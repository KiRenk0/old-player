package com.oldplayer.core.audio

import com.oldplayer.core.t
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import kotlin.math.*

/** A setting of an effect. [step] 1 with a range of 0 to 1 is a switch. */
class EffectValue(val name: String, private val zh: String, private val en: String, val least: Double, val most: Double, val usual: Double, val step: Double, val unit: String = "") {
    val label get() = t(zh, en)
    val isSwitch get() = step == 1.0 && least == 0.0 && most == 1.0
}

private val PERCENT = "%"

/** What effects there are. The same names and ranges on all ports. The two equalisers have pages of their own, and there is one of each. */
enum class EffectKind(private val zh: String, private val en: String, val values: List<EffectValue> = emptyList()) {
    Equalizer("均衡器", "Equaliser"), Parametric("参数均衡器", "Parametric equaliser"),
    Channels("声道", "Channels", listOf(
        EffectValue("balance", "左右平衡", "Balance", -100.0, 100.0, 0.0, 1.0, PERCENT), EffectValue("width", "声场宽度", "Stereo width", 0.0, 200.0, 100.0, 1.0, PERCENT),
        EffectValue("swap", "左右互换", "Swap left and right", 0.0, 1.0, 0.0, 1.0), EffectValue("fold", "环绕声合成立体声", "Fold surround into stereo", 0.0, 1.0, 0.0, 1.0))),
    Crossfeed("耳机串音", "Headphone crossfeed", listOf(EffectValue("amount", "程度", "Amount", 0.0, 100.0, 60.0, 1.0, PERCENT), EffectValue("cutoff", "频率上限", "Up to", 300.0, 2000.0, 700.0, 10.0, "Hz"))),
    Compressor("压缩", "Compressor", listOf(
        EffectValue("threshold", "阈值", "Threshold", -60.0, 0.0, -20.0, 0.5, "dB"), EffectValue("ratio", "比例", "Ratio", 1.0, 20.0, 3.0, 0.1, ":1"), EffectValue("attack", "启动", "Attack", 0.1, 200.0, 10.0, 0.1, "ms"),
        EffectValue("release", "释放", "Release", 10.0, 2000.0, 200.0, 10.0, "ms"), EffectValue("makeup", "补偿增益", "Make-up gain", 0.0, 24.0, 0.0, 0.5, "dB"))),
    Echo("回声", "Echo", listOf(EffectValue("delay", "间隔", "Delay", 20.0, 1000.0, 300.0, 10.0, "ms"), EffectValue("feedback", "重复", "Feedback", 0.0, 90.0, 35.0, 1.0, PERCENT), EffectValue("mix", "音量", "Level", 0.0, 100.0, 30.0, 1.0, PERCENT))),
    Reverb("混响", "Reverb", listOf(EffectValue("room", "房间大小", "Room size", 0.0, 100.0, 50.0, 1.0, PERCENT), EffectValue("damping", "高频衰减", "Damping", 0.0, 100.0, 50.0, 1.0, PERCENT), EffectValue("mix", "音量", "Level", 0.0, 100.0, 25.0, 1.0, PERCENT))),
    Convolution("卷积（房间校正）", "Convolution (room correction)", listOf(EffectValue("gain", "增益", "Gain", -30.0, 12.0, 0.0, 0.5, "dB"), EffectValue("mix", "比例", "Mix", 0.0, 100.0, 100.0, 1.0, PERCENT))),
    Limiter("预读限幅", "Look-ahead limiter", listOf(EffectValue("gain", "输入增益", "Input gain", 0.0, 24.0, 0.0, 0.5, "dB"), EffectValue("ceiling", "上限", "Ceiling", -12.0, 0.0, -1.0, 0.1, "dB"), EffectValue("release", "释放", "Release", 10.0, 1000.0, 150.0, 10.0, "ms")));

    val title get() = t(zh, en)
    val isFixed get() = this == Equalizer || this == Parametric
}

/** One link of the chain as it is stored. Values that are missing have their usual size. */
data class EffectSpec(val kind: EffectKind, val on: Boolean = true, val values: Map<String, Double> = emptyMap(), val file: String = "") {
    operator fun get(name: String): Double {
        val v = kind.values.first { it.name == name }
        return values[name]?.takeIf { it.isFinite() }?.coerceIn(v.least, v.most) ?: v.usual
    }
    fun with(name: String, value: Double) = copy(values = values + (name to value))
}

object EffectBook {
    const val MOST = 16
    val usual = listOf(EffectSpec(EffectKind.Equalizer), EffectSpec(EffectKind.Parametric))

    /** Exactly one of each equaliser; one that is missing goes where it always was, at the beginning. */
    fun tidy(chain: Iterable<EffectSpec>): List<EffectSpec> {
        val list = ArrayList<EffectSpec>()
        for (e in chain) if (list.size < MOST && !(e.kind.isFixed && list.any { it.kind == e.kind })) list.add(if (e.kind.isFixed) EffectSpec(e.kind) else e)
        if (list.none { it.kind == EffectKind.Parametric }) list.add(list.indexOfFirst { it.kind == EffectKind.Equalizer } + 1, EffectSpec(EffectKind.Parametric))
        if (list.none { it.kind == EffectKind.Equalizer }) list.add(0, EffectSpec(EffectKind.Equalizer))
        return list
    }

    fun write(chain: Iterable<EffectSpec>): String = JSONArray().apply {
        for (e in chain) put(JSONObject().apply {
            put("kind", e.kind.name)
            put("on", e.on)
            if (e.values.isNotEmpty()) put("values", JSONObject().apply { for ((k, v) in e.values.toSortedMap()) put(k, v) })
            if (e.file.isNotEmpty()) put("file", e.file)
        })
    }.toString()

    /** Leaves out what it does not know, so a chain of a later version still opens. */
    fun read(json: String): List<EffectSpec> {
        val list = ArrayList<EffectSpec>()
        try {
            val all = JSONArray(json)
            for (i in 0 until all.length()) {
                val o = all.optJSONObject(i) ?: continue
                val kind = EffectKind.entries.firstOrNull { it.name == o.opt("kind") } ?: continue
                val map = o.optJSONObject("values")
                val values = kind.values.mapNotNull { v -> (map?.opt(v.name) as? Number)?.toDouble()?.takeIf { it.isFinite() }?.let { v.name to it.coerceIn(v.least, v.most) } }.toMap()
                list.add(EffectSpec(kind, o.opt("on") as? Boolean ?: true, values, o.opt("file") as? String ?: ""))
            }
        } catch (_: JSONException) { }
        return tidy(list)
    }
}

/** Works on interleaved samples in place, on the audio thread. [set] may come from any thread meanwhile. */
interface Effect {
    fun set(s: EffectSpec)
    fun process(x: FloatArray, count: Int)
    /** Forgets what is still ringing, before other music begins. */
    fun reset()
}

/** The effects in the listener's order. An effect that stays in the chain keeps its state when others move, come or go. The same sums as Effects.cs; shared/testdata/effects.json checks both. */
class EffectChain(private val rate: Int, private val channels: Int, private val equalizer: Equalizer, private val parametric: ParametricEqualizer, private val impulse: (String, Int) -> Array<FloatArray>? = { _, _ -> null }) {
    private class Link(val kind: EffectKind, val effect: Effect?, val file: String)

    @Volatile private var links = arrayOf(Link(EffectKind.Equalizer, null, ""), Link(EffectKind.Parametric, null, ""))
    @Volatile private var forget = false

    /** May take a while when an impulse response has to be read, so not on the audio thread. */
    @Synchronized fun set(chain: Iterable<EffectSpec>) {
        val old = links.toMutableList()
        links = EffectBook.tidy(chain).filter { it.on || it.kind.isFixed }.mapNotNull { spec ->
            if (spec.kind.isFixed) return@mapNotNull Link(spec.kind, null, "")
            val kept = old.indexOfFirst { it.kind == spec.kind && it.file == spec.file }
            val effect = (if (kept >= 0) old.removeAt(kept).effect else create(spec)) ?: return@mapNotNull null
            effect.set(spec)
            Link(spec.kind, effect, spec.file)
        }.toTypedArray()
    }

    private fun create(s: EffectSpec): Effect? = when (s.kind) {
        EffectKind.Channels -> ChannelEffect(channels); EffectKind.Crossfeed -> Crossfeed(rate, channels); EffectKind.Compressor -> Compressor(rate, channels)
        EffectKind.Echo -> Echo(rate, channels); EffectKind.Reverb -> Reverb(rate, channels); EffectKind.Limiter -> LookAheadLimiter(rate, channels)
        EffectKind.Convolution -> if (s.file.isEmpty()) null else impulse(s.file, rate)?.takeIf { it.isNotEmpty() && it[0].isNotEmpty() }?.let { Convolver(channels, it) }
        else -> null
    }

    fun reset() { forget = true }

    fun process(x: FloatArray, count: Int) {
        val all = links
        if (forget) { forget = false; for (l in all) l.effect?.reset() }
        for (l in all) if (l.effect != null) l.effect.process(x, count) else if (l.kind == EffectKind.Equalizer) equalizer.process(x, count) else parametric.process(x, count)
    }
}

/** Balance, width and order of the two sides, and surround folded into them. Other channels pass unless they are folded. */
class ChannelEffect(private val channels: Int) : Effect {
    private class State(val left: Float, val right: Float, val width: Float, val swap: Boolean, val fold: Boolean)
    @Volatile private var state = State(1f, 1f, 1f, false, false)

    override fun set(s: EffectSpec) {
        val balance = s["balance"] / 100
        state = State(min(1.0, 1 - balance).toFloat(), min(1.0, 1 + balance).toFloat(), (s["width"] / 100).toFloat(), s["swap"] >= 0.5, s["fold"] >= 0.5)
    }
    override fun reset() {}

    override fun process(x: FloatArray, count: Int) {
        if (channels < 2) return
        val s = state
        val half = 0.70710678f
        val fold = s.fold && channels >= 6
        var i = 0
        while (i + channels <= count) {
            var l = x[i]
            var r = x[i + 1]
            if (fold) {
                // Left, right, centre, bass, then pairs. The bass channel is left out, as is usual, and the sum is kept from getting louder.
                l += half * x[i + 2]
                r += half * x[i + 2]
                var c = 4
                while (c + 1 < channels) { l += half * x[i + c]; r += half * x[i + c + 1]; c += 2 }
                val scale = 1 / (1 + half * (channels / 2 - 1))
                l *= scale
                r *= scale
                for (k in 2 until channels) x[i + k] = 0f
            }
            if (s.swap) { val k = l; l = r; r = k }
            val mid = 0.5f * (l + r)
            val side = 0.5f * (l - r) * s.width
            x[i] = (mid + side) * s.left
            x[i + 1] = (mid - side) * s.right
            i += channels
        }
    }
}

/** Lets each ear hear some bass of the other side, as with loudspeakers. What is in the middle stays exactly as it was. */
class Crossfeed(private val rate: Int, private val channels: Int) : Effect {
    private class State(val share: Double, val smooth: Double)
    @Volatile private var state = State(0.0, 1.0)
    private var low = 0.0

    override fun set(s: EffectSpec) { state = State(s["amount"] / 200, 1 - exp(-2 * PI * s["cutoff"] / rate)) }
    override fun reset() { low = 0.0 }

    override fun process(x: FloatArray, count: Int) {
        if (channels < 2) return
        val s = state
        var i = 0
        while (i + channels <= count) {
            low += s.smooth * (x[i + 1].toDouble() - x[i] - low)
            if (abs(low) < 1e-18) low = 0.0
            val add = s.share * low
            x[i] = (x[i] + add).toFloat()
            x[i + 1] = (x[i + 1] - add).toFloat()
            i += channels
        }
    }
}

/** Turns down what is louder than the threshold. All channels move together, so the picture does not wander. */
class Compressor(private val rate: Int, private val channels: Int) : Effect {
    private class State(val threshold: Double, val slope: Double, val attack: Double, val release: Double, val makeup: Double)
    @Volatile private var state = State(0.0, 0.0, 1.0, 1.0, 0.0)
    private var reduction = 0.0 // in dB, 0 or below

    private fun speed(ms: Double) = 1 - exp(-1000 / (ms * rate))
    override fun set(s: EffectSpec) { state = State(s["threshold"], 1 - 1 / s["ratio"], speed(s["attack"]), speed(s["release"]), s["makeup"]) }
    override fun reset() { reduction = 0.0 }

    override fun process(x: FloatArray, count: Int) {
        val s = state
        var i = 0
        while (i + channels <= count) {
            var peak = 0f
            for (c in 0 until channels) peak = max(peak, abs(x[i + c]))
            val over = if (peak > 1e-6f) 20 * log10(peak.toDouble()) - s.threshold else 0.0
            val target = if (over > 0) -over * s.slope else 0.0
            reduction += (if (target < reduction) s.attack else s.release) * (target - reduction)
            val gain = 10.0.pow((reduction + s.makeup) / 20).toFloat()
            for (c in 0 until channels) x[i + c] *= gain
            i += channels
        }
    }
}

class Echo(private val rate: Int, private val channels: Int) : Effect {
    private class State(val frames: Int, val feedback: Float, val mix: Float)
    private val line = FloatArray((rate + 1) * channels) // the longest delay is a second
    private var at = 0
    @Volatile private var state = State(1, 0f, 0f)

    override fun set(s: EffectSpec) { state = State(max(1, (s["delay"] * rate / 1000).toInt()), (s["feedback"] / 100).toFloat(), (s["mix"] / 100).toFloat()) }
    override fun reset() = line.fill(0f)

    override fun process(x: FloatArray, count: Int) {
        val s = state
        val frames = line.size / channels
        var i = 0
        while (i + channels <= count) {
            var from = at - s.frames
            if (from < 0) from += frames
            for (c in 0 until channels) {
                val old = line[from * channels + c]
                val keep = x[i + c] + old * s.feedback
                line[at * channels + c] = if (abs(keep) < 1e-15f) 0f else keep
                x[i + c] += old * s.mix
            }
            if (++at == frames) at = 0
            i += channels
        }
    }
}

/** Eight damped combs and four all-passes a side, after Schroeder and Moorer, with the lengths of the public domain "Freeverb". */
class Reverb(private val rate: Int, private val channels: Int) : Effect {
    private class State(val feedback: Float, val damp: Float, val mix: Float)
    private val sideLines = intArrayOf(0, 23) // the right side is a little longer
    private fun lines(lengths: IntArray) = Array(lengths.size * 2) { n -> FloatArray(max(1, ((lengths[n % lengths.size] + sideLines[n / lengths.size]).toLong() * rate / 44100).toInt())) }
    private val combs = lines(intArrayOf(1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617))
    private val passes = lines(intArrayOf(556, 441, 341, 225))
    private val combAt = IntArray(16)
    private val passAt = IntArray(8)
    private val low = FloatArray(16)
    @Volatile private var state = State(0f, 0f, 0f)

    override fun set(s: EffectSpec) { state = State((0.7 + 0.28 * s["room"] / 100).toFloat(), (0.4 * s["damping"] / 100).toFloat(), (s["mix"] / 100).toFloat()) }
    override fun reset() { for (l in combs) l.fill(0f); for (l in passes) l.fill(0f); low.fill(0f) }

    override fun process(x: FloatArray, count: Int) {
        val s = state
        val sides = min(2, channels)
        var i = 0
        while (i + channels <= count) {
            val input = (if (sides == 2) x[i] + x[i + 1] else 2 * x[i]) * 0.015f
            for (side in 0 until sides) {
                var sum = 0f
                for (n in side * 8 until side * 8 + 8) {
                    val line = combs[n]
                    val old = line[combAt[n]]
                    sum += old
                    val v = old * (1 - s.damp) + low[n] * s.damp
                    low[n] = if (abs(v) < 1e-15f) 0f else v
                    line[combAt[n]] = input + low[n] * s.feedback
                    if (++combAt[n] == line.size) combAt[n] = 0
                }
                for (n in side * 4 until side * 4 + 4) {
                    val line = passes[n]
                    val old = line[passAt[n]]
                    val keep = sum + old * 0.5f
                    line[passAt[n]] = if (abs(keep) < 1e-15f) 0f else keep
                    sum = old - sum
                    if (++passAt[n] == line.size) passAt[n] = 0
                }
                x[i + side] += sum * s.mix * 3
            }
            i += channels
        }
    }
}

/**
 * Never lets a sample above the ceiling: it sees peaks 5 ms ahead and turns the music down smoothly before they come.
 * The gain is the average over those 5 ms of the lowest gain any peak in reach needs, which can never be above what the peak itself needs.
 */
class LookAheadLimiter(private val rate: Int, private val channels: Int) : Effect {
    private class State(val gain: Float, val ceiling: Double, val release: Double)
    private val reach = max(1, rate / 200) + 1
    private val line = FloatArray(reach * channels)
    private val held = DoubleArray(reach) { 1.0 }
    private val least = DoubleArray(reach + 1) // the lowest needed gains still in reach
    private val leastAt = LongArray(reach + 1)
    private var frame = 0L
    private var first = 0L
    private var last = 0L // first until last is what `least` holds
    private var level = 1.0
    private var sum = reach.toDouble()
    @Volatile private var state = State(1f, 1.0, 1.0)

    override fun set(s: EffectSpec) { state = State(10.0.pow(s["gain"] / 20).toFloat(), 10.0.pow(s["ceiling"] / 20), 1 - exp(-1000 / (s["release"] * rate))) }
    override fun reset() { line.fill(0f); held.fill(1.0); frame = 0; first = 0; last = 0; level = 1.0; sum = reach.toDouble() }

    override fun process(x: FloatArray, count: Int) {
        val s = state
        val size = least.size
        var i = 0
        while (i + channels <= count) {
            var peak = 0f
            for (c in 0 until channels) { x[i + c] *= s.gain; peak = max(peak, abs(x[i + c])) }
            val need = if (peak > s.ceiling) s.ceiling / peak else 1.0
            while (last > first && least[((last - 1) % size).toInt()] >= need) last--
            least[(last % size).toInt()] = need
            leastAt[(last % size).toInt()] = frame
            last++
            if (leastAt[(first % size).toInt()] <= frame - reach) first++
            level = min(least[(first % size).toInt()], level + s.release * (1 - level))
            val at = (frame % reach).toInt()
            sum += level - held[at]
            held[at] = level
            val gain = (sum / reach).toFloat()
            val next = ((frame + 1) % reach).toInt() // written `reach - 1` frames ago
            for (c in 0 until channels) {
                line[at * channels + c] = x[i + c]
                x[i + c] = line[next * channels + c] * gain
            }
            frame++
            i += channels
        }
    }
}

/**
 * Convolution with an impulse response, in blocks of 512 frames by FFT. The sound comes out one block (about 10 ms) later.
 * A response with one channel goes to all; otherwise each side has its own.
 */
class Convolver(private val channels: Int, impulse: Array<FloatArray>) : Effect {
    private val parts = (impulse[0].size + BLOCK - 1) / BLOCK
    private val fourier = Fourier(SIZE)
    private val workRe = DoubleArray(SIZE)
    private val workIm = DoubleArray(SIZE)
    private val sumRe = DoubleArray(BINS)
    private val sumIm = DoubleArray(BINS)
    private val re = Array(channels) { FloatArray(parts * BINS) } // spectra of the response: [channel][part * BINS + bin]
    private val im = Array(channels) { FloatArray(parts * BINS) }
    private val pastRe = Array(channels) { FloatArray(parts * BINS) }
    private val pastIm = Array(channels) { FloatArray(parts * BINS) }
    private val input = FloatArray(channels * SIZE)
    private val output = FloatArray(channels * BLOCK)
    private var at = 0
    private var part = 0
    @Volatile private var levels = floatArrayOf(1f, 1f) // wet, dry

    init {
        for (c in 0 until channels) {
            val sound = impulse[min(c, impulse.size - 1)]
            for (p in 0 until parts) {
                for (i in 0 until SIZE) { workRe[i] = if (i < BLOCK && p * BLOCK + i < sound.size) sound[p * BLOCK + i].toDouble() else 0.0; workIm[i] = 0.0 }
                fourier.run(workRe, workIm, false)
                for (b in 0 until BINS) { re[c][p * BINS + b] = workRe[b].toFloat(); im[c][p * BINS + b] = workIm[b].toFloat() }
            }
        }
    }

    override fun set(s: EffectSpec) { levels = floatArrayOf((10.0.pow(s["gain"] / 20) * s["mix"] / 100).toFloat(), (1 - s["mix"] / 100).toFloat()) }
    override fun reset() { for (a in pastRe) a.fill(0f); for (a in pastIm) a.fill(0f); input.fill(0f); output.fill(0f); at = 0 }

    override fun process(x: FloatArray, count: Int) {
        val now = levels
        var i = 0
        while (i + channels <= count) {
            for (c in 0 until channels) {
                val sample = x[i + c]
                x[i + c] = output[c * BLOCK + at] * now[0] + input[c * SIZE + at] * now[1] // the older half of `input` is the music one block ago
                input[c * SIZE + BLOCK + at] = sample
            }
            if (++at == BLOCK) { at = 0; turn() }
            i += channels
        }
    }

    private fun turn() {
        for (c in 0 until channels) {
            for (i in 0 until SIZE) { workRe[i] = input[c * SIZE + i].toDouble(); workIm[i] = 0.0 }
            fourier.run(workRe, workIm, false)
            val ar = pastRe[c]
            val ai = pastIm[c]
            val hr = re[c]
            val hi = im[c]
            for (b in 0 until BINS) { ar[part * BINS + b] = workRe[b].toFloat(); ai[part * BINS + b] = workIm[b].toFloat() }
            sumRe.fill(0.0)
            sumIm.fill(0.0)
            for (p in 0 until parts) {
                val past = (part - p + parts) % parts * BINS
                val own = p * BINS
                for (b in 0 until BINS) {
                    sumRe[b] += (ar[past + b] * hr[own + b] - ai[past + b] * hi[own + b]).toDouble()
                    sumIm[b] += (ar[past + b] * hi[own + b] + ai[past + b] * hr[own + b]).toDouble()
                }
            }
            for (b in 0 until BINS) { workRe[b] = sumRe[b]; workIm[b] = sumIm[b] }
            for (b in BINS until SIZE) { workRe[b] = sumRe[SIZE - b]; workIm[b] = -sumIm[SIZE - b] }
            fourier.run(workRe, workIm, true)
            for (i in 0 until BLOCK) output[c * BLOCK + i] = workRe[BLOCK + i].toFloat()
            input.copyInto(input, c * SIZE, c * SIZE + BLOCK, c * SIZE + SIZE)
        }
        part = (part + 1) % parts
    }

    companion object {
        const val BLOCK = 512
        private const val SIZE = BLOCK * 2
        private const val BINS = BLOCK + 1
    }
}

/** A plain radix-2 FFT that works in place without allocating. */
class Fourier(private val size: Int) {
    private val order = IntArray(size)
    private val cosines = DoubleArray(size / 2) { cos(2 * PI * it / size) }
    private val sines = DoubleArray(size / 2) { sin(2 * PI * it / size) }

    init {
        var j = 0
        for (i in 1 until size) {
            var bit = size shr 1
            while (j and bit != 0) { j = j xor bit; bit = bit shr 1 }
            j = j xor bit
            order[i] = j
        }
    }

    fun run(re: DoubleArray, im: DoubleArray, back: Boolean) {
        for (i in 1 until size) {
            val o = order[i]
            if (o > i) { val r = re[i]; re[i] = re[o]; re[o] = r; val m = im[i]; im[i] = im[o]; im[o] = m }
        }
        var half = 1
        while (half < size) {
            val step = size / (2 * half)
            var start = 0
            while (start < size) {
                for (k in 0 until half) {
                    val wr = cosines[k * step]
                    val wi = if (back) sines[k * step] else -sines[k * step]
                    val a = start + k
                    val b = a + half
                    val tr = re[b] * wr - im[b] * wi
                    val ti = re[b] * wi + im[b] * wr
                    re[b] = re[a] - tr
                    im[b] = im[a] - ti
                    re[a] += tr
                    im[a] += ti
                }
                start += 2 * half
            }
            half *= 2
        }
        if (back) for (i in 0 until size) { re[i] /= size.toDouble(); im[i] /= size.toDouble() }
    }
}
