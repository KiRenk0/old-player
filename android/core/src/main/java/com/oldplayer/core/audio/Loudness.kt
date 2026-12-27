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
        val b10 = b1[0]; val b11 = b1[1]; val b12 = b1[2]
        val a10 = a1[0]; val a11 = a1[1]
        val a20 = a2[0]; val a21 = a2[1]
        var pk = peak
        var sm = sum
        var cnt = count
        val stp = step
        if (channels == 2) {
            var z0 = z[0]; var z1 = z[1]; var z2 = z[2]; var z3 = z[3]
            var z4 = z[4]; var z5 = z[5]; var z6 = z[6]; var z7 = z[7]
            var i = 0
            val limit = size - 1
            while (i < limit) {
                val xl = samples[i].toDouble()
                val axl = abs(xl)
                if (axl > pk) pk = axl
                val yl = b10 * xl + z0
                z0 = b11 * xl - a10 * yl + z1
                z1 = b12 * xl - a11 * yl
                val wl = yl + z2
                z2 = -2 * yl - a20 * wl + z3
                z3 = yl - a21 * wl

                val xr = samples[i + 1].toDouble()
                val axr = abs(xr)
                if (axr > pk) pk = axr
                val yr = b10 * xr + z4
                z4 = b11 * xr - a10 * yr + z5
                z5 = b12 * xr - a11 * yr
                val wr = yr + z6
                z6 = -2 * yr - a20 * wr + z7
                z7 = yr - a21 * wr

                sm += wl * wl
                sm += wr * wr
                i += 2
                if (++cnt < stp) continue
                steps.add(sm / stp)
                sm = 0.0
                cnt = 0
            }
            z[0] = z0; z[1] = z1; z[2] = z2; z[3] = z3
            z[4] = z4; z[5] = z5; z[6] = z6; z[7] = z7
            peak = pk
            sum = sm
            count = cnt
            return
        }
        var i = 0
        while (i + channels <= size) {
            for (c in 0 until channels) {
                val x = samples[i + c].toDouble()
                val ax = abs(x)
                if (ax > pk) pk = ax
                val s = c * 4
                val y = b10 * x + z[s]
                z[s] = b11 * x - a10 * y + z[s + 1]
                z[s + 1] = b12 * x - a11 * y
                val w = y + z[s + 2]
                z[s + 2] = -2 * y - a20 * w + z[s + 3]
                z[s + 3] = y - a21 * w
                sm += w * w
            }
            i += channels
            if (++cnt < stp) continue
            steps.add(sm / stp)
            sm = 0.0
            cnt = 0
        }
        peak = pk
        sum = sm
        count = cnt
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
