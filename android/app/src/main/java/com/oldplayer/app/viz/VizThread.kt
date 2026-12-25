package com.oldplayer.app.viz

import android.content.Context
import android.graphics.SurfaceTexture
import android.opengl.*
import android.os.PowerManager
import com.oldplayer.core.audio.PlaybackEngine
import com.oldplayer.core.audio.PlaybackState
import com.oldplayer.core.visuals.*
import kotlin.concurrent.thread

/** Owns the OpenGL context and draws until [close]. One per visible surface. */
class VizThread(private val context: Context, private val surface: SurfaceTexture, width: Int, height: Int, private val book: VizBook,
                private val engine: PlaybackEngine, private val preset: () -> VizPreset, private val lowRes: () -> Boolean, private val failed: (String) -> Unit) {
    @Volatile private var running = true
    @Volatile private var size = width to height
    private val worker = thread(name = "visuals") { try { run() } catch (e: Exception) { if (running) failed(e.message ?: e.toString()) } finally { surface.release() } }

    fun resize(width: Int, height: Int) { size = width to height }

    /** The surface belongs to this thread and is released by it. */
    fun close() { running = false }

    private fun run() {
        val display = EGL14.eglGetDisplay(EGL14.EGL_DEFAULT_DISPLAY)
        val version = IntArray(2)
        check(EGL14.eglInitialize(display, version, 0, version, 1)) { "EGL 无法启动" }
        val configs = arrayOfNulls<EGLConfig>(1)
        val count = IntArray(1)
        val wanted = intArrayOf(EGL14.EGL_RENDERABLE_TYPE, EGLExt.EGL_OPENGL_ES3_BIT_KHR, EGL14.EGL_SURFACE_TYPE, EGL14.EGL_WINDOW_BIT,
            EGL14.EGL_RED_SIZE, 8, EGL14.EGL_GREEN_SIZE, 8, EGL14.EGL_BLUE_SIZE, 8, EGL14.EGL_NONE)
        check(EGL14.eglChooseConfig(display, wanted, 0, configs, 0, 1, count, 0) && count[0] > 0) { "此设备不支持 OpenGL ES 3" }
        val gl = EGL14.eglCreateContext(display, configs[0], EGL14.EGL_NO_CONTEXT, intArrayOf(EGL14.EGL_CONTEXT_CLIENT_VERSION, 3, EGL14.EGL_NONE), 0)
        val target = EGL14.eglCreateWindowSurface(display, configs[0], surface, intArrayOf(EGL14.EGL_NONE), 0)
        try {
            check(gl != EGL14.EGL_NO_CONTEXT && target != EGL14.EGL_NO_SURFACE && EGL14.eglMakeCurrent(display, target, target, gl)) { "无法创建 OpenGL ES 3 画面" }
            draw(display, target)
        } finally {
            EGL14.eglMakeCurrent(display, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_CONTEXT)
            if (target != EGL14.EGL_NO_SURFACE) EGL14.eglDestroySurface(display, target)
            if (gl != EGL14.EGL_NO_CONTEXT) EGL14.eglDestroyContext(display, gl) // takes every GL object with it
            EGL14.eglReleaseThread()
        }
    }

    private fun draw(display: EGLDisplay, target: EGLSurface) {
        val renderer = VizRenderer(context.assets, book, System.nanoTime().toInt())
        val audio = AudioAnalyzer()
        val power = context.getSystemService(PowerManager::class.java)
        var last = System.nanoTime()
        var shown: VizPreset? = null
        var shownLowRes = false
        var shownWidth = 0
        var shownHeight = 0
        var saving = false
        var frames = 0
        while (running) {
            if (frames++ % 120 == 0) saving = power.isPowerSaveMode
            // 60 frames a second at most, 30 when the phone saves power, whatever the screen can do.
            val wait = (if (saving) 33_000_000L else 16_300_000L) - (System.nanoTime() - last)
            if (wait > 500_000) Thread.sleep(wait / 1_000_000, (wait % 1_000_000).toInt())
            val now = System.nanoTime()
            val dt = (now - last) / 1e9
            last = now
            val (w, h) = size
            if (w < 2 || h < 2) { Thread.sleep(40); continue }
            val wanted = preset()
            val wantLow = lowRes()
            val paused = engine.state == PlaybackState.Paused
            val changed = shown !== wanted || shownLowRes != wantLow || shownWidth != w || shownHeight != h
            if (paused) {
                // Freeze the current frame and analyser state while paused; redraw only if preset, quality, or size changes.
                if (!changed) { Thread.sleep(80); continue }
            } else {
                audio.update(engine::snapshot, engine.tap.sampleRate, wanted.barCount, dt)
                if (audio.idle && !changed) { Thread.sleep(80); continue } // the last picture stays up at no cost
            }
            renderer.render(wanted, audio, w, h, if (paused) 0.0 else dt, wantLow)
            shown = wanted
            shownLowRes = wantLow
            shownWidth = w
            shownHeight = h
            if (!EGL14.eglSwapBuffers(display, target)) return
        }
    }
}
