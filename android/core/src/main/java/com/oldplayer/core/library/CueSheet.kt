package com.oldplayer.core.library

data class CueTrack(val file: String, val number: Int, val title: String, val artist: String, val start: Double, val end: Double?)

data class CueSheet(val album: String, val albumArtist: String, val genre: String, val year: Int, val tracks: List<CueTrack>) {
    class Part(val title: String, val artist: String, val start: Double)

    companion object {
        private val VALUE = Regex("^\"(.*?)\"|^(\\S+)")
        private val FILE = Regex("^\"(.*)\"|^(.+?)\\s+\\S+$")
        private val SPACE = Regex("\\s+")

        private class Draft(var file: String, val number: Int, var title: String = "", var artist: String = "", var start: Double? = null)

        fun parse(text: String): CueSheet {
            var album = ""; var albumArtist = ""; var genre = ""; var file = ""; var year = 0
            val drafts = ArrayList<Draft>()
            for (raw in text.lines()) {
                val line = raw.trim()
                val word = line.takeWhile { !it.isWhitespace() }
                val rest = line.drop(word.length).trim()
                when (word.uppercase()) {
                    "REM" -> if (rest.startsWith("GENRE ", true)) genre = value(rest.drop(6))
                        else if (rest.startsWith("DATE ", true)) year = value(rest.drop(5)).take(4).toIntOrNull() ?: 0
                    "FILE" -> file = FILE.find(rest)?.let { it.groups[1]?.value ?: it.groups[2]?.value } ?: ""
                    "TRACK" -> rest.substringBefore(' ').toIntOrNull()?.let { drafts.add(Draft(file, it)) }
                    "TITLE" -> drafts.lastOrNull()?.let { it.title = value(rest) } ?: run { album = value(rest) }
                    "PERFORMER" -> drafts.lastOrNull()?.let { it.artist = value(rest) } ?: run { albumArtist = value(rest) }
                    "INDEX" -> {
                        val parts = rest.split(SPACE)
                        // FILE may appear between INDEX 00 and 01; the file named last owns the track.
                        if (parts.size >= 2 && parts[0].toIntOrNull() == 1) drafts.lastOrNull()?.let { it.start = time(parts[1]); it.file = file }
                    }
                }
            }
            val usable = drafts.filter { it.start != null }
            return CueSheet(album, albumArtist, genre, year, usable.mapIndexed { i, t ->
                val following = usable.getOrNull(i + 1)
                CueTrack(t.file, t.number, t.title, t.artist.ifEmpty { albumArtist }, t.start!!, if (following?.file == t.file) following.start else null)
            })
        }

        /** A sheet for one file that holds all of the tracks; shared/testdata/tools.json checks it. */
        fun write(file: String, album: String, albumArtist: String, genre: String, year: Int, tracks: List<Part>): String = buildString {
            fun quoted(s: String) = "\"" + s.replace('"', '\'').replace('\n', ' ').replace('\r', ' ') + "\""
            fun line(s: String) { append(s).append("\r\n") }
            fun two(n: Long) = n.toString().padStart(2, '0')
            if (genre.isNotEmpty()) line("REM GENRE ${quoted(genre)}")
            if (year > 0) line("REM DATE $year")
            if (albumArtist.isNotEmpty()) line("PERFORMER ${quoted(albumArtist)}")
            if (album.isNotEmpty()) line("TITLE ${quoted(album)}")
            line("FILE ${quoted(file)} WAVE")
            tracks.forEachIndexed { i, t ->
                line("  TRACK ${two(i + 1L)} AUDIO")
                if (t.title.isNotEmpty()) line("    TITLE ${quoted(t.title)}")
                if (t.artist.isNotEmpty()) line("    PERFORMER ${quoted(t.artist)}")
                val frames = Math.rint(t.start * 75).toLong()
                line("    INDEX 01 ${two(frames / 4500)}:${two(frames / 75 % 60)}:${two(frames % 75)}")
            }
        }

        private fun value(s: String) = VALUE.find(s.trim())?.groups?.get(1)?.value ?: s.trim()

        /** mm:ss:ff with 75 frames per second. */
        private fun time(s: String): Double? {
            val p = s.split(':').map { it.toIntOrNull() ?: return null }
            return if (p.size == 3) p[0] * 60 + p[1] + p[2] / 75.0 else null
        }
    }
}
