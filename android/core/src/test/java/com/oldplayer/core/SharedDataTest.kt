package com.oldplayer.core

import com.oldplayer.core.audio.*
import com.oldplayer.core.library.CueSheet
import com.oldplayer.core.library.TextFile
import com.oldplayer.core.lyrics.LyricParser
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File

/** Checks shared/testdata/core.json, which the C# tests write and check too. */
class SharedDataTest {
    private val data = JSONObject(File("../../shared/testdata/core.json").readText())

    private fun noise(count: Int): FloatArray {
        var s = 12345
        return FloatArray(count) { s = s * 1664525 + 1013904223; s / 2147483648f }
    }

    @Test fun lyrics() {
        val cases = data.getJSONArray("lyrics")
        for (n in 0 until cases.length()) {
            val case = cases.getJSONObject(n)
            val d = LyricParser.parse(case.getString("text"))
            assertEquals("case $n", case.getBoolean("synced"), d.synced)
            val lines = case.getJSONArray("lines")
            assertEquals("case $n", lines.length(), d.lines.size)
            for (i in 0 until lines.length()) {
                val want = lines.getJSONObject(i)
                val got = d.lines[i]
                assertEquals("case $n line $i", listOf(want.getInt("start"), want.getInt("end"), want.getString("text"), want.opt("translation").takeIf { it != JSONObject.NULL }),
                    listOf(got.startMs, got.endMs, got.text, got.translation))
                val words = want.getJSONArray("words")
                assertEquals("case $n line $i", (0 until words.length()).map { words.getJSONObject(it).let { w -> Triple(w.getInt("start"), w.getInt("end"), w.getString("text")) } },
                    got.words.map { Triple(it.startMs, it.endMs, it.text) })
            }
        }
    }

    @Test fun cue() {
        val want = data.getJSONObject("cue")
        val got = CueSheet.parse(want.getString("text"))
        assertEquals(listOf(want.getString("album"), want.getString("albumArtist"), want.getString("genre"), want.getInt("year")), listOf(got.album, got.albumArtist, got.genre, got.year))
        val tracks = want.getJSONArray("tracks")
        assertEquals(tracks.length(), got.tracks.size)
        got.tracks.forEachIndexed { i, t ->
            val w = tracks.getJSONObject(i)
            assertEquals(listOf(w.getString("file"), w.getInt("number"), w.getString("title"), w.getString("artist")), listOf(t.file, t.number, t.title, t.artist))
            assertEquals(w.getDouble("start"), t.start, 1e-6)
            if (w.isNull("end")) assertNull(t.end) else assertEquals(w.getDouble("end"), t.end!!, 1e-6)
        }
    }

    @Test fun encodings() {
        val all = data.getJSONArray("encodings")
        for (i in 0 until all.length()) all.getJSONObject(i).let { e ->
            assertEquals(e.getString("text"), TextFile.decode(e.getString("bytes").chunked(2).map { it.toInt(16).toByte() }.toByteArray()))
        }
    }

    @Test fun dsp() {
        val want = data.getJSONObject("dsp")
        val filtered = noise(9600)
        Equalizer(48000, 2).apply { set(true, -3.0, doubleArrayOf(6.0, -4.0, 3.0, 0.0, 5.0, -12.0, 2.0, 0.0, 8.0, -6.0)) }.process(filtered, filtered.size)
        val limited = noise(9600).also { for (i in it.indices) it[i] *= 3f }
        Limiter(48000, 2).process(limited, limited.size)
        for (i in 0 until 64) {
            assertEquals(want.getJSONArray("equalizer").getDouble(i), filtered[i * 149].toDouble(), 1e-5)
            assertEquals(want.getJSONArray("limiter").getDouble(i), limited[i * 149].toDouble(), 1e-5)
        }
        val meter = LoudnessMeter(44100, 2)
        meter.add(noise(44100 * 4).also { for (i in it.indices) it[i] *= 0.2f }, 44100 * 4)
        assertEquals(want.getDouble("loudness"), LoudnessMeter.integrated(listOf(meter))!!, 1e-4)
        assertEquals(want.getDouble("peak"), meter.peak, 1e-6)
    }
}
