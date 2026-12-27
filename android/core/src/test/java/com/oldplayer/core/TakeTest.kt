package com.oldplayer.core

import com.oldplayer.core.audio.TakeMixer
import org.junit.Assert.*
import org.junit.Test

class TakeTest {
    @Test fun songAndVoiceStayWhereTheyWereHeard() {
        val m = TakeMixer(48000).apply { voiceGain = 1f }
        // The song from the start; the microphone wakes up after half a second; a pause of one second in the song.
        for (i in 0 until 300) {
            val now = (i + 1) * 0.01
            if (i < 100 || i >= 200) m.addMusic(FloatArray(960) { 0.25f }, 960, now)
            if (i >= 50) m.addVoice(FloatArray(960) { 0.5f }, 960, now)
        }
        val all = ArrayList<Float>()
        val piece = FloatArray(2048)
        while (m.take(piece, 3.4)) all.addAll(piece.toList())
        fun at(s: Double) = all[(s * 48000).toInt() * 2]
        assertEquals(0.25f, at(0.25), 1e-3f)
        assertEquals(0.75f, at(0.75), 1e-3f)
        assertEquals(0.5f, at(1.5), 1e-3f)
        assertEquals(0.75f, at(2.5), 1e-3f)
        assertTrue(all.size / 2 / 48000.0 in 2.9..3.0)
    }

    @Test fun nothingComesOutBeforeItCanBeComplete() {
        val m = TakeMixer(48000)
        m.addMusic(FloatArray(9600) { 0.1f }, 9600, 0.1)
        assertFalse(m.take(FloatArray(2048), 0.1))
        assertTrue(m.take(FloatArray(2048), 1.0))
    }
}
