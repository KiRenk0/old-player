package com.oldplayer.app.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.*
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.*
import com.oldplayer.core.lyrics.LyricLine
import com.oldplayer.core.t
import kotlinx.coroutines.delay
import kotlin.math.abs
import kotlin.math.exp

/** Lyrics that follow the song, word by word where the file has word times. Drag to look around, tap a line to go there. */
@Composable
fun LyricsView(active: Color, idle: Color, size: TextUnit, modifier: Modifier = Modifier, adjust: Boolean = true) {
    val ui = LocalUi.current
    val doc = ui.lyrics
    if (doc.lines.isEmpty()) {
        Box(modifier, Alignment.Center) { if (ui.current != null) Words(t("没有找到歌词", "No lyrics found"), idle, size * 0.85f) }
        return
    }
    BoxWithConstraints(modifier.clipToBounds()) {
        val measurer = rememberTextMeasurer(0)
        val density = LocalDensity.current
        val wide = constraints.maxWidth
        val rows = remember(doc, wide, size, density) {
            val style = TextStyle(fontSize = size, fontWeight = FontWeight.SemiBold, textAlign = TextAlign.Center)
            val room = Constraints(minWidth = (wide - with(density) { 24.dp.roundToPx() }).coerceAtLeast(40), maxWidth = (wide - with(density) { 24.dp.roundToPx() }).coerceAtLeast(40))
            val gap = with(density) { size.toPx() } * 0.75f
            var y = 0f
            doc.lines.map { line ->
                val words = measurer.measure(line.text, style, constraints = room)
                val translation = line.translation?.takeIf { it.isNotEmpty() }?.let { measurer.measure(it, style.copy(fontSize = size * 0.72f), constraints = room) }
                val height = words.size.height + (translation?.size?.height ?: 0) + gap
                Row(line, words, translation, y, height).also { y += height }
            }
        }
        val high = constraints.maxHeight.toFloat()
        val total = rows.last().let { it.top + it.height }
        var scroll by remember(doc) { mutableFloatStateOf(0f) }
        var now by remember(doc) { mutableIntStateOf(0) }
        var browsing by remember(doc) { mutableStateOf(false) }
        fun ms() = (ui.exactPosition() * 1000).toInt() + ui.lyricOffsetMs
        fun limit(v: Float) = if (doc.synced) v.coerceIn(0f, total) else v.coerceIn(0f, maxOf(0f, total - high + 24 * density.density))

        if (doc.synced) LaunchedEffect(doc, rows) {
            var last = 0L
            while (true) withFrameNanos { frame ->
                val dt = if (last == 0L) 1f else ((frame - last) / 1e9f).coerceAtMost(0.1f) // the first frame jumps to its place
                val first = last == 0L
                last = frame
                val at = ms()
                val i = doc.indexAt(at)
                // Between lines nothing changes, so no frame is drawn for it.
                if (i != doc.indexAt(now) || (i >= 0 && doc.lines[i].hasWords)) now = at
                if (!browsing) {
                    val target = if (i < 0) 0f else rows[i].top + rows[i].height / 2
                    if (first) scroll = target else if (abs(target - scroll) > 0.3f) scroll += (target - scroll) * (1 - exp(-dt * 7))
                }
            }
        }
        val dragging = rememberScrollableState { d -> val old = scroll; scroll = limit(scroll - d); browsing = true; old - scroll }
        LaunchedEffect(scroll, dragging.isScrollInProgress) { if (browsing && !dragging.isScrollInProgress) { delay(4000); browsing = false } }

        Canvas(Modifier.fillMaxSize().scrollable(dragging, Orientation.Vertical).semantics { contentDescription = doc.lines.getOrNull(doc.indexAt(now))?.text ?: t("歌词", "Lyrics") }
            .pointerInput(rows) {
                detectTapGestures { p ->
                    if (!doc.synced) return@detectTapGestures
                    val y = p.y - high / 2 + scroll
                    val row = rows.firstOrNull { y >= it.top && y < it.top + it.height } ?: return@detectTapGestures
                    ui.player.seek(((row.line.startMs - ui.lyricOffsetMs) / 1000.0).coerceAtLeast(0.0))
                    browsing = false
                }
            }) {
            val current = if (doc.synced) doc.indexAt(now) else -1
            val origin = if (doc.synced) high / 2 - scroll else 12.dp.toPx() - scroll
            rows.forEachIndexed { i, row ->
                val y = origin + row.top
                if (y > high || y + row.height < 0) return@forEachIndexed
                // Lines dissolve toward the top and bottom edges.
                val middle = y + row.height / 2
                val clear = (minOf(middle, high - middle) / (high * 0.22f)).coerceIn(0.05f, 1f)
                val at = Offset(12.dp.toPx(), y + size.toPx() * 0.35f)
                val lit = i == current && !row.line.hasWords
                drawText(row.words, if (lit) active else idle, at, alpha = clear)
                if (i == current && row.line.hasWords) sung(row, at, now, active)
                row.translation?.let { drawText(it, idle, Offset(at.x, at.y + row.words.size.height), alpha = clear) }
            }
        }
        if (adjust && doc.synced && ui.track != null) {
            val secs = ui.lyricOffsetMs / 1000.0
            val text = if (ui.lyricOffsetMs == 0) t("0.0 秒", "0.0 s") else t("%+.1f 秒".format(secs), "%+.1f s".format(secs))
            Row(Modifier.align(Alignment.BottomEnd).padding(8.dp).clip(RoundedCornerShape(14.dp)).background(Color(0x66000000)).padding(horizontal = 6.dp, vertical = 2.dp),
                verticalAlignment = Alignment.CenterVertically) {
                Press(t("歌词早 0.5 秒", "Lyrics 0.5 s earlier"), { ui.setLyricOffset(ui.lyricOffsetMs + 500) }, Modifier.padding(horizontal = 6.dp, vertical = 4.dp)) { down ->
                    Words(t("早 0.5 秒", "0.5 s earlier"), if (down) Color.White else 80.light, 11.sp)
                }
                Press(t("重置歌词时间", "Reset lyric timing"), { if (ui.lyricOffsetMs != 0) ui.setLyricOffset(0) }, Modifier.padding(horizontal = 6.dp, vertical = 4.dp)) {
                    Words(text, 75.light, 11.sp)
                }
                Press(t("歌词晚 0.5 秒", "Lyrics 0.5 s later"), { ui.setLyricOffset(ui.lyricOffsetMs - 500) }, Modifier.padding(horizontal = 6.dp, vertical = 4.dp)) { down ->
                    Words(t("晚 0.5 秒", "0.5 s later"), if (down) Color.White else 80.light, 11.sp)
                }
            }
        }
    }
}

private class Row(val line: LyricLine, val words: TextLayoutResult, val translation: TextLayoutResult?, val top: Float, val height: Float)

/** The part of a (possibly wrapped) line already sung, with the current character partly covered. */
private fun DrawScope.sung(row: Row, at: Offset, now: Int, active: Color) {
    val length = row.line.text.length
    val done = row.line.progress(now) * length
    val whole = done.toInt().coerceAtMost(length)
    val area = Path()
    if (whole > 0) area.addPath(row.words.getPathForRange(0, whole))
    if (whole < length) row.words.getBoundingBox(whole).let { b -> area.addRect(Rect(b.left, b.top, b.left + b.width * (done - whole).toFloat(), b.bottom)) }
    area.translate(at)
    clipPath(area) { drawText(row.words, active, at) }
}
