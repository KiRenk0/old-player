package com.oldplayer.app.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.oldplayer.core.MeterMode
import com.oldplayer.core.audio.PlaybackState
import com.oldplayer.core.t
import com.oldplayer.core.visuals.MeterAnalyser
import com.oldplayer.core.visuals.MeterFrame
import kotlinx.coroutines.delay
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.sin

/** Optional waveform seek bar tinted with the active skin accent. */
@Composable
fun WaveformSeekBar(
    progress: Float,
    peaks: FloatArray?,
    accent: Color,
    trackDim: Color,
    onSeek: (Float) -> Unit,
    modifier: Modifier = Modifier,
) {
    val label = t("波形进度条", "Waveform seek bar")
    Canvas(
        modifier = modifier
            .height(28.dp)
            .semantics { contentDescription = label }
            .pointerInput(Unit) {
                detectTapGestures { off -> if (size.width > 0) onSeek((off.x / size.width).coerceIn(0f, 1f)) }
            }
            .pointerInput(Unit) {
                detectHorizontalDragGestures { change, _ ->
                    change.consume()
                    if (size.width > 0) onSeek((change.position.x / size.width).coerceIn(0f, 1f))
                }
            },
    ) {
        val count = if (peaks != null && peaks.size > 8) peaks.size else 96
        val step = size.width / count
        val barW = max(1.5f, step * 0.65f)
        val midY = size.height * 0.5f
        val maxHalf = size.height * 0.44f
        val cut = progress.coerceIn(0f, 1f) * size.width
        for (i in 0 until count) {
            val m = if (peaks != null && peaks.size > 8) peaks[i].coerceIn(0.08f, 1f) else (0.22f + 0.18f * abs(sin(i * 0.37f)))
            val half = m * maxHalf
            val x = i * step + (step - barW) * 0.5f
            val played = x + barW * 0.5f <= cut
            drawRoundRect(
                color = if (played) accent else trackDim,
                topLeft = Offset(x, midY - half),
                size = Size(barW, half * 2f),
                cornerRadius = CornerRadius(1.5f, 1.5f),
            )
        }
        drawRect(Color.White, Offset((cut - 1f).coerceIn(0f, max(0f, size.width - 2f)), 0f), Size(2f, size.height))
    }
}

/** Studio-style VU/Peak, 48-band spectrum and spectrogram meter panel tinted with the active skin. */
@Composable
fun MeterPanel(
    mode: MeterMode,
    accent: Color,
    back: Color,
    dim: Color,
    edge: Color,
    lowSpec: Boolean,
    modifier: Modifier = Modifier,
) {
    val ui = LocalUi.current
    val analyser = remember { MeterAnalyser() }
    var frame by remember { mutableStateOf(analyser.snapshot()) }
    val left = remember { FloatArray(1024) }
    val right = remember { FloatArray(1024) }

    LaunchedEffect(mode, lowSpec) {
        if (mode == MeterMode.Off) return@LaunchedEffect
        val waitMs = if (lowSpec) 66L else 33L
        while (true) {
            val engine = ui.player.engine
            val paused = ui.player.state.value == PlaybackState.Paused
            if (!paused) {
                val ok = try { engine.snapshot(left, right) } catch (_: Throwable) { false }
                if (!ok) { left.fill(0f); right.fill(0f) }
                frame = analyser.step(left, right, 44100, waitMs / 1000.0)
            }
            delay(waitMs)
        }
    }

    val shown = if (mode == MeterMode.Off) MeterMode.All else mode
    Column(
        modifier
            .fillMaxWidth()
            .height(86.dp)
            .clip(RoundedCornerShape(4.dp))
            .background(back)
            .border(1.dp, edge, RoundedCornerShape(4.dp))
            .padding(horizontal = 8.dp, vertical = 5.dp),
    ) {
        Words(
            when (shown) {
                MeterMode.VuPeak -> "VU / PEAK"
                MeterMode.Spectrum -> t("频谱", "SPECTRUM")
                MeterMode.Spectrogram -> t("声谱图", "SPECTROGRAM")
                else -> t("仪表板", "METERS")
            },
            dim, 9.5.sp,
        )
        Spacer(Modifier.height(3.dp))
        Canvas(Modifier.fillMaxSize()) {
            when (shown) {
                MeterMode.VuPeak -> drawVu(frame, 0f, size.width, size.height, accent)
                MeterMode.Spectrum -> drawSpectrum(frame, 0f, size.width, size.height, accent)
                MeterMode.Spectrogram -> drawSpectrogram(frame, 0f, size.width, size.height, accent, if (lowSpec) 2 else 1)
                else -> {
                    val third = (size.width - 16f) / 3f
                    drawVu(frame, 0f, third, size.height, accent)
                    drawSpectrum(frame, third + 8f, third, size.height, accent)
                    drawSpectrogram(frame, (third + 8f) * 2f, third, size.height, accent, if (lowSpec) 2 else 1)
                }
            }
        }
    }
}

private fun androidx.compose.ui.graphics.drawscope.DrawScope.drawVu(f: MeterFrame, x0: Float, w: Float, h: Float, accent: Color) {
    if (w < 20f || h < 12f) return
    val barH = ((h - 6f) / 2f).coerceAtLeast(4f)
    fun channel(y: Float, vu: Float, pk: Float, hold: Float, clip: Boolean) {
        val bw = (w - 10f).coerceAtLeast(10f)
        drawRect(Color.Gray.copy(alpha = 0.25f), Offset(x0, y), Size(bw, barH))
        val segs = max(8, (bw / 7f).toInt())
        val sw = bw / segs
        for (i in 0 until segs) {
            val frac = (i + 1).toFloat() / segs
            if (frac > pk && frac > vu) continue
            val col = when { frac > 0.9f -> Color(0xFFE84343); frac > 0.72f -> Color(0xFFF0B429); else -> accent }
            drawRect(col.copy(alpha = if (frac <= vu) 0.95f else 0.6f), Offset(x0 + i * sw + 0.5f, y + 1f), Size(max(1f, sw - 1.5f), barH - 2f))
        }
        val hx = x0 + hold.coerceIn(0f, 1f) * bw
        drawRect(Color.White, Offset(hx.coerceIn(x0, x0 + bw - 2f), y), Size(2f, barH))
        drawCircle(if (clip) Color(0xFFFF3B3B) else Color.Gray.copy(alpha = 0.3f), 3.5f, Offset(x0 + w - 4f, y + barH * 0.5f))
    }
    channel(0f, f.vuLeft, f.peakLeft, f.holdLeft, f.clipLeft)
    channel(barH + 6f, f.vuRight, f.peakRight, f.holdRight, f.clipRight)
}

private fun androidx.compose.ui.graphics.drawscope.DrawScope.drawSpectrum(f: MeterFrame, x0: Float, w: Float, h: Float, accent: Color) {
    if (w < 20f || h < 8f) return
    val bands = f.spectrum.size
    val step = w / bands
    val bw = max(1f, step * 0.72f)
    for (i in 0 until bands) {
        val x = x0 + i * step
        val bh = f.spectrum[i].coerceIn(0f, 1f) * h
        drawRect(accent, Offset(x, h - bh), Size(bw, bh))
        val py = h - f.spectrumPeaks[i].coerceIn(0f, 1f) * h
        drawRect(Color.White, Offset(x, py.coerceIn(0f, h - 1.5f)), Size(bw, 1.5f))
    }
}

private fun androidx.compose.ui.graphics.drawscope.DrawScope.drawSpectrogram(f: MeterFrame, x0: Float, w: Float, h: Float, accent: Color, stepY: Int) {
    if (w < 20f || h < 8f) return
    val cols = MeterAnalyser.SPECTROGRAM_COLUMNS
    val bands = MeterAnalyser.SPECTRUM_BANDS
    val cw = w / cols
    val ch = h / bands
    for (c in 0 until cols) {
        val idx = ((f.spectrogramHead + c) % cols) * bands
        val x = x0 + c * cw
        var b = 0
        while (b < bands) {
            val v = f.spectrogram[idx + b]
            if (v >= 0.08f) {
                val col = if (v > 0.78f) Color(0xFFFFF0B8).copy(alpha = v) else accent.copy(alpha = v.coerceIn(0f, 1f) * 0.92f)
                drawRect(col, Offset(x, h - (b + stepY) * ch), Size(cw + 0.5f, ch * stepY + 0.5f))
            }
            b += stepY
        }
    }
}
