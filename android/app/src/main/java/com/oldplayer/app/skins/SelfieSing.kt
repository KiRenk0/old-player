package com.oldplayer.app.skins

import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.graphics.SurfaceTexture
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.view.TextureView
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asAndroidBitmap
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.unit.*
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.oldplayer.app.ui.*
import com.oldplayer.core.ErrorLog
import com.oldplayer.core.audio.SelfieEffect
import com.oldplayer.core.t
import kotlinx.coroutines.delay
import java.text.SimpleDateFormat
import java.util.*

/** Selfie Sing: the camera with the lyrics on it, the volume of the vocals, and a button that records a clip. */
@Composable
fun SelfieSingPage() {
    val ui = LocalUi.current
    val view = LocalView.current
    var front by remember { mutableStateOf(true) }
    var effect by remember { mutableIntStateOf(0) }
    var status by remember { mutableStateOf<String?>(null) }
    var take by remember { mutableStateOf<TakeRecorder?>(null) }
    var made by remember { mutableStateOf<Uri?>(null) }
    var finishing by remember { mutableStateOf(false) }
    val stage = remember { SelfieStage(ui.context) { status = it } }
    LocalConfiguration.current // turning the device draws this again

    fun end() { take?.let { finishing = true; it.stop() } }
    fun begin() {
        val main = Handler(Looper.getMainLooper())
        val name = "${(ui.track?.displayTitle ?: "Selfie Sing").replace(Regex("""[\\/:*?"<>|\p{Cntrl}]"""), "_").take(80)} ${SimpleDateFormat("yyyy-MM-dd HH.mm.ss", Locale.ROOT).format(Date())}.mp4"
        val recorder = TakeRecorder(ui, stage, view.width > view.height) { uri ->
            main.post {
                take = null
                finishing = false
                made = uri
                if (uri == null) status = t("录制失败，详情在错误日志里", "Recording failed; the error log says why")
            }
        }
        made = null
        try {
            recorder.start(name, ContextCompat.checkSelfPermission(ui.context, android.Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED)
        } catch (e: Exception) {
            ErrorLog.write("take", e.message ?: "$e", e)
            status = t("无法录制：${e.message}", "Cannot record: ${e.message}")
            return
        }
        take = recorder
        status = if (recorder.hasMicrophone) null else t("没有可用的麦克风，只录歌曲和画面", "No microphone: only the song and the picture are recorded")
        if (!ui.playing) ui.player.toggle()
    }
    fun record() {
        if (finishing) return
        if (take != null) return end()
        if (ContextCompat.checkSelfPermission(ui.context, android.Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED) begin()
        else { ui.afterMicrophone = ::begin; ui.wish(Wish.AskMicrophone) }
    }

    BackHandler(take != null) { end() }
    val life = LocalLifecycleOwner.current.lifecycle
    DisposableEffect(life, ui.cameraGranted, front) {
        // The camera is only on while the page can be seen.
        val watch = LifecycleEventObserver { _, event ->
            if (event == Lifecycle.Event.ON_START && ui.cameraGranted) stage.openCamera(front)
            if (event == Lifecycle.Event.ON_STOP) { end(); stage.closeCamera() }
        }
        life.addObserver(watch) // also brings the events until now
        onDispose { life.removeObserver(watch) }
    }
    DisposableEffect(Unit) {
        if (!ui.cameraGranted) ui.wish(Wish.AskCamera)
        onDispose { ui.afterMicrophone = null; end(); stage.close() }
    }
    LaunchedEffect(effect) { stage.effect = SelfieEffect.ALL[effect] }
    SideEffect { stage.turn = view.display?.rotation ?: 0 }

    // Without a camera the blurred cover is the stage.
    val cover = rememberCover(ui.track, Covers.LARGE)
    val backdrop = remember(cover) { cover?.asAndroidBitmap()?.let { blurred(it) } }
    LaunchedEffect(backdrop) { stage.still(backdrop) }

    Box(Modifier.fillMaxSize().background(Color.Black).pointerInput(Unit) { }) {
        AndroidView({ context ->
            TextureView(context).apply {
                surfaceTextureListener = object : TextureView.SurfaceTextureListener {
                    override fun onSurfaceTextureAvailable(s: SurfaceTexture, w: Int, h: Int) = stage.show(s, w, h)
                    override fun onSurfaceTextureSizeChanged(s: SurfaceTexture, w: Int, h: Int) = stage.show(s, w, h)
                    override fun onSurfaceTextureDestroyed(s: SurfaceTexture): Boolean { stage.show(null, 0, 0) { s.release() }; return false }
                    override fun onSurfaceTextureUpdated(s: SurfaceTexture) = Unit
                }
            }
        }, Modifier.fillMaxSize())
        Box(Modifier.fillMaxSize().background(Brush.verticalGradient(0f to Color(0x66000000), 0.2f to Color.Transparent, 0.4f to Color.Transparent, 1f to Color(0xA6000000))))

        BoxWithConstraints(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.safeDrawing)) {
            val low = maxHeight < 480.dp
            LyricsView(Color.White, if (low) 25.sp else 30.sp, Modifier.align(Alignment.BottomStart).fillMaxWidth().fillMaxHeight(if (low) 0.68f else 0.56f).padding(bottom = if (low) 60.dp else 96.dp, end = if (low) 60.dp else 0.dp), tools = false)

            Row(Modifier.align(Alignment.TopCenter).fillMaxWidth().padding(12.dp), Arrangement.spacedBy(10.dp), Alignment.CenterVertically) {
                RoundButton(t("关闭", "Close"), { if (take != null) end() else ui.back() }) { Glyph(Icons.Close, Color.White, 20.dp) }
                Column(Modifier.weight(1f)) {
                    Words(ui.track?.displayTitle ?: "Selfie Sing", Color.White, 15.sp, bold = true)
                    Words(ui.track?.displayArtist.orEmpty(), 75.light, 12.5.sp)
                }
                val e = SelfieEffect.ALL[effect]
                Pill(t("效果：${e.chinese}", "Effect: ${e.english}")) { effect = (effect + 1) % SelfieEffect.ALL.size }
                if (ui.cameraGranted && stage.hasBothSides) RoundButton(t("换摄像头", "Switch camera"), { front = !front }) { Glyph(Icons.Camera, Color.White, 22.dp) }
            }
            Column(Modifier.align(Alignment.TopStart).padding(start = 16.dp, top = 68.dp, end = 16.dp), Arrangement.spacedBy(8.dp)) {
                if (!ui.cameraGranted) Pill(t("打开摄像头", "Turn the camera on")) { ui.wish(Wish.AskCamera) }
                status?.let { Words(it, 85.light, 12.5.sp, lines = 3) }
            }

            Box(Modifier.align(Alignment.BottomStart).padding(20.dp, 18.dp)) {
                RoundButton(if (ui.playing) t("暂停", "Pause") else t("播放", "Play"), ui.player::toggle) { Glyph(if (ui.playing) Icons.Pause else Icons.Play, Color.White, 20.dp) }
            }
            Column(Modifier.align(Alignment.BottomCenter).padding(bottom = 10.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                take?.let { Clock(it) }
                Press(if (take != null) t("停止录制", "Stop recording") else t("录制（戴耳机时，录下的人声最干净）", "Record (with headphones on, your voice comes out cleanest)"), ::record, Modifier.size(62.dp)) { down ->
                    Box(Modifier.fillMaxSize().border(4.dp, Color.White, CircleShape))
                    val on = take != null
                    Box(Modifier.size(if (on) 26.dp else if (down) 44.dp else 48.dp).clip(if (on) RoundedCornerShape(6.dp) else CircleShape).background(Color(0xFFE5302B)))
                }
            }
            VocalControl(if (low) 150.dp else 172.dp, Modifier.align(Alignment.BottomEnd).padding(20.dp, 18.dp))

            made?.let { uri ->
                Column(Modifier.align(Alignment.BottomCenter).padding(16.dp, 88.dp).clip(RoundedCornerShape(18.dp)).background(Color(0xF0202228)).padding(18.dp, 14.dp), Arrangement.spacedBy(12.dp), Alignment.CenterHorizontally) {
                    Words(if (android.os.Build.VERSION.SDK_INT >= 29) t("已保存到 Movies/Old Player", "Saved to Movies/Old Player") else t("已保存在 Old Player 的文件夹里", "Saved in Old Player's folder"), Color.White, 13.5.sp)
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        Pill(t("播放", "Play")) { if (ui.playing) ui.player.toggle(); ui.context.open(Intent(Intent.ACTION_VIEW).setDataAndType(uri, "video/mp4")) }
                        Pill(t("分享", "Share")) {
                            ui.context.open(Intent.createChooser(Intent(Intent.ACTION_SEND).setType("video/mp4").putExtra(Intent.EXTRA_STREAM, uri).apply { clipData = android.content.ClipData.newRawUri("", uri) }.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION), null))
                        }
                        Pill(t("好", "Done")) { made = null }
                    }
                }
            }
        }
    }
}

private fun android.content.Context.open(intent: Intent) = try {
    startActivity(intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_GRANT_READ_URI_PERMISSION))
} catch (e: android.content.ActivityNotFoundException) { ErrorLog.write("take", e.message ?: "$e", e) }

@Composable
private fun Clock(take: TakeRecorder) {
    var seconds by remember { mutableIntStateOf(0) }
    LaunchedEffect(take) { while (true) { seconds = take.seconds.toInt(); delay(200) } }
    Box(Modifier.padding(bottom = 8.dp).clip(RoundedCornerShape(7.dp)).background(Color(0xE5E5302B)).padding(horizontal = 9.dp, vertical = 3.dp)) {
        Words("%d:%02d".format(seconds / 60, seconds % 60), Color.White, 13.sp, bold = true)
    }
}

@Composable
private fun Pill(text: String, onClick: () -> Unit) = Press(null, onClick, Modifier.height(44.dp).clip(RoundedCornerShape(22.dp))) { down ->
    Box(Modifier.fillMaxHeight().background((if (down) 36 else 22).light).padding(horizontal = 15.dp), Alignment.Center) { Words(text, Color.White, 13.sp) }
}

/** Small, soft and, below 1, darker. The graphics chip makes it large again. */
internal fun blurred(cover: Bitmap, light: Float = 0.7f): Bitmap {
    val side = 96
    val keep = (light * 256).toInt()
    val soft = if (cover.config == Bitmap.Config.HARDWARE) cover.copy(Bitmap.Config.ARGB_8888, false) else cover
    val small = Bitmap.createScaledBitmap(soft, side, side, true)
    var from = IntArray(side * side).also { small.getPixels(it, 0, side, 0, 0, side, side) }
    var to = IntArray(from.size)
    // Three passes of a moving average in both directions come close to a true blur. Each pass turns the picture over its diagonal.
    repeat(6) {
        for (y in 0 until side) for (x in 0 until side) {
            var r = 0; var g = 0; var b = 0
            for (k in -RADIUS..RADIUS) from[y * side + (x + k).coerceIn(0, side - 1)].let { r += it shr 16 and 255; g += it shr 8 and 255; b += it and 255 }
            val n = 2 * RADIUS + 1
            to[x * side + y] = 255 shl 24 or (r / n shl 16) or (g / n shl 8) or b / n
        }
        from = to.also { to = from }
    }
    fun part(v: Int) = (v and 255) * keep shr 8
    for (i in from.indices) from[i].let { c -> from[i] = 255 shl 24 or (part(c shr 16) shl 16) or (part(c shr 8) shl 8) or part(c) }
    return Bitmap.createBitmap(from, side, side, Bitmap.Config.ARGB_8888)
}

private const val RADIUS = 7
