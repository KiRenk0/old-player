package com.oldplayer.core

import com.oldplayer.core.audio.*
import com.oldplayer.core.library.CueSheet
import com.oldplayer.core.library.TextFile
import com.oldplayer.core.lyrics.LyricFlow
import com.oldplayer.core.lyrics.LyricMotion
import com.oldplayer.core.lyrics.LyricParser
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File
import kotlin.math.floor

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
                assertEquals("case $n line $i", words(want), got.words.map { Triple(it.startMs, it.endMs, it.text) })
                assertEquals("case $n line $i", want.getBoolean("right"), got.right)
                val back = want.optJSONObject("background")
                assertEquals("case $n line $i", back?.let { listOf(it.getInt("start"), it.getInt("end"), it.getString("text"), words(it)) },
                    got.background?.let { b -> listOf(b.startMs, b.endMs, b.text, b.words.map { Triple(it.startMs, it.endMs, it.text) }) })
            }
        }
    }

    private fun words(line: JSONObject) = line.getJSONArray("words").let { all ->
        (0 until all.length()).map { all.getJSONObject(it).let { w -> Triple(w.getInt("start"), w.getInt("end"), w.getString("text")) } }
    }

    private fun near(what: String, want: JSONArray, vararg got: Double) {
        assertEquals(what, want.length(), got.size)
        got.forEachIndexed { i, v -> assertEquals("$what [$i]", want.getDouble(i), v, 0.0015) }
    }

    @Test fun lyricMotion() {
        val want = data.getJSONObject("motion")
        val d = LyricParser.parse(want.getString("text"))
        val m = LyricMotion()
        m.lay(d, listOf(60.0, 40.0, 40.0, 80.0, 40.0))
        val frames = want.getJSONArray("frames")
        var ms = 4000.0
        for (n in 0 until 700) {
            if (n == 500) ms = 5200.0
            if (n == 600) m.browse(35.0)
            m.step(0.016, floor(ms / 20) * 20, 1.0, 400.0, 30.0, n in 600 until 640)
            ms += 16
            if (n % 23 != 0) continue
            val f = frames.getJSONObject(n / 23)
            assertEquals("frame $n", f.getInt("current"), m.current)
            assertEquals("frame $n", f.getDouble("now"), m.now, 0.0015)
            near("frame $n dots", f.getJSONArray("dots"), m.dots.y, m.dots.scale, m.dots.progress)
            for (i in 0 until 5) near("frame $n row $i", f.getJSONArray("rows").getJSONArray(i), m.y(i), m.active(i), m.opacity(i), m.blur(i))
        }

        val words = d.lines[0].karaokeWords()
        val full = doubleArrayOf(50.0, 40.0, 45.0)
        val bare = doubleArrayOf(44.0, 34.0, 45.0)
        for (side in listOf("left", "right")) LyricFlow.place(full, bare, 100.0, side == "right").forEachIndexed { i, p ->
            near("$side $i", want.getJSONArray(side).getJSONArray(i), p.row.toDouble(), p.x, p.width)
        }
        for (i in 0 until want.getJSONArray("edges").length()) want.getJSONArray("edges").getJSONArray(i).let { e ->
            val got = LyricFlow.edge(words, LyricFlow.place(full, bare, 100.0, false), e.getDouble(0), 8.0)
            near("edge $i", e, e.getDouble(0), got.row.toDouble(), got.x)
        }
        for (i in 0 until want.getJSONArray("poses").length()) want.getJSONArray("poses").getJSONArray(i).let { e ->
            val got = LyricFlow.pose(words[0], false, 2, 5, e.getDouble(0))
            near("pose $i", e, e.getDouble(0), got.rise, got.scale, got.glow)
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
