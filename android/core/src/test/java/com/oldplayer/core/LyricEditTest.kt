package com.oldplayer.core

import com.oldplayer.core.lyrics.*
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File

/** Checks shared/testdata/lyric-edit.json, which the C# tests write and the Swift tests check too. */
class LyricEditTest {
    private val data = JSONObject(File("../../shared/testdata/lyric-edit.json").readText())
    private fun JSONArray.objects() = (0 until length()).map { getJSONObject(it) }
    private fun JSONArray.texts() = (0 until length()).map { if (isNull(it)) null else getString(it) }

    @Test fun textsAreReadAndWrittenAsOnWindows() {
        for (c in data.getJSONArray("texts").objects()) {
            val d = LyricParser.parse(c.getString("text"))
            assertEquals(c.getJSONArray("romans").texts(), d.lines.map { it.roman })
            assertEquals(c.getJSONArray("translations").texts(), d.lines.map { it.translation })
            assertEquals(c.getString("lrc"), LyricWriter.lrc(d, false, listOf("ti" to "Title]", "ar" to "")))
            assertEquals(c.getString("words"), LyricWriter.lrc(d, true))
        }
    }

    @Test fun aHandTimesTheSame() {
        for (h in data.getJSONArray("hands").objects()) {
            val e = LyricEditor(LyricParser.parse(h.getString("text")))
            val steps = h.getJSONArray("steps")
            for (i in 0 until steps.length()) {
                val s = steps.getJSONArray(i)
                when (s.getString(0)) {
                    "tap" -> e.tap(s.getInt(1))
                    "stop" -> e.stop(s.getInt(1))
                    "undo" -> e.undo()
                    "byWord" -> e.setByWord(s.getInt(1) == 1)
                    "select" -> e.select(s.getInt(1))
                    "move" -> e.move(s.getInt(1), s.getInt(2))
                    "moveAll" -> e.moveAll(s.getInt(1))
                    "text" -> e.setText(s.getInt(1), s.getString(2))
                    "extras" -> e.setExtras(s.getInt(1), s.getString(2), s.getString(3), s.getInt(4) == 1)
                    "insert" -> e.insert(s.getInt(1), s.getString(2))
                    "remove" -> e.remove(s.getInt(1))
                    "clear" -> e.clear()
                    "replace" -> e.replace(s.getString(1))
                    else -> fail(s.getString(0))
                }
                val want = h.getJSONArray("after").getJSONArray(i)
                assertEquals("$s of ${h.getString("text")}", (0 until 4).map(want::getInt), listOf(e.line, e.word, e.missing, if (e.canSave) 1 else 0))
            }
            assertEquals(h.getString("result"), LyricWriter.lrc(e.document(), true))
            val end = e.lines
            e.moveAll(10)
            assertTrue(e.undo())
            assertEquals(end, e.lines)
        }
    }

    @Test fun rowsStandInTheMiddle() {
        val places = data.getJSONArray("places")
        for ((i, a) in listOf(0.0, 0.5, 1.0).withIndex()) {
            val want = places.getJSONArray(i)
            LyricFlow.place(doubleArrayOf(50.0, 40.0, 45.0), doubleArrayOf(44.0, 34.0, 45.0), 100.0, a).forEachIndexed { k, p -> assertEquals(want.getDouble(k), p.x, 1e-9) }
        }
    }
}
