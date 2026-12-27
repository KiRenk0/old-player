package com.oldplayer.app.viz

import android.content.res.AssetManager
import android.opengl.GLES30.*
import com.oldplayer.core.visuals.*
import java.nio.ByteBuffer
import java.nio.ByteOrder

/** Draws one frame of a preset with the shaders in shared/shaders. The same sequence as windows/.../VizRenderer.cs, on OpenGL ES 3. */
class VizRenderer(assets: AssetManager, book: VizBook, seed: Int) {
    private class Program(val id: Int) {
        val uAudio = glGetUniformLocation(id, "uAudio")
        val uPrev = glGetUniformLocation(id, "uPrev")
        val uRes = glGetUniformLocation(id, "uRes")
        val uTime = glGetUniformLocation(id, "uTime")
        val uStep = glGetUniformLocation(id, "uStep")
        val uBand = glGetUniformLocation(id, "uBand")
        val uBeat = glGetUniformLocation(id, "uBeat")
        val uPal0 = glGetUniformLocation(id, "uPal0")
        val uPal1 = glGetUniformLocation(id, "uPal1")
        val uPal2 = glGetUniformLocation(id, "uPal2")
        val uPal3 = glGetUniformLocation(id, "uPal3")
        val uLook = glGetUniformLocation(id, "uLook")
        val uBars = glGetUniformLocation(id, "uBars")
        val uFade = glGetUniformLocation(id, "uFade")
        val uWarpA = glGetUniformLocation(id, "uWarpA")
        val uWarpB = glGetUniformLocation(id, "uWarpB")
        val uWarpC = glGetUniformLocation(id, "uWarpC")
        val uPlace = glGetUniformLocation(id, "uPlace")
        val uBack = glGetUniformLocation(id, "uBack")
        val uAnchor = glGetUniformLocation(id, "uAnchor")
        val uPoints = glGetUniformLocation(id, "uPoints")
        val uLineA = glGetUniformLocation(id, "uLineA")
        val uLineB = glGetUniformLocation(id, "uLineB")
        val uInk = glGetUniformLocation(id, "uInk")

        fun set4(loc: Int, v: FloatArray) = glUniform4f(loc, v[0], v[1], v[2], v[3])
    }

    private val alchemy = AlchemyDirector(book.alchemy, seed)
    private val programs: Map<String, Program>
    private val customPrograms = HashMap<String, Program>()
    private val failedShaders = HashSet<String>()
    private val quadVert: String
    private var preset: VizPreset? = null
    private var frame: VizFrame? = null
    private val vao = IntArray(1)
    private val audioTexture = IntArray(1)
    private val fbo = IntArray(2)
    private val textures = IntArray(2)
    private val upload = ByteBuffer.allocateDirect(AudioAnalyzer.POINTS * 2 * 4 * 4).order(ByteOrder.nativeOrder()).asFloatBuffer()
    private var front = 0
    private var width = 0
    private var height = 0
    private var time = 0.0
    private var sinceCommit = 0.0
    private var dirtyFeedback = false
    private var audioUploaded = false

    init {
        fun text(name: String) = assets.open("shaders/$name").use { it.readBytes().decodeToString() }
        val common = text("common.glsl")
        fun source(name: String) = "$HEADER\n$common\n${text(name)}"
        quadVert = source("quad.vert")
        programs = listOf("warp" to "quad", "ribbon" to "ribbon", "bars" to "quad", "mist" to "quad", "present" to "quad")
            .associate { (name, vertex) -> name to link(name, source("$vertex.vert"), source("$name.frag")) }
        glGenVertexArrays(1, vao, 0)
        glGenTextures(1, audioTexture, 0)
        glBindTexture(GL_TEXTURE_2D, audioTexture[0])
        glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA16F, AudioAnalyzer.POINTS, 2, 0, GL_RGBA, GL_FLOAT, null)
        sampling()
    }

    private fun sampling() {
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR)
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR)
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE)
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE)
    }

    private fun link(name: String, vertex: String, fragment: String): Program {
        val ok = IntArray(1)
        fun compile(type: Int, source: String): Int {
            val s = glCreateShader(type)
            glShaderSource(s, source)
            glCompileShader(s)
            glGetShaderiv(s, GL_COMPILE_STATUS, ok, 0)
            check(ok[0] != 0) { "$name: ${glGetShaderInfoLog(s)}" }
            return s
        }
        val v = compile(GL_VERTEX_SHADER, vertex)
        val f = compile(GL_FRAGMENT_SHADER, fragment)
        val p = glCreateProgram()
        glAttachShader(p, v)
        glAttachShader(p, f)
        glLinkProgram(p)
        glGetProgramiv(p, GL_LINK_STATUS, ok, 0)
        check(ok[0] != 0) { "$name: ${glGetProgramInfoLog(p)}" }
        glDeleteShader(v)
        glDeleteShader(f)
        return Program(p)
    }

    private fun resize(w: Int, h: Int) {
        if (w == width && h == height) return
        width = w
        height = h
        if (fbo[0] == 0) { glGenFramebuffers(2, fbo, 0); glGenTextures(2, textures, 0) }
        for (i in 0..1) {
            glBindTexture(GL_TEXTURE_2D, textures[i])
            // Ten bits per channel: with eight, slow fades stall and leave grey ghosts.
            glTexImage2D(GL_TEXTURE_2D, 0, GL_RGB10_A2, w, h, 0, GL_RGBA, GL_UNSIGNED_INT_2_10_10_10_REV, null)
            sampling()
            glBindFramebuffer(GL_FRAMEBUFFER, fbo[i])
            glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, textures[i], 0)
            glClearColor(0f, 0f, 0f, 1f)
            glClear(GL_COLOR_BUFFER_BIT)
        }
    }

    private fun clearFeedback() {
        for (i in 0..1) {
            if (fbo[i] == 0) continue
            glBindFramebuffer(GL_FRAMEBUFFER, fbo[i])
            glClearColor(0f, 0f, 0f, 1f)
            glClear(GL_COLOR_BUFFER_BIT)
        }
    }

    private fun blitToScreen(texIndex: Int, w: Int, h: Int, audio: AudioAnalyzer, dt: Double, frame: VizFrame, look: FloatArray) {
        glViewport(0, 0, w, h)
        glBindFramebuffer(GL_FRAMEBUFFER, 0)
        glActiveTexture(GL_TEXTURE1)
        glBindTexture(GL_TEXTURE_2D, textures[texIndex])
        val p = use("present", audio, dt, frame)
        p.set4(p.uLook, look)
        glDrawArrays(GL_TRIANGLES, 0, 3)
    }

    fun render(preset: VizPreset, audio: AudioAnalyzer, w: Int, h: Int, elapsed: Double, lowRes: Boolean = false) {
        if (w < 2 || h < 2) return
        val uploadAudio = !audioUploaded || elapsed > 0.0
        val dt = elapsed.coerceIn(0.0005, 0.1)
        time += dt
        if (preset.kind == "alchemy") frame = alchemy.next(dt, audio.beat) else if (preset !== this.preset) frame = VizFrame(preset)
        this.preset = preset
        val frame = frame!!

        val (rw, rh) = VizQuality.renderSize(w, h, lowRes)
        val scaled = rw != w || rh != h
        resize(rw, rh)
        glViewport(0, 0, rw, rh)
        glDisable(GL_DEPTH_TEST)
        glDisable(GL_CULL_FACE)
        glDisable(GL_SCISSOR_TEST)
        glDisable(GL_BLEND)
        glDisable(GL_DITHER)
        glBindVertexArray(vao[0])
        glActiveTexture(GL_TEXTURE0)
        glBindTexture(GL_TEXTURE_2D, audioTexture[0])
        if (uploadAudio) {
            upload.clear()
            upload.put(audio.texture).flip()
            glTexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, AudioAnalyzer.POINTS, 2, GL_RGBA, GL_FLOAT, upload)
            audioUploaded = true
        }

        if (preset.kind == "shader" && !preset.shader.isNullOrEmpty()) {
            val custom = customProgram(preset.id, preset.shader!!)
            if (scaled) { glBindFramebuffer(GL_FRAMEBUFFER, fbo[0]); dirtyFeedback = true }
            else glBindFramebuffer(GL_FRAMEBUFFER, 0)
            if (custom != null) {
                glUseProgram(custom.id)
                glUniform1i(custom.uAudio, 0)
                glUniform2f(custom.uRes, width.toFloat(), height.toFloat())
                glUniform1f(custom.uTime, (time % 3600).toFloat())
                glUniform4f(custom.uBand, audio.bass, audio.mid, audio.treble, audio.level)
                glUniform1f(custom.uBeat, audio.beat)
                glDrawArrays(GL_TRIANGLES, 0, 3)
            } else {
                val bars = use("bars", audio, dt, frame)
                bars.set4(bars.uBars, preset.bars)
                glDrawArrays(GL_TRIANGLES, 0, 3)
            }
            if (scaled) blitToScreen(0, w, h, audio, dt, frame, ZERO_LOOK)
            return
        }

        if (preset.kind == "bars") {
            if (scaled) { glBindFramebuffer(GL_FRAMEBUFFER, fbo[0]); dirtyFeedback = true }
            else glBindFramebuffer(GL_FRAMEBUFFER, 0)
            val bars = use("bars", audio, dt, frame)
            bars.set4(bars.uBars, preset.bars)
            glDrawArrays(GL_TRIANGLES, 0, 3)
            if (scaled) blitToScreen(0, w, h, audio, dt, frame, ZERO_LOOK)
            return
        }

        if (dirtyFeedback) { clearFeedback(); dirtyFeedback = false }

        // Always redraw from the last committed frame; keep the result only when a commit is due.
        sinceCommit += dt
        val back = 1 - front
        glBindFramebuffer(GL_FRAMEBUFFER, fbo[back])
        glActiveTexture(GL_TEXTURE1)
        glBindTexture(GL_TEXTURE_2D, textures[front])
        if (preset.kind == "mist") {
            val p = use("mist", audio, sinceCommit, frame)
            p.set4(p.uBars, preset.bars)
            p.set4(p.uFade, preset.fade)
            glDrawArrays(GL_TRIANGLES, 0, 3)
        } else {
            var p = use("warp", audio, sinceCommit, frame)
            p.set4(p.uWarpA, frame.warpA)
            p.set4(p.uWarpB, frame.warpB)
            p.set4(p.uWarpC, frame.warpC)
            p.set4(p.uFade, frame.fade)
            p.set4(p.uPlace, frame.place)
            glUniform4f(p.uBack, frame.back[0], frame.back[1], frame.back[2], frame.sink)
            glDrawArrays(GL_TRIANGLES, 0, 3)

            glEnable(GL_BLEND)
            glBlendFunc(GL_ONE, if (frame.max) GL_ONE else GL_ONE_MINUS_SRC_ALPHA)
            glBlendEquation(if (frame.max) GL_MAX else GL_FUNC_ADD)
            p = use("ribbon", audio, dt, frame)
            p.set4(p.uAnchor, frame.anchor)
            for (line in frame.lines) {
                val points = when (line.a[0].toInt()) { 0 -> 900; 8 -> 26; 9 -> 90; 10 -> 28; 7 -> 160; else -> 360 }
                glUniform1f(p.uPoints, points.toFloat())
                p.set4(p.uLineA, line.a)
                p.set4(p.uLineB, line.b)
                p.set4(p.uInk, line.ink)
                glDrawArraysInstanced(GL_TRIANGLES, 0, points * 6, maxOf(1, line.a[1].toInt()))
            }
            glBlendEquation(GL_FUNC_ADD)
            glDisable(GL_BLEND)
        }
        if (sinceCommit >= COMMIT_SECONDS - 0.001) { front = back; sinceCommit = 0.0 }

        blitToScreen(back, w, h, audio, dt, frame, preset.look)
    }

    private fun customProgram(id: String, body: String): Program? {
        customPrograms[id]?.let { return it }
        if (id in failedShaders) return null
        return try {
            link(id, quadVert, CustomShader.wrapEs(body)).also { customPrograms[id] = it }
        } catch (e: Exception) {
            failedShaders.add(id)
            com.oldplayer.core.ErrorLog.write("shader", "Custom shader '$id' failed: ${e.message}")
            null
        }
    }

    private fun use(name: String, audio: AudioAnalyzer, dt: Double, frame: VizFrame): Program {
        val p = programs.getValue(name)
        glUseProgram(p.id)
        glUniform1i(p.uAudio, 0)
        glUniform1i(p.uPrev, 1)
        glUniform2f(p.uRes, width.toFloat(), height.toFloat())
        glUniform1f(p.uTime, (time % 3600).toFloat())
        glUniform1f(p.uStep, (dt * 60).toFloat())
        glUniform4f(p.uBand, audio.bass, audio.mid, audio.treble, audio.level)
        glUniform1f(p.uBeat, audio.beat)
        val pal = frame.palette
        glUniform3f(p.uPal0, pal[0][0], pal[0][1], pal[0][2])
        glUniform3f(p.uPal1, pal[1][0], pal[1][1], pal[1][2])
        glUniform3f(p.uPal2, pal[2][0], pal[2][1], pal[2][2])
        glUniform3f(p.uPal3, pal[3][0], pal[3][1], pal[3][2])
        return p
    }

    private companion object {
        const val HEADER = "#version 300 es\nprecision highp float;\nprecision highp int;\nprecision highp sampler2D;"
        /** Trails are laid down this often. The gap between neighbouring lines is part of the look. */
        const val COMMIT_SECONDS = 1 / 30.0
        val ZERO_LOOK = floatArrayOf(0f, 0f, 0f, 0f)
    }
}
