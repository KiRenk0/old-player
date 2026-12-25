package com.oldplayer.core.library

import java.util.Calendar

data class YearReportData(
    val year: Int, val totalPlays: Int, val totalMs: Long, val uniqueTracks: Int, val uniqueArtists: Int,
    val monthlyPlays: IntArray, val topArtists: List<PlayStat>, val topSongs: List<PlayStat>,
    val topAlbums: List<PlayStat>, val topGenre: String, val availableYears: List<Int>,
)

object YearReport {
    fun build(db: LibraryDb, year: Int): YearReportData {
        val cal = Calendar.getInstance()
        cal.set(year, Calendar.JANUARY, 1, 0, 0, 0)
        cal.set(Calendar.MILLISECOND, 0)
        val start = cal.timeInMillis
        cal.set(year + 1, Calendar.JANUARY, 1, 0, 0, 0)
        val end = cal.timeInMillis

        val history = db.historyBetween(start, end)
        val tracks = db.allTracks().associateBy { it.id }
        val years = db.availableYears().toMutableList().apply { if (year !in this) add(0, year) }

        val monthly = IntArray(12)
        val artists = HashMap<String, Pair<Int, Long>>()
        val songs = HashMap<String, Pair<Int, Long>>()
        val albums = HashMap<String, Pair<Int, Long>>()
        val genres = HashMap<String, Int>()
        val uniqueTracks = HashSet<Long>()
        var totalMs = 0L

        fun add(map: HashMap<String, Pair<Int, Long>>, key: String, ms: Long) {
            if (key.isBlank()) return
            val cur = map[key] ?: (0 to 0L)
            map[key] = (cur.first + 1) to (cur.second + ms)
        }

        for (h in history) {
            cal.timeInMillis = h.playedAt
            val m = cal.get(Calendar.MONTH)
            if (m in 0..11) monthly[m]++
            totalMs += h.listenedMs
            uniqueTracks.add(h.trackId)
            val t = tracks[h.trackId] ?: continue
            add(artists, t.displayArtist, h.listenedMs)
            add(songs, t.displayTitle, h.listenedMs)
            add(albums, t.album, h.listenedMs)
            if (t.genre.isNotBlank()) genres[t.genre] = (genres[t.genre] ?: 0) + 1
        }

        fun top(map: HashMap<String, Pair<Int, Long>>) = map.entries
            .sortedWith(compareByDescending<Map.Entry<String, Pair<Int, Long>>> { it.value.first }.thenByDescending { it.value.second })
            .take(5).map { PlayStat(it.key, it.value.first, it.value.second) }

        val topGenre = genres.maxByOrNull { it.value }?.key ?: ""
        return YearReportData(year, history.size, totalMs, uniqueTracks.size, artists.size,
            monthly, top(artists), top(songs), top(albums), topGenre, years)
    }
}
