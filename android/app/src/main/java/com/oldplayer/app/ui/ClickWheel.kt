package com.oldplayer.app.ui

import android.content.Context
import android.media.AudioAttributes
import android.media.SoundPool
import android.os.Build
import android.os.SystemClock
import android.view.HapticFeedbackConstants
import android.view.View
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.*
import androidx.compose.ui.text.*
import androidx.compose.ui.text.font.FontWeight
import com.oldplayer.core.t
import kotlinx.coroutines.*
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.math.*

enum class WheelKey { Menu, Previous, Next, PlayPause, Centre }

/** Touch ring with four labels and a centre button. Going round it gives steps, clockwise positive; fast spins give several at once. */
@Composable
fun ClickWheel(clicks: Boolean, modifier: Modifier = Modifier, onTurn: (Int) -> Unit, onHold: (WheelKey) -> Unit, onPress: (WheelKey) -> Unit) {
    val context = LocalContext.current
    val view = LocalView.current
    val scope = rememberCoroutineScope()
    val tick = remember { Tick(context, view) }
    DisposableEffect(Unit) { onDispose { tick.close() } }
    tick.sound = clicks
    val turn by rememberUpdatedState(onTurn)
    val hold by rememberUpdatedState(onHold)
    val press by rememberUpdatedState(onPress)
    var down by remember { mutableStateOf<WheelKey?>(null) }
    val measurer = rememberTextMeasurer()

    Box(modifier.semantics {
        contentDescription = t("转盘", "Click wheel")
        customActions = listOf(
            CustomAccessibilityAction(t("下一项", "Next item")) { turn(1); true }, CustomAccessibilityAction(t("上一项", "Previous item")) { turn(-1); true },
            CustomAccessibilityAction(t("返回", "Menu")) { press(WheelKey.Menu); true }, CustomAccessibilityAction(t("播放或暂停", "Play or pause")) { press(WheelKey.PlayPause); true },
            CustomAccessibilityAction(t("下一首", "Next song")) { press(WheelKey.Next); true }, CustomAccessibilityAction(t("上一首", "Previous song")) { press(WheelKey.Previous); true })
        onClick(t("确定", "Select")) { press(WheelKey.Centre); true }
    }) {
        Canvas(Modifier.fillMaxSize().pointerInput(Unit) {
            var glide: Job? = null
            var rest = 0f
            var speed = 0f
            fun move(degrees: Float) {
                rest += degrees
                val steps = (rest / STEP).toInt()
                if (steps == 0) return
                rest -= steps * STEP
                // The faster the finger, the more rows each step covers.
                val boost = abs(speed).let { if (it > 1100) 6 else if (it > 800) 3 else if (it > 550) 2 else 1 }
                tick()
                turn(steps * boost)
            }
            awaitEachGesture {
                val first = awaitFirstDown()
                val centre = Offset(size.width / 2f, size.height / 2f)
                val radius = min(size.width, size.height) / 2f
                val v = first.position - centre
                if (v.getDistance() > radius) return@awaitEachGesture
                first.consume()
                glide?.cancel()
                rest = 0f
                speed = 0f
                val key = if (v.getDistance() < radius * HOLE) WheelKey.Centre
                    else if (abs(v.x) > abs(v.y)) (if (v.x > 0) WheelKey.Next else WheelKey.Previous) else if (v.y < 0) WheelKey.Menu else WheelKey.PlayPause
                down = key
                var held = false
                val holding = scope.launch { delay(600); held = true; tick(); hold(key) }
                var angle = atan2(v.y, v.x) * 180 / PI.toFloat()
                var travel = 0f
                var time = first.uptimeMillis
                while (true) {
                    val c = awaitPointerEvent().changes.firstOrNull { it.id == first.id } ?: break
                    if (!c.pressed) { time = if (c.uptimeMillis - time < 60) -1 else time; c.consume(); break }
                    c.consume()
                    if (key == WheelKey.Centre || held) continue
                    val p = c.position - centre
                    val now = atan2(p.y, p.x) * 180 / PI.toFloat()
                    val delta = (now - angle).IEEErem(360f)
                    if (delta == 0f) continue
                    angle = now
                    travel += abs(delta)
                    speed = speed * 0.6f + 0.4f * delta / max(0.008f, (c.uptimeMillis - time) / 1000f)
                    time = c.uptimeMillis
                    if (travel > 6) { if (down != null) { down = null; holding.cancel() }; move(delta) }
                }
                holding.cancel()
                if (down != null) { down = null; if (!held) { tick(); press(key) } }
                else if (time == -1L && abs(speed) > 200) {
                    speed = speed.coerceIn(-1400f, 1400f)
                    glide = scope.launch { while (abs(speed) >= 60) { delay(16); speed *= 0.93f; move(speed * 0.016f) } }
                }
            }
        }) {
            val c = center
            val r = size.minDimension / 2
            val hole = r * HOLE
            fun shade(top: Long, bottom: Long, radius: Float) = Brush.verticalGradient(listOf(color(top), color(bottom)), c.y - radius, c.y + radius)
            drawCircle(shade(0x90000000, 0xA0FFFFFF, r), r, c) // groove in the case
            drawCircle(shade(0xFDFDFE, 0xE4E7EB, r), r * 0.988f, c)
            down?.takeIf { it != WheelKey.Centre }?.let { k ->
                val at = c + when (k) { WheelKey.Menu -> Offset(0f, -1f); WheelKey.PlayPause -> Offset(0f, 1f); WheelKey.Next -> Offset(1f, 0f); else -> Offset(-1f, 0f) } * (r * 0.68f)
                clipPath(Path().apply { addOval(androidx.compose.ui.geometry.Rect(c, r * 0.985f)) }) { drawCircle(Brush.radialGradient(listOf(color(0x50406090), Color(0x00406090)), at, r * 0.5f), r * 0.5f, at) }
            }
            val pressed = down == WheelKey.Centre
            drawCircle(shade(0x70303844, 0xC0FFFFFF, hole), hole * 1.03f, c)
            drawCircle(if (pressed) shade(0xB4BAC2, 0xD0D4DA, hole) else shade(0xCFD3D9, 0xF2F4F6, hole), hole, c)
            val word = measurer.measure("MENU", TextStyle(INK, (r * 0.125f).toSp(), FontWeight.Bold))
            drawText(word, topLeft = Offset(c.x - word.size.width / 2f, c.y - r * 0.8f - word.size.height / 2f))
            fun put(path: Path, x: Float, y: Float, scale: Float) = glyph(path, SolidColor(INK), 24 * scale * r, Offset(c.x + x * r - 12 * scale * r, c.y + y * r - 12 * scale * r))
            put(Icons.Next, 0.78f, 0f, 0.0095f)
            put(Icons.Previous, -0.78f, 0f, 0.0095f)
            put(Icons.Play, -0.075f, 0.79f, 0.0082f)
            put(Icons.Pause, 0.085f, 0.79f, 0.0082f)
        }
    }
}

private const val STEP = 15f
private const val HOLE = 0.36f
private val INK = color(0x8F96A0)

/** The click: a 4 ms damped knock and a light buzz, if the phone's own settings allow them. */
private class Tick(context: Context, private val view: View) {
    var sound = true
    private val pool = SoundPool.Builder().setMaxStreams(3).setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_ASSISTANCE_SONIFICATION)
        .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build()).build()
    private val knock = pool.load(File(context.cacheDir, "tick.wav").also { it.writeBytes(wav()) }.path, 1)
    private var last = 0L

    operator fun invoke() {
        val now = SystemClock.uptimeMillis()
        if (now - last < 28) return
        last = now
        if (sound) pool.play(knock, 1f, 1f, 0, 0, 1f)
        view.performHapticFeedback(if (Build.VERSION.SDK_INT >= 34) HapticFeedbackConstants.SEGMENT_FREQUENT_TICK else HapticFeedbackConstants.CLOCK_TICK)
    }

    fun close() = pool.release()

    private fun wav(): ByteArray {
        val rate = 44100
        val count = 700
        val b = ByteBuffer.allocate(44 + count * 2).order(ByteOrder.LITTLE_ENDIAN)
        b.put("RIFF".toByteArray()).putInt(36 + count * 2).put("WAVEfmt ".toByteArray()).putInt(16).putShort(1).putShort(1).putInt(rate).putInt(rate * 2)
            .putShort(2).putShort(16).put("data".toByteArray()).putInt(count * 2)
        for (i in 0 until count) {
            val s = i / rate.toDouble()
            b.putShort((5200 * exp(-s * 900) * (sin(2 * PI * 2300 * s) + 0.5 * sin(2 * PI * 4100 * s))).toInt().toShort())
        }
        return b.array()
    }
}
