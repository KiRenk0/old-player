package com.oldplayer.core

import com.oldplayer.core.audio.TimeStretcher
import com.oldplayer.core.library.*
import org.junit.Assert.*
import org.junit.Test
import java.io.File
import kotlin.math.PI
import kotlin.math.sin

class Step2Test {
    @Test fun smartPlaylistsEvaluateRules() {
        val now = System.currentTimeMillis()
        val day = 86_400_000L
        val tracks = listOf(
            Track(id = 1, uri = "/m/old.flac", title = "Old", artist = "A", year = 1995, rating = 5, playCount = 10, lastPlayedAt = now - 40 * day, addedAt = now - 60 * day),
            Track(id = 2, uri = "/m/new.mp3", title = "New", artist = "B", year = 2022, rating = 3, playCount = 2, lastPlayedAt = now - 2 * day, addedAt = now - 5 * day),
            Track(id = 3, uri = "/m/noyear.mp3", title = "NoYear", artist = "C", year = 0, rating = 4, playCount = 0, lastPlayedAt = null, addedAt = now - 100 * day),
        )
        val before2000 = SmartPlaylistEngine.evaluate(tracks, SmartPlaylistPresets.all.first { it.en == "Before 2000" }.spec, now)
        assertEquals(listOf(1L), before2000.map { it.id })

        val notPlayed = SmartPlaylistEngine.evaluate(tracks, SmartPlaylistPresets.all.first { it.en == "Not played in 30 days" }.spec, now)
        assertEquals(listOf(1L, 3L), notPlayed.map { it.id }.sorted())
    }

    @Test fun m3uExportsAndMatchesCrossPlatform() {
        val tracks = listOf(
            Track(id = 1, uri = "content://docs/one.flac", title = "One", artist = "Band", durationMs = 180_000),
            Track(id = 2, uri = "content://docs/two.mp3", title = "Two", artist = "Singer", durationMs = 200_000),
        )
        val text = M3u.export(tracks)
        assertTrue(text.contains("#EXTM3U"))
        val (matched, total) = M3u.match(M3u.parse(text), tracks)
        assertEquals(2, total)
        assertEquals(listOf(1L, 2L), matched.map { it.id })

        val winText = "#EXTM3U\n#EXTINF:200,Singer - Two\nC:\\Music\\other.mp3\n"
        val (metaMatch, _) = M3u.match(M3u.parse(winText), tracks)
        assertEquals(listOf(2L), metaMatch.map { it.id })
    }

    @Test fun duplicatesPrefersLossless() {
        val tracks = listOf(
            Track(id = 1, uri = "/m/a.mp3", title = "Hello", artist = "World", codec = "mp3", bitRate = 320, durationMs = 180_000),
            Track(id = 2, uri = "/m/a.flac", title = "hello", artist = "world", codec = "flac", bitDepth = 16, sampleRate = 44100, durationMs = 180_500),
            Track(id = 3, uri = "/m/c.flac", title = "Part", artist = "X", cueStartMs = 0, durationMs = 60_000),
            Track(id = 4, uri = "/m/c.flac", title = "Part", artist = "X", cueStartMs = 60_000, durationMs = 60_000),
        )
        val groups = DuplicateFinder.find(tracks)
        assertEquals(1, groups.size)
        assertEquals(2L, groups[0].recommended.id)
    }

    @Test fun onlineCoversParsesAndCaches() {
        val dir = File.createTempFile("op-cov-", "").apply { delete(); mkdirs() }
        try {
            assertEquals("abc-123", OnlineCovers.parseMbid("""{"release-groups":[{"id":"abc-123"}]}"""))
            val track = Track(uri = "a.flac", album = "Abbey", artist = "Fab")
            var calls = 0
            val fake = byteArrayOf(1, 2, 3)
            val a = OnlineCovers.find(track, dir) { _, _ -> calls++; fake }
            val b = OnlineCovers.find(track, dir) { _, _ -> calls++; fake }
            assertArrayEquals(fake, a)
            assertArrayEquals(fake, b)
            assertEquals(1, calls)
        } finally {
            dir.deleteRecursively()
        }
    }

    @Test fun timeStretcherScalesLengthAndPreservesPitch() {
        val rate = 44100
        val input = FloatArray(rate * 2) { i -> sin(2 * PI * 440.0 * i / rate).toFloat() }
        val stretcher = TimeStretcher(rate, 1)

        val (_, bypassCount) = stretcher.process(input, input.size)
        assertEquals(input.size, bypassCount)

        stretcher.setSpeed(2.0)
        val out2 = ArrayList<Float>()
        stretcher.process(input, input.size).let { (d, n) -> for (i in 0 until n) out2.add(d[i]) }
        stretcher.flush().let { (d, n) -> for (i in 0 until n) out2.add(d[i]) }
        val ratio2 = out2.size / input.size.toDouble()
        assertTrue("ratio2=$ratio2", ratio2 in 0.45..0.56)
        val hz2 = estimateHz(out2, rate)
        assertTrue("hz2=$hz2", hz2 in 410.0..470.0)
    }

    private fun estimateHz(samples: List<Float>, rate: Int): Double {
        val start = samples.size / 4
        val end = samples.size * 3 / 4
        var crossings = 0
        for (i in start + 1 until end) if (samples[i - 1] <= 0f && samples[i] > 0f) crossings++
        return crossings / ((end - start) / rate.toDouble())
    }

    @Test fun errorLogWritesReadsAndClears() {
        val file = File.createTempFile("op-err-", ".log")
        try {
            ErrorLog.init(file)
            ErrorLog.clear()
            ErrorLog.write("unit", "boom")
            assertTrue(ErrorLog.readAll().contains("[unit] boom"))
            ErrorLog.clear()
            assertEquals("", ErrorLog.readAll())
        } finally {
            file.delete()
        }
    }
}
