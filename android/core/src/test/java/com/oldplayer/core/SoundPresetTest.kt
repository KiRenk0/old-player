package com.oldplayer.core

import com.oldplayer.core.audio.SoundPreset
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File

/** Checks shared/testdata/sound-presets.json, as the C# and Swift tests do. */
class SoundPresetTest {
    /** Whole numbers may be written as 1 or 1.0. */
    private fun same(a: Any?, b: Any?): Boolean = when (a) {
        is JSONObject -> b is JSONObject && a.keys().asSequence().toSet() == b.keys().asSequence().toSet() && a.keys().asSequence().all { same(a.get(it), b.get(it)) }
        is JSONArray -> b is JSONArray && a.length() == b.length() && (0 until a.length()).all { same(a.get(it), b.get(it)) }
        is Number -> b is Number && a.toDouble() == b.toDouble()
        else -> a == b
    }

    @Test fun `presets are read as on the other ports`() {
        val data = JSONObject(File("../../shared/testdata/sound-presets.json").readText())
        val presets = SoundPreset.read(data.getJSONArray("stored").toString())
        val written = SoundPreset.write(presets)
        assertTrue(written, same(data.getJSONArray("read"), JSONArray(written)))
        assertTrue(same(data.getJSONArray("read"), JSONArray(SoundPreset.write(SoundPreset.read(written)))))
        assertTrue(SoundPreset.read("").isEmpty())
        assertTrue(SoundPreset.read("{}").isEmpty())
        assertTrue(presets[1].matches(SoundPreset("another name")))
        assertFalse(presets[0].matches(presets[1]))
    }
}
