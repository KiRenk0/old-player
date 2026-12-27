package com.oldplayer.core.lyrics

import com.oldplayer.core.library.Track

/**
 * What headsets, car radios, the notification and the lock screen are told about the song. They only know a title and an artist, so
 * the line being sung has to take the place of one of them.
 */
enum class SessionWords {
    Off, Title, Artist;

    fun about(t: Track, line: String): Pair<String, String> = when {
        line.isBlank() || this == Off -> t.displayTitle to t.displayArtist
        this == Title -> line to "${t.displayTitle} - ${t.displayArtist}"
        else -> t.displayTitle to line
    }

    companion object { fun of(name: String) = entries.firstOrNull { it.name == name } ?: Off }
}
