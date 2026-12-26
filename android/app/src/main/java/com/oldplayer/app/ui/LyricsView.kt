package com.oldplayer.app.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.graphics.drawscope.translate
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.*
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.*
import com.oldplayer.core.lyrics.CountdownState
import com.oldplayer.core.lyrics.LyricLine
import com.oldplayer.core.lyrics.LyricStyle
import com.oldplayer.core.t
import kotlinx.coroutines.delay
import kotlin.math.*

private val RetroUnsungColor = Color(0xFFF4FAFF)
private val RetroCyan = Color(0xFF00E5FF)
private val RetroMint = Color(0xFF7FF5C8)
private val RetroGold = Color(0xFFFFE066)
private val RetroOutlineColor = Color(0xE00A1424)
private val RetroOutlineSoft = Color(0x88060C16)
private val AppleGlowColor = Color(0x55FFF2C6)
private val SingPink = Color(0xFFFF3B6B)

/**
 * Scrolling karaoke lyrics with selectable styles:
 * - Apple Music Sing (glowing gradient sweep, per-word lift, distance dimming, interlude dots)
 * - Retro KTV (bold dark outline, white -> cyan/gold wipe, 3-2-1 countdown cues)
 * - Standard (classic clean highlight)
 */
@Composable
fun LyricsView(
    active: Color,
    idle: Color,
    size: TextUnit,
    modifier: Modifier = Modifier,
    adjust: Boolean = true,
    styleOverride: String? = null,
    showControlsBar: Boolean = adjust,
) {
    val ui = LocalUi.current
    val doc = ui.lyrics
    val style = LyricStyle.parse(styleOverride ?: ui.lyricStyle)

    if (doc.lines.isEmpty()) {
        Box(modifier) {
            if (ui.current != null) Words(t("没有找到歌词", "No lyrics found"), idle, size * 0.85f, Modifier.align(Alignment.Center))
            if (showControlsBar && ui.current != null) {
                SingControlsPill(Modifier.align(Alignment.BottomCenter).padding(bottom = 8.dp))
            }
        }
        return
    }
    BoxWithConstraints(modifier.clipToBounds()) {
        val measurer = rememberTextMeasurer(0)
        val density = LocalDensity.current
        val wide = constraints.maxWidth
        val bottomReserve = if (showControlsBar) with(density) { 46.dp.toPx() } else 0f
        val rows = remember(doc, wide, size, density, style) {
            val weight = if (style == LyricStyle.RetroKaraoke) FontWeight.Bold else FontWeight.SemiBold
            val textStyle = TextStyle(fontSize = size, fontWeight = weight, textAlign = TextAlign.Center)
            val outlineStyle = textStyle.copy(
                drawStyle = Stroke(width = with(density) { 3.2.dp.toPx() }, join = StrokeJoin.Round),
            )
            val softOutlineStyle = textStyle.copy(
                drawStyle = Stroke(width = with(density) { 1.8.dp.toPx() }, join = StrokeJoin.Round),
            )
            val roomPx = (wide - with(density) { 28.dp.roundToPx() }).coerceAtLeast(40)
            val room = Constraints(minWidth = roomPx, maxWidth = roomPx)
            val gapFactor = if (style == LyricStyle.AppleMusic) 0.95f else 0.78f
            val gap = with(density) { size.toPx() } * gapFactor
            var y = 0f
            doc.lines.map { line ->
                val words = measurer.measure(line.text, textStyle, constraints = room)
                val outline = if (style == LyricStyle.RetroKaraoke) measurer.measure(line.text, outlineStyle, constraints = room) else null
                val softOutline = if (style == LyricStyle.RetroKaraoke) measurer.measure(line.text, softOutlineStyle, constraints = room) else null
                val translation = line.translation?.takeIf { it.isNotEmpty() }?.let {
                    measurer.measure(it, textStyle.copy(fontSize = size * 0.72f, fontWeight = FontWeight.Normal), constraints = room)
                }
                val height = words.size.height + (translation?.size?.height ?: 0) + gap
                Row(line, words, outline, softOutline, translation, y, height).also { y += height }
            }
        }
        val high = (constraints.maxHeight.toFloat() - bottomReserve).coerceAtLeast(80f)
        val total = rows.last().let { it.top + it.height }
        var scroll by remember(doc) { mutableFloatStateOf(0f) }
        var now by remember(doc) { mutableIntStateOf(0) }
        var browsing by remember(doc) { mutableStateOf(false) }
        fun ms() = (ui.exactPosition() * 1000).toInt() + ui.lyricOffsetMs
        fun limit(v: Float) = if (doc.synced) v.coerceIn(0f, total) else v.coerceIn(0f, maxOf(0f, total - high + 24 * density.density))

        if (doc.synced) LaunchedEffect(doc, rows, style) {
            var last = 0L
            while (true) withFrameNanos { frame ->
                val dt = if (last == 0L) 1f else ((frame - last) / 1e9f).coerceAtMost(0.1f)
                val first = last == 0L
                last = frame
                val at = ms()
                val i = doc.indexAt(at)
                val cd = doc.countdownState(at)
                val needsFrame = i != doc.indexAt(now) ||
                    (i >= 0 && (style != LyricStyle.Standard || doc.lines[i].hasWords)) ||
                    cd.active
                if (needsFrame) now = at
                if (!browsing) {
                    val target = when {
                        i >= 0 -> rows[i].top + rows[i].height / 2
                        cd.active && cd.nextLineIndex == 0 -> maxOf(0f, rows[0].top)
                        else -> 0f
                    }
                    val speed = if (style == LyricStyle.AppleMusic) 6.5f else 8.5f
                    if (first) scroll = target else if (abs(target - scroll) > 0.3f) scroll += (target - scroll) * (1 - exp(-dt * speed))
                }
            }
        }
        val dragging = rememberScrollableState { d -> val old = scroll; scroll = limit(scroll - d); browsing = true; old - scroll }
        LaunchedEffect(scroll, dragging.isScrollInProgress) { if (browsing && !dragging.isScrollInProgress) { delay(4000); browsing = false } }

        val fontPx = with(density) { size.toPx() }
        Canvas(
            Modifier.fillMaxSize().scrollable(dragging, Orientation.Vertical)
                .semantics { contentDescription = doc.lines.getOrNull(doc.indexAt(now))?.text ?: t("歌词", "Lyrics") }
                .pointerInput(rows) {
                    detectTapGestures { p ->
                        if (!doc.synced) return@detectTapGestures
                        val y = p.y - high / 2 + scroll
                        val row = rows.firstOrNull { y >= it.top && y < it.top + it.height } ?: return@detectTapGestures
                        ui.player.seek(((row.line.startMs - ui.lyricOffsetMs) / 1000.0).coerceAtLeast(0.0))
                        browsing = false
                    }
                },
        ) {
            val current = if (doc.synced) doc.indexAt(now) else -1
            val origin = if (doc.synced) high / 2 - scroll else 12.dp.toPx() - scroll
            val countdown = if (doc.synced) doc.countdownState(now) else CountdownState(false, -1, 0, 0.0)
            val padX = 14.dp.toPx()
            val centerX = this.size.width / 2f

            rows.forEachIndexed { i, row ->
                val y = origin + row.top
                if (y > high + 40f || y + row.height < -40f) return@forEachIndexed
                val middle = y + row.height / 2
                val edge = (minOf(middle, high - middle) / (high * 0.22f)).coerceIn(0.05f, 1f)
                val dist = if (syncedAndCurrent(doc.synced, current)) abs(i - current) else 0
                val distAlpha = if (style == LyricStyle.AppleMusic && doc.synced) (1f - dist * 0.14f).coerceIn(0.28f, 1f) else 1f
                val alpha = (edge * distAlpha).coerceIn(0.04f, 1f)
                val at = Offset(padX, y + fontPx * (if (style == LyricStyle.AppleMusic) 0.44f else 0.35f))
                val isActive = doc.synced && i == current

                if (isActive) {
                    when (style) {
                        LyricStyle.AppleMusic -> drawAppleActive(row, at, centerX, now, active, idle, alpha)
                        LyricStyle.RetroKaraoke -> drawRetroActive(row, at, centerX, now, alpha)
                        LyricStyle.Standard -> drawStandardActive(row, at, now, active, idle, alpha)
                    }
                } else if (style == LyricStyle.AppleMusic && doc.synced) {
                    val sc = (0.95f - maxOf(0, dist - 1) * 0.015f).coerceIn(0.90f, 0.95f)
                    scale(sc, sc, pivot = Offset(centerX, at.y + row.words.size.height / 2f)) {
                        drawText(row.words, idle, at, alpha = alpha)
                    }
                } else if (style == LyricStyle.RetroKaraoke && doc.synced && row.softOutline != null) {
                    drawText(row.softOutline, RetroOutlineSoft, at, alpha = alpha)
                    drawText(row.words, idle, at, alpha = alpha)
                } else {
                    drawText(row.words, idle, at, alpha = alpha)
                }

                row.translation?.let {
                    drawText(it, idle, Offset(at.x, at.y + row.words.size.height + if (isActive && style == LyricStyle.AppleMusic) 4.dp.toPx() else 2.dp.toPx()), alpha = alpha * 0.9f)
                }
            }

            if (countdown.active && style != LyricStyle.Standard) {
                val nextRow = rows.getOrNull(countdown.nextLineIndex)
                val cy = if (nextRow != null) (origin + nextRow.top - fontPx * 0.35f).coerceIn(22.dp.toPx(), high - 26.dp.toPx())
                else high * 0.35f
                drawCountdown(style, countdown, centerX, cy, fontPx)
            }
        }

        if (showControlsBar) {
            Row(
                Modifier.align(Alignment.BottomCenter).fillMaxWidth().padding(horizontal = 8.dp, vertical = 6.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                SingControlsPill()
                if (adjust && doc.synced && ui.track != null) {
                    val secs = ui.lyricOffsetMs / 1000.0
                    val text = if (ui.lyricOffsetMs == 0) "0.0s" else "%+.1fs".format(secs)
                    Row(
                        Modifier.clip(RoundedCornerShape(14.dp)).background(Color(0x66000000)).padding(horizontal = 4.dp, vertical = 2.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Press(t("歌词早 0.5 秒", "Lyrics 0.5 s earlier"), { ui.setLyricOffset(ui.lyricOffsetMs + 500) }, Modifier.padding(horizontal = 5.dp, vertical = 4.dp)) { down ->
                            Words("-0.5", if (down) Color.White else 80.light, 10.5.sp)
                        }
                        Press(t("重置歌词时间", "Reset lyric timing"), { if (ui.lyricOffsetMs != 0) ui.setLyricOffset(0) }, Modifier.padding(horizontal = 4.dp, vertical = 4.dp)) {
                            Words(text, 80.light, 10.5.sp)
                        }
                        Press(t("歌词晚 0.5 秒", "Lyrics 0.5 s later"), { ui.setLyricOffset(ui.lyricOffsetMs - 500) }, Modifier.padding(horizontal = 5.dp, vertical = 4.dp)) { down ->
                            Words("+0.5", if (down) Color.White else 80.light, 10.5.sp)
                        }
                    }
                }
            }
        }
    }
}

private fun syncedAndCurrent(synced: Boolean, current: Int) = synced && current >= 0

@Composable
private fun SingControlsPill(modifier: Modifier = Modifier) {
    val ui = LocalUi.current
    val styleName = when (LyricStyle.parse(ui.lyricStyle)) {
        LyricStyle.AppleMusic -> "Apple"
        LyricStyle.RetroKaraoke -> "KTV"
        LyricStyle.Standard -> t("标准", "Std")
    }
    Row(
        modifier.clip(RoundedCornerShape(16.dp))
            .background(Color(0x7810141E))
            .border(1.dp, Color(0x33FFFFFF), RoundedCornerShape(16.dp))
            .padding(horizontal = 6.dp, vertical = 3.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(4.dp),
    ) {
        Box(
            Modifier.clip(RoundedCornerShape(12.dp))
                .background(Color(0x28FFFFFF))
                .clickable { ui.cycleLyricStyle() }
                .padding(horizontal = 7.dp, vertical = 4.dp),
        ) {
            Words(styleName, Color.White, 10.5.sp, bold = true)
        }
        Row(
            Modifier.clip(RoundedCornerShape(12.dp))
                .background(if (ui.singEnabled) SingPink.copy(alpha = 0.88f) else Color(0x28FFFFFF))
                .clickable { ui.setSing(!ui.singEnabled) }
                .padding(horizontal = 7.dp, vertical = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(3.dp),
        ) {
            Glyph(Icons.Mic, Color.White, 12.dp)
            Words(t("唱歌", "Sing"), Color.White, 10.5.sp, bold = true)
        }
        if (ui.singEnabled) {
            MiniVocalSlider(
                value = ui.vocalLevel,
                onChange = { ui.setSing(true, it) },
                modifier = Modifier.width(64.dp).height(20.dp),
            )
            Words("${(ui.vocalLevel * 100).toInt()}%", Color.White, 9.5.sp)
        }
        Box(
            Modifier.clip(RoundedCornerShape(12.dp))
                .background(Color(0x28FFFFFF))
                .clickable { ui.openSelfieSing() }
                .padding(horizontal = 6.dp, vertical = 4.dp),
        ) {
            Glyph(Icons.Camera, Color.White, 12.5.dp)
        }
    }
}

@Composable
internal fun MiniVocalSlider(value: Float, onChange: (Float) -> Unit, modifier: Modifier = Modifier) {
    val current by rememberUpdatedState(onChange)
    Canvas(
        modifier
            .pointerInput(Unit) {
                detectTapGestures { pos -> current((pos.x / size.width.coerceAtLeast(1)).coerceIn(0f, 1f)) }
            }
            .pointerInput(Unit) {
                detectHorizontalDragGestures { change, _ ->
                    change.consume()
                    current((change.position.x / size.width.coerceAtLeast(1)).coerceIn(0f, 1f))
                }
            },
    ) {
        val h = 4.dp.toPx()
        val cy = size.height / 2f
        val fillW = (size.width * value.coerceIn(0f, 1f))
        drawRoundRect(Color(0x45FFFFFF), Offset(0f, cy - h / 2f), Size(size.width, h), CornerRadius(h / 2f))
        drawRoundRect(SingPink, Offset(0f, cy - h / 2f), Size(fillW, h), CornerRadius(h / 2f))
        drawCircle(Color.White, radius = 6.dp.toPx(), center = Offset(fillW.coerceIn(6.dp.toPx(), size.width - 6.dp.toPx()), cy))
    }
}

private class Row(
    val line: LyricLine,
    val words: TextLayoutResult,
    val outline: TextLayoutResult?,
    val softOutline: TextLayoutResult?,
    val translation: TextLayoutResult?,
    val top: Float,
    val height: Float,
)

private fun DrawScope.drawStandardActive(row: Row, at: Offset, now: Int, active: Color, idle: Color, alpha: Float) {
    val lit = !row.line.hasWords
    drawText(row.words, if (lit) active else idle, at, alpha = alpha)
    if (row.line.hasWords) {
        val area = sungPath(row, row.line.progress(now), at)
        if (area != null) clipPath(area) { drawText(row.words, active, at, alpha = alpha) }
    }
}

private fun DrawScope.drawAppleActive(row: Row, at: Offset, centerX: Float, now: Int, active: Color, idle: Color, alpha: Float) {
    scale(1.045f, 1.045f, pivot = Offset(centerX, at.y + row.words.size.height / 2f)) {
        drawText(row.words, idle, at, alpha = alpha)

        val progress = row.line.karaokeProgress(now)
        if (progress > 0.0) {
            val area = sungPath(row, progress, at)
            if (area != null) {
                clipPath(area) {
                    drawText(row.words, active, Offset(at.x, at.y - 0.8f), alpha = alpha * 0.28f)
                    drawText(row.words, active, Offset(at.x, at.y + 0.8f), alpha = alpha * 0.28f)
                    drawText(row.words, active, at, alpha = alpha)
                }
            }
        }

        val activeWord = row.line.activeWordState(now)
        val tokens = row.line.karaokeWords()
        val length = row.line.text.length
        if (activeWord != null && activeWord.tokenIndex in tokens.indices) {
            val tok = tokens[activeWord.tokenIndex]
            val start = tok.charStart.coerceIn(0, length)
            val end = (tok.charStart + tok.charLength).coerceIn(start, length)
            if (end > start) {
                val lift = (-3.dp.toPx()) * sin(activeWord.progress * PI).toFloat()
                val path = row.words.getPathForRange(start, end)
                val b = path.getBounds()
                if (b.width > 0f && b.height > 0f) {
                    val gCx = at.x + b.left + b.width / 2f
                    val gCy = at.y + b.top + lift + b.height / 2f
                    val gR = maxOf(b.width, b.height) * 0.85f
                    drawCircle(
                        brush = Brush.radialGradient(
                            0.0f to AppleGlowColor.copy(alpha = 0.48f * alpha),
                            0.55f to AppleGlowColor.copy(alpha = 0.18f * alpha),
                            1.0f to Color.Transparent,
                            center = Offset(gCx, gCy),
                            radius = gR,
                        ),
                        radius = gR,
                        center = Offset(gCx, gCy),
                    )
                    val tokClip = Path().apply { addPath(path); translate(at) }
                    val sweepBrush = Brush.horizontalGradient(
                        0.0f to Color.White,
                        (activeWord.progress.toFloat()).coerceIn(0.05f, 0.95f) to Color(0xFFFFF4CC),
                        1.0f to active.copy(alpha = 0.65f),
                        startX = at.x + b.left,
                        endX = at.x + b.right,
                    )
                    translate(top = lift) {
                        clipPath(tokClip) {
                            drawText(row.words, brush = sweepBrush, topLeft = at, alpha = alpha)
                        }
                    }
                }
            }
        }
    }
}

private fun DrawScope.drawRetroActive(row: Row, at: Offset, centerX: Float, now: Int, alpha: Float) {
    scale(1.035f, 1.035f, pivot = Offset(centerX, at.y + row.words.size.height / 2f)) {
        // 1. Thick dark KTV outline
        row.outline?.let { drawText(it, RetroOutlineColor, at, alpha = alpha) }
        // 2. Crisp white unsung fill
        drawText(row.words, RetroUnsungColor, at, alpha = alpha)
        // 3. Cyan-to-gold KTV wipe
        val progress = row.line.karaokeProgress(now)
        if (progress > 0.0) {
            val area = sungPath(row, progress, at)
            if (area != null) {
                val wipe = Brush.horizontalGradient(
                    listOf(RetroCyan, RetroMint, RetroGold),
                    startX = at.x,
                    endX = at.x + row.words.size.width,
                )
                clipPath(area) {
                    drawText(row.words, brush = wipe, topLeft = at, alpha = alpha)
                }
            }
        }
    }
}

private fun DrawScope.drawCountdown(style: LyricStyle, cd: CountdownState, centerX: Float, centerY: Float, textPx: Float) {
    if (style == LyricStyle.AppleMusic) {
        val r = maxOf(4.dp.toPx(), textPx * 0.22f)
        val spacing = r * 3.1f
        for (i in 0 until 3) {
            val segStart = i / 3.0
            val segFill = ((cd.progress - segStart) * 3.0).coerceIn(0.0, 1.0).toFloat()
            val x = centerX + (i - 1) * spacing
            drawCircle(Color(0x45FFFFFF), r, Offset(x, centerY))
            if (segFill > 0.02f) {
                val s = 0.8f + 0.32f * sin(segFill * PI * 0.5).toFloat()
                drawCircle(Color.White.copy(alpha = segFill.coerceIn(0.2f, 1f)), r * s, Offset(x, centerY))
            }
        }
    } else {
        val secs = ceil(cd.remainingMs / 1000.0).toInt()
        if (secs !in 1..4) return
        val r = maxOf(4.dp.toPx(), textPx * 0.20f)
        val filled = 4 - minOf(3, secs)
        for (i in 0 until 3) {
            val x = centerX + (i - 1) * (r * 3.2f)
            drawCircle(if (i < filled) RetroGold else Color(0x45FFFFFF), r, Offset(x, centerY))
            drawCircle(RetroOutlineColor, r, Offset(x, centerY), style = Stroke(1.5.dp.toPx()))
        }
    }
}

private fun sungPath(row: Row, progress: Double, at: Offset): Path? {
    val length = row.line.text.length
    if (length == 0 || progress <= 0.0) return null
    val done = progress.coerceIn(0.0, 1.0) * length
    val whole = done.toInt().coerceAtMost(length)
    val area = Path()
    if (whole > 0) area.addPath(row.words.getPathForRange(0, whole))
    if (whole < length) row.words.getBoundingBox(whole).let { b ->
        area.addRect(Rect(b.left, b.top, b.left + b.width * (done - whole).toFloat(), b.bottom))
    }
    area.translate(at)
    return area
}
