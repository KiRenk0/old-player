package com.oldplayer.core

import com.oldplayer.core.lyrics.LyricLine
import com.oldplayer.core.lyrics.LyricParser
import com.oldplayer.core.lyrics.Readings
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Test
import java.io.File

/** Checks shared/testdata/readings.json, which the C# tests write and check too. */
class ReadingTest {
    private val data = JSONObject(File("../../shared/testdata/readings.json").readText())
    init { Readings.open = { File("../../shared/readings/readings.dat").inputStream() } }

    private fun JSONArray.objects() = (0 until length()).map(::getJSONObject)

    @Test fun lines() {
        for (language in listOf("japanese", "others")) for (l in data.getJSONArray(language).objects()) {
            val want = l.getJSONArray("pieces").let { a -> (0 until a.length()).map { i -> a.getJSONArray(i).let { listOf(it.getInt(0), it.getInt(1), it.getString(2)) } } }
            assertEquals(l.getString("text"), want, Readings.of(l.getString("text"), language == "japanese").map { listOf(it.start, it.length, it.text) })
        }
    }

    @Test fun songs() {
        fun got(l: LyricLine?) = l?.let { listOf(it.startMs, it.endMs, it.text, it.words.map { w -> listOf(w.startMs, w.endMs, w.text) }) }
        fun want(o: JSONObject?) = o?.let { listOf(it.getInt("start"), it.getInt("end"), it.getString("text"), it.getJSONArray("words").let { a -> (0 until a.length()).map { i -> a.getJSONArray(i).let { w -> listOf(w.getInt(0), w.getInt(1), w.getString(2)) } } }) }
        for (song in data.getJSONArray("songs").objects()) {
            val lines = Readings.add(LyricParser.parse(song.getString("text")), song.getBoolean("chinese")).lines
            val wanted = song.getJSONArray("lines").objects()
            assertEquals(wanted.size, lines.size)
            for ((w, l) in wanted.zip(lines)) {
                assertEquals(w.getString("text"), l.text)
                assertEquals(l.text, w.opt("translation").takeIf { it != JSONObject.NULL }, l.translation)
                assertEquals(l.text, w.opt("roman").takeIf { it != JSONObject.NULL }, l.roman)
                assertEquals(l.text, want(w.optJSONObject("reading")), got(l.reading))
                assertEquals(l.text, want(w.optJSONObject("background")), got(l.background?.reading))
            }
        }
    }
}
