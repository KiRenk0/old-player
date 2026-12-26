package com.oldplayer.core

import com.oldplayer.core.library.AudioFiles
import com.oldplayer.core.library.StreamingDownloads
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File

/** StreamingTests.cs and StreamingTests.swift check the same file. */
class StreamingTest {
    private val data = JSONObject(File("../../shared/testdata/streaming.json").readText())
    private fun cases(name: String) = data.getJSONArray(name).let { all -> (0 until all.length()).map { all.getJSONArray(it) } }
    private fun JSONArray.answer() = if (isNull(1)) null else getString(1)

    @Test fun lockedNames() { for (c in cases("locked")) assertEquals(c.getString(0), c.answer(), StreamingDownloads.lockedBy(c.getString(0))?.id) }
    @Test fun places() { for (c in cases("places")) assertEquals(c.getString(0), c.answer(), StreamingDownloads.placeOf(c.getString(0))?.id) }
    @Test fun noLockedFormatIsAudio() = assertEquals(emptyList<String>(), StreamingDownloads.apps.flatMap { it.locked }.filter { AudioFiles.isAudio("a.$it") })
    @Test fun ownPlacesAreRecognised() { for (a in StreamingDownloads.apps) if (a.id != "youtube") for (p in a.places) assertEquals(p, a.id, StreamingDownloads.placeOf("/storage/emulated/0/$p/a.mp3")?.id) }
    @Test fun describes() {
        val before = Lang.english
        try {
            Lang.choose("en")
            assertEquals("2 from QQ Music, 1 from KuGou", StreamingDownloads.describe(mapOf("kugou" to 1, "qq" to 2, "kuwo" to 0)))
        } finally { Lang.choose(if (before) "en" else "zh") }
    }
}
