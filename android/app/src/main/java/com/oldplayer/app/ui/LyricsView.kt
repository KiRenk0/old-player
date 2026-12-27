package com.oldplayer.app.ui

import androidx.compose.animation.core.*
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.*
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.RoundRect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.graphics.drawscope.clipRect
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChange
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.*
import androidx.compose.ui.unit.*
import com.oldplayer.core.t
import kotlinx.coroutines.delay
import kotlin.math.abs

/** Scrolling lyrics; see [LyricPainter]. [tools]: the microphone, the way to Selfie Sing and the timing. */
@Composable
fun LyricsView(active: Color, size: TextUnit, modifier: Modifier = Modifier, tools: Boolean = true) {
    val ui = LocalUi.current
    val doc = ui.lyrics
    BoxWithConstraints(modifier.clipToBounds()) {
        val roomy = maxWidth >= 600.dp
        val tall = (maxHeight - 144.dp).coerceIn(96.dp, 172.dp)
        if (doc.lines.isEmpty()) {
            if (ui.current != null) Words(t("没有找到歌词", "No lyrics found"), active.copy(alpha = 0.5f), size * 0.8f, Modifier.align(Alignment.Center))
        } else Lines(active, (if (roomy) size * 1.25f else size) * ui.lyricLook.scale, Modifier.fillMaxSize().padding(end = if (roomy && tools) 56.dp else 0.dp))
        if (!tools || ui.current == null) return@BoxWithConstraints
        Column(Modifier.align(Alignment.BottomEnd).padding(end = 12.dp, bottom = 12.dp), Arrangement.spacedBy(10.dp), Alignment.End) {
            VocalControl(tall)
            if (ui.lyricsHaveMore) RoundButton(t("读音和翻译", "Pronunciation and translation"), ui::linesMenu) { Words("文A", Color.White, 13.5.sp, bold = true) }
            RoundButton(t("Selfie Sing：对着镜头唱，录成短片", "Selfie Sing: sing to the camera and record a clip"), ui::openSelfieSing) { Glyph(Icons.Camera, Color.White, 22.dp) }
        }
        if (doc.synced && ui.track != null) Row(Modifier.align(Alignment.BottomStart).padding(8.dp), verticalAlignment = Alignment.CenterVertically) {
            Press(t("歌词早 0.5 秒", "Lyrics 0.5 s earlier"), { ui.setLyricOffset(ui.lyricOffsetMs + 500) }, Modifier.padding(horizontal = 8.dp, vertical = 8.dp)) { down ->
                Words("−0.5", if (down) active else active.copy(alpha = 0.55f), 11.sp)
            }
            Press(t("重置歌词时间", "Reset lyric timing"), { if (ui.lyricOffsetMs != 0) ui.setLyricOffset(0) }, Modifier.padding(horizontal = 4.dp, vertical = 8.dp)) {
                Words(if (ui.lyricOffsetMs == 0) "0.0 s" else "%+.1f s".format(ui.lyricOffsetMs / 1000.0), active.copy(alpha = 0.4f), 11.sp)
            }
            Press(t("歌词晚 0.5 秒", "Lyrics 0.5 s later"), { ui.setLyricOffset(ui.lyricOffsetMs - 500) }, Modifier.padding(horizontal = 8.dp, vertical = 8.dp)) { down ->
                Words("+0.5", if (down) active else active.copy(alpha = 0.55f), 11.sp)
            }
        }
    }
}

@Composable
private fun Lines(active: Color, size: TextUnit, modifier: Modifier) = BoxWithConstraints(modifier) {
    val ui = LocalUi.current
    val doc = ui.lyrics
    val density = LocalDensity.current
    val em = with(density) { size.toPx() }
    val painter = remember(doc, constraints.maxWidth, em, active, ui.lyricLook) { LyricPainter(doc, constraints.maxWidth.toFloat(), em, active.toArgb(), with(density) { 16.dp.toPx() }, look = ui.lyricLook) }
    val high = constraints.maxHeight.toFloat()
    var frame by remember { mutableIntStateOf(0) }
    var browsingUntil by remember(doc) { mutableLongStateOf(0) }
    var browseTick by remember { mutableIntStateOf(0) }
    var seekTick by remember { mutableIntStateOf(0) }

    LaunchedEffect(painter, high, ui.playing, ui.singEnabled, ui.lyricOffsetMs, browseTick, seekTick) {
        var last = 0L
        while (true) {
            var still = false
            var done = false
            withFrameNanos { time ->
                val dt = if (last == 0L) 0.0 else ((time - last) / 1e9).coerceIn(0.0, 0.1)
                val first = last == 0L
                last = time
                val ms = ui.exactPosition() * 1000 + ui.lyricOffsetMs
                val browsing = System.nanoTime() < browsingUntil
                val moving = painter.motion.step(dt, ms, if (ui.playing) ui.settings.engine.playbackSpeed else 0.0, high.toDouble(), em.toDouble(), browsing)
                val sweeping = painter.sweeping(ui.singEnabled)
                if (first || moving || sweeping) frame++
                else if (!ui.playing && !browsing) done = true
                else still = true
            }
            if (done) break
            if (still) delay(24) // the eye sees nothing of it, the battery does
        }
    }

    val dragging = rememberScrollableState { d ->
        painter.motion.browse(-d.toDouble())
        browsingUntil = System.nanoTime() + 4_000_000_000
        browseTick++
        frame++
        d
    }
    Canvas(
        Modifier.fillMaxSize().scrollable(dragging, Orientation.Vertical)
            .semantics { contentDescription = doc.lines.getOrNull(painter.motion.current)?.text ?: t("歌词", "Lyrics"); onLongClick(t("歌词菜单", "Lyrics menu")) { ui.lyricMenu(); true } }
            .pointerInput(painter) {
                detectTapGestures(onLongPress = { ui.lyricMenu() }) { p ->
                    val line = painter.lineAt(p.y) ?: return@detectTapGestures
                    ui.player.seek(((line.startMs - ui.lyricOffsetMs) / 1000.0).coerceAtLeast(0.0))
                    browsingUntil = 0
                    seekTick++
                }
            },
    ) {
        frame // drawn again whenever this changes
        drawIntoCanvas { painter.draw(it.nativeCanvas, high, ui.singEnabled) }
    }
}

@Composable
fun RoundButton(name: String, onClick: () -> Unit, modifier: Modifier = Modifier, content: @Composable () -> Unit) =
    Press(name, onClick, modifier.size(44.dp).clip(CircleShape)) { down ->
        Box(Modifier.fillMaxSize().background(Color.White.copy(alpha = if (down) 0.36f else 0.22f)), Alignment.Center) { content() }
    }

/**
 * The microphone of Sing. A tap turns singing on and off; while it is on the button grows into a tall slider for the volume of
 * the voice: drag anywhere on it.
 */
@Composable
fun VocalControl(tall: Dp = 172.dp, modifier: Modifier = Modifier) {
    val ui = LocalUi.current
    val open by animateFloatAsState(if (ui.singEnabled) 1f else 0f, tween(320, easing = FastOutSlowInEasing), label = "sing")
    val pulse = if (!ui.singEnabled || !ui.singPreparing) 1f
        else rememberInfiniteTransition(label = "voice").animateFloat(1f, 0.35f, infiniteRepeatable(tween(500), androidx.compose.animation.core.RepeatMode.Reverse), label = "voice").value
    val round = 44.dp
    Canvas(
        modifier.size(round, round + (tall - round) * open)
            .semantics {
                contentDescription = t("唱歌：点一下开关，向上或向下拖动调节人声音量", "Sing: tap to turn on or off, drag up or down for the volume of the vocals")
                role = Role.Switch
                toggleableState = androidx.compose.ui.state.ToggleableState(ui.singEnabled)
                onClick { ui.setSing(!ui.singEnabled); true }
                if (ui.singEnabled) {
                    progressBarRangeInfo = ProgressBarRangeInfo(ui.vocalLevel, 0f..1f)
                    setProgress { ui.setSing(true, it); true }
                }
            }
            .pointerInput(tall) {
                awaitEachGesture {
                    val down = awaitFirstDown()
                    down.consume()
                    var moved = 0f
                    var dragged = false
                    val up = drag(down.id) {
                        moved += it.positionChange().y
                        if (abs(moved) > viewConfiguration.touchSlop / 2) dragged = true
                        // Counted from the lower end, which stays where it is while the button grows.
                        if (dragged) ui.setSing(true, ((this@pointerInput.size.height - it.position.y) / tall.toPx()).coerceIn(0f, 1f))
                        it.consume()
                    }
                    if (up && !dragged) ui.setSing(!ui.singEnabled)
                }
            },
    ) {
        val r = CornerRadius(size.width / 2)
        val glass = Color.White.copy(alpha = 0.22f)
        drawRoundRect(glass, cornerRadius = r)
        val light = Color.White.copy(alpha = 0.95f)
        val fill = size.height * ui.vocalLevel
        val body = Path().apply { addRoundRect(RoundRect(0f, 0f, size.width, size.height, r)) }
        if (open > 0.02f) clipPath(body) { drawRect(light, Offset(0f, size.height - fill), Size(size.width, fill), alpha = open) }
        val mic = 24.dp.toPx()
        val at = Offset((size.width - mic) / 2, size.height - size.width / 2 - mic / 2)
        glyph(Icons.Mic, SolidColor(light.copy(alpha = light.alpha * pulse)), mic, at)
        // The microphone is dark where the light stands behind it.
        if (open > 0.5f) clipRect(top = size.height - fill) { glyph(Icons.Mic, SolidColor(Color(0xFF20222A).copy(alpha = pulse)), mic, at) }
    }
}
