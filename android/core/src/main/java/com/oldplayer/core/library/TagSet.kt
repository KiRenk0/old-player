package com.oldplayer.core.library

import java.util.TreeMap

/** A song's tags beyond the ones the library has columns for. Names are in capitals. The same as TagSet.cs. */
class TagSet private constructor(private val map: Map<String, String>) {
    val size get() = map.size
    val items: Set<Map.Entry<String, String>> get() = map.entries
    operator fun get(name: String): String? = if (map.isEmpty()) null else map[name.uppercase()]

    override fun equals(other: Any?) = other is TagSet && map == other.map
    override fun hashCode() = map.hashCode()

    companion object {
        val EMPTY = TagSet(emptyMap())
        private const val MOST = 64
        private const val LONGEST_VALUE = 1000

        // Kept elsewhere: in columns, in the lyric view, or as the cover.
        private val elsewhere = setOf(
            "TITLE", "ARTIST", "ALBUM", "ALBUMARTIST", "ALBUM ARTIST", "ALBUM_ARTIST", "GENRE", "COMPOSER", "YEAR", "TRACK", "TRACKNUMBER", "DISC", "DISCNUMBER",
            "UNSYNCEDLYRICS", "UNSYNCED LYRICS", "SYNCEDLYRICS", "METADATA_BLOCK_PICTURE", "COVERART", "COVERARTMIME",
            // What containers say about themselves.
            "MAJOR_BRAND", "MINOR_VERSION", "COMPATIBLE_BRANDS", "HANDLER_NAME", "VENDOR_ID", "CREATION_TIME",
        )
        private val elsewhereStarts = listOf("LYRICS", "REPLAYGAIN_", "ITUN", "COVER ART")

        /** TagLib and FFmpeg call some tags differently; TagLib's names win. */
        private val sameAs = mapOf(
            "PUBLISHER" to "LABEL", "ENCODER" to "ENCODING", "ENCODED_BY" to "ENCODEDBY", "ENCODED-BY" to "ENCODEDBY", "TRACKTOTAL" to "TOTALTRACKS", "DISCTOTAL" to "TOTALDISCS",
            "ALBUM-SORT" to "ALBUMSORT", "ARTIST-SORT" to "ARTISTSORT", "TITLE-SORT" to "TITLESORT", "SORT_ALBUM" to "ALBUMSORT", "SORT_ARTIST" to "ARTISTSORT", "SORT_NAME" to "TITLESORT",
            "TBPM" to "BPM", "TMPO" to "BPM", "TSRC" to "ISRC", "TMOO" to "MOOD", "TKEY" to "INITIALKEY", "TEXT" to "LYRICIST", "TPE4" to "REMIXER", "TMED" to "MEDIA",
            "TIT3" to "SUBTITLE", "TDOR" to "ORIGINALDATE", "GRP1" to "GROUPING",
        )

        /** Rows as they were stored. */
        fun stored(rows: Map<String, String>) = if (rows.isEmpty()) EMPTY else TagSet(TreeMap(rows))

        /** Picks what is worth keeping from everything a file says. Repeated names become one value, joined with " / ". */
        fun from(raw: Iterable<Pair<String, String>>): TagSet {
            val kept = TreeMap<String, MutableList<String>>()
            for ((rawName, rawValue) in raw) {
                var name = rawName.trim().uppercase()
                var value = rawValue.trim('\u0000', ' ', '\r', '\n')
                if (name.startsWith("WM/")) name = name.substring(3)
                name = sameAs[name] ?: name
                // "3/12" holds the album's length as well, which has no column.
                val slash = value.indexOf('/')
                if (slash > 0 && name in setOf("TRACK", "TRACKNUMBER", "DISC", "DISCNUMBER")) {
                    name = if (name.startsWith('T')) "TOTALTRACKS" else "TOTALDISCS"
                    value = value.substring(slash + 1).trim(' ').trimStart('0')
                }
                if (name.isEmpty() || name.length > 60 || value.isEmpty() || '\uFFFD' in value || name in elsewhere || elsewhereStarts.any { name.startsWith(it) }) continue
                if (name == "DATE" && value.length <= 4) continue // the year has its own column
                value = value.take(LONGEST_VALUE)
                kept.getOrPut(name) { ArrayList() }.let { if (value !in it) it.add(value) }
            }
            return if (kept.isEmpty()) EMPTY else TagSet(TreeMap<String, String>().apply { for ((k, v) in kept.entries.take(MOST)) put(k, v.joinToString(" / ")) })
        }
    }
}
