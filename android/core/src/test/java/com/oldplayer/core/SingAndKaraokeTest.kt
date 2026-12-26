package com.oldplayer.core

import com.oldplayer.core.audio.VocalRemover
import com.oldplayer.core.library.Backup
import com.oldplayer.core.library.BackupSettings
import com.oldplayer.core.library.LibraryDb
import com.oldplayer.core.lyrics.LyricParser
import com.oldplayer.core.lyrics.LyricStyle
import org.junit.Assert.*
import org.junit.Test
import kotlin.math.*

class SingAndKaraokeTest {
    private val sr = 48000

    private fun makeStereo(frames: Int, fn: (Double) -> Pair<Float, Float>): FloatArray {
        val out = FloatArray(frames * 2)
        for (i in 0 until frames) {
            val (l, r) = fn(i / sr.toDouble())
            out[i * 2] = l
            out[i * 2 + 1] = r
        }
        return out
    }

    private fun rmsDb(buf: FloatArray, startFrame: Int = 0): Double {
        var sum = 0.0
        val count = max(1, buf.size - startFrame * 2)
        for (i in startFrame * 2 until buf.size) sum += buf[i] * buf[i]
        return 20.0 * log10(max(1e-9, sqrt(sum / count)))
    }

    @Test
    fun vocalRemoverBypassIsBitExact() {
        val input = makeStereo(4096) { t ->
            val v = sin(2 * PI * 1000 * t).toFloat()
            v to v
        }
        val work = input.copyOf()
        val vr = VocalRemover(sr, 2)
        vr.set(false, 0f)
        vr.process(work, work.size)
        assertArrayEquals(input, work, 0f)

        vr.set(true, 1f)
        vr.process(work, work.size)
        assertArrayEquals(input, work, 0f)
    }

    @Test
    fun vocalRemoverAttenuatesCenterAndPreservesBass() {
        val vocal = makeStereo(sr / 2) { t ->
            val v = (0.5 * sin(2 * PI * 1000 * t)).toFloat()
            v to v
        }
        val vocalOut = vocal.copyOf()
        val vr = VocalRemover(sr, 2)
        vr.set(true, 0f)
        vr.process(vocalOut, vocalOut.size)
        val lossDb = rmsDb(vocal, sr / 6) - rmsDb(vocalOut, sr / 6)
        assertTrue("Expected >14 dB cut at 1kHz center, got $lossDb", lossDb > 14.0)
        assertTrue(vocalOut.all { it.isFinite() })

        val bass = makeStereo(sr / 2) { t ->
            val v = (0.5 * sin(2 * PI * 80 * t)).toFloat()
            v to v
        }
        val bassOut = bass.copyOf()
        val vrBass = VocalRemover(sr, 2)
        vrBass.set(true, 0f)
        vrBass.process(bassOut, bassOut.size)
        val bassLoss = rmsDb(bass, sr / 6) - rmsDb(bassOut, sr / 6)
        assertTrue("Expected <2 dB bass loss at 80Hz, got $bassLoss", bassLoss < 2.0)

        val mono = FloatArray(8192) { i -> (0.5 * sin(2 * PI * 1000 * i / sr)).toFloat() }
        val vrMono = VocalRemover(sr, 1)
        vrMono.set(true, 0f)
        vrMono.process(mono, mono.size)
        assertTrue(mono.all { it.isFinite() })
    }

    @Test
    fun karaokeTokenizationProgressAndCountdown() {
        val cjk = LyricParser.parse("[00:05.00]晴天故事里\n[00:10.00]再见")
        val line = cjk.lines[0]
        val tokens = line.karaokeWords()
        assertEquals(5, tokens.size)
        assertEquals(line.text, tokens.joinToString("") { it.text })
        assertEquals(0.0, line.karaokeProgress(5000), 1e-6)
        assertTrue(line.karaokeProgress(7500) in 0.3..0.7)
        assertEquals(1.0, line.karaokeProgress(10000), 1e-6)

        val cdIntro = cjk.countdownState(1200)
        assertTrue(cdIntro.active)
        assertEquals(0, cdIntro.nextLineIndex)
        assertEquals(3800, cdIntro.remainingMs)

        val eng = LyricParser.parse("[00:01.00]Hello world tonight\n[00:05.00]Bye")
        assertEquals(3, eng.lines[0].karaokeWords().size)
        assertNotNull(eng.lines[0].activeWordState(2500))

        val enhanced = LyricParser.parse("[00:01.00]<00:01.00>Hi <00:02.00>there<00:03.00>\n[00:08.00]Again")
        val enhTokens = enhanced.lines[0].karaokeWords()
        assertEquals(2, enhTokens.size)
        assertEquals(1000, enhTokens[0].startMs)
        assertEquals(2000, enhTokens[0].endMs)
        val cdGap = enhanced.countdownState(5500)
        assertTrue(cdGap.active)
        assertEquals(1, cdGap.nextLineIndex)
        assertEquals(2500, cdGap.remainingMs)
    }

    @Test
    fun backupSettingsRoundTripsLyricStyle() {
        val json = """
            {
              "format": "oldplayer-backup",
              "version": 1,
              "exportedAt": 1700000000000,
              "settings": { "lyricStyle": "retro" },
              "tracks": [],
              "playlists": [],
              "smartPlaylists": [],
              "history": []
            }
        """.trimIndent()
        val parsed = Backup.parse(json)
        assertEquals(LyricStyle.RetroKaraoke.id, parsed.settings.lyricStyle)
    }
}
