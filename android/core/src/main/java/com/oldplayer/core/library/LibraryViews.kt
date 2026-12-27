package com.oldplayer.core.library

import com.oldplayer.core.t

/** How the listener wants the library shown. It only hides and groups: ratings and play counts of hidden songs stay. The same as LibraryViews.cs. */
data class LibraryRules(
    /** What stands between two artists, such as "&" or "feat.". Names are left whole when empty. */
    val artistSeparators: List<String> = emptyList(),
    /** Names that hold a separator but are one artist, such as "Simon & Garfunkel". */
    val artistExceptions: List<String> = emptyList(),
    /** Whether "Rock / Pop" is listed under both. */
    val splitGenres: Boolean = false,
    val excludedFolders: List<String> = emptyList(),
    /** Songs shorter than this are not shown; 0 shows all. */
    val shortestSeconds: Int = 0,
) {
    private val excluded = excludedFolders.map { it.replace('\\', '/').trimEnd('/').lowercase() }.filter { it.isNotEmpty() }.map { "$it/" }

    fun shows(t: Track) = !(t.durationMs > 0 && t.durationMs < shortestSeconds * 1000L) && !excludes(t.uri)

    fun excludes(uri: String): Boolean {
        if (excluded.isEmpty()) return false
        val path = LibraryViews.pathOf(uri).lowercase()
        return excluded.any { path.startsWith(it) }
    }

    /** The artists named in one tag, in order and without repeats. */
    fun split(names: String): List<String> {
        val whole = if (names.isEmpty()) emptyList() else listOf(names)
        if (artistSeparators.isEmpty()) return whole
        val parts = ArrayList<String>()
        fun add(text: String) {
            var part = text.trim(' ')
            // "A (feat. B)" leaves half a pair of brackets on each side.
            while (part.isNotEmpty() && (part.last() == '(' || part.last() == '[' || part.last() == ')' && '(' !in part || part.last() == ']' && '[' !in part)) part = part.dropLast(1).trimEnd(' ')
            if (part.isNotEmpty() && parts.none { it.lowercase() == part.lowercase() }) parts.add(part)
        }
        var start = 0
        var i = 0
        while (i < names.length) {
            val one = longestAt(names, i, artistExceptions)
            if (one > 0) { i += one; continue }
            val gap = longestAt(names, i, artistSeparators)
            if (gap > 0) { add(names.substring(start, i)); i += gap; start = i; continue }
            i++
        }
        add(names.substring(start))
        return parts.ifEmpty { whole }
    }

    /** Words only count where a word begins and ends: "ft" must not cut "Daft Punk". */
    private fun longestAt(s: String, at: Int, words: List<String>): Int {
        var longest = 0
        for (w in words) {
            val end = at + w.length
            if (w.length <= longest || end > s.length || s.substring(at, end).lowercase() != w.lowercase()) continue
            if (w.first().isLetterOrDigit() && at > 0 && s[at - 1].isLetterOrDigit()) continue
            if (w.last().isLetterOrDigit() && end < s.length && s[end].isLetterOrDigit()) continue
            longest = w.length
        }
        return longest
    }

    companion object {
        val NONE = LibraryRules()
        /** Offered when splitting is switched on. */
        val usualSeparators = listOf(" / ", ";", "、", "&", "feat.", "ft.")
    }
}

enum class Facet {
    Artist, AlbumArtist, Album, Genre, Composer, Year, Decade, Format;

    val title get() = when (this) {
        Artist -> t("艺术家", "Artist"); AlbumArtist -> t("专辑艺术家", "Album artist"); Album -> t("专辑", "Album"); Genre -> t("流派", "Genre")
        Composer -> t("作曲", "Composer"); Year -> t("年份", "Year"); Decade -> t("年代", "Decade"); Format -> t("格式", "Format")
    }

    fun titleOf(key: String) = if (key.isNotEmpty()) (if (this == Decade) t("$key 年代", "${key}s") else key) else when (this) {
        Artist, AlbumArtist -> t("未知艺术家", "Unknown artist"); Album -> t("未知专辑", "Unknown album"); Genre -> t("未知流派", "Unknown genre")
        Composer -> t("未知作曲", "Unknown composer"); Format -> t("未知格式", "Unknown format"); Year, Decade -> t("未知年份", "Unknown year")
    }
}

/** Songs that share a value. The key is empty for songs that have none. */
data class FacetGroup(val key: String, val tracks: List<Track>)

/** The ways to look at the library. shared/testdata/views.json holds the answers all three ports must give. */
object LibraryViews {
    /** Where a song is, in a form a listener can read: documents the system hands out hide their path. */
    fun pathOf(uri: String): String {
        if (!uri.startsWith("content:")) return uri.replace('\\', '/')
        val id = java.net.URLDecoder.decode(uri.substringAfterLast("/document/").replace("+", "%2B"), "UTF-8")
        return LibraryScanner.pathOf(id) ?: id
    }

    fun valuesOf(t: Track, facet: Facet, rules: LibraryRules): List<String> = when (facet) {
        // Whole names go by the album's artist, as the artist list always has.
        Facet.Artist -> if (rules.artistSeparators.isEmpty()) listOf(t.albumArtist.ifEmpty { t.artist }) else rules.split(t.artist.ifEmpty { t.albumArtist })
        Facet.AlbumArtist -> listOf(t.albumArtist.ifEmpty { t.artist })
        Facet.Album -> listOf(t.album)
        Facet.Genre -> if (rules.splitGenres) t.genre.split(" / ").filter { it.isNotEmpty() } else listOf(t.genre)
        Facet.Composer -> rules.split(t.composer)
        Facet.Year -> listOf(if (t.year > 0) t.year.toString() else "")
        Facet.Decade -> listOf(if (t.year > 0) (t.year / 10 * 10).toString() else "")
        Facet.Format -> listOf(t.codec)
    }.ifEmpty { listOf("") }

    /** In order of name, songs without a value last. A song with several values is in several groups. */
    fun group(tracks: Iterable<Track>, facet: Facet, rules: LibraryRules, order: Comparator<String> = String.CASE_INSENSITIVE_ORDER): List<FacetGroup> {
        val map = LinkedHashMap<String, Pair<String, MutableList<Track>>>()
        for (t in tracks) for (value in valuesOf(t, facet, rules)) map.getOrPut(value.lowercase()) { value to ArrayList() }.second.add(t)
        return map.values.map { FacetGroup(it.first, it.second) }.sortedWith(compareBy<FacetGroup> { it.key.isEmpty() }.thenBy(order) { it.key })
    }

    /** Songs that have one of the chosen values in every facet where something is chosen. */
    fun narrow(tracks: Iterable<Track>, chosen: Map<Facet, Collection<String>>, rules: LibraryRules): List<Track> {
        val wanted = chosen.filterValues { it.isNotEmpty() }.mapValues { (_, v) -> v.mapTo(HashSet()) { it.lowercase() } }
        return tracks.filter { t -> wanted.all { (facet, keys) -> valuesOf(t, facet, rules).any { it.lowercase() in keys } } }
    }
}

/** A folder with songs somewhere below it. */
class FolderNode private constructor(name: String, val path: String) {
    var name = name; private set
    var folders: List<FolderNode> = ArrayList(); private set
    val tracks: List<Track> = ArrayList()
    val allTracks: List<Track> get() = folders.flatMap { it.allTracks } + tracks

    private fun fold(): FolderNode {
        var at = this
        var whole = name
        while (at.tracks.isEmpty() && at.folders.size == 1) { at = at.folders[0]; whole += "/" + at.name }
        at.name = whole
        return at
    }

    private fun sort(order: Comparator<String>) {
        folders = folders.sortedWith(compareBy(order) { it.name })
        folders.forEach { it.sort(order) }
    }

    companion object {
        /** The top holds no name; folders above the first one that matters are folded into its name. */
        fun tree(tracks: Iterable<Track>, order: Comparator<String> = String.CASE_INSENSITIVE_ORDER): FolderNode {
            val top = FolderNode("", "")
            for (t in tracks) {
                val path = LibraryViews.pathOf(t.uri)
                var at = top
                // The server's id belongs to the first step of src://id/…
                var slash = path.indexOf('/', if (path.startsWith("src://")) 6 else if (path.startsWith('/')) 1 else 0)
                while (slash >= 0) {
                    val name = path.substring(if (at.path.isEmpty()) 0 else at.path.length + 1, slash)
                    val here = at.folders as MutableList
                    at = here.firstOrNull { it.name.equals(name, true) } ?: FolderNode(name, path.substring(0, slash)).also { here.add(it) }
                    slash = path.indexOf('/', slash + 1)
                }
                (at.tracks as MutableList).add(t)
            }
            top.folders = top.folders.map { it.fold() }
            top.sort(order)
            return top
        }
    }
}
