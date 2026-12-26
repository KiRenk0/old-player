package com.oldplayer.app.skins

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.*
import android.hardware.camera2.*
import android.os.Handler
import android.os.HandlerThread
import android.view.Surface
import android.view.TextureView
import android.view.View
import androidx.compose.foundation.*
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.unit.*
import androidx.compose.ui.viewinterop.AndroidView
import com.oldplayer.app.ui.*
import com.oldplayer.core.lyrics.LyricStyle
import com.oldplayer.core.lyrics.SelfieFilter
import com.oldplayer.core.t
import kotlinx.coroutines.delay
import kotlin.math.sqrt

private val SingAccent = Color(0xFFFF3B6B)

/**
 * Full-screen Selfie Sing stage using built-in Camera2 -> GPU TextureView (zero CPU frame copies),
 * GPU ColorMatrixColorFilter presets, beat-reactive border glow, graceful album-art fallback,
 * Apple Music Sing vocal attenuator slider, and word-by-word karaoke lyrics.
 */
@Composable
fun SelfieSingPage() {
    val ui = LocalUi.current
    var useFront by remember { mutableStateOf(true) }
    var hudVisible by remember { mutableStateOf(true) }
    var cameraError by remember { mutableStateOf<String?>(null) }
    var cameraActive by remember { mutableStateOf(false) }
    var beatEnergy by remember { mutableFloatStateOf(0f) }

    val filter = SelfieFilter.parse(ui.selfieFilter)
    val style = LyricStyle.parse(ui.lyricStyle)

    // Sample AudioTap energy smoothly (~25 fps) for stage glow
    LaunchedEffect(ui.playing) {
        val left = FloatArray(256)
        val right = FloatArray(256)
        while (true) {
            if (ui.playing && ui.player.engine.snapshot(left, right)) {
                var sum = 0.0
                for (i in left.indices) {
                    val s = 0.5 * (left[i] + right[i])
                    sum += s * s
                }
                val target = (sqrt(sum / left.size) * 3.0).toFloat().coerceIn(0f, 1f)
                beatEnergy += (target - beatEnergy) * if (target > beatEnergy) 0.5f else 0.14f
            } else {
                beatEnergy *= 0.85f
            }
            delay(40)
        }
    }

    Box(Modifier.fillMaxSize().background(Color(0xFF0A0C12))) {
        // Fallback Album-Art Concert Stage backdrop
        val cur = ui.track
        if (cur != null) {
            Cover(cur, Covers.LARGE, Modifier.fillMaxSize().alpha(0.58f))
        }
        Box(
            Modifier.fillMaxSize().background(
                Brush.radialGradient(
                    listOf(Color(0x552E154A), Color(0xCC0A0C12)),
                ),
            ),
        )

        // Live Camera2 GPU TextureView (only when permission is granted)
        if (ui.cameraGranted) {
            Camera2Preview(
                useFront = useFront,
                filter = filter,
                onState = { active, err ->
                    cameraActive = active
                    cameraError = err
                },
                modifier = Modifier.fillMaxSize(),
            )
        }

        // Lightweight GPU filter tint / scanlines
        when (filter) {
            SelfieFilter.StageNeon -> Box(
                Modifier.fillMaxSize().background(
                    Brush.linearGradient(listOf(Color(0x4A7A00FF), Color(0x4000D4FF))),
                ),
            )
            SelfieFilter.RetroKtv -> {
                Box(
                    Modifier.fillMaxSize().background(
                        Brush.verticalGradient(listOf(Color(0x30FF3399), Color(0x3000CCFF))),
                    ),
                )
                Canvas(Modifier.fillMaxSize().alpha(0.18f)) {
                    var y = 0f
                    val step = 6.dp.toPx()
                    val stroke = 2.dp.toPx()
                    while (y < size.height) {
                        drawRect(Color.Black, Offset(0f, y), Size(size.width, stroke))
                        y += step
                    }
                }
            }
            SelfieFilter.WarmConcert -> Box(
                Modifier.fillMaxSize().background(
                    Brush.radialGradient(listOf(Color(0x18FFC65C), Color(0x663A1604))),
                ),
            )
            else -> Unit
        }

        // Readability scrim
        Box(
            Modifier.fillMaxSize().background(
                Brush.verticalGradient(
                    0.0f to Color(0x9906080E),
                    0.28f to Color(0x2806080E),
                    0.62f to Color(0x4806080E),
                    1.0f to Color(0xDC06080E),
                ),
            ),
        )

        // Beat-reactive concert border glow
        val glowColor = when (filter) {
            SelfieFilter.StageNeon -> Color(0xFF00E5FF)
            SelfieFilter.RetroKtv -> Color(0xFFFFE066)
            SelfieFilter.Noir -> Color(0xFFEEEEEE)
            SelfieFilter.WarmConcert -> Color(0xFFFFA83C)
            SelfieFilter.Natural -> SingAccent
        }
        Canvas(Modifier.fillMaxSize()) {
            if (beatEnergy > 0.02f) {
                drawRect(
                    color = glowColor.copy(alpha = (beatEnergy * 0.72f).coerceIn(0f, 0.85f)),
                    style = Stroke(width = 4.dp.toPx()),
                )
            }
        }

        // Karaoke lyrics stage
        LyricsView(
            active = Color.White,
            idle = Color(0xA6FFFFFF),
            size = 26.sp,
            modifier = Modifier.fillMaxSize()
                .windowInsetsPadding(WindowInsets.safeDrawing)
                .padding(start = 14.dp, end = 14.dp, top = if (hudVisible) 66.dp else 18.dp, bottom = if (hudVisible) 186.dp else 28.dp),
            adjust = false,
            showControlsBar = false,
        )

        // Top HUD
        if (hudVisible) {
            Row(
                Modifier.align(Alignment.TopCenter).fillMaxWidth()
                    .windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Top + WindowInsetsSides.Horizontal))
                    .padding(12.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Row(
                    Modifier.weight(1f, fill = false)
                        .clip(RoundedCornerShape(16.dp))
                        .background(Color(0x700C1018))
                        .border(1.dp, Color(0x2EFFFFFF), RoundedCornerShape(16.dp))
                        .padding(horizontal = 12.dp, vertical = 7.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Words(cur?.displayTitle ?: "Selfie Sing", Color.White, 13.sp, bold = true)
                    if (cur != null) {
                        Spacer(Modifier.width(6.dp))
                        Words(cur.displayArtist, Color(0xCCFFFFFF), 12.sp)
                    }
                }
                Spacer(Modifier.width(8.dp))
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    if (ui.cameraGranted) {
                        StagePill(t("切镜", "Flip")) { useFront = !useFront }
                    }
                    StagePill(t("隐藏", "HUD")) { hudVisible = false }
                    StagePill(t("关闭", "Close")) { ui.back() }
                }
            }
        } else {
            StagePill(
                t("显示控制", "Show HUD"),
                Modifier.align(Alignment.TopEnd)
                    .windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Top + WindowInsetsSides.Horizontal))
                    .padding(12.dp),
            ) { hudVisible = true }
        }

        // Camera permission / fallback banner
        if (hudVisible && (!ui.cameraGranted || (!cameraActive && cameraError != null))) {
            Row(
                Modifier.align(Alignment.TopCenter)
                    .windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Top))
                    .padding(top = 60.dp)
                    .clip(RoundedCornerShape(14.dp))
                    .background(Color(0x88161C2B))
                    .border(1.dp, Color(0x40FFD266), RoundedCornerShape(14.dp))
                    .padding(horizontal = 12.dp, vertical = 6.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Words(
                    if (!ui.cameraGranted) t("当前为封面舞台背景 · 开启摄像头体验 Selfie Sing", "Artwork stage active · Enable camera for Selfie Sing")
                    else cameraError.orEmpty(),
                    Color(0xFFFFE599),
                    11.sp,
                )
                if (!ui.cameraGranted) {
                    StagePill(t("允许", "Allow"), accent = true) { ui.wish(Wish.AskCamera) }
                }
            }
        }

        // Bottom HUD
        if (hudVisible) {
            Column(
                Modifier.align(Alignment.BottomCenter).fillMaxWidth()
                    .windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Bottom + WindowInsetsSides.Horizontal))
                    .padding(horizontal = 12.dp, vertical = 10.dp)
                    .clip(RoundedCornerShape(18.dp))
                    .background(Color(0x900A0E17))
                    .border(1.dp, Color(0x30FFFFFF), RoundedCornerShape(18.dp))
                    .padding(12.dp),
                verticalArrangement = Arrangement.spacedBy(9.dp),
            ) {
                // Filter pills + Lyric style
                Row(
                    Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    val filters = listOf(
                        SelfieFilter.Natural to t("自然", "Natural"),
                        SelfieFilter.StageNeon to t("霓虹", "Neon"),
                        SelfieFilter.RetroKtv to "KTV",
                        SelfieFilter.Noir to t("黑白", "Noir"),
                        SelfieFilter.WarmConcert to t("暖光", "Warm"),
                    )
                    for ((f, label) in filters) {
                        StagePill(label, accent = f == filter) { ui.setSelfieFilter(f.id) }
                    }
                    Spacer(Modifier.width(4.dp))
                    val styleLabel = when (style) {
                        LyricStyle.AppleMusic -> "Apple Music"
                        LyricStyle.RetroKaraoke -> t("老式 KTV", "Retro KTV")
                        LyricStyle.Standard -> t("标准", "Std")
                    }
                    StagePill(styleLabel) { ui.cycleLyricStyle() }
                }

                // Sing toggle + Vocal level slider
                Row(
                    Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    Row(
                        Modifier.clip(RoundedCornerShape(14.dp))
                            .background(if (ui.singEnabled) SingAccent.copy(alpha = 0.9f) else Color(0x40FFFFFF))
                            .clickable { ui.setSing(!ui.singEnabled) }
                            .padding(horizontal = 11.dp, vertical = 6.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        Glyph(Icons.Mic, Color.White, 14.dp)
                        Words(t("唱歌", "Sing"), Color.White, 12.sp, bold = true)
                    }
                    Words(t("人声", "Vocal"), Color(0xCCFFFFFF), 11.5.sp)
                    MiniVocalSlider(
                        value = ui.vocalLevel,
                        onChange = { ui.setSing(true, it) },
                        modifier = Modifier.weight(1f).height(26.dp),
                    )
                    Words("${(ui.vocalLevel * 100).toInt()}%", Color.White, 11.5.sp)
                }

                // Transport + Seek
                val dur = ui.duration.coerceAtLeast(1.0)
                val pos = ui.position.coerceIn(0.0, dur)
                Row(
                    Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    Press(t("上一首", "Previous"), ui.player::previous, Modifier.size(34.dp)) { Glyph(Icons.Previous, Color.White, 18.dp) }
                    Box(
                        Modifier.size(40.dp).clip(CircleShape).background(Color.White).clickable { ui.player.toggle() },
                        contentAlignment = Alignment.Center,
                    ) {
                        Glyph(if (ui.playing) Icons.Pause else Icons.Play, Color.Black, 20.dp)
                    }
                    Press(t("下一首", "Next"), ui.player::next, Modifier.size(34.dp)) { Glyph(Icons.Next, Color.White, 18.dp) }
                    Words(formatSec(pos), Color(0xCCFFFFFF), 11.sp)
                    StageSeekBar(
                        progress = (pos / dur).toFloat().coerceIn(0f, 1f),
                        onSeek = { ui.player.seek(dur * it) },
                        modifier = Modifier.weight(1f).height(22.dp),
                    )
                    Words(formatSec(dur), Color(0xCCFFFFFF), 11.sp)
                }
            }
        }
    }
}

@Composable
private fun StagePill(text: String, modifier: Modifier = Modifier, accent: Boolean = false, onClick: () -> Unit) {
    Box(
        modifier.clip(RoundedCornerShape(14.dp))
            .background(if (accent) SingAccent.copy(alpha = 0.88f) else Color(0x661A202E))
            .border(1.dp, if (accent) Color(0xFFFF9AB3) else Color(0x3DFFFFFF), RoundedCornerShape(14.dp))
            .clickable(onClick = onClick)
            .padding(horizontal = 10.dp, vertical = 5.dp),
    ) {
        Words(text, Color.White, 11.5.sp, bold = accent)
    }
}

@Composable
private fun StageSeekBar(progress: Float, onSeek: (Float) -> Unit, modifier: Modifier = Modifier) {
    val current by rememberUpdatedState(onSeek)
    Canvas(
        modifier
            .pointerInput(Unit) { detectTapGestures { pos -> current((pos.x / size.width.coerceAtLeast(1)).coerceIn(0f, 1f)) } }
            .pointerInput(Unit) {
                detectHorizontalDragGestures { change, _ ->
                    change.consume()
                    current((change.position.x / size.width.coerceAtLeast(1)).coerceIn(0f, 1f))
                }
            },
    ) {
        val h = 3.5.dp.toPx()
        val cy = size.height / 2f
        val x = size.width * progress.coerceIn(0f, 1f)
        drawRoundRect(Color(0x45FFFFFF), Offset(0f, cy - h / 2f), Size(size.width, h), CornerRadius(h / 2f))
        drawRoundRect(Color.White, Offset(0f, cy - h / 2f), Size(x, h), CornerRadius(h / 2f))
        drawCircle(Color.White, 5.dp.toPx(), Offset(x.coerceIn(5.dp.toPx(), size.width - 5.dp.toPx()), cy))
    }
}

private fun formatSec(sec: Double): String {
    val s = sec.toInt().coerceAtLeast(0)
    return "%d:%02d".format(s / 60, s % 60)
}

@SuppressLint("MissingPermission")
@Composable
private fun Camera2Preview(
    useFront: Boolean,
    filter: SelfieFilter,
    onState: (Boolean, String?) -> Unit,
    modifier: Modifier = Modifier,
) {
    val holder = remember { Camera2Holder() }

    DisposableEffect(Unit) {
        onDispose { holder.close() }
    }

    AndroidView(
        factory = { ctx ->
            TextureView(ctx).also { tv ->
                holder.attach(ctx, tv, useFront, onState)
                applyGpuFilter(tv, filter)
            }
        },
        update = { tv ->
            applyGpuFilter(tv, filter)
            if (holder.useFront != useFront) holder.switchCamera(useFront)
        },
        modifier = modifier,
    )
}

private fun applyGpuFilter(view: TextureView, filter: SelfieFilter) {
    val matrix = when (filter) {
        SelfieFilter.Noir -> ColorMatrix().apply { setSaturation(0f) }
        SelfieFilter.WarmConcert -> ColorMatrix(floatArrayOf(
            1.15f, 0f, 0f, 0f, 10f,
            0f, 1.0f, 0f, 0f, 0f,
            0f, 0f, 0.85f, 0f, -8f,
            0f, 0f, 0f, 1f, 0f,
        ))
        SelfieFilter.StageNeon -> ColorMatrix(floatArrayOf(
            0.95f, 0f, 0.1f, 0f, 4f,
            0f, 1.02f, 0.08f, 0f, 0f,
            0.08f, 0f, 1.18f, 0f, 8f,
            0f, 0f, 0f, 1f, 0f,
        ))
        SelfieFilter.RetroKtv -> ColorMatrix().apply { setSaturation(1.22f) }
        SelfieFilter.Natural -> null
    }
    if (matrix != null) {
        val paint = Paint().apply { colorFilter = ColorMatrixColorFilter(matrix) }
        view.setLayerType(View.LAYER_TYPE_HARDWARE, paint)
    } else {
        view.setLayerType(View.LAYER_TYPE_HARDWARE, null)
    }
}

private class Camera2Holder : TextureView.SurfaceTextureListener {
    private var context: Context? = null
    private var textureView: TextureView? = null
    private var device: CameraDevice? = null
    private var session: CameraCaptureSession? = null
    private var bgThread: HandlerThread? = null
    private var bgHandler: Handler? = null
    private var callback: ((Boolean, String?) -> Unit)? = null
    var useFront: Boolean = true; private set

    fun attach(ctx: Context, tv: TextureView, front: Boolean, onState: (Boolean, String?) -> Unit) {
        context = ctx
        textureView = tv
        useFront = front
        callback = onState
        bgThread = HandlerThread("selfie-cam").apply { start() }
        bgHandler = Handler(bgThread!!.looper)
        tv.surfaceTextureListener = this
        if (tv.isAvailable) openCamera()
    }

    fun switchCamera(front: Boolean) {
        useFront = front
        closeCamera()
        if (textureView?.isAvailable == true) openCamera()
    }

    override fun onSurfaceTextureAvailable(surface: SurfaceTexture, width: Int, height: Int) {
        openCamera()
    }

    override fun onSurfaceTextureSizeChanged(surface: SurfaceTexture, width: Int, height: Int) {
        textureView?.let { configureTransform(it, width, height) }
    }

    override fun onSurfaceTextureDestroyed(surface: SurfaceTexture): Boolean {
        closeCamera()
        return true
    }

    override fun onSurfaceTextureUpdated(surface: SurfaceTexture) = Unit

    @SuppressLint("MissingPermission")
    private fun openCamera() {
        val ctx = context ?: return
        val tv = textureView ?: return
        try {
            val mgr = ctx.getSystemService(Context.CAMERA_SERVICE) as? CameraManager ?: run {
                callback?.invoke(false, t("此设备不支持摄像头", "Camera unavailable on this device"))
                return
            }
            val ids = mgr.cameraIdList
            if (ids.isEmpty()) {
                callback?.invoke(false, t("未检测到摄像头，已切换为舞台封面背景", "No camera found; using artwork stage"))
                return
            }
            val desiredFacing = if (useFront) CameraCharacteristics.LENS_FACING_FRONT else CameraCharacteristics.LENS_FACING_BACK
            val camId = ids.firstOrNull {
                mgr.getCameraCharacteristics(it).get(CameraCharacteristics.LENS_FACING) == desiredFacing
            } ?: ids.first()

            val chars = mgr.getCameraCharacteristics(camId)
            val map = chars.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP)
            val sizes = map?.getOutputSizes(SurfaceTexture::class.java)
            val chosen = sizes?.filter { it.width <= 1280 && it.height <= 720 }
                ?.maxByOrNull { it.width * it.height } ?: sizes?.firstOrNull()

            val st = tv.surfaceTexture ?: return
            if (chosen != null) st.setDefaultBufferSize(chosen.width, chosen.height)
            configureTransform(tv, tv.width, tv.height)

            mgr.openCamera(camId, object : CameraDevice.StateCallback() {
                override fun onOpened(cam: CameraDevice) {
                    device = cam
                    startSession(cam, st)
                }

                override fun onDisconnected(cam: CameraDevice) {
                    cam.close()
                    if (device === cam) device = null
                    callback?.invoke(false, t("摄像头已断开", "Camera disconnected"))
                }

                override fun onError(cam: CameraDevice, error: Int) {
                    cam.close()
                    if (device === cam) device = null
                    callback?.invoke(false, t("摄像头不可用（$error）", "Camera unavailable ($error)"))
                }
            }, bgHandler)
        } catch (_: SecurityException) {
            callback?.invoke(false, t("需要摄像头权限", "Camera permission required"))
        } catch (_: Exception) {
            callback?.invoke(false, t("无法启动摄像头，已使用舞台封面", "Could not start camera; using artwork stage"))
        }
    }

    @Suppress("DEPRECATION")
    private fun startSession(cam: CameraDevice, st: SurfaceTexture) {
        try {
            val surface = Surface(st)
            val req = cam.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW).apply {
                addTarget(surface)
                set(CaptureRequest.CONTROL_AF_MODE, CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_VIDEO)
            }
            cam.createCaptureSession(listOf(surface), object : CameraCaptureSession.StateCallback() {
                override fun onConfigured(s: CameraCaptureSession) {
                    session = s
                    try {
                        s.setRepeatingRequest(req.build(), null, bgHandler)
                        textureView?.post { callback?.invoke(true, null) }
                    } catch (_: Exception) {
                        textureView?.post { callback?.invoke(false, t("预览启动失败", "Preview failed")) }
                    }
                }

                override fun onConfigureFailed(s: CameraCaptureSession) {
                    textureView?.post { callback?.invoke(false, t("预览配置失败", "Preview config failed")) }
                }
            }, bgHandler)
        } catch (_: Exception) {
            textureView?.post { callback?.invoke(false, t("预览创建失败", "Preview creation failed")) }
        }
    }

    private fun configureTransform(tv: TextureView, width: Int, height: Int) {
        if (width <= 0 || height <= 0) return
        val m = Matrix()
        if (useFront) m.postScale(-1f, 1f, width / 2f, height / 2f)
        tv.setTransform(m)
    }

    private fun closeCamera() {
        try { session?.close() } catch (_: Exception) { }
        session = null
        try { device?.close() } catch (_: Exception) { }
        device = null
    }

    fun close() {
        closeCamera()
        bgThread?.quitSafely()
        bgThread = null
        bgHandler = null
        textureView = null
        context = null
        callback = null
    }
}
