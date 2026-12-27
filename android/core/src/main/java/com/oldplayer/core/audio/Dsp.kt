package com.oldplayer.core.audio

import kotlin.math.*

/** The same maths as windows/OldPlayer.Core/Audio/Dsp.cs; shared/dsp-testdata checks both. */
class Equalizer(private val rate: Int, private val channels: Int) {
    private class Coefficients(
        val active: Boolean,
        val preamp: Double,
        val activeCount: Int,
        val activeIndex: IntArray,
        val b0: DoubleArray,
        val b1: DoubleArray,
        val b2: DoubleArray,
        val a1: DoubleArray,
        val a2: DoubleArray,
    )

    private val z1 = DoubleArray(BANDS * channels)
    private val z2 = DoubleArray(BANDS * channels)
    private val bufL = DoubleArray(128)
    private val bufR = DoubleArray(128)
    @Volatile private var current = build(false, 0.0, DoubleArray(BANDS))
    private var lastCoeff: Coefficients? = null

    /** Safe to call while audio is running. */
    fun set(enabled: Boolean, preampDb: Double, gainsDb: DoubleArray) { current = build(enabled, preampDb, gainsDb) }

    private fun build(enabled: Boolean, preampDb: Double, gains: DoubleArray): Coefficients {
        val idx = IntArray(BANDS)
        val b0 = DoubleArray(BANDS)
        val b1 = DoubleArray(BANDS)
        val b2 = DoubleArray(BANDS)
        val a1 = DoubleArray(BANDS)
        val a2 = DoubleArray(BANDS)
        var active = 0
        for (i in 0 until BANDS) {
            // Bands at or above Nyquist, and flat bands, pass straight through.
            if (FREQUENCIES[i] >= rate * 0.49 || abs(gains[i]) < 0.01) continue
            val a = 10.0.pow(gains[i] / 40)
            val w = 2 * PI * FREQUENCIES[i] / rate
            val alpha = sin(w) / (2 * Q)
            val a0 = 1 + alpha / a
            idx[active] = i
            b0[active] = (1 + alpha * a) / a0
            b1[active] = -2 * cos(w) / a0
            b2[active] = (1 - alpha * a) / a0
            a1[active] = b1[active]
            a2[active] = (1 - alpha / a) / a0
            active++
        }
        return Coefficients(enabled, 10.0.pow(preampDb / 20), active, idx, b0, b1, b2, a1, a2)
    }

    fun process(samples: FloatArray, count: Int) {
        val c = current
        if (!c.active || count <= 0) return
        val active = c.activeCount
        if (lastCoeff !== c) {
            for (ch in 0 until channels) {
                val chBase = ch * BANDS
                for (b in 0 until BANDS) {
                    var used = false
                    for (k in 0 until active) {
                        if (c.activeIndex[k] == b) { used = true; break }
                    }
                    if (!used) { z1[chBase + b] = 0.0; z2[chBase + b] = 0.0 }
                }
            }
            lastCoeff = c
        }
        val preamp = c.preamp
        if (active == 0) {
            if (preamp == 1.0) return
            for (i in 0 until count) samples[i] = (samples[i] * preamp).toFloat()
            return
        }
        if (channels == 2) {
            val xl = bufL
            val xr = bufR
            val frames = count ushr 1
            var offset = 0
            while (offset < frames) {
                val n = min(128, frames - offset)
                val sBase = offset shl 1
                for (i in 0 until n) {
                    val k = sBase + (i shl 1)
                    xl[i] = samples[k] * preamp
                    xr[i] = samples[k + 1] * preamp
                }
                for (b in 0 until active) {
                    val b0 = c.b0[b]; val b1 = c.b1[b]; val b2 = c.b2[b]
                    val a1 = c.a1[b]; val a2 = c.a2[b]
                    val sl = c.activeIndex[b]
                    val sr = BANDS + sl
                    var z1l = z1[sl]; var z2l = z2[sl]
                    var z1r = z1[sr]; var z2r = z2[sr]
                    for (i in 0 until n) {
                        val x = xl[i]
                        val y = b0 * x + z1l
                        z1l = b1 * x - a1 * y + z2l
                        z2l = b2 * x - a2 * y
                        xl[i] = y

                        val rx = xr[i]
                        val ry = b0 * rx + z1r
                        z1r = b1 * rx - a1 * ry + z2r
                        z2r = b2 * rx - a2 * ry
                        xr[i] = ry
                    }
                    z1[sl] = z1l; z2[sl] = z2l
                    z1[sr] = z1r; z2[sr] = z2r
                }
                for (i in 0 until n) {
                    val k = sBase + (i shl 1)
                    samples[k] = xl[i].toFloat()
                    samples[k + 1] = xr[i].toFloat()
                }
                offset += n
            }
            return
        }
        var i = 0
        while (i < count) {
            val chBase = (i % channels) * BANDS
            var x = samples[i] * preamp
            for (b in 0 until active) {
                val s = chBase + c.activeIndex[b]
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
    private class State(
        val active: Boolean,
        val preamp: Float,
        val count: Int,
        val b0: DoubleArray,
        val b1: DoubleArray,
        val b2: DoubleArray,
        val a1: DoubleArray,
        val a2: DoubleArray,
    )

    private var z1 = DoubleArray(0)
    private var z2 = DoubleArray(0)
    private val bufL = DoubleArray(128)
    private val bufR = DoubleArray(128)
    @Volatile private var current = State(false, 1f, 0, DoubleArray(0), DoubleArray(0), DoubleArray(0), DoubleArray(0), DoubleArray(0))

    fun set(enabled: Boolean, preampDb: Double, bands: List<ParametricBand>) {
        val cap = bands.size
        val b0a = DoubleArray(cap)
        val b1a = DoubleArray(cap)
        val b2a = DoubleArray(cap)
        val a1a = DoubleArray(cap)
        val a2a = DoubleArray(cap)
        var n = 0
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
            b0a[n] = b0 / a0
            b1a[n] = b1 / a0
            b2a[n] = b2 / a0
            a1a[n] = a1 / a0
            a2a[n] = a2 / a0
            n++
        }
        current = State(enabled && n > 0, 10.0.pow(preampDb / 20.0).toFloat(), n, b0a, b1a, b2a, a1a, a2a)
    }

    fun process(samples: FloatArray, count: Int) {
        val st = current
        if (!st.active || count <= 0) return
        val n = st.count
        if (z1.size != n * channels) { z1 = DoubleArray(n * channels); z2 = DoubleArray(n * channels) }
        val preamp = st.preamp
        if (channels == 2) {
            val xl = bufL
            val xr = bufR
            val frames = count ushr 1
            var offset = 0
            while (offset < frames) {
                val len = min(128, frames - offset)
                val sBase = offset shl 1
                for (i in 0 until len) {
                    val k = sBase + (i shl 1)
                    xl[i] = (samples[k] * preamp).toDouble()
                    xr[i] = (samples[k + 1] * preamp).toDouble()
                }
                for (f in 0 until n) {
                    val b0 = st.b0[f]; val b1 = st.b1[f]; val b2 = st.b2[f]
                    val a1 = st.a1[f]; val a2 = st.a2[f]
                    val sr = n + f
                    var z1l = z1[f]; var z2l = z2[f]
                    var z1r = z1[sr]; var z2r = z2[sr]
                    for (i in 0 until len) {
                        val x = xl[i]
                        val y = b0 * x + z1l
                        z1l = b1 * x - a1 * y + z2l
                        z2l = b2 * x - a2 * y
                        xl[i] = y

                        val rx = xr[i]
                        val ry = b0 * rx + z1r
                        z1r = b1 * rx - a1 * ry + z2r
                        z2r = b2 * rx - a2 * ry
                        xr[i] = ry
                    }
                    z1[f] = z1l; z2[f] = z2l
                    z1[sr] = z1r; z2[sr] = z2r
                }
                for (i in 0 until len) {
                    val k = sBase + (i shl 1)
                    samples[k] = xl[i].toFloat()
                    samples[k + 1] = xr[i].toFloat()
                }
                offset += len
            }
            return
        }
        var i = 0
        while (i < count) {
            val ch = i % channels
            var x = (samples[i] * preamp).toDouble()
            for (f in 0 until n) {
                val s = ch * n + f
                val y = st.b0[f] * x + z1[s]
                z1[s] = st.b1[f] * x - st.a1[f] * y + z2[s]
                z2[s] = st.b2[f] * x - st.a2[f] * y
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
        var g = gain
        val r = release
        if (channels == 2) {
            var i = 0
            val limit = count - 1
            while (i < limit) {
                val l = samples[i]
                val ri = samples[i + 1]
                val peak = max(abs(l), abs(ri))
                g = 1f - (1f - g) * r
                if (peak * g > CEILING) g = CEILING / peak
                if (g < 0.99999f) {
                    samples[i] = l * g
                    samples[i + 1] = ri * g
                }
                i += 2
            }
            gain = g
            return
        }
        var i = 0
        while (i + channels <= count) {
            var peak = 0f
            for (c in 0 until channels) peak = max(peak, abs(samples[i + c]))
            g = 1 - (1 - g) * r
            if (peak * g > CEILING) g = CEILING / peak
            if (g < 0.99999f) for (c in 0 until channels) samples[i + c] *= g
            i += channels
        }
        gain = g
    }

    private companion object { const val CEILING = 0.989f } // -0.1 dBFS
}

/** Auto takes the album's gain while an album is played in its order, and the song's otherwise. */
enum class ReplayGainMode { Off, Track, Album, Auto }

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
        val clamped = value.coerceIn(0.25, 4.0) // half to double speed, with the pitch an octave off either way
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

            val drop = min(floor(nextPos).toInt() - search - 1, inputFrames) // at high speeds the next place may not have come in yet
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

    /** Where a listener of [heard] goes on; -1 begins now. */
    class Ear { var from = -1L }

    /** What has been heard since the last time [ear] listened. Stereo. Returns frames. */
    @Synchronized fun heard(ear: Ear, latency: Long, stereo: FloatArray): Int {
        if (data.isEmpty()) return 0
        val from = ear.from
        val end = max(0, frames - max(0, latency))
        val capacity = data.size / channels
        if (from < 0 || from > frames || from < frames - capacity) { ear.from = end; return 0 }
        val count = min(end - from, (stereo.size / 2).toLong()).toInt()
        if (count <= 0) return 0
        val r = if (channels > 1) 1 else 0
        for (i in 0 until count) {
            val at = ((from + i) % capacity).toInt() * channels
            stereo[2 * i] = data[at]
            stereo[2 * i + 1] = data[at + r]
        }
        ear.from = from + count
        return count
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
