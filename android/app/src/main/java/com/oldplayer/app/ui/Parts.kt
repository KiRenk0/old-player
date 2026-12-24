package com.oldplayer.app.ui

import androidx.compose.foundation.*
import androidx.compose.foundation.gestures.*
import androidx.compose.foundation.interaction.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.*
import androidx.compose.ui.*
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.*
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.*
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.*
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.*
import com.oldplayer.core.library.Track
import kotlin.math.roundToInt

/** Top to bottom, as (place, 0xRRGGBB or 0xAARRGGBB). Colours without alpha are opaque. */
fun glass(vararg stops: Pair<Double, Long>) = Brush.verticalGradient(*stops.map { it.first.toFloat() to color(it.second) }.toTypedArray())
fun glass(top: Long, bottom: Long) = glass(0.0 to top, 1.0 to bottom)
fun color(v: Long) = Color(if (v <= 0xFFFFFF) v or 0xFF000000 else v)
val Int.dark get() = Color.Black.copy(alpha = this / 100f)
val Int.light get() = Color.White.copy(alpha = this / 100f)

@Composable
fun Words(text: String, color: Color, size: TextUnit = 14.sp, modifier: Modifier = Modifier, bold: Boolean = false, align: TextAlign = TextAlign.Start, lines: Int = 1, shadow: Shadow? = null) =
    BasicText(text, modifier, TextStyle(color, size, if (bold) FontWeight.Bold else FontWeight.Normal, textAlign = align, shadow = shadow), overflow = TextOverflow.Ellipsis, maxLines = lines)

/** Text cut into metal: a dark edge above it. */
val engraved @Composable get() = with(LocalDensity.current) { Shadow(Color.Black.copy(alpha = 0.5f), Offset(0f, -1.dp.toPx()), 0.1f) }

/** An area to press. Tells its content whether a finger is on it; the skins draw that in their own way. */
@OptIn(ExperimentalFoundationApi::class)
@Composable
fun Press(name: String?, onClick: () -> Unit, modifier: Modifier = Modifier, onLong: (() -> Unit)? = null, role: Role = Role.Button, chosen: Boolean? = null, align: Alignment = Alignment.Center, content: @Composable BoxScope.(Boolean) -> Unit) {
    val touches = remember { MutableInteractionSource() }
    val down by touches.collectIsPressedAsState()
    Box(modifier.combinedClickable(touches, null, role = role, onLongClick = onLong, onClick = onClick)
        .semantics { name?.let { contentDescription = it }; chosen?.let { selected = it } }, align) { content(down) }
}

fun DrawScope.glyph(path: Path, brush: Brush, side: Float = size.minDimension, at: Offset = Offset((size.width - side) / 2, (size.height - side) / 2)) =
    withTransform({ translate(at.x, at.y); scale(side / 24f, side / 24f, Offset.Zero) }) { drawPath(path, brush) }

@Composable
fun Glyph(path: Path, color: Color, side: Dp, modifier: Modifier = Modifier) = Canvas(modifier.size(side)) { glyph(path, SolidColor(color)) }

/** The brush spans the 24-unit drawing, so gradients run from the glyph's top to its bottom. */
@Composable
fun Glyph(path: Path, brush: Brush, side: Dp, modifier: Modifier = Modifier) = Canvas(modifier.size(side)) { glyph(path, brush) }

@Composable
fun Cover(track: Track?, size: Int, modifier: Modifier = Modifier) {
    val image = rememberCover(track, size)
    Canvas(modifier) { sleeve(image, Offset.Zero, this.size) }
}

private val blankSleeve = Brush.linearGradient(listOf(color(0x9AA4B0), color(0x565F6B)))
/** A cover cut to a square, or a plain sleeve with a note on it. */
fun DrawScope.sleeve(image: ImageBitmap?, at: Offset, size: Size, alpha: Float = 1f) {
    if (image != null) {
        val side = minOf(image.width, image.height)
        drawImage(image, IntOffset((image.width - side) / 2, (image.height - side) / 2), IntSize(side, side), IntOffset(at.x.roundToInt(), at.y.roundToInt()),
            IntSize(size.width.roundToInt(), size.height.roundToInt()), alpha, filterQuality = FilterQuality.Medium)
    } else translate(at.x, at.y) {
        drawRect(blankSleeve, size = size, alpha = alpha)
        glyph(Icons.Note, SolidColor(Color.White.copy(alpha = 0.35f * alpha)), size.minDimension * 0.55f, Offset(size.width * 0.225f, size.height * 0.225f))
    }
}

/** The cover standing on a polished surface. */
@Composable
fun ReflectedCover(track: Track?, modifier: Modifier = Modifier, floor: Float = 0.22f, size: Int = Covers.LARGE) {
    val image = rememberCover(track, size)
    Canvas(modifier) {
        val side = minOf(this.size.width, this.size.height / (1 + floor))
        val x = (this.size.width - side) / 2
        sleeve(image, Offset(x, 0f), Size(side, side))
        // The mirror lives in its own layer, so the mask fades the picture and not what is behind it.
        val area = Rect(x, side + 1, x + side, side + 1 + side * floor)
        drawIntoCanvas { it.saveLayer(area, Paint()) }
        clipRect(area.left, area.top, area.right, area.bottom) { scale(1f, -1f, Offset(0f, side + 0.5f)) { sleeve(image, Offset(x, 0f), Size(side, side)) } }
        drawRect(Brush.verticalGradient(listOf(Color.Black.copy(alpha = 0.38f), Color.Transparent), area.top, area.bottom), area.topLeft, area.size, blendMode = BlendMode.DstIn)
        drawIntoCanvas { it.restore() }
    }
}

/**
 * A slider that draws nothing itself. [onMove] arrives with every movement, [onDone] when the finger leaves; between the two the
 * content gets the finger's place instead of [value].
 */
@Composable
fun Slide(name: String, value: Float, modifier: Modifier, inset: Dp = 0.dp, spoken: String? = null, onMove: (Float) -> Unit = {}, onDone: (Float) -> Unit = {}, draw: DrawScope.(share: Float, held: Boolean) -> Unit) {
    var held by remember { mutableStateOf<Float?>(null) }
    val move by rememberUpdatedState(onMove)
    val done by rememberUpdatedState(onDone)
    Canvas(modifier.semantics {
        contentDescription = name
        progressBarRangeInfo = ProgressBarRangeInfo(value, 0f..1f)
        spoken?.let { stateDescription = it }
        setProgress { move(it); done(it); true }
    }.pointerInput(Unit) {
        awaitEachGesture {
            val pad = inset.toPx()
            fun share(x: Float) = ((x - pad) / (size.width - 2 * pad)).coerceIn(0f, 1f)
            val first = awaitFirstDown()
            first.consume()
            held = share(first.position.x)
            move(held!!)
            val finished = drag(first.id) { held = share(it.position.x); move(held!!); it.consume() }
            if (finished) done(held!!)
            held = null
        }
    }) { draw(held ?: value, held != null) }
}

/** The song's position, in whatever clothes [draw] gives it. */
@Composable
fun SeekSlide(modifier: Modifier, inset: Dp = 0.dp, draw: DrawScope.(share: Float, held: Boolean) -> Unit) {
    val ui = LocalUi.current
    Slide(com.oldplayer.core.t("播放进度", "Position"), ui.progress, modifier, inset, ui.positionText, onDone = ui::seekTo, draw = draw)
}

@Composable
fun VolumeSlide(modifier: Modifier, inset: Dp = 0.dp, draw: DrawScope.(share: Float, held: Boolean) -> Unit) {
    val ui = LocalUi.current
    Slide(com.oldplayer.core.t("音量", "Volume"), ui.volume, modifier, inset, onMove = ui::setLoudness, draw = draw)
}

fun Modifier.fill(brush: Brush) = drawBehind { drawRect(brush) }
/** A hairline at the lower edge. */
fun Modifier.underline(c: Color, thick: Dp = 1.dp) = drawBehind { drawRect(c, Offset(0f, size.height - thick.toPx()), Size(size.width, thick.toPx())) }

@Composable
fun Toast(modifier: Modifier = Modifier) {
    val text = LocalUi.current.let { it.toast ?: it.scanning } ?: return
    Box(modifier.padding(24.dp).background(Color.Black.copy(alpha = 0.78f), androidx.compose.foundation.shape.RoundedCornerShape(8.dp))
        .semantics { liveRegion = LiveRegionMode.Polite }.padding(16.dp, 10.dp)) { Words(text, Color.White, 13.sp, lines = 3, align = TextAlign.Center) }
}
