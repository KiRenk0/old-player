package com.oldplayer.app.ui

import androidx.compose.animation.core.*
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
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
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.launch
import kotlin.math.*

/** Where the row of sleeves stands. Kept outside, so a wheel can turn it too. */
class FlowState(first: Int = 0) {
    internal val place = Animatable(first.toFloat())
    var index by mutableIntStateOf(first); internal set
    var count = 0; internal set
    suspend fun go(to: Int, speed: Float = place.velocity) {
        index = to.coerceIn(0, max(0, count - 1))
        place.animateTo(index.toFloat(), spring(Spring.DampingRatioNoBouncy, 110f), speed)
    }
    suspend fun jump(to: Int) { index = to.coerceIn(0, max(0, count - 1)); place.snapTo(index.toFloat()) }
}

private const val REACH = 7

/** Sleeves standing on a black mirror. Drag to browse, tap a side sleeve to bring it here, tap the front one to open it. */
@Composable
fun CoverFlow(items: List<Group>, state: FlowState, modifier: Modifier = Modifier, onOpen: (Group) -> Unit) {
    state.count = items.size
    val scope = rememberCoroutineScope()
    val open by rememberUpdatedState(onOpen)
    LaunchedEffect(items.size) { if (state.index >= items.size) state.jump(items.size - 1) }
    BoxWithConstraints(modifier.background(Color.Black).clipToBounds().semantics {
        contentDescription = "Cover Flow"
        stateDescription = items.getOrNull(state.index)?.let { "${it.title}, ${it.subtitle}" } ?: ""
        scrollBy { x, _ -> scope.launch { state.go(state.index + x.sign.toInt()) }; true }
        onClick { items.getOrNull(state.index)?.let(open); true }
    }) {
        // Tall screens keep room for the neighbours.
        val side = min(maxHeight.value * 0.66f, maxWidth.value * 0.52f).dp
        val px = with(androidx.compose.ui.platform.LocalDensity.current) { side.toPx() }
        val wide = constraints.maxWidth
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
        val middle by remember { derivedStateOf { state.place.value.roundToInt() } }
        for (i in max(0, middle - REACH)..min(items.size - 1, middle + REACH)) key(i) { Sleeve(items[i], side, Modifier.align(Alignment.Center).zIndex(-abs(i - middle).toFloat())) { i - state.place.value } }
    }
}

@Composable
private fun Sleeve(item: Group, side: androidx.compose.ui.unit.Dp, modifier: Modifier, away: () -> Float) {
    val image = rememberCover(item.cover, Covers.MIDDLE)
    Canvas(modifier.requiredSize(side, side * 1.6f).offset(y = side * 0.22f).graphicsLayer {
        val d = away()
        val near = d.coerceIn(-1f, 1f)
        val beyond = d - near
        val far = 1 - 0.155f * abs(near) // as seen from three sleeve widths away
        rotationY = -near * 62
        cameraDistance = side.value * 3f / 72f * 1.0f
        transformOrigin = TransformOrigin(0.5f, 0.35f)
        translationX = (near * 0.80f + beyond * 0.30f) * side.toPx()
        scaleX = far
        scaleY = far
    }) {
        val d = away()
        val box = Size(size.width, size.width)
        sleeve(image, Offset.Zero, box)
        scale(1f, -1f, Offset(0f, box.height)) { sleeve(image, Offset.Zero, box) }
        drawRect(Brush.verticalGradient(0f to Color.Black.copy(alpha = 0.54f), 0.55f to Color.Black, startY = box.height, endY = box.height * 2), Offset(0f, box.height), box)
        val shade = (abs(d).coerceAtMost(1f) * 0.22f + max(0f, abs(d) - 5) * 0.4f).coerceIn(0f, 1f)
        if (shade > 0) drawRect(Color.Black.copy(alpha = shade), Offset.Zero, box)
    }
}
