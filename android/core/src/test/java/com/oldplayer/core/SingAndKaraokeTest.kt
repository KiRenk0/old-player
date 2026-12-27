package com.oldplayer.core

import com.oldplayer.core.library.Backup
import com.oldplayer.core.lyrics.LyricParser
import org.junit.Assert.*
import org.junit.Test

class SingAndKaraokeTest {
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

    @Test fun lyricSwitchesAcceptOldNamesButPreferCurrentValues() {
        val old = Backup.parse("""{"format":"oldplayer-backup","version":1,"exportedAt":1,"settings":{"lyricRoman":false,"lyricTranslation":false},"tracks":[],"playlists":[],"smartPlaylists":[],"history":[]}""").settings
        assertEquals(false, old.showReading)
        assertEquals(false, old.showTranslation)
        val both = Backup.parse("""{"format":"oldplayer-backup","version":1,"exportedAt":1,"settings":{"lyricRoman":false,"showReading":true,"showTranslation":false,"lyricTranslation":true},"tracks":[],"playlists":[],"smartPlaylists":[],"history":[]}""").settings
        assertEquals(true, both.showReading)
        assertEquals(false, both.showTranslation)
    }

    @Test
    fun aBackupThatStillNamesALyricStyleCanBeRead() {
        val parsed = Backup.parse("""{"format":"oldplayer-backup","version":1,"exportedAt":1,"settings":{"lyricStyle":"retro","shuffle":true},"tracks":[],"playlists":[],"smartPlaylists":[],"history":[]}""")
        assertEquals(true, parsed.settings.shuffle)
    }
}
