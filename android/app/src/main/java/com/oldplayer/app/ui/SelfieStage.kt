package com.oldplayer.app.ui

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Bitmap
import android.graphics.SurfaceTexture
import android.hardware.camera2.*
import android.opengl.*
import android.os.Handler
import android.os.HandlerThread
import android.os.Looper
import android.view.Surface
import com.oldplayer.core.ErrorLog
import com.oldplayer.core.audio.SelfieEffect
import com.oldplayer.core.t
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.math.max

/**
 * The picture of Selfie Sing: camera -> graphics chip -> screen, and while recording also -> video encoder, with the lyrics laid
 * over it. Without a camera a still picture takes its place. One thread owns the camera and the graphics.
 */
class SelfieStage(private val context: Context, private val onState: (String?) -> Unit) {
    private val thread = HandlerThread("selfie").apply { start() }
    private val gl = Handler(thread.looper)
    private val main = Handler(Looper.getMainLooper())
    @Volatile private var closed = false

    @Volatile var effect: SelfieEffect = SelfieEffect.ALL[0]
    /** How far the screen is turned from its natural position, in quarter turns. */
    @Volatile var turn = 0
    val hasBothSides: Boolean = try {
        val sides = cameras().mapNotNull { it.second.get(CameraCharacteristics.LENS_FACING) }
        CameraCharacteristics.LENS_FACING_FRONT in sides && CameraCharacteristics.LENS_FACING_BACK in sides
    } catch (_: Exception) { false }

    // ---- graphics ------------------------------------------------------------------------------

    private var display = EGL14.EGL_NO_DISPLAY
    private var egl = EGL14.EGL_NO_CONTEXT
    private var config: EGLConfig? = null
    private var nowhere = EGL14.EGL_NO_SURFACE
    private var screen = EGL14.EGL_NO_SURFACE
    private var screenWidth = 0
    private var screenHeight = 0
    private var cameraProgram = 0
    private var flatProgram = 0
    private var cameraTexture = 0
    private var stillTexture = 0
    private var wordsTexture = 0
    private var frames: SurfaceTexture? = null
    private val frameMatrix = FloatArray(16)
    private var hasFrame = false
    private var hasStill = false
    private var stillRatio = 1f
    private var bufferWidth = 1280
    private var bufferHeight = 720
    private var sensorTurn = 270

    private fun onGl(work: () -> Unit) {
        gl.post {
            if (closed) return@post
            try { ready(); work() } catch (e: Exception) { ErrorLog.write("selfie", e.message ?: "$e", e); tell(t("画面出错：${e.message}", "Picture failed: ${e.message}")) }
        }
    }

    private fun tell(text: String?) { main.post { if (!closed) onState(text) } }

    private fun ready() {
        if (egl != EGL14.EGL_NO_CONTEXT) return
        display = EGL14.eglGetDisplay(EGL14.EGL_DEFAULT_DISPLAY)
        val version = IntArray(2)
        check(EGL14.eglInitialize(display, version, 0, version, 1)) { "EGL" }
        val found = arrayOfNulls<EGLConfig>(1)
        val count = IntArray(1)
        EGL14.eglChooseConfig(display, intArrayOf(EGL14.EGL_RED_SIZE, 8, EGL14.EGL_GREEN_SIZE, 8, EGL14.EGL_BLUE_SIZE, 8, EGL14.EGL_ALPHA_SIZE, 8,
            EGL14.EGL_RENDERABLE_TYPE, EGL14.EGL_OPENGL_ES2_BIT, EGL14.EGL_SURFACE_TYPE, EGL14.EGL_WINDOW_BIT or EGL14.EGL_PBUFFER_BIT, RECORDABLE, 1, EGL14.EGL_NONE), 0, found, 0, 1, count, 0)
        config = found[0] ?: throw IllegalStateException("EGL config")
        egl = EGL14.eglCreateContext(display, config, EGL14.EGL_NO_CONTEXT, intArrayOf(EGL14.EGL_CONTEXT_CLIENT_VERSION, 2, EGL14.EGL_NONE), 0)
        check(egl != EGL14.EGL_NO_CONTEXT) { "EGL context" }
        nowhere = EGL14.eglCreatePbufferSurface(display, config, intArrayOf(EGL14.EGL_WIDTH, 1, EGL14.EGL_HEIGHT, 1, EGL14.EGL_NONE), 0)
        EGL14.eglMakeCurrent(display, nowhere, nowhere, egl)
        cameraProgram = program(CAMERA)
        flatProgram = program(FLAT)
        val names = IntArray(3)
        GLES20.glGenTextures(3, names, 0)
        cameraTexture = names[0]
        stillTexture = names[1]
        wordsTexture = names[2]
        smooth(GLES11Ext.GL_TEXTURE_EXTERNAL_OES, cameraTexture)
        smooth(GLES20.GL_TEXTURE_2D, stillTexture)
        smooth(GLES20.GL_TEXTURE_2D, wordsTexture)
    }

    private fun smooth(kind: Int, name: Int) {
        GLES20.glBindTexture(kind, name)
        for ((key, value) in listOf(GLES20.GL_TEXTURE_MIN_FILTER to GLES20.GL_LINEAR, GLES20.GL_TEXTURE_MAG_FILTER to GLES20.GL_LINEAR,
            GLES20.GL_TEXTURE_WRAP_S to GLES20.GL_CLAMP_TO_EDGE, GLES20.GL_TEXTURE_WRAP_T to GLES20.GL_CLAMP_TO_EDGE)) GLES20.glTexParameteri(kind, key, value)
    }

    private fun program(fragment: String): Int {
        fun shader(kind: Int, source: String) = GLES20.glCreateShader(kind).also {
            GLES20.glShaderSource(it, source)
            GLES20.glCompileShader(it)
            val ok = IntArray(1)
            GLES20.glGetShaderiv(it, GLES20.GL_COMPILE_STATUS, ok, 0)
            check(ok[0] != 0) { "shader: ${GLES20.glGetShaderInfoLog(it)}" }
        }
        return GLES20.glCreateProgram().also {
            GLES20.glAttachShader(it, shader(GLES20.GL_VERTEX_SHADER, VERTEX))
            GLES20.glAttachShader(it, shader(GLES20.GL_FRAGMENT_SHADER, fragment))
            GLES20.glLinkProgram(it)
        }
    }

    /** Where the picture is shown; null takes the screen away. */
    fun show(surface: SurfaceTexture?, width: Int, height: Int, done: () -> Unit = {}) {
        if (closed) { done(); return }
        gl.post {
            try {
                if (!closed) {
                    ready()
                    EGL14.eglMakeCurrent(display, nowhere, nowhere, egl)
                    if (screen != EGL14.EGL_NO_SURFACE) EGL14.eglDestroySurface(display, screen)
                    screen = if (surface == null) EGL14.EGL_NO_SURFACE else EGL14.eglCreateWindowSurface(display, config, surface, intArrayOf(EGL14.EGL_NONE), 0)
                    screenWidth = width
                    screenHeight = height
                    drawScreen()
                }
            } catch (e: Exception) { ErrorLog.write("selfie", e.message ?: "$e", e) }
            done()
        }
    }

    /** What stands in for the camera. */
    fun still(picture: Bitmap?) = onGl {
        hasStill = picture != null
        if (picture != null) {
            GLES20.glBindTexture(GLES20.GL_TEXTURE_2D, stillTexture)
            GLUtils.texImage2D(GLES20.GL_TEXTURE_2D, 0, picture, 0)
            stillRatio = picture.width / picture.height.toFloat()
        }
        drawScreen()
    }

    private fun drawScreen() {
        if (screen == EGL14.EGL_NO_SURFACE) return
        if (!EGL14.eglMakeCurrent(display, screen, screen, egl)) return
        drawPicture(screenWidth, screenHeight)
        EGL14.eglSwapBuffers(display, screen)
    }

    private val quad = floats(-1f, -1f, 1f, -1f, -1f, 1f, 1f, 1f)
    private val corners = floats(0f, 0f, 1f, 0f, 0f, 1f, 1f, 1f)
    private val place = FloatArray(16)
    private val upright = FloatArray(16).also { Matrix.setIdentityM(it, 0) }
    // Bitmaps begin at the top.
    private val flipped = FloatArray(16).also { Matrix.setIdentityM(it, 0); it[5] = -1f; it[13] = 1f }

    private fun drawPicture(width: Int, height: Int) {
        GLES20.glViewport(0, 0, width, height)
        GLES20.glClearColor(0f, 0f, 0f, 1f)
        GLES20.glClear(GLES20.GL_COLOR_BUFFER_BIT)
        GLES20.glDisable(GLES20.GL_BLEND)
        if (hasFrame) {
            // The camera's matrix turns the picture upright for the device's natural position; the rest is the way the screen is turned.
            val lying = sensorTurn % 180 != 0
            val w = if (lying) bufferHeight else bufferWidth
            val h = if (lying) bufferWidth else bufferHeight
            val quarter = turn
            fit(if (quarter % 2 == 0) w / h.toFloat() else h / w.toFloat(), width, height)
            Matrix.rotateM(place, 0, 90f * quarter, 0f, 0f, 1f)
            draw(cameraProgram, GLES11Ext.GL_TEXTURE_EXTERNAL_OES, cameraTexture, place, frameMatrix, effect.matrix)
        } else if (hasStill) {
            fit(stillRatio, width, height)
            draw(flatProgram, GLES20.GL_TEXTURE_2D, stillTexture, place, flipped, null)
        }
    }

    /** Fills the whole area and cuts off what sticks out. */
    private fun fit(ratio: Float, width: Int, height: Int) {
        val area = width / height.toFloat()
        Matrix.setIdentityM(place, 0)
        Matrix.scaleM(place, 0, max(1f, ratio / area), max(1f, area / ratio), 1f)
    }

    private fun draw(program: Int, kind: Int, texture: Int, position: FloatArray, sample: FloatArray, colours: FloatArray?) {
        GLES20.glUseProgram(program)
        GLES20.glActiveTexture(GLES20.GL_TEXTURE0)
        GLES20.glBindTexture(kind, texture)
        GLES20.glUniform1i(GLES20.glGetUniformLocation(program, "picture"), 0)
        GLES20.glUniformMatrix4fv(GLES20.glGetUniformLocation(program, "place"), 1, false, position, 0)
        GLES20.glUniformMatrix4fv(GLES20.glGetUniformLocation(program, "from"), 1, false, sample, 0)
        if (colours != null) GLES20.glUniform4fv(GLES20.glGetUniformLocation(program, "colours"), 3, colours, 0)
        for ((name, data) in listOf("corner" to quad, "at" to corners)) {
            val slot = GLES20.glGetAttribLocation(program, name)
            GLES20.glEnableVertexAttribArray(slot)
            GLES20.glVertexAttribPointer(slot, 2, GLES20.GL_FLOAT, false, 0, data)
        }
        GLES20.glDrawArrays(GLES20.GL_TRIANGLE_STRIP, 0, 4)
    }

    // ---- recording -----------------------------------------------------------------------------

    /** Takes the pictures of a recording. All calls arrive on the graphics thread. */
    interface Film {
        val width: Int
        val height: Int
        /** The lyrics now, laid over the lower end of the picture; its height is up to the film. */
        fun words(): Bitmap
        /** When the picture being drawn belongs, in ns from the start; -1 once it is over. */
        fun time(): Long
        fun drawn()
        fun over()
    }

    private var film: Film? = null
    private var filmSurface = EGL14.EGL_NO_SURFACE

    fun record(target: Surface, film: Film) = onGl {
        filmSurface = EGL14.eglCreateWindowSurface(display, config, target, intArrayOf(EGL14.EGL_NONE), 0)
        check(filmSurface != EGL14.EGL_NO_SURFACE) { "encoder surface" }
        this.film = film
        nextFrame(android.os.SystemClock.uptimeMillis())
    }

    private fun nextFrame(due: Long) {
        val film = film ?: return
        val time = film.time()
        if (closed || time < 0) return endFilm()
        try {
            val words = film.words()
            check(EGL14.eglMakeCurrent(display, filmSurface, filmSurface, egl)) { "encoder" }
            drawPicture(film.width, film.height)
            GLES20.glBindTexture(GLES20.GL_TEXTURE_2D, wordsTexture)
            GLUtils.texImage2D(GLES20.GL_TEXTURE_2D, 0, words, 0)
            GLES20.glEnable(GLES20.GL_BLEND)
            GLES20.glBlendFunc(GLES20.GL_ONE, GLES20.GL_ONE_MINUS_SRC_ALPHA)
            val share = words.height / film.height.toFloat()
            Matrix.setIdentityM(place, 0)
            Matrix.translateM(place, 0, 0f, share - 1, 0f)
            Matrix.scaleM(place, 0, 1f, share, 1f)
            draw(flatProgram, GLES20.GL_TEXTURE_2D, wordsTexture, place, flipped, null)
            EGLExt.eglPresentationTimeANDROID(display, filmSurface, time)
            EGL14.eglSwapBuffers(display, filmSurface)
            film.drawn()
        } catch (e: Exception) {
            ErrorLog.write("take", e.message ?: "$e", e)
            return endFilm()
        }
        val next = max(due + 33, android.os.SystemClock.uptimeMillis())
        gl.postAtTime({ nextFrame(next) }, next)
    }

    private fun endFilm() {
        val ended = film ?: return
        film = null
        EGL14.eglMakeCurrent(display, nowhere, nowhere, egl)
        EGL14.eglDestroySurface(display, filmSurface)
        filmSurface = EGL14.EGL_NO_SURFACE
        ended.over()
    }

    // ---- camera --------------------------------------------------------------------------------

    private var device: CameraDevice? = null
    private var session: CameraCaptureSession? = null
    private var asked = 0 // counts, so that a camera which opens too late is closed again

    private fun cameras(): List<Pair<String, CameraCharacteristics>> {
        val all = context.getSystemService(CameraManager::class.java) ?: return emptyList()
        return all.cameraIdList.map { it to all.getCameraCharacteristics(it) }
    }

    @SuppressLint("MissingPermission") // whoever calls has it; without, the exception says so
    fun openCamera(front: Boolean) = onGl {
        if (cameraOff) return@onGl
        stopCamera()
        val mine = ++asked
        try {
            val facing = if (front) CameraCharacteristics.LENS_FACING_FRONT else CameraCharacteristics.LENS_FACING_BACK
            val all = cameras()
            val (id, about) = all.firstOrNull { it.second.get(CameraCharacteristics.LENS_FACING) == facing } ?: all.firstOrNull()
                ?: return@onGl tell(t("没有摄像头，以封面作背景", "No camera, the cover is the background"))
            val sizes = about.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP)?.getOutputSizes(SurfaceTexture::class.java).orEmpty()
            // 16:9 if there is, and no more than the recording needs.
            val size = sizes.filter { it.width <= 1280 && it.height <= 960 }.maxWithOrNull(compareBy({ it.width * 9 == it.height * 16 }, { it.width * it.height })) ?: sizes.first()
            bufferWidth = size.width
            bufferHeight = size.height
            sensorTurn = about.get(CameraCharacteristics.SENSOR_ORIENTATION) ?: 270
            val into = frames ?: SurfaceTexture(cameraTexture).also { made ->
                frames = made
                made.setOnFrameAvailableListener({ onFrame(it) }, gl)
            }
            into.setDefaultBufferSize(size.width, size.height)
            context.getSystemService(CameraManager::class.java).openCamera(id, object : CameraDevice.StateCallback() {
                override fun onOpened(camera: CameraDevice) {
                    if (closed || mine != asked) { camera.close(); return }
                    device = camera
                    try { begin(camera, Surface(into)) } catch (e: Exception) { lost(camera, e.message ?: "$e") }
                }
                override fun onDisconnected(camera: CameraDevice) = lost(camera, t("被其他应用占用", "taken by another app"))
                override fun onError(camera: CameraDevice, error: Int) = lost(camera, "$error")
            }, gl)
        } catch (_: SecurityException) {
            tell(t("需要摄像头权限", "Camera permission required"))
        } catch (e: CameraAccessException) {
            ErrorLog.write("selfie", e.message ?: "$e", e)
            tell(when (e.reason) {
                CameraAccessException.CAMERA_DISABLED -> t("系统停用了摄像头", "The camera is switched off in the system")
                CameraAccessException.CAMERA_IN_USE, CameraAccessException.MAX_CAMERAS_IN_USE -> t("摄像头正被其他应用使用", "Another app is using the camera")
                else -> t("摄像头不可用", "Camera unavailable")
            })
        }
    }

    private fun lost(camera: CameraDevice, why: String) {
        camera.close()
        if (device !== camera) return
        device = null
        session = null
        hasFrame = false
        drawScreen()
        tell(t("摄像头不可用：$why", "Camera unavailable: $why"))
    }

    @Suppress("DEPRECATION") // the replacement needs a newer Android than the oldest one supported
    private fun begin(camera: CameraDevice, target: Surface) {
        val request = camera.createCaptureRequest(CameraDevice.TEMPLATE_RECORD).apply {
            addTarget(target)
            set(CaptureRequest.CONTROL_AF_MODE, CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_VIDEO)
        }
        camera.createCaptureSession(listOf(target), object : CameraCaptureSession.StateCallback() {
            override fun onConfigured(s: CameraCaptureSession) {
                if (device !== camera) return
                session = s
                try { s.setRepeatingRequest(request.build(), null, gl) } catch (e: CameraAccessException) { lost(camera, e.message ?: "$e") } catch (_: IllegalStateException) { }
            }
            override fun onConfigureFailed(s: CameraCaptureSession) = lost(camera, "session")
        }, gl)
    }

    private fun onFrame(from: SurfaceTexture) {
        if (closed || device == null) return
        EGL14.eglMakeCurrent(display, nowhere, nowhere, egl)
        from.updateTexImage()
        from.getTransformMatrix(frameMatrix)
        if (!hasFrame) { hasFrame = true; tell(null) }
        drawScreen()
    }

    private fun stopCamera() {
        try { session?.close() } catch (_: IllegalStateException) { }
        session = null
        device?.close()
        device = null
        hasFrame = false
    }

    fun closeCamera() = onGl { asked++; stopCamera(); drawScreen() }

    fun close() {
        if (closed) return
        gl.post {
            closed = true
            asked++
            stopCamera()
            endFilm()
            frames?.release()
            if (egl != EGL14.EGL_NO_CONTEXT) {
                EGL14.eglMakeCurrent(display, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_CONTEXT)
                if (screen != EGL14.EGL_NO_SURFACE) EGL14.eglDestroySurface(display, screen)
                EGL14.eglDestroySurface(display, nowhere)
                EGL14.eglDestroyContext(display, egl)
                EGL14.eglReleaseThread()
            }
            thread.quitSafely()
        }
    }

    companion object {
        /** For tests: the camera stays off. */
        @Volatile var cameraOff = false
        private const val RECORDABLE = 0x3142 // EGL_RECORDABLE_ANDROID
        private const val VERTEX = "attribute vec2 corner; attribute vec2 at; uniform mat4 place; uniform mat4 from; varying vec2 spot;\n" +
            "void main() { gl_Position = place * vec4(corner, 0.0, 1.0); spot = (from * vec4(at, 0.0, 1.0)).xy; }"
        private const val FLAT = "precision mediump float; varying vec2 spot; uniform sampler2D picture; void main() { gl_FragColor = texture2D(picture, spot); }"
        private const val CAMERA = "#extension GL_OES_EGL_image_external : require\nprecision mediump float; varying vec2 spot; uniform samplerExternalOES picture; uniform vec4 colours[3];\n" +
            "void main() { vec4 c = vec4(texture2D(picture, spot).rgb, 1.0); gl_FragColor = vec4(clamp(vec3(dot(colours[0], c), dot(colours[1], c), dot(colours[2], c)), 0.0, 1.0), 1.0); }"

        private fun floats(vararg v: Float) = ByteBuffer.allocateDirect(v.size * 4).order(ByteOrder.nativeOrder()).asFloatBuffer().apply { put(v); position(0) }
    }
}
