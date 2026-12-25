package com.oldplayer.app.ui

import androidx.compose.animation.core.*
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.*
import androidx.compose.foundation.layout.*
import androidx.compose.runtime.*
import androidx.compose.ui.*
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.util.VelocityTracker
import androidx.compose.ui.semantics.*
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.launch
import kotlin.math.*

/** Where the row of sleeves stands. Kept outside, so a wheel can turn it too. */
class FlowState(first: Int = 0) {
    internal val place = Animatable(first.toFloat())
    internal val flip = Animatable(0f)
    var index by mutableIntStateOf(first); internal set
    var count = 0; internal set
    var flipped by mutableStateOf(false); internal set
    val flipProgress: Float get() = flip.value

    suspend fun go(to: Int, speed: Float = place.velocity) {
        if (flipped) snapClosed()
        index = to.coerceIn(0, max(0, count - 1))
        place.animateTo(index.toFloat(), spring(Spring.DampingRatioNoBouncy, 110f), speed)
    }

    suspend fun jump(to: Int) {
        snapClosed()
        index = to.coerceIn(0, max(0, count - 1))
        place.snapTo(index.toFloat())
    }

    suspend fun flipOpen() {
        if (count == 0) return
        place.snapTo(index.toFloat())
        flipped = true
        flip.animateTo(1f, tween(580, easing = FastOutSlowInEasing))
    }

    suspend fun flipClose() {
        flipped = false
        flip.animateTo(0f, tween(520, easing = FastOutSlowInEasing))
    }

    suspend fun snapClosed() {
        flipped = false
        flip.snapTo(0f)
    }
}

private const val REACH = 7

/** Sleeves standing on a black mirror. Drag to browse, tap a side sleeve to bring it here, tap the front one to flip it over. */
@Composable
fun CoverFlow(
    items: List<Group>,
    state: FlowState,
    modifier: Modifier = Modifier,
    flipAspect: Float = 1f,
    backContent: (@Composable (album: Group, close: () -> Unit) -> Unit)? = null,
    onOpen: (Group) -> Unit,
) {
    state.count = items.size
    val scope = rememberCoroutineScope()
    val open by rememberUpdatedState(onOpen)
    LaunchedEffect(items.size) { if (state.index >= items.size) state.jump(items.size - 1) }
    BoxWithConstraints(modifier.background(Color.Black).clipToBounds().semantics {
        contentDescription = "Cover Flow"
        stateDescription = items.getOrNull(state.index)?.let { "${it.title}, ${it.subtitle}" } ?: ""
        scrollBy { x, _ -> if (!state.flipped) { scope.launch { state.go(state.index + x.sign.toInt()) }; true } else false }
        onClick { if (!state.flipped) { items.getOrNull(state.index)?.let(open); true } else false }
    }) {
        // Tall screens keep room for the neighbours.
        val side = min(maxHeight.value * 0.66f, maxWidth.value * 0.52f).dp
        val maxH = maxHeight * 0.86f
        val maxW = maxWidth * 0.84f
        val backH = minOf(maxH, maxW / flipAspect)
        val backW = backH * flipAspect
        val px = with(androidx.compose.ui.platform.LocalDensity.current) { side.toPx() }
        val wide = constraints.maxWidth
        val activeFlip = state.flipped || state.flip.value > 0.02f
        if (!activeFlip) {
            Box(Modifier.fillMaxSize().pointerInput(items, px) {
                awaitEachGesture {
                    val down = awaitFirstDown()
                    val start = state.place.value
                    val speed = VelocityTracker()
                    var moved = false
                    scope.launch { state.place.stop() }
                    val slop = awaitHorizontalTouchSlopOrCancellation(down.id) { change, _ -> moved = true; change.consume() }
                    if (slop != null) {
                        val from = slop.position.x
                        horizontalDrag(slop.id) { c ->
                            speed.addPosition(c.uptimeMillis, c.position)
                            val to = (start - (c.position.x - from) / (px * 0.42f)).coerceIn(-0.4f, items.size - 0.6f)
                            state.index = to.roundToInt().coerceIn(0, max(0, items.size - 1))
                            scope.launch { state.place.snapTo(to) }
                            c.consume()
                        }
                        val v = -speed.calculateVelocity().x / (px * 0.42f)
                        scope.launch { state.go((state.place.value + v * 0.28f).roundToInt(), v) }
                    } else if (!moved && !currentEvent.changes.any { it.pressed }) {
                        val d = (down.position.x - wide / 2f) / px
                        val near = 0.5f
                        if (abs(d) < near) { if (abs(state.place.value - state.index) < 0.3f) items.getOrNull(state.index)?.let(open) }
                        else scope.launch { state.go(state.place.value.roundToInt() + (sign(d) * (1 + ((abs(d) - near) / 0.30f).toInt())).toInt()) }
                    } else scope.launch { state.go(state.place.value.roundToInt(), 0f) }
                }
            })
        }
        val middle by remember { derivedStateOf { state.place.value.roundToInt() } }
        val f = state.flip.value
        val flippedIdx = state.index
        for (i in max(0, middle - REACH)..min(items.size - 1, middle + REACH)) key(i) {
            val isFlippedSlot = f > 0f && i == flippedIdx
            Sleeve(
                item = items[i],
                side = side,
                backW = backW,
                backH = backH,
                flip = f,
                isFlippedSlot = isFlippedSlot,
                modifier = Modifier.align(Alignment.Center).zIndex(if (isFlippedSlot) 10f else -abs(i - middle).toFloat()),
            ) { i - state.place.value }
        }
        if (activeFlip) {
            Box(Modifier.fillMaxSize().zIndex(8f).clickable(null, null) { scope.launch { state.flipClose() } })
        }
        if (f > 0f && backContent != null) items.getOrNull(flippedIdx)?.let { album ->
            val angle = f * 180f
            val curW = side + (backW - side) * f
            val curH = side + (backH - side) * f
            val frontOffsetY = -side * 0.08f
            val curCenterY = frontOffsetY * (1f - f)
            val litShade = (1f - abs(cos(angle * PI / 180.0)).toFloat()) * 0.22f
            val cam = max(12f, backW.value * 3.6f / 72f)
            Box(
                Modifier.align(Alignment.Center).zIndex(11f).requiredSize(backW, backH)
                    .graphicsLayer {
                        scaleX = curW / backW
                        scaleY = curH / backH
                        rotationY = angle - 180f
                        cameraDistance = cam
                        translationY = curCenterY.toPx()
                        transformOrigin = TransformOrigin(0.5f, 0.5f)
                        alpha = if (angle > 90f) 1f else 0f
                    }
                    .clickable(null, null) {},
            ) {
                backContent(album) { scope.launch { state.flipClose() } }
                if (litShade > 0.005f) Box(Modifier.fillMaxSize().background(Color.Black.copy(alpha = litShade)))
            }
            // Soft reflection strip beneath the flipped back card on the black mirror floor.
            if (angle > 90f) {
                Box(
                    Modifier.align(Alignment.Center).zIndex(9f).requiredSize(backW, backH * 0.30f)
                        .graphicsLayer {
                            translationY = (curCenterY + backH * 0.65f).toPx()
                            scaleX = curW / backW
                            alpha = ((angle - 90f) / 90f).coerceIn(0f, 1f)
                        }
                        .background(Brush.verticalGradient(0f to Color.White.copy(alpha = 0.20f), 0.7f to Color.Transparent)),
                )
            }
        }
    }
}

@Composable
private fun Sleeve(
    item: Group,
    side: Dp,
    backW: Dp,
    backH: Dp,
    flip: Float,
    isFlippedSlot: Boolean,
    modifier: Modifier,
    away: () -> Float,
) {
    val image = rememberCover(item.cover, Covers.MIDDLE)
    Canvas(modifier.requiredSize(side, side * 1.6f).offset(y = side * 0.22f).graphicsLayer {
        if (isFlippedSlot) {
            val angle = flip * 180f
            val curW = side + (backW - side) * flip
            val curH = side + (backH - side) * flip
            val frontOffsetY = -side * 0.08f
            val curCenterY = frontOffsetY * (1f - flip)
            rotationY = angle
            cameraDistance = max(12f, backW.value * 3.6f / 72f)
            transformOrigin = TransformOrigin(0.5f, 0.3125f)
            scaleX = curW / side
            scaleY = curH / side
            translationX = 0f
            translationY = (curCenterY - frontOffsetY).toPx()
            alpha = if (angle <= 90f) 1f else 0f
        } else {
            val d = away()
            val near = d.coerceIn(-1f, 1f)
            val beyond = d - near
            val far = (1 - 0.155f * abs(near)) * (1f - 0.10f * flip) // as seen from three sleeve widths away
            rotationY = -near * 62
            cameraDistance = side.value * 3f / 72f * 1.0f
            transformOrigin = TransformOrigin(0.5f, 0.35f)
            translationX = (near * 0.80f + beyond * 0.30f + sign(d) * 0.22f * flip) * side.toPx()
            translationY = 0f
            scaleX = far
            scaleY = far
            alpha = 1f
        }
    }) {
        val box = Size(size.width, size.width)
        sleeve(image, Offset.Zero, box)
        scale(1f, -1f, Offset(0f, box.height)) { sleeve(image, Offset.Zero, box) }
        drawRect(Brush.verticalGradient(0f to Color.Black.copy(alpha = 0.54f), 0.55f to Color.Black, startY = box.height, endY = box.height * 2), Offset(0f, box.height), box)
        val shade = if (isFlippedSlot) {
            ((1f - abs(cos(flip * 180f * PI / 180.0)).toFloat()) * 0.22f).coerceIn(0f, 1f)
        } else {
            val d = away()
            (abs(d).coerceAtMost(1f) * 0.22f + max(0f, abs(d) - 5) * 0.4f + 0.62f * flip).coerceIn(0f, 1f)
        }
        if (shade > 0) drawRect(Color.Black.copy(alpha = shade), Offset.Zero, size)
    }
}
