package com.oldplayer.core

import com.oldplayer.core.audio.*
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File
import kotlin.math.abs
import kotlin.math.pow

/** Checks shared/testdata/effects.json, which the C# tests write and the Swift tests check too. */
class EffectTest {
    private val data = JSONObject(File("../../shared/testdata/effects.json").readText())
    private fun JSONArray.objects() = (0 until length()).map { getJSONObject(it) }

    private fun noise(count: Int, seed: Int = 1): FloatArray {
        var x = seed
        return FloatArray(count) { x = x * 1664525 + 1013904223; (x ushr 16) / 32768f - 1 }
    }
    private fun impulse(): Array<FloatArray> {
        val n = noise(1500, 7)
        return arrayOf(FloatArray(1500) { n[it] * 0.1f * 0.995f.pow(it) }, FloatArray(1500) { n[1499 - it] * 0.1f * 0.99f.pow(it) })
    }
    private fun chain(channels: Int, effects: List<EffectSpec>) = EffectChain(48000, channels, Equalizer(48000, channels), ParametricEqualizer(48000, channels)) { _, _ -> impulse() }.apply { set(effects) }

    private fun run(chain: EffectChain, sound: FloatArray, channels: Int): FloatArray {
        val out = sound.copyOf()
        val sizes = intArrayOf(441, 64, 1000, 7, 480)
        var at = 0
        var i = 0
        while (at < out.size) {
            val n = minOf(sizes[i++ % 5] * channels, out.size - at)
            val piece = out.copyOfRange(at, at + n)
            chain.process(piece, n)
            piece.copyInto(out, at)
            at += n
        }
        return out
    }

    @Test fun effectsHaveTheSameNamesAndRanges() {
        val wanted = data.getJSONArray("effects").objects()
        assertEquals(wanted.map { it.getString("kind") }, EffectKind.entries.map { it.name })
        for ((w, k) in wanted.zip(EffectKind.entries))
            assertEquals(w.getJSONArray("values").objects().map { v -> v.getString("name") to listOf("least", "most", "usual", "step").map { v.getDouble(it) } }, k.values.map { it.name to listOf(it.least, it.most, it.usual, it.step) })
    }

    @Test fun answersMatchTheSharedFile() {
        for (case in data.getJSONArray("cases").objects()) {
            val name = case.getString("name")
            val channels = case.getInt("channels")
            val chain = EffectBook.read(case.getJSONArray("chain").toString())
            assertEquals(name, EffectBook.read(case.getJSONArray("tidy").toString()), chain)
            val got = run(chain(channels, chain), noise(9600 * channels), channels)
            val wanted = case.getJSONArray("sound")
            for (i in 0 until wanted.length()) assertEquals("$name $i", wanted.getDouble(i), got[i * 199 % got.size].toDouble(), 2e-5)
        }
    }

    @Test fun withBothEqualisersOffNothingIsTouched() = assertArrayEquals(noise(9600), run(chain(2, EffectBook.usual), noise(9600), 2), 0f)

    @Test fun nothingPassesTheCeiling() {
        val sound = noise(96000).also { s -> for (i in s.indices) s[i] *= if (i / 4000 % 5 == 0) 1.5f else 0.05f }
        for (gain in listOf(0.0, 12.0, 24.0))
            assertTrue(run(chain(2, listOf(EffectSpec(EffectKind.Limiter).with("gain", gain))), sound, 2).maxOf { abs(it) } <= 10.0.pow(-1 / 20.0) + 1e-6)
    }

    @Test fun anEffectKeepsRingingWhileOthersChange() {
        val echo = EffectSpec(EffectKind.Echo).with("delay", 20.0)
        val moved = chain(1, listOf(echo))
        moved.process(FloatArray(600).also { it[0] = 1f }, 600)
        moved.set(listOf(EffectSpec(EffectKind.Channels), echo))
        val rest = FloatArray(1000)
        moved.process(rest, 1000)
        assertEquals(0.3f, rest[360], 0f)
        moved.reset()
        assertArrayEquals(FloatArray(1000), FloatArray(1000).also { moved.process(it, 1000) }, 0f)
    }

    @Test fun aChainSurvivesBeingWrittenDown() {
        val chain = EffectBook.tidy(listOf(EffectSpec(EffectKind.Reverb, false), EffectSpec(EffectKind.Echo).with("delay", 250.0), EffectSpec(EffectKind.Convolution, file = "/sdcard/房间.wav")))
        assertEquals(chain, EffectBook.read(EffectBook.write(chain)))
        val odd = EffectBook.read("""[{"kind":"Warp"},{"kind":"Echo","values":{"delay":1e9,"mix":"loud"}},{"kind":"Equalizer"},{"kind":"Equalizer"},7]""")
        assertEquals(listOf(EffectKind.Echo, EffectKind.Equalizer, EffectKind.Parametric), odd.map { it.kind })
        assertEquals(1000.0 to 30.0, odd[0]["delay"] to odd[0]["mix"])
        for (bad in listOf("", "{", "{}", "null")) assertEquals(EffectBook.usual, EffectBook.read(bad))
    }
}
