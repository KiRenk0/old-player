package com.oldplayer.core.visuals

import kotlin.math.*

/**
 * Turns the audio being heard into what the shaders read: the same 1024-point waveform and spectrum pair that Windows Media
 * Player handed its visualisations, plus bars with falling peaks and a beat pulse. A port of AudioAnalyzer.cs.
 */
class AudioAnalyzer {
    private val left = FloatArray(FFT)
    private val right = FloatArray(FFT)
    private val re = DoubleArray(FFT)
    private val im = DoubleArray(FFT)
    private val window = FloatArray(FFT) { 0.5f - 0.5f * cos(2 * PI.toFloat() * it / (FFT - 1)) }
    private val turnRe = DoubleArray(FFT / 2) { cos(-2 * PI * it / FFT) }
    private val turnIm = DoubleArray(FFT / 2) { sin(-2 * PI * it / FFT) }
    private val specL = FloatArray(POINTS)
    private val specR = FloatArray(POINTS)
    private val bars = FloatArray(MAX_BARS)
    private val peak = FloatArray(MAX_BARS)
    private val peakSpeed = FloatArray(MAX_BARS)
    private val softL = FloatArray(POINTS)
    private val softR = FloatArray(POINTS)
    private val work = FloatArray(POINTS + 64)
    private val copy = FloatArray(POINTS + 64)
    private var bassAverage = 0f
    private var sinceBeat = 0.0
    private var silence = 0.0

    /** RGBA float texture, 1024 x 2; layout described in shared/shaders/common.glsl. */
    val texture = FloatArray(POINTS * 2 * 4)
    var bass = 0f; private set
    var mid = 0f; private set
    var treble = 0f; private set
    var level = 0f; private set
    var beat = 0f; private set
    /** Nothing has moved for a while, so the renderer may stop drawing. */
    var idle = false; private set

    fun update(source: (FloatArray, FloatArray) -> Boolean, sampleRate: Int, barCount: Int, elapsed: Double) {
        val dt = elapsed.coerceIn(0.001, 0.1)
        val count = barCount.coerceIn(8, MAX_BARS)
        if (!source(left, right)) { left.fill(0f); right.fill(0f) }

        // One complex FFT handles both channels: left in the real part, right in the imaginary part.
        for (i in 0 until FFT) { re[i] = (left[i] * window[i]).toDouble(); im[i] = (right[i] * window[i]).toDouble() }
        fft()
        val keep = exp(-dt * 14).toFloat()
        for (k in 1 until POINTS) {
            val n = FFT - k
            specL[k] = max(scale((re[k] + re[n]) / 2, (im[k] - im[n]) / 2, k), specL[k] * keep)
            specR[k] = max(scale((im[k] + im[n]) / 2, (re[n] - re[k]) / 2, k), specR[k] * keep)
        }
        updateBars(sampleRate, count, dt)
        updateBands(sampleRate, dt)
        fillTexture(count, dt)

        val silent = level < 0.002f && (0 until count).none { peak[it] > 0.004f }
        silence = if (silent) silence + dt else 0.0
        idle = silence > 4 // long enough for every trail to fade out
    }

    /** Maps -72..0 dB to 0..1, lifting highs a little because music falls off with frequency. */
    private fun scale(re: Double, im: Double, k: Int): Float {
        val db = 20 * log10(sqrt(re * re + im * im) / (FFT / 4.0) + 1e-9) + 6.0 * log10(1 + k / 24.0)
        return ((db + 72) / 72).coerceIn(0.0, 1.0).toFloat()
    }

    private fun both(k: Int) = max(specL[k], specR[k])

    private fun updateBars(rate: Int, count: Int, dt: Double) {
        val low = 40.0
        val ratio = min(16000.0, rate * 0.45) / low
        for (b in 0 until count) {
            val from = low * ratio.pow(b / count.toDouble()) * FFT / rate
            val to = low * ratio.pow((b + 1) / count.toDouble()) * FFT / rate
            var v = 0f
            if (to - from < 1.5) {
                // Bass bars are narrower than one FFT bin, so interpolate instead of repeating a value.
                val c = ((from + to) / 2).coerceIn(1.0, POINTS - 2.0)
                val i = c.toInt()
                val f = (c - i).toFloat()
                v = both(i) * (1 - f) + both(i + 1) * f
            } else for (k in max(1, from.toInt())..min(POINTS - 1, to.toInt())) v = max(v, both(k))
            v = ((v - 0.18f) / 0.78f).coerceIn(0f, 1f)
            v *= v * (3 - 2 * v) * 0.35f + 0.65f

            bars[b] = if (v > bars[b]) v else max(v, bars[b] - (dt * 1.9).toFloat())
            if (bars[b] >= peak[b]) { peak[b] = bars[b]; peakSpeed[b] = -0.25f } // short hang before falling
            else {
                peakSpeed[b] += (dt * 1.6).toFloat()
                peak[b] = max(0f, peak[b] - max(0f, peakSpeed[b]) * dt.toFloat())
            }
        }
    }

    private fun average(from: Double, to: Double, rate: Int): Float {
        val a = max(1, (from * FFT / rate).toInt())
        val b = min(POINTS - 1, max(a, (to * FFT / rate).toInt()))
        var total = 0f
        for (k in a..b) total += (specL[k] + specR[k]) / 2
        return total / (b - a + 1)
    }

    private fun updateBands(rate: Int, dt: Double) {
        val ease = 1 - exp(-dt * 18).toFloat()
        val now = average(30.0, 150.0, rate)
        bass += (now - bass) * ease
        mid += (average(300.0, 2500.0, rate) - mid) * ease
        treble += (average(4000.0, 12000.0, rate) - treble) * ease
        var sum = 0.0
        for (i in FFT - POINTS until FFT) sum += left[i] * left[i] + right[i] * right[i]
        level += ((sqrt(sum / (2 * POINTS)).toFloat() * 2.6f).coerceIn(0f, 1f) - level) * ease

        // A beat is bass energy clearly above its own recent average.
        sinceBeat += dt
        beat *= exp(-dt * 5).toFloat()
        if (now > 0.35f && now > bassAverage * 1.12f && sinceBeat > 0.22) { beat = 1f; sinceBeat = 0.0 }
        bassAverage += (now - bassAverage) * (1 - exp(-dt * 1.6).toFloat())
    }

    /**
     * Raw samples make a drawn curve look like fur. This keeps only the slow shape, evens out loud and quiet songs,
     * and eases from frame to frame so neighbouring trails run parallel.
     */
    private fun soften(source: FloatArray, start: Int, target: FloatArray, ease: Float) {
        val half = 16
        for (i in work.indices) work[i] = source[(start - 32 + i).coerceIn(0, FFT - 1)]
        repeat(2) {
            work.copyInto(copy)
            var sum = 0f
            for (i in 0 until half * 2) sum += copy[i]
            for (i in half until work.size - half) {
                work[i] = sum / (half * 2)
                sum += copy[i + half] - copy[i - half]
            }
        }
        for (i in 0 until POINTS) target[i] += (tanh(work[i + 32] * 1.8f) - target[i]) * ease
    }

    private fun fillTexture(count: Int, dt: Double) {
        // Start the waveform at a rising zero crossing so a steady tone stands still, as on a real oscilloscope.
        var start = FFT - POINTS
        for (i in FFT - POINTS downTo FFT - POINTS - 699)
            if (left[i - 1] + right[i - 1] < 0 && left[i] + right[i] >= 0) { start = i; break }

        val ease = 1 - exp(-dt * 16).toFloat()
        soften(left, start, softL, ease)
        soften(right, start, softR, ease)
        val row = POINTS * 4
        for (i in 0 until POINTS) {
            texture[i * 4] = left[start + i].coerceIn(-1f, 1f)
            texture[i * 4 + 1] = right[start + i].coerceIn(-1f, 1f)
            texture[i * 4 + 2] = specL[i]
            texture[i * 4 + 3] = specR[i]
            val b = i * count / POINTS
            texture[row + i * 4] = bars[b]
            texture[row + i * 4 + 1] = peak[b]
            texture[row + i * 4 + 2] = softL[i]
            texture[row + i * 4 + 3] = softR[i]
        }
    }

    private fun fft() {
        var j = 0
        for (i in 1 until FFT) {
            var bit = FFT shr 1
            while (j and bit != 0) { j = j xor bit; bit = bit shr 1 }
            j = j xor bit
            if (i < j) { val a = re[i]; re[i] = re[j]; re[j] = a; val b = im[i]; im[i] = im[j]; im[j] = b }
        }
        var len = 2
        while (len <= FFT) {
            val skip = FFT / len
            for (i in 0 until FFT step len) for (k in 0 until len / 2) {
                val a = i + k
                val b = a + len / 2
                val cr = turnRe[k * skip]
                val ci = turnIm[k * skip]
                val tr = re[b] * cr - im[b] * ci
                val ti = re[b] * ci + im[b] * cr
                re[b] = re[a] - tr; im[b] = im[a] - ti
                re[a] += tr; im[a] += ti
            }
            len = len shl 1
        }
    }

    companion object {
        const val POINTS = 1024
        const val MAX_BARS = 128
        private const val FFT = POINTS * 2
        const val SNAPSHOT = FFT
    }
}
