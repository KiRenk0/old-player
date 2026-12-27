package com.oldplayer.core.visuals

import kotlin.math.*

/** Normalised peak buckets for a song's waveform progress bar. */
object WaveformPeaks {
    const val DEFAULT_BUCKETS = 160

    fun fromSamples(interleaved: FloatArray, channels: Int, buckets: Int = DEFAULT_BUCKETS): FloatArray {
        if (buckets <= 0) return FloatArray(0)
        val output = FloatArray(buckets)
        if (channels <= 0 || interleaved.size < channels) return output
        val frames = interleaved.size / channels
        for (f in 0 until frames) {
            val bucket = min(buckets - 1, ((f.toLong() * buckets) / frames).toInt())
            var peak = 0f
            val offset = f * channels
            for (c in 0 until channels) {
                val value = abs(interleaved[offset + c])
                if (value > peak) peak = value
            }
            if (peak > output[bucket]) output[bucket] = peak
        }
        normalise(output)
        return output
    }

    fun normalise(buckets: FloatArray) {
        var max = 0f
        for (v in buckets) if (v > max) max = v
        if (max <= 1e-6f) return
        for (i in buckets.indices) buckets[i] = (buckets[i] / max).coerceIn(0f, 1f)
    }
}

class WaveformBuilder(totalFrames: Long, buckets: Int = WaveformPeaks.DEFAULT_BUCKETS) {
    private val total = max(1L, totalFrames)
    private val data = FloatArray(max(1, buckets))
    private var cursor = 0L

    fun add(interleaved: FloatArray, channels: Int) {
        if (channels <= 0) return
        val frames = interleaved.size / channels
        for (f in 0 until frames) {
            val idx = cursor + f
            val bucket = min(data.size - 1, ((idx * data.size) / total).toInt())
            var peak = 0f
            val offset = f * channels
            for (c in 0 until channels) {
                val value = abs(interleaved[offset + c])
                if (value > peak) peak = value
            }
            if (peak > data[bucket]) data[bucket] = peak
        }
        cursor += frames
    }

    fun build(): FloatArray = data.copyOf().also(WaveformPeaks::normalise)
}

data class MeterFrame(
    val vuLeft: Float, val vuRight: Float, val vuLeftDb: Float, val vuRightDb: Float,
    val peakLeft: Float, val peakRight: Float, val holdLeft: Float, val holdRight: Float,
    val clipLeft: Boolean, val clipRight: Boolean,
    val spectrum: FloatArray, val spectrumPeaks: FloatArray, val spectrogram: FloatArray, val spectrogramHead: Int,
)

/** Studio-style stereo VU/Peak meter, 48-band logarithmic spectrum and 96-column spectrogram history. */
class MeterAnalyser {
    private val spectrum = FloatArray(SPECTRUM_BANDS)
    private val spectrumPeaks = FloatArray(SPECTRUM_BANDS)
    private val spectrogram = FloatArray(SPECTROGRAM_COLUMNS * SPECTRUM_BANDS)
    private val re = DoubleArray(512)
    private val im = DoubleArray(512)
    private val window = FloatArray(512) { i -> (0.5 - 0.5 * cos(2.0 * PI * i / 511.0)).toFloat() }
    private var head = 0

    private var vuLeft = 0.0
    private var vuRight = 0.0
    private var peakLeft = 0.0
    private var peakRight = 0.0
    private var holdLeft = 0.0
    private var holdRight = 0.0
    private var holdTimerL = 0.0
    private var holdTimerR = 0.0
    private var clipTimerL = 0.0
    private var clipTimerR = 0.0

    fun reset() {
        vuLeft = 0.0; vuRight = 0.0; peakLeft = 0.0; peakRight = 0.0
        holdLeft = 0.0; holdRight = 0.0; holdTimerL = 0.0; holdTimerR = 0.0
        clipTimerL = 0.0; clipTimerR = 0.0
        spectrum.fill(0f); spectrumPeaks.fill(0f); spectrogram.fill(0f)
        head = 0
    }

    fun step(left: FloatArray, right: FloatArray, sampleRate: Int, dtRaw: Double, freeze: Boolean = false): MeterFrame {
        if (freeze) return snapshot()
        val dt = dtRaw.coerceIn(0.001, 0.25)
        val rmsL = rms(left); val rmsR = rms(right)
        val rawL = peak(left); val rawR = peak(right)
        val alpha = 1.0 - exp(-dt / VU_TAU)
        vuLeft += (min(1.0, rmsL) - vuLeft) * alpha
        vuRight += (min(1.0, rmsR) - vuRight) * alpha

        val l = stepPeak(rawL, dt, peakLeft, holdLeft, holdTimerL, clipTimerL)
        peakLeft = l[0]; holdLeft = l[1]; holdTimerL = l[2]; clipTimerL = l[3]
        val r = stepPeak(rawR, dt, peakRight, holdRight, holdTimerR, clipTimerR)
        peakRight = r[0]; holdRight = r[1]; holdTimerR = r[2]; clipTimerR = r[3]

        if (left.size >= 64) stepSpectrum(left, right, max(8000, sampleRate), dt)
        return snapshot()
    }

    fun snapshot() = MeterFrame(
        vuLeft.toFloat(), vuRight.toFloat(), toDb(vuLeft), toDb(vuRight),
        peakLeft.toFloat(), peakRight.toFloat(), holdLeft.toFloat(), holdRight.toFloat(),
        clipTimerL > 0.0, clipTimerR > 0.0,
        spectrum, spectrumPeaks, spectrogram, head,
    )

    private fun stepPeak(rawIn: Double, dt: Double, pkIn: Double, hdIn: Double, htIn: Double, ctIn: Double): DoubleArray {
        val raw = rawIn.coerceIn(0.0, 1.0)
        val pk = if (raw >= pkIn) raw else max(raw, pkIn * exp(-dt * 6.0))
        val hd: Double
        val ht: Double
        if (raw >= hdIn) {
            hd = raw; ht = HOLD_SECONDS
        } else if (htIn > 0.0) {
            hd = hdIn; ht = max(0.0, htIn - dt)
        } else {
            val holdDb = 20.0 * log10(max(hdIn, 1e-5)) - HOLD_DECAY_DB_PER_SEC * dt
            hd = if (holdDb <= -60.0) 0.0 else 10.0.pow(holdDb / 20.0)
            ht = 0.0
        }
        val ct = if (raw >= CLIP_THRESHOLD) CLIP_LATCH_SECONDS else max(0.0, ctIn - dt)
        return doubleArrayOf(pk, hd, ht, ct)
    }

    private fun stepSpectrum(left: FloatArray, right: FloatArray, sampleRate: Int, dt: Double) {
        val n = 512
        val srcLen = min(left.size, right.size)
        for (i in 0 until n) {
            val s = if (i < srcLen) {
                val idx = srcLen - 1 - min(srcLen - 1, n - 1 - i)
                (left[idx] + right[idx]) * 0.5f
            } else 0f
            re[i] = (s * window[i]).toDouble()
            im[i] = 0.0
        }
        fft(re, im)
        val half = n / 2
        val minHz = 40.0
        val maxHz = min(16000.0, sampleRate * 0.45)
        val decay = (dt * 1.8).toFloat()
        val colOffset = head * SPECTRUM_BANDS
        for (b in 0 until SPECTRUM_BANDS) {
            val from = minHz * (maxHz / minHz).pow(b.toDouble() / SPECTRUM_BANDS) * n / sampleRate
            val to = minHz * (maxHz / minHz).pow((b + 1).toDouble() / SPECTRUM_BANDS) * n / sampleRate
            val lo = from.toInt().coerceIn(1, half - 1)
            val hi = ceil(to).toInt().coerceIn(lo, half - 1)
            var maxMag = 0.0
            for (k in lo..hi) {
                val mag = sqrt(re[k] * re[k] + im[k] * im[k]) / (n * 0.25)
                if (mag > maxMag) maxMag = mag
            }
            val db = 20.0 * log10(maxMag + 1e-9) + 5.0 * log10(1.0 + b / 8.0)
            val norm = ((db + 68.0) / 68.0).coerceIn(0.0, 1.0).toFloat()
            spectrum[b] = if (norm > spectrum[b]) norm else max(norm, spectrum[b] - decay)
            spectrumPeaks[b] = if (spectrum[b] >= spectrumPeaks[b]) spectrum[b] else max(spectrum[b], spectrumPeaks[b] - (dt * 0.45).toFloat())
            spectrogram[colOffset + b] = norm
        }
        head = (head + 1) % SPECTROGRAM_COLUMNS
    }

    private fun rms(samples: FloatArray): Double {
        if (samples.isEmpty()) return 0.0
        var sum = 0.0
        for (s in samples) sum += s.toDouble() * s.toDouble()
        return sqrt(sum / samples.size)
    }

    private fun peak(samples: FloatArray): Double {
        var max = 0f
        for (s in samples) { val v = abs(s); if (v > max) max = v }
        return max.toDouble()
    }

    private fun toDb(v: Double) = (20.0 * log10(max(v, 1e-5))).toFloat()

    private fun fft(re: DoubleArray, im: DoubleArray) {
        val n = re.size
        var j = 0
        for (i in 1 until n) {
            var bit = n shr 1
            while ((j and bit) != 0) { j = j xor bit; bit = bit shr 1 }
            j = j xor bit
            if (i < j) {
                val tr = re[i]; re[i] = re[j]; re[j] = tr
                val ti = im[i]; im[i] = im[j]; im[j] = ti
            }
        }
        var len = 2
        while (len <= n) {
            val ang = -2.0 * PI / len
            val wr = cos(ang); val wi = sin(ang)
            var i = 0
            while (i < n) {
                var cr = 1.0; var ci = 0.0
                for (k in 0 until len / 2) {
                    val a = i + k; val b = a + len / 2
                    val tr = re[b] * cr - im[b] * ci
                    val ti = re[b] * ci + im[b] * cr
                    re[b] = re[a] - tr; im[b] = im[a] - ti
                    re[a] += tr; im[a] += ti
                    val ncr = cr * wr - ci * wi
                    ci = cr * wi + ci * wr
                    cr = ncr
                }
                i += len
            }
            len = len shl 1
        }
    }

    companion object {
        const val SPECTRUM_BANDS = 48
        const val SPECTROGRAM_COLUMNS = 96
        private const val VU_TAU = 0.30
        private const val HOLD_SECONDS = 0.6
        private const val HOLD_DECAY_DB_PER_SEC = 18.0
        private const val CLIP_LATCH_SECONDS = 1.5
        private const val CLIP_THRESHOLD = 0.995
    }
}
