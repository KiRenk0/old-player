package com.oldplayer.core.audio

import kotlin.math.*

/**
 * Integrated loudness after EBU R128 / ITU-R BS.1770-4: K-weighting, 400 ms blocks every 100 ms, absolute gate at
 * -70 LUFS and relative gate at -10 LU. ReplayGain 2.0 aims for -18 LUFS. Same as Loudness.cs.
 */
class LoudnessMeter(rate: Int, private val channels: Int) {
    private val step = rate / 10
    private val b1: DoubleArray; private val a1: DoubleArray; private val a2: DoubleArray
    private val z = DoubleArray(channels * 4)
    private val steps = ArrayList<Double>() // mean square of each 100 ms step
    private var sum = 0.0
    private var count = 0
    var peak = 0.0; private set

    init {
        var k = tan(PI * 1681.974450955533 / rate)
        val q = 0.7071752369554196
        val vh = 10.0.pow(3.999843853973347 / 20)
        val vb = vh.pow(0.4996667741545416)
        var a0 = 1 + k / q + k * k
        b1 = doubleArrayOf((vh + vb * k / q + k * k) / a0, 2 * (k * k - vh) / a0, (vh - vb * k / q + k * k) / a0)
        a1 = doubleArrayOf(2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0)
        k = tan(PI * 38.13547087602444 / rate)
        val q2 = 0.5003270373238773
        a0 = 1 + k / q2 + k * k
        a2 = doubleArrayOf(2 * (k * k - 1) / a0, (1 - k / q2 + k * k) / a0)
    }

    fun add(samples: FloatArray, size: Int) {
        var i = 0
        while (i + channels <= size) {
            for (c in 0 until channels) {
                val x = samples[i + c].toDouble()
                peak = max(peak, abs(x))
                val s = c * 4
                val y = b1[0] * x + z[s]
                z[s] = b1[1] * x - a1[0] * y + z[s + 1]
                z[s + 1] = b1[2] * x - a1[1] * y
                val w = y + z[s + 2]
                z[s + 2] = -2 * y - a2[0] * w + z[s + 3]
                z[s + 3] = y - a2[1] * w
                sum += w * w
            }
            i += channels
            if (++count < step) continue
            steps.add(sum / step)
            sum = 0.0
            count = 0
        }
    }

    private fun blocks() = (3 until steps.size).map { (steps[it] + steps[it - 1] + steps[it - 2] + steps[it - 3]) / 4 }

    companion object {
        const val TARGET_LUFS = -18.0
        private fun lufs(energy: Double) = -0.691 + 10 * log10(energy)

        /** Loudness of one or several tracks taken together (an album). Null for silence. */
        fun integrated(parts: List<LoudnessMeter>): Double? {
            val blocks = parts.flatMap { it.blocks() }.filter { it > 0 && lufs(it) > -70 }
            if (blocks.isEmpty()) return null
            val gate = lufs(blocks.average()) - 10
            return lufs(blocks.filter { lufs(it) > gate }.average())
        }

        /** Reads a file, or the part of it a CUE track covers. [goOn] is asked now and then. */
        fun measure(source: PcmSource, start: Double, end: Double?, goOn: () -> Boolean): LoudnessMeter? {
            if (source.outputChannels > 2) source.configure(source.outputRate, 2)
            if (start > 0) source.seek(start)
            val meter = LoudnessMeter(source.outputRate, source.outputChannels)
            var left = if (end != null) ((end - start) * source.outputRate).toLong() * source.outputChannels else Long.MAX_VALUE
            val buffer = FloatArray(16384 * source.outputChannels)
            while (left > 0) {
                if (!goOn()) return null
                val n = source.read(buffer, min(left, buffer.size.toLong()).toInt())
                if (n <= 0) break
                meter.add(buffer, n)
                left -= n
            }
            return meter
        }
    }
}
