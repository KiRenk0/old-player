package com.oldplayer.core.library

import java.util.Calendar

enum class StatsRange { Days7, Days30, Days90, ThisYear, All }

data class LocalStatsSnapshot(
    val range: StatsRange,
    val periodPlays: Int,
    val periodMs: Long,
    val uniqueTracks: Int,
    val uniqueArtists: Int,
    val activeDays: Int,
    val allTimePlays: Int,
    val allTimeMs: Long,
    val topArtists: List<PlayStat>,
    val topSongs: List<PlayStat>,
    val topAlbums: List<PlayStat>,
    val topGenres: List<PlayStat>,
)

object LocalStats {
    private const val DAY_MS = 86_400_000L

    fun since(range: StatsRange, nowMs: Long = System.currentTimeMillis()): Long = when (range) {
        StatsRange.Days7 -> nowMs - 7 * DAY_MS
        StatsRange.Days30 -> nowMs - 30 * DAY_MS
        StatsRange.Days90 -> nowMs - 90 * DAY_MS
        StatsRange.ThisYear -> Calendar.getInstance().apply {
            timeInMillis = nowMs
            set(Calendar.MONTH, Calendar.JANUARY)
            set(Calendar.DAY_OF_MONTH, 1)
            set(Calendar.HOUR_OF_DAY, 0)
            set(Calendar.MINUTE, 0)
            set(Calendar.SECOND, 0)
            set(Calendar.MILLISECOND, 0)
        }.timeInMillis
        StatsRange.All -> Long.MIN_VALUE
    }

    fun summarize(
        tracks: List<Track>,
        allHistory: List<HistoryRow>,
        range: StatsRange,
        nowMs: Long = System.currentTimeMillis(),
        limit: Int = 10,
    ): LocalStatsSnapshot {
        val sinceMs = since(range, nowMs)
        val byId = tracks.associateBy { it.id }
        val cal = Calendar.getInstance()

        var allTimeMs = 0L
        var periodMs = 0L
        var periodPlays = 0
        val uniqueTracks = HashSet<Long>()
        val uniqueArtists = HashSet<String>()
        val activeDays = HashSet<Int>()
        val artists = HashMap<String, Pair<Int, Long>>()
        val songs = HashMap<String, Pair<Int, Long>>()
        val albums = HashMap<String, Pair<Int, Long>>()
        val genres = HashMap<String, Pair<Int, Long>>()

        fun add(map: HashMap<String, Pair<Int, Long>>, key: String, ms: Long) {
            if (key.isBlank()) return
            val cur = map[key] ?: (0 to 0L)
            map[key] = (cur.first + 1) to (cur.second + ms)
        }

        for (h in allHistory) {
            allTimeMs += h.listenedMs
            if (h.playedAt < sinceMs) continue
            periodPlays++
            periodMs += h.listenedMs
            uniqueTracks.add(h.trackId)
            cal.timeInMillis = h.playedAt
            activeDays.add(cal.get(Calendar.YEAR) * 10000 + (cal.get(Calendar.MONTH) + 1) * 100 + cal.get(Calendar.DAY_OF_MONTH))
            val t = byId[h.trackId] ?: continue
            if (t.artist.isNotBlank()) uniqueArtists.add(t.artist.lowercase())
            add(artists, t.artist, h.listenedMs)
            add(songs, t.title.ifEmpty { t.displayTitle }, h.listenedMs)
            add(albums, t.album, h.listenedMs)
            add(genres, t.genre, h.listenedMs)
        }

        val capped = maxOf(1, limit)
        fun top(map: HashMap<String, Pair<Int, Long>>) = map.entries
            .sortedWith(compareByDescending<Map.Entry<String, Pair<Int, Long>>> { it.value.first }
                .thenByDescending { it.value.second }
                .thenBy { it.key.lowercase() })
            .take(capped)
            .map { PlayStat(it.key, it.value.first, it.value.second) }

        return LocalStatsSnapshot(
            range = range,
            periodPlays = periodPlays,
            periodMs = periodMs,
            uniqueTracks = uniqueTracks.size,
            uniqueArtists = uniqueArtists.size,
            activeDays = activeDays.size,
            allTimePlays = allHistory.size,
            allTimeMs = allTimeMs,
            topArtists = top(artists),
            topSongs = top(songs),
            topAlbums = top(albums),
            topGenres = top(genres),
        )
    }

    fun build(db: LibraryDb, range: StatsRange, nowMs: Long = System.currentTimeMillis(), limit: Int = 10): LocalStatsSnapshot =
        summarize(db.allTracks(), db.allHistory(), range, nowMs, limit)
}
