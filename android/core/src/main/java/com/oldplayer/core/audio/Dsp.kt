package com.oldplayer.core.audio

import kotlin.math.*

/** The same maths as windows/OldPlayer.Core/Audio/Dsp.cs; shared/dsp-testdata checks both. */
class Equalizer(private val rate: Int, private val channels: Int) {
    private class Coefficients(val active: Boolean, val preamp: Double, val b0: DoubleArray, val b1: DoubleArray, val b2: DoubleArray, val a1: DoubleArray, val a2: DoubleArray)

    private val z1 = DoubleArray(BANDS * channels)
    private val z2 = DoubleArray(BANDS * channels)
    @Volatile private var current = build(false, 0.0, DoubleArray(BANDS))

    /** Safe to call while audio is running. */
    fun set(enabled: Boolean, preampDb: Double, gainsDb: DoubleArray) { current = build(enabled, preampDb, gainsDb) }

    private fun build(enabled: Boolean, preampDb: Double, gains: DoubleArray): Coefficients {
        val c = Coefficients(enabled, 10.0.pow(preampDb / 20), DoubleArray(BANDS), DoubleArray(BANDS), DoubleArray(BANDS), DoubleArray(BANDS), DoubleArray(BANDS))
        for (i in 0 until BANDS) {
            // Bands at or above Nyquist, and flat bands, pass straight through.
            if (FREQUENCIES[i] >= rate * 0.49 || abs(gains[i]) < 0.01) { c.b0[i] = 1.0; continue }
            val a = 10.0.pow(gains[i] / 40)
            val w = 2 * PI * FREQUENCIES[i] / rate
            val alpha = sin(w) / (2 * Q)
            val a0 = 1 + alpha / a
            c.b0[i] = (1 + alpha * a) / a0
            c.b1[i] = -2 * cos(w) / a0
            c.b2[i] = (1 - alpha * a) / a0
            c.a1[i] = c.b1[i]
            c.a2[i] = (1 - alpha / a) / a0
        }
        return c
    }

    fun process(samples: FloatArray, count: Int) {
        val c = current
        if (!c.active) return
        for (channel in 0 until channels) {
            // Flat bands are identity filters with empty state, so they can be left out.
            for (b in 0 until BANDS) {
                if (c.b0[b] == 1.0 && c.b1[b] == 0.0 && c.a1[b] == 0.0) { z1[channel * BANDS + b] = 0.0; z2[channel * BANDS + b] = 0.0 }
            }
        }
        var i = 0
        while (i < count) {
            val first = i % channels * BANDS
            var x = samples[i] * c.preamp
            for (b in 0 until BANDS) {
                if (c.b0[b] == 1.0 && c.b1[b] == 0.0) continue
                val s = first + b
                val y = c.b0[b] * x + z1[s]
                z1[s] = c.b1[b] * x - c.a1[b] * y + z2[s]
                z2[s] = c.b2[b] * x - c.a2[b] * y
                x = y
            }
            samples[i++] = x.toFloat()
        }
    }

    companion object {
        val FREQUENCIES = doubleArrayOf(31.25, 62.5, 125.0, 250.0, 500.0, 1000.0, 2000.0, 4000.0, 8000.0, 16000.0)
        val BANDS = FREQUENCIES.size
        private const val Q = 1.41
    }
}

enum class FilterKind { Peaking, LowShelf, HighShelf }
data class ParametricBand(val kind: FilterKind, val frequency: Double, val gainDb: Double, val q: Double, val enabled: Boolean = true)
data class ParametricProfile(val name: String, val preampDb: Double, val bands: List<ParametricBand>)

/** Arbitrary-band RBJ cookbook parametric EQ (PK / LSC / HSC) for AutoEq headphone correction. */
class ParametricEqualizer(private val rate: Int, private val channels: Int) {
    private class Coeff(val b0: Double, val b1: Double, val b2: Double, val a1: Double, val a2: Double)
    private class State(val active: Boolean, val preamp: Float, val filters: Array<Coeff>)

    private var z1 = DoubleArray(0)
    private var z2 = DoubleArray(0)
    @Volatile private var current = State(false, 1f, emptyArray())

    fun set(enabled: Boolean, preampDb: Double, bands: List<ParametricBand>) {
        val list = ArrayList<Coeff>(bands.size)
        for (b in bands) {
            if (!b.enabled || b.frequency <= 0 || b.frequency >= rate * 0.49 || b.q <= 0 || abs(b.gainDb) < 0.01) continue
            val a = 10.0.pow(b.gainDb / 40.0)
            val w = 2.0 * PI * b.frequency / rate
            val cosW = cos(w)
            val sinW = sin(w)
            val alpha = sinW / (2.0 * b.q)
            val b0: Double; val b1: Double; val b2: Double; val a0: Double; val a1: Double; val a2: Double
            when (b.kind) {
                FilterKind.LowShelf -> {
                    val sq = 2.0 * sqrt(a) * alpha
                    b0 = a * ((a + 1) - (a - 1) * cosW + sq)
                    b1 = 2 * a * ((a - 1) - (a + 1) * cosW)
                    b2 = a * ((a + 1) - (a - 1) * cosW - sq)
                    a0 = (a + 1) + (a - 1) * cosW + sq
                    a1 = -2 * ((a - 1) + (a + 1) * cosW)
                    a2 = (a + 1) + (a - 1) * cosW - sq
                }
                FilterKind.HighShelf -> {
                    val sq = 2.0 * sqrt(a) * alpha
                    b0 = a * ((a + 1) + (a - 1) * cosW + sq)
                    b1 = -2 * a * ((a - 1) + (a + 1) * cosW)
                    b2 = a * ((a + 1) + (a - 1) * cosW - sq)
                    a0 = (a + 1) - (a - 1) * cosW + sq
                    a1 = 2 * ((a - 1) - (a + 1) * cosW)
                    a2 = (a + 1) - (a - 1) * cosW - sq
                }
                FilterKind.Peaking -> {
                    b0 = 1 + alpha * a
                    b1 = -2 * cosW
                    b2 = 1 - alpha * a
                    a0 = 1 + alpha / a
                    a1 = b1
                    a2 = 1 - alpha / a
                }
            }
            list.add(Coeff(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0))
        }
        current = State(enabled && list.isNotEmpty(), 10.0.pow(preampDb / 20.0).toFloat(), list.toTypedArray())
    }

    fun process(samples: FloatArray, count: Int) {
        val st = current
        if (!st.active) return
        val n = st.filters.size
        if (z1.size != n * channels) { z1 = DoubleArray(n * channels); z2 = DoubleArray(n * channels) }
        var i = 0
        while (i < count) {
            val ch = i % channels
            var x = (samples[i] * st.preamp).toDouble()
            for (f in 0 until n) {
                val c = st.filters[f]
                val s = ch * n + f
                val y = c.b0 * x + z1[s]
                z1[s] = c.b1 * x - c.a1 * y + z2[s]
                z2[s] = c.b2 * x - c.a2 * y
                x = y
            }
            samples[i++] = x.toFloat()
        }
    }
}

/** Parses EqualizerAPO / AutoEq ParametricEQ.txt profiles. */
object AutoEqParser {
    private val preampRe = Regex("""[-+]?\d+(?:\.\d+)?""")
    private val filterRe = Regex("""Filter\s+\d*\s*:\s*(ON|OFF)\s+(PK|PEQ|LSC|LSQ|LS|HSC|HSQ|HS)\s+Fc\s+([\d.]+)\s*Hz\s+Gain\s+([-+]?[\d.]+)\s*dB(?:\s+Q\s+([\d.]+))?""", RegexOption.IGNORE_CASE)

    fun parse(text: String, fallbackName: String = "AutoEq"): ParametricProfile {
        var preamp = 0.0
        val bands = ArrayList<ParametricBand>()
        for (raw in text.split('\r', '\n')) {
            val line = raw.trim()
            if (line.isEmpty() || line.startsWith('#')) continue
            if (line.startsWith("Preamp:", ignoreCase = true)) {
                preampRe.find(line)?.value?.toDoubleOrNull()?.let { preamp = it }
                continue
            }
            val m = filterRe.find(line) ?: continue
            val enabled = m.groupValues[1].equals("ON", ignoreCase = true)
            val kind = when (m.groupValues[2].uppercase()) {
                "LS", "LSC", "LSQ" -> FilterKind.LowShelf
                "HS", "HSC", "HSQ" -> FilterKind.HighShelf
                else -> FilterKind.Peaking
            }
            val fc = m.groupValues[3].toDoubleOrNull() ?: continue
            val gain = m.groupValues[4].toDoubleOrNull() ?: continue
            val q = m.groupValues[5].toDoubleOrNull() ?: 0.707
            bands.add(ParametricBand(kind, fc, gain, q, enabled))
        }
        return ParametricProfile(fallbackName, preamp, bands)
    }
}

/** Instant-attack, slow-release peak limiter. Leaves audio below the ceiling untouched. */
class Limiter(rate: Int, private val channels: Int) {
    private val release = exp(-1.0 / (0.15 * rate)).toFloat()
    private var gain = 1f

    fun process(samples: FloatArray, count: Int) {
        var i = 0
        while (i + channels <= count) {
            var peak = 0f
            for (c in 0 until channels) peak = max(peak, abs(samples[i + c]))
            gain = 1 - (1 - gain) * release
            if (peak * gain > CEILING) gain = CEILING / peak
            if (gain < 0.99999f) for (c in 0 until channels) samples[i + c] *= gain
            i += channels
        }
    }

    private companion object { const val CEILING = 0.989f } // -0.1 dBFS
}

enum class ReplayGainMode { Off, Track, Album }

data class ReplayGain(val trackDb: Double? = null, val trackPeak: Double? = null, val albumDb: Double? = null, val albumPeak: Double? = null) {
    /** Linear gain, lowered if needed so the known peak does not clip. */
    fun linear(mode: ReplayGainMode, preampDb: Double): Float {
        if (mode == ReplayGainMode.Off) return 1f
        val useAlbum = mode == ReplayGainMode.Album && albumDb != null
        val db = (if (useAlbum) albumDb else trackDb ?: albumDb) ?: return 1f
        val peak = if (useAlbum) albumPeak else trackPeak ?: albumPeak
        val gain = 10.0.pow((db + preampDb) / 20)
        return (if (peak != null && peak > 0) min(gain, 1 / peak) else gain).toFloat()
    }
}

/**
 * Pitch-preserving time stretcher (WSOLA) with Hann overlap-add.
 * Mirrors windows/OldPlayer.Core/Audio/Dsp.cs.
 */
class TimeStretcher(sampleRate: Int, private val channels: Int) {
    private val window = max(64, sampleRate / 25) and 1.inv()
    private val overlap = window / 2
    private val search = max(16, sampleRate / 100)
    private val hann = FloatArray(overlap) { i -> (0.5 * (1.0 - cos(PI * i / overlap))).toFloat() }
    private val prevTail = FloatArray(overlap * channels)
    private var input = FloatArray((window * 4 + search * 2) * channels)
    private var inputFrames = 0
    private var nextPos = 0.0
    private var primed = false
    var speed: Double = 1.0; private set
    val isBypass: Boolean get() = abs(speed - 1.0) < 1e-4

    fun setSpeed(value: Double) {
        val clamped = value.coerceIn(0.5, 2.0)
        if (abs(clamped - speed) < 1e-4) return
        speed = clamped
        reset()
    }

    fun reset() {
        inputFrames = 0
        nextPos = 0.0
        primed = false
        prevTail.fill(0f)
    }

    private class OutBuf {
        var data = FloatArray(8192)
        var size = 0
        fun clear() { size = 0 }
        fun ensure(extra: Int) {
            if (size + extra > data.size) data = data.copyOf(max(data.size * 2, size + extra))
        }
        fun add(v: Float) { ensure(1); data[size++] = v }
        fun addAll(src: FloatArray, from: Int, count: Int) { ensure(count); src.copyInto(data, size, from, from + count); size += count }
    }

    private val out = OutBuf()

    fun process(samples: FloatArray, count: Int): Pair<FloatArray, Int> {
        if (isBypass) return samples to count
        out.clear()
        appendInput(samples, count)
        drain(flush = false)
        return out.data to out.size
    }

    fun flush(): Pair<FloatArray, Int> {
        if (isBypass) return FloatArray(0) to 0
        out.clear()
        drain(flush = true)
        if (primed) out.addAll(prevTail, 0, prevTail.size)
        else if (inputFrames > 0) out.addAll(input, 0, inputFrames * channels)
        reset()
        return out.data to out.size
    }

    private fun appendInput(samples: FloatArray, count: Int) {
        val addFrames = count / channels
        if (addFrames <= 0) return
        val needed = (inputFrames + addFrames) * channels
        if (needed > input.size) input = input.copyOf(max(needed, input.size * 2))
        samples.copyInto(input, inputFrames * channels, 0, addFrames * channels)
        inputFrames += addFrames
    }

    private fun drain(flush: Boolean) {
        if (!primed) {
            if (inputFrames < window) return
            out.addAll(input, 0, overlap * channels)
            input.copyInto(prevTail, 0, overlap * channels, window * channels)
            nextPos = overlap * speed
            primed = true
        }
        while (true) {
            val expected = Math.round(nextPos).toInt()
            val maxStart = inputFrames - window
            if (!flush && expected + search > maxStart) break
            if (flush && expected > maxStart) break
            val lo = max(0, expected - search)
            val hi = min(maxStart, expected + search)
            if (lo > hi) break
            val best = if (expected in lo..hi) findBestOffset(lo, hi) else expected.coerceIn(lo, hi)
            val base = best * channels
            out.ensure(overlap * channels)
            for (i in 0 until overlap) {
                val wUp = hann[i]
                val wDown = 1f - wUp
                for (c in 0 until channels) {
                    val k = i * channels + c
                    out.data[out.size++] = prevTail[k] * wDown + input[base + k] * wUp
                }
            }
            input.copyInto(prevTail, 0, (best + overlap) * channels, (best + window) * channels)
            nextPos += overlap * speed

            val drop = floor(nextPos).toInt() - search - 1
            if (drop > overlap) {
                val keep = inputFrames - drop
                if (keep > 0) input.copyInto(input, 0, drop * channels, inputFrames * channels)
                inputFrames = max(0, keep)
                nextPos -= drop
            }
        }
    }

    private fun findBestOffset(lo: Int, hi: Int): Int {
        var bestOffset = lo
        var bestScore = Double.NEGATIVE_INFINITY
        var pos = lo
        while (pos <= hi) {
            var corr = 0.0
            var norm = 1e-9
            val base = pos * channels
            var i = 0
            while (i < overlap) {
                for (c in 0 until channels) {
                    val a = prevTail[i * channels + c]
                    val b = input[base + i * channels + c]
                    corr += a * b
                    norm += b * b
                }
                i += 2
            }
            val score = corr / sqrt(norm)
            if (score > bestScore) { bestScore = score; bestOffset = pos }
            pos += 2
        }
        return bestOffset
    }
}

/**
 * Ultra-low-overhead, zero-latency, zero-allocation real-time vocal attenuator (Apple Music Sing style).
 * Uses an exact-complementary 3-band TPT State-Variable Filter (180 Hz / 6800 Hz) with adaptive Mid/Side attenuation.
 * Mirrors windows/OldPlayer.Core/Audio/Dsp.cs and ios/OldPlayerCore/.../Dsp.swift.
 */
class VocalRemover(sampleRate: Int, private val channels: Int) {
    private val ch = max(1, channels)
    private val a1Low: Double
    private val a2Low: Double
    private val a3Low: Double
    private val a1High: Double
    private val a2High: Double
    private val a3High: Double
    private val envAlpha: Double
    private val gainAlpha: Double

    private var ic1Low = 0.0
    private var ic2Low = 0.0
    private var ic1High = 0.0
    private var ic2High = 0.0
    private var eM = 0.0
    private var eS = 0.0
    private var currentGain = 1.0

    @Volatile private var enabled = false
    @Volatile private var vocalLevel = 1f

    init {
        val sr = max(8000, sampleRate)
        val k = sqrt(2.0)

        val g1 = tan(PI * min(180.0, sr * 0.45) / sr)
        a1Low = 1.0 / (1.0 + g1 * (g1 + k))
        a2Low = g1 * a1Low
        a3Low = g1 * a2Low

        val g2 = tan(PI * min(6800.0, sr * 0.45) / sr)
        a1High = 1.0 / (1.0 + g2 * (g2 + k))
        a2High = g2 * a1High
        a3High = g2 * a2High

        envAlpha = 1.0 - exp(-1.0 / (0.015 * sr))
        gainAlpha = 1.0 - exp(-1.0 / (0.005 * sr))
    }

    /** Safe to call while audio is running. [level]: 0 = max removal, 1 = full vocal. */
    fun set(on: Boolean, level: Float) {
        vocalLevel = level.coerceIn(0f, 1f)
        enabled = on
    }

    fun reset() {
        ic1Low = 0.0; ic2Low = 0.0
        ic1High = 0.0; ic2High = 0.0
        eM = 0.0; eS = 0.0
        currentGain = 1.0
    }

    fun process(samples: FloatArray, count: Int) {
        val level = vocalLevel
        if (!enabled || level >= 0.999f) return
        val n = min(count, samples.size)
        val minGain = 0.04 + 0.96 * level

        if (ch >= 2) {
            var i = 0
            while (i + ch <= n) {
                val l = samples[i].toDouble()
                val r = samples[i + 1].toDouble()
                val m = 0.5 * (l + r)
                val s = 0.5 * (l - r)

                val v3Low = m - ic2Low
                val v1Low = a1Low * ic1Low + a2Low * v3Low
                val v2Low = ic2Low + a2Low * ic1Low + a3Low * v3Low
                ic1Low = 2.0 * v1Low - ic1Low
                ic2Low = 2.0 * v2Low - ic2Low
                val low = v2Low
                val rest = m - low

                val v3High = rest - ic2High
                val v1High = a1High * ic1High + a2High * v3High
                val v2High = ic2High + a2High * ic1High + a3High * v3High
                ic1High = 2.0 * v1High - ic1High
                ic2High = 2.0 * v2High - ic2High
                val vocal = v2High
                val air = rest - vocal

                eM += envAlpha * (vocal * vocal - eM)
                eS += envAlpha * (s * s - eS)
                val centerRatio = eM / (eM + eS + 1e-7)
                val targetGain = minGain + (1.0 - minGain) * 0.22 * (1.0 - centerRatio)
                currentGain += gainAlpha * (targetGain - currentGain)

                val mOut = low + vocal * currentGain + air * (0.35 + 0.65 * currentGain)
                val sOut = s * (1.0 + 0.18 * (1.0 - currentGain))
                samples[i] = (mOut + sOut).toFloat()
                samples[i + 1] = (mOut - sOut).toFloat()
                i += ch
            }
        } else {
            var i = 0
            while (i < n) {
                val x = samples[i].toDouble()
                val v3Low = x - ic2Low
                val v1Low = a1Low * ic1Low + a2Low * v3Low
                val v2Low = ic2Low + a2Low * ic1Low + a3Low * v3Low
                ic1Low = 2.0 * v1Low - ic1Low
                ic2Low = 2.0 * v2Low - ic2Low
                val low = v2Low
                val rest = x - low

                val v3High = rest - ic2High
                val v1High = a1High * ic1High + a2High * v3High
                val v2High = ic2High + a2High * ic1High + a3High * v3High
                ic1High = 2.0 * v1High - ic1High
                ic2High = 2.0 * v2High - ic2High
                val vocal = v2High
                val air = rest - vocal

                currentGain += gainAlpha * (minGain - currentGain)
                samples[i] = (low + vocal * (0.25 + 0.75 * currentGain) + air).toFloat()
                i++
            }
        }
    }
}

/** Keeps the last two seconds of what went to the device, for the visuals. */
class AudioTap {
    private var data = FloatArray(0)
    private var channels = 2
    private var frames = 0L
    var sampleRate = 48000; private set

    @Synchronized fun reset(rate: Int, count: Int) { sampleRate = rate; channels = count; data = FloatArray(rate * 2 * count); frames = 0 }

    @Synchronized fun write(samples: FloatArray, count: Int) {
        if (data.isEmpty() || count > data.size) return
        val at = (frames * channels % data.size).toInt()
        val head = min(count, data.size - at)
        samples.copyInto(data, at, 0, head)
        samples.copyInto(data, 0, head, count)
        frames += count / channels
    }

    /** The newest samples the listener has actually heard, [latency] frames behind what was written. */
    @Synchronized fun snapshot(latency: Long, left: FloatArray, right: FloatArray): Boolean {
        if (data.isEmpty()) return false
        val capacity = data.size / channels
        val start = frames - max(0, latency) - left.size
        if (start < max(0, frames - capacity)) return false
        val r = if (channels > 1) 1 else 0
        for (i in left.indices) {
            val at = ((start + i) % capacity).toInt() * channels
            left[i] = data[at]
            right[i] = data[at + r]
        }
        return true
    }
}
