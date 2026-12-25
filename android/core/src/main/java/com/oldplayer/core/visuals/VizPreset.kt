package com.oldplayer.core.visuals

import com.oldplayer.core.t
import org.json.JSONArray
import org.json.JSONObject
import kotlin.math.*
import kotlin.random.Random

class VizLine(val a: FloatArray, val b: FloatArray, val ink: FloatArray)

/** One entry of shared/viz-presets.json. A port of VizPreset.cs; the numbers are explained in the shaders. */
class VizPreset(
    val id: String, private val zh: String, private val en: String, val kind: String, val back: FloatArray, val sink: Float, val look: FloatArray, val bars: FloatArray,
    val warpA: FloatArray, val warpB: FloatArray, val warpC: FloatArray, val fade: FloatArray, val place: FloatArray, val max: Boolean,
    val palette: Array<FloatArray>, val lines: List<VizLine>, val shader: String? = null,
) {
    val fullName get() = t(zh, en)
    val barCount get() = bars[0].toInt()
}

class AlchemyWarp(val a: FloatArray, val b: FloatArray, val c: FloatArray, val fade: FloatArray, val place: FloatArray, val sink: Float)
class AlchemyBook(val shortest: Double, val longest: Double, val blend: Double, val warps: List<AlchemyWarp>, val casts: List<List<VizLine>>)

class VizBook(val alchemy: AlchemyBook, val presets: List<VizPreset>) {
    companion object {
        private fun JSONArray.floats() = FloatArray(length()) { getDouble(it).toFloat() }
        private fun JSONObject.vector(name: String, vararg default: Float) = optJSONArray(name)?.floats() ?: default
        private fun <T> JSONArray.list(read: (JSONObject) -> T) = List(length()) { read(getJSONObject(it)) }
        private fun line(o: JSONObject) = VizLine(o.getJSONArray("a").floats(), o.getJSONArray("b").floats(), o.getJSONArray("ink").floats())
        private fun color(hex: String): FloatArray {
            val v = hex.substring(1).toInt(16)
            return floatArrayOf((v shr 16 and 255) / 255f, (v shr 8 and 255) / 255f, (v and 255) / 255f)
        }

        fun load(json: String): VizBook {
            val root = JSONObject(json)
            val al = root.getJSONObject("alchemy")
            val seconds = al.getJSONArray("sceneSeconds")
            val casts = al.getJSONArray("casts")
            return VizBook(
                AlchemyBook(seconds.getDouble(0), seconds.getDouble(1), al.getDouble("blendSeconds"),
                    al.getJSONArray("warps").list { AlchemyWarp(it.vector("a"), it.vector("b"), it.vector("c"), it.vector("fade"), it.vector("place"), it.optDouble("sink", 0.0).toFloat()) },
                    List(casts.length()) { casts.getJSONArray(it).list(::line) }),
                root.getJSONArray("presets").list(::preset))
        }

        /** Plugins bring entries of the same form. */
        internal fun preset(p: JSONObject): VizPreset {
            val palette = p.optJSONArray("palette")
            return VizPreset(p.getString("id"), p.getString("group") + "：" + p.getString("name"), p.getString("groupEn") + ": " + p.getString("nameEn"), p.getString("kind"), color(p.optString("back", "#000000")),
                p.optDouble("sink", 0.0).toFloat(), p.vector("look", 1.5f, 0.3f, 0.5f, 0f), p.vector("bars", 64f, 0.25f, 0f, 0f),
                p.vector("warpA", 1f, 0f, 0f, 0f), p.vector("warpB", 0f, 1f, 0f, 1f), p.vector("warpC", 0f, 0f, 1f, 0f),
                p.vector("fade", 0.95f, 0f, 0f, 0.002f), p.vector("place", 0f, 0f, 0f, 0f), p.optBoolean("max"),
                Array(4) { i -> color(palette?.getString(i) ?: "#ffffff") }, p.optJSONArray("lines")?.list(::line) ?: emptyList(),
                p.optString("shader").takeIf { it.isNotEmpty() })
        }
    }
}

/** What one frame needs, whether it came from a fixed preset or from the Alchemy director. */
class VizFrame(
    val warpA: FloatArray, val warpB: FloatArray, val warpC: FloatArray, val fade: FloatArray, val place: FloatArray, val look: FloatArray,
    val anchor: FloatArray, val back: FloatArray, val sink: Float, val palette: Array<FloatArray>, val lines: List<VizLine>, val max: Boolean,
) {
    constructor(p: VizPreset) : this(p.warpA, p.warpB, p.warpC, p.fade, p.place, p.look, FloatArray(4), p.back, p.sink, p.palette, p.lines, p.max)
}

/**
 * Runs Alchemy: every few seconds, preferably on a beat, a new combination of motion, curves and colours.
 * Numbers glide from one scene to the next; folds and curves switch at once and the trails hide the cut.
 */
class AlchemyDirector(private val book: AlchemyBook, seed: Int) {
    private val random = Random(seed)
    private var from: AlchemyWarp? = null
    private var to: AlchemyWarp? = null
    private var cast = emptyList<VizLine>()
    private var age = 0.0
    private var length = 0.0
    private var time = 0.0
    private val hueFrom = DoubleArray(4)
    private val hueTo = DoubleArray(4)
    private var backFrom = 0.0
    private var backTo = 0.0
    private var anchorSeed = 0.0

    fun next(dt: Double, beat: Float): VizFrame {
        time += dt
        age += dt
        if (to == null || age > length || (age > book.shortest && beat > 0.98f)) newScene()
        val a = from!!
        val b = to!!
        var k = (age / book.blend).coerceIn(0.0, 1.0)
        k = k * k * (3 - 2 * k)
        fun mix(x: FloatArray, y: FloatArray) = FloatArray(4) { (x[it] + (y[it] - x[it]) * k).toFloat() }
        fun hue(i: Int) = hueFrom[i] + (hueTo[i] - hueFrom[i]) * k + time * 0.012
        val back = hsv(hue(0), 0.55, backFrom + (backTo - backFrom) * k)
        val wander = time * 0.23 + anchorSeed
        return VizFrame(mix(a.a, b.a), mix(a.b, b.b), b.c, mix(a.fade, b.fade), mix(a.place, b.place), floatArrayOf(0f, 0f, 0.15f, 0f),
            floatArrayOf((0.10 * sin(wander * 1.7)).toFloat(), (0.07 * cos(wander * 1.3)).toFloat(), 0f, 0f), back, (a.sink + (b.sink - a.sink) * k).toFloat(),
            arrayOf(back, hsv(hue(1), 0.72, 0.95), hsv(hue(2), 0.80, 0.85), hsv(hue(3), 0.60, 1.0)), cast, false)
    }

    private fun newScene() {
        val next = pick(book.warps, to)
        from = to ?: next
        to = next
        cast = pick(book.casts, cast)
        length = book.shortest + random.nextDouble() * (book.longest - book.shortest)
        anchorSeed = random.nextDouble() * 6.28
        hueTo.copyInto(hueFrom)
        val hue = random.nextDouble()
        hueTo[0] = hue
        for (i in 1..3) hueTo[i] = hue + 0.18 + 0.20 * i + random.nextDouble() * 0.12 // spread round the wheel
        if (time <= age) hueTo.copyInto(hueFrom)
        backFrom = backTo
        backTo = if (random.nextDouble() < 0.35) 0.0 else 0.18 + random.nextDouble() * 0.30
        age = 0.0
    }

    private fun <T> pick(options: List<T>, not: T?): T {
        while (true) { val c = options[random.nextInt(options.size)]; if (options.size == 1 || c !== not) return c }
    }

    private fun hsv(h: Double, s: Double, v: Double): FloatArray {
        fun f(n: Int): Float { val k = (n + (h - floor(h)) * 6) % 6; return (v - v * s * min(k, 4 - k).coerceIn(0.0, 1.0)).toFloat() }
        return floatArrayOf(f(5), f(3), f(1))
    }
}

object VizQuality {
    fun renderSize(width: Int, height: Int, lowRes: Boolean): Pair<Int, Int> {
        if (!lowRes || width < 2 || height < 2) return width to height
        val shortEdge = minOf(width, height)
        val scale = minOf(0.45f, 200f / shortEdge)
        val rw = Math.round(width * scale).coerceIn(minOf(64, width), width)
        val rh = Math.round(height * scale).coerceIn(minOf(64, height), height)
        return rw to rh
    }
}
