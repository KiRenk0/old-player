package com.oldplayer.core.audio

import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject

/** Everything that shapes the sound, under a name: the chain and what both equalisers are set to. */
class SoundPreset(val name: String, val effects: List<EffectSpec> = EffectBook.usual, val eqOn: Boolean = false, val eqPreamp: Double = 0.0, val eqGains: DoubleArray = DoubleArray(10),
    val peqOn: Boolean = false, val peqName: String = "", val peqPreamp: Double = 0.0, val peqBands: List<ParametricBand> = emptyList()) {

    fun named(name: String) = SoundPreset(name, effects, eqOn, eqPreamp, eqGains, peqOn, peqName, peqPreamp, peqBands)
    /** Whether both sound the same, whatever they are called. */
    fun matches(other: SoundPreset) = effects == other.effects && eqOn == other.eqOn && near(eqPreamp, other.eqPreamp) && eqGains.indices.all { near(eqGains[it], other.eqGains[it]) } &&
        peqOn == other.peqOn && peqName == other.peqName && near(peqPreamp, other.peqPreamp) && peqBands == other.peqBands

    companion object {
        /** The settings keep some of these as floats. */
        private fun near(a: Double, b: Double) = kotlin.math.abs(a - b) < 1e-4

        /** The same text on all ports, so that a backup can move between them; shared/testdata/sound-presets.json checks it. */
        fun write(presets: Iterable<SoundPreset>): String = JSONArray().apply {
            for (p in presets) put(JSONObject().apply {
                put("name", p.name); put("effects", JSONArray(EffectBook.write(p.effects)))
                put("eqOn", p.eqOn); put("eqPreamp", p.eqPreamp); put("eqGains", JSONArray().also { a -> p.eqGains.forEach { a.put(it) } })
                put("peqOn", p.peqOn); put("peqName", p.peqName); put("peqPreamp", p.peqPreamp)
                put("peqBands", JSONArray().also { a -> for (b in p.peqBands) a.put(JSONObject().apply { put("kind", b.kind.name); put("freq", b.frequency); put("gain", b.gainDb); put("q", b.q); put("on", b.enabled) }) })
            })
        }.toString()

        /** What cannot be read has its usual value. A preset without a name is left out, and so is a second one of the same name. */
        fun read(json: String): List<SoundPreset> {
            val all = try { JSONArray(json) } catch (_: JSONException) { return emptyList() }
            fun number(v: Any?, usual: Double, least: Double, most: Double) = (v as? Number)?.toDouble()?.takeIf { it.isFinite() }?.coerceIn(least, most) ?: usual
            val list = ArrayList<SoundPreset>()
            for (i in 0 until all.length()) {
                val o = all.optJSONObject(i) ?: continue
                val name = (o.opt("name") as? String)?.trim().orEmpty()
                if (name.isEmpty() || list.any { it.name == name }) continue
                val gains = o.optJSONArray("eqGains")
                val bands = o.optJSONArray("peqBands") ?: JSONArray()
                list.add(SoundPreset(name, EffectBook.read(o.optJSONArray("effects")?.toString() ?: "[]"), o.opt("eqOn") as? Boolean ?: false, number(o.opt("eqPreamp"), 0.0, -12.0, 12.0),
                    DoubleArray(10) { number(gains?.opt(it), 0.0, -12.0, 12.0) }, o.opt("peqOn") as? Boolean ?: false, o.opt("peqName") as? String ?: "", number(o.opt("peqPreamp"), 0.0, -60.0, 60.0),
                    (0 until bands.length()).mapNotNull { bands.optJSONObject(it) }.mapNotNull { b ->
                        val kind = FilterKind.entries.firstOrNull { it.name == b.opt("kind") } ?: return@mapNotNull null
                        ParametricBand(kind, number(b.opt("freq"), 1000.0, 1.0, 200_000.0), number(b.opt("gain"), 0.0, -60.0, 60.0), number(b.opt("q"), 0.707, 0.01, 100.0), b.opt("on") as? Boolean ?: true)
                    }))
            }
            return list
        }
    }
}
