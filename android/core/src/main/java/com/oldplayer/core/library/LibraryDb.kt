package com.oldplayer.core.library

import android.content.ContentValues
import android.content.Context
import android.database.Cursor
import android.database.sqlite.SQLiteDatabase
import android.database.sqlite.SQLiteOpenHelper

/** The same tables as windows/OldPlayer.Core/Library/LibraryDb.cs. Call from worker threads. */
class LibraryDb(context: Context, name: String? = "library.db") : SQLiteOpenHelper(context, name, null, 5) {
    init { setWriteAheadLoggingEnabled(true) }

    override fun onConfigure(db: SQLiteDatabase) = db.setForeignKeyConstraintsEnabled(true)
    override fun onUpgrade(db: SQLiteDatabase, from: Int, to: Int) {
        if (from < 2) db.execSQL("ALTER TABLE tracks ADD COLUMN lyric_offset_ms INTEGER NOT NULL DEFAULT 0")
        if (from < 3) db.execSQL("CREATE TABLE IF NOT EXISTS smart_playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, rules_json TEXT NOT NULL, created_at INTEGER NOT NULL)")
        if (from < 4) {
            db.execSQL("ALTER TABLE tracks ADD COLUMN first_played_at INTEGER")
            db.execSQL("ALTER TABLE tracks ADD COLUMN skip_count INTEGER NOT NULL DEFAULT 0")
            db.execSQL("ALTER TABLE tracks ADD COLUMN resume_ms INTEGER NOT NULL DEFAULT 0")
            version4Tables(db)
            for (table in listOf("playlists", "smart_playlists")) db.execSQL("ALTER TABLE $table ADD COLUMN folder_id INTEGER REFERENCES playlist_folders(id) ON DELETE SET NULL")
            db.execSQL("UPDATE tracks SET first_played_at=(SELECT MIN(played_at) FROM history WHERE track_id=tracks.id)")
            // Files on this device are read once more at the next scan, for the tags that had no place until now.
            db.execSQL("UPDATE tracks SET size=0, modified_at=0 WHERE uri NOT LIKE 'src://%'")
        }
        if (from < 5) ownLyrics(db)
    }

    private fun ownLyrics(db: SQLiteDatabase) = db.execSQL("CREATE TABLE own_lyrics(track_id INTEGER PRIMARY KEY REFERENCES tracks(id) ON DELETE CASCADE, text TEXT NOT NULL, saved_at INTEGER NOT NULL)")

    private fun version4Tables(db: SQLiteDatabase) {
        db.execSQL("""CREATE TABLE track_tags(
            track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE, name TEXT NOT NULL, value TEXT NOT NULL,
            PRIMARY KEY(track_id, name)) WITHOUT ROWID""")
        db.execSQL("CREATE TABLE playlist_folders(id INTEGER PRIMARY KEY, name TEXT NOT NULL)")
        db.execSQL("""CREATE TABLE bookmarks(
            id INTEGER PRIMARY KEY, track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE,
            position_ms INTEGER NOT NULL, name TEXT NOT NULL, created_at INTEGER NOT NULL)""")
        db.execSQL("""CREATE TABLE queues(
            id INTEGER PRIMARY KEY, name TEXT NOT NULL, track_ids TEXT NOT NULL, current_index INTEGER NOT NULL,
            position_ms INTEGER NOT NULL, updated_at INTEGER NOT NULL)""")
    }
    override fun onCreate(db: SQLiteDatabase) {
        db.execSQL("""CREATE TABLE tracks(
            id INTEGER PRIMARY KEY, uri TEXT NOT NULL, title TEXT NOT NULL, artist TEXT NOT NULL, album TEXT NOT NULL,
            album_artist TEXT NOT NULL, genre TEXT NOT NULL, composer TEXT NOT NULL, year INTEGER NOT NULL,
            track_no INTEGER NOT NULL, disc_no INTEGER NOT NULL, duration_ms INTEGER NOT NULL, codec TEXT NOT NULL,
            sample_rate INTEGER NOT NULL, bit_depth INTEGER NOT NULL, channels INTEGER NOT NULL, bit_rate INTEGER NOT NULL,
            cue_start_ms INTEGER NOT NULL, cue_end_ms INTEGER, track_gain REAL, track_peak REAL, album_gain REAL,
            album_peak REAL, size INTEGER NOT NULL, modified_at INTEGER NOT NULL, added_at INTEGER NOT NULL,
            play_count INTEGER NOT NULL DEFAULT 0, last_played_at INTEGER, rating INTEGER NOT NULL DEFAULT 0,
            lyric_offset_ms INTEGER NOT NULL DEFAULT 0, first_played_at INTEGER, skip_count INTEGER NOT NULL DEFAULT 0,
            resume_ms INTEGER NOT NULL DEFAULT 0,
            UNIQUE(uri, cue_start_ms))""")
        version4Tables(db)
        ownLyrics(db)
        db.execSQL("CREATE TABLE playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, created_at INTEGER NOT NULL, folder_id INTEGER REFERENCES playlist_folders(id) ON DELETE SET NULL)")
        db.execSQL("""CREATE TABLE smart_playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, rules_json TEXT NOT NULL, created_at INTEGER NOT NULL,
            folder_id INTEGER REFERENCES playlist_folders(id) ON DELETE SET NULL)""")
        db.execSQL("""CREATE TABLE playlist_items(
            playlist_id INTEGER NOT NULL REFERENCES playlists(id) ON DELETE CASCADE, position INTEGER NOT NULL,
            track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE, PRIMARY KEY(playlist_id, position))""")
        db.execSQL("""CREATE TABLE history(
            id INTEGER PRIMARY KEY, track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE,
            played_at INTEGER NOT NULL, listened_ms INTEGER NOT NULL)""")
        db.execSQL("CREATE INDEX history_time ON history(played_at)")
    }

    private val now get() = System.currentTimeMillis()

    private inline fun <T> transaction(body: (SQLiteDatabase) -> T): T {
        val db = writableDatabase
        db.beginTransaction()
        try { return body(db).also { db.setTransactionSuccessful() } } finally { db.endTransaction() }
    }

    private fun tracks(sql: String, vararg args: String): List<Track> = readableDatabase.rawQuery(sql, args).use { c ->
        val at = HashMap<String, Int>()
        for (i in 0 until c.columnCount) at.putIfAbsent(c.getColumnName(i), i)
        fun s(n: String) = c.getString(at[n]!!)
        fun i(n: String) = c.getInt(at[n]!!)
        fun l(n: String) = c.getLong(at[n]!!)
        fun d(n: String) = at[n]!!.let { if (c.isNull(it)) null else c.getDouble(it) }
        fun ln(n: String) = at[n]!!.let { if (c.isNull(it)) null else c.getLong(it) }
        c.rows {
            Track(l("id"), s("uri"), s("title"), s("artist"), s("album"), s("album_artist"), s("genre"), s("composer"), i("year"), i("track_no"),
                i("disc_no"), l("duration_ms"), s("codec"), i("sample_rate"), i("bit_depth"), i("channels"), i("bit_rate"), l("cue_start_ms"),
                ln("cue_end_ms"), d("track_gain"), d("track_peak"), d("album_gain"), d("album_peak"), l("size"), l("modified_at"), l("added_at"),
                i("play_count"), ln("last_played_at"), i("rating"), i("lyric_offset_ms"), ln("first_played_at"), i("skip_count"), l("resume_ms"))
        }
    }.let { all ->
        val tags = tagsOf(all.mapTo(HashSet()) { it.id })
        if (tags.isEmpty()) all else all.map { t -> tags[t.id]?.let { t.copy(tags = it) } ?: t }
    }

    /** A short list does not need everybody's tags. */
    private fun tagsOf(ids: Set<Long>): Map<Long, TagSet> {
        val map = HashMap<Long, HashMap<String, String>>()
        readableDatabase.rawQuery("SELECT track_id, name, value FROM track_tags" + if (ids.size <= 500) " WHERE track_id IN (${ids.joinToString(",")})" else "", null)
            .use { c -> while (c.moveToNext()) map.getOrPut(c.getLong(0)) { HashMap() }[c.getString(1)] = c.getString(2) }
        return map.mapValues { TagSet.stored(it.value) }
    }

    private inline fun <T> Cursor.rows(read: (Cursor) -> T): List<T> { val all = ArrayList<T>(count); while (moveToNext()) all.add(read(this)); return all }

    private fun Cursor.longOrNull(i: Int) = if (isNull(i)) null else getLong(i)

    fun allTracks() = tracks("SELECT * FROM tracks")

    /** uri -> (size, modified time) so a rescan can skip files that have not changed. */
    fun fingerprints(): Map<String, Pair<Long, Long>> =
        readableDatabase.rawQuery("SELECT uri, size, modified_at FROM tracks GROUP BY uri", null).use { c -> c.rows { it.getString(0) to (it.getLong(1) to it.getLong(2)) }.toMap() }

    /**
     * Replaces what is known about the given files. Existing rows keep their id, play count and rating; rows for CUE
     * positions that no longer exist are removed. (Old Androids have an SQLite without UPSERT.)
     */
    fun upsert(all: List<Track>) = transaction { db ->
        for ((uri, parts) in all.groupBy { it.uri })
            db.delete("tracks", "uri=? AND cue_start_ms NOT IN (${parts.joinToString(",") { it.cueStartMs.toString() }})", arrayOf(uri))
        for (t in all) {
            val v = ContentValues().apply {
                put("uri", t.uri); put("title", t.title); put("artist", t.artist); put("album", t.album); put("album_artist", t.albumArtist)
                put("genre", t.genre); put("composer", t.composer); put("year", t.year); put("track_no", t.trackNo); put("disc_no", t.discNo)
                put("duration_ms", t.durationMs); put("codec", t.codec); put("sample_rate", t.sampleRate); put("bit_depth", t.bitDepth)
                put("channels", t.channels); put("bit_rate", t.bitRate); put("cue_start_ms", t.cueStartMs); put("cue_end_ms", t.cueEndMs)
                // A gain measured here survives a rescan of a file that carries none.
                t.trackGain?.let { put("track_gain", it) }; t.trackPeak?.let { put("track_peak", it) }
                t.albumGain?.let { put("album_gain", it) }; t.albumPeak?.let { put("album_peak", it) }
                put("size", t.size); put("modified_at", t.modifiedAt)
            }
            if (db.update("tracks", v, "uri=? AND cue_start_ms=?", arrayOf(t.uri, t.cueStartMs.toString())) == 0) {
                v.put("added_at", now)
                db.insertOrThrow("tracks", null, v)
            }
            val id = db.rawQuery("SELECT id FROM tracks WHERE uri=? AND cue_start_ms=?", arrayOf(t.uri, t.cueStartMs.toString())).use { it.moveToFirst(); it.getLong(0) }
            db.delete("track_tags", "track_id=?", arrayOf(id.toString()))
            for ((name, value) in t.tags.items) db.execSQL("INSERT INTO track_tags VALUES(?,?,?)", arrayOf<Any>(id, name, value))
        }
    }

    fun remove(uris: Collection<String>) = transaction { db -> for (u in uris) db.delete("tracks", "uri=?", arrayOf(u)) }

    fun setGain(id: Long, gain: Double, peak: Double) = writableDatabase.execSQL("UPDATE tracks SET track_gain=?, track_peak=? WHERE id=?", arrayOf<Any>(gain, peak, id))
    fun setAlbumGain(ids: List<Long>, gain: Double, peak: Double) =
        transaction { db -> for (id in ids) db.execSQL("UPDATE tracks SET album_gain=?, album_peak=? WHERE id=?", arrayOf<Any>(gain, peak, id)) }
    /** A file moved; its history, rating and playlists stay with it. */
    fun rename(from: String, to: String) = writableDatabase.execSQL("UPDATE OR REPLACE tracks SET uri=? WHERE uri=?", arrayOf(to, from))
    fun setRating(id: Long, rating: Int) = writableDatabase.execSQL("UPDATE tracks SET rating=? WHERE id=?", arrayOf<Any>(rating.coerceIn(0, 5), id))
    fun setLyricOffset(id: Long, offsetMs: Int) = writableDatabase.execSQL("UPDATE tracks SET lyric_offset_ms=? WHERE id=?", arrayOf<Any>(offsetMs, id))

    /** Where a song was left, 0 for its beginning. */
    fun resumeOf(id: Long): Long = readableDatabase.rawQuery("SELECT resume_ms FROM tracks WHERE id=?", arrayOf(id.toString())).use { if (it.moveToFirst()) it.getLong(0) else 0L }
    fun setResume(id: Long, positionMs: Long) = writableDatabase.execSQL("UPDATE tracks SET resume_ms=? WHERE id=?", arrayOf<Any>(maxOf(0, positionMs), id))
    fun recordSkip(id: Long) = writableDatabase.execSQL("UPDATE tracks SET skip_count=skip_count+1 WHERE id=?", arrayOf<Any>(id))

    fun restoreTrackMeta(id: Long, rating: Int?, playCount: Int?, lastPlayedAt: Long?, lyricOffsetMs: Int?, firstPlayedAt: Long? = null, skipCount: Int = 0, resumeMs: Long = 0) {
        writableDatabase.execSQL(
            """UPDATE tracks SET
                rating = CASE WHEN ? > 0 THEN ? ELSE rating END,
                play_count = MAX(play_count, ?),
                last_played_at = CASE WHEN ? IS NULL THEN last_played_at WHEN last_played_at IS NULL THEN ? ELSE MAX(last_played_at, ?) END,
                lyric_offset_ms = CASE WHEN ? <> 0 THEN ? ELSE lyric_offset_ms END,
                first_played_at = CASE WHEN ? IS NULL THEN first_played_at WHEN first_played_at IS NULL THEN ? ELSE MIN(first_played_at, ?) END,
                skip_count = MAX(skip_count, ?),
                resume_ms = CASE WHEN resume_ms = 0 THEN ? ELSE resume_ms END
               WHERE id = ?""",
            arrayOf<Any?>(rating ?: 0, rating ?: 0, playCount ?: 0, lastPlayedAt, lastPlayedAt, lastPlayedAt, lyricOffsetMs ?: 0, lyricOffsetMs ?: 0,
                firstPlayedAt, firstPlayedAt, firstPlayedAt, skipCount, resumeMs, id),
        )
    }

    // ---- history -------------------------------------------------------------------------------

    fun recordPlay(id: Long, listenedMs: Long) = transaction { db ->
        db.execSQL("INSERT INTO history(track_id,played_at,listened_ms) SELECT ?1,?2,?3 WHERE EXISTS(SELECT 1 FROM tracks WHERE id=?1)", arrayOf<Any>(id, now, listenedMs))
        db.execSQL("UPDATE tracks SET play_count=play_count+1, last_played_at=?, first_played_at=COALESCE(first_played_at,?) WHERE id=?", arrayOf<Any>(now, now, id))
    }

    fun recent(limit: Int): List<Track> =
        tracks("SELECT t.* FROM (SELECT track_id, MAX(played_at) p FROM history GROUP BY track_id) h JOIN tracks t ON t.id=h.track_id ORDER BY h.p DESC LIMIT $limit")

    /** Top artists, albums or titles since a moment in time. */
    fun topPlayed(column: String, since: Long, limit: Int): List<PlayStat> {
        require(column in setOf("artist", "album", "title", "genre"))
        return readableDatabase.rawQuery("SELECT t.$column, COUNT(*), SUM(h.listened_ms) FROM history h JOIN tracks t ON t.id=h.track_id " +
            "WHERE h.played_at >= $since AND t.$column <> '' GROUP BY t.$column ORDER BY 2 DESC, 3 DESC LIMIT $limit", null)
            .use { c -> c.rows { PlayStat(it.getString(0), it.getInt(1), it.getLong(2)) } }
    }

    fun totals(since: Long): Pair<Int, Long> = readableDatabase.rawQuery("SELECT COUNT(*), COALESCE(SUM(listened_ms),0) FROM history WHERE played_at >= $since", null)
        .use { it.moveToFirst(); it.getInt(0) to it.getLong(1) }

    fun allHistory(): List<HistoryRow> = readableDatabase.rawQuery("SELECT track_id, played_at, listened_ms FROM history ORDER BY played_at ASC", null)
        .use { c -> c.rows { HistoryRow(it.getLong(0), it.getLong(1), it.getLong(2)) } }

    fun historyBetween(fromMs: Long, toMs: Long): List<HistoryRow> =
        readableDatabase.rawQuery("SELECT track_id, played_at, listened_ms FROM history WHERE played_at >= ? AND played_at < ? ORDER BY played_at ASC", arrayOf(fromMs.toString(), toMs.toString()))
            .use { c -> c.rows { HistoryRow(it.getLong(0), it.getLong(1), it.getLong(2)) } }

    fun availableYears(): List<Int> {
        val cal = java.util.Calendar.getInstance()
        return readableDatabase.rawQuery("SELECT played_at FROM history ORDER BY played_at DESC", null).use { c ->
            val years = java.util.TreeSet<Int>(compareByDescending { it })
            while (c.moveToNext()) { cal.timeInMillis = c.getLong(0); years.add(cal.get(java.util.Calendar.YEAR)) }
            years.toList()
        }
    }

    fun importHistory(rows: List<HistoryRow>): Int = transaction { db ->
        var added = 0
        for (h in rows) {
            val exists = db.rawQuery("SELECT 1 FROM tracks WHERE id=?", arrayOf(h.trackId.toString())).use { it.moveToFirst() }
            if (!exists) continue
            val dup = db.rawQuery("SELECT 1 FROM history WHERE track_id=? AND played_at=?", arrayOf(h.trackId.toString(), h.playedAt.toString())).use { it.moveToFirst() }
            if (dup) continue
            db.insert("history", null, ContentValues().apply { put("track_id", h.trackId); put("played_at", h.playedAt); put("listened_ms", h.listenedMs) })
            added++
        }
        added
    }

    // ---- smart playlists -----------------------------------------------------------------------

    fun smartPlaylists(): List<SmartPlaylist> = readableDatabase.rawQuery("SELECT id, name, rules_json, created_at, folder_id FROM smart_playlists ORDER BY name", null)
        .use { c -> c.rows { SmartPlaylist(it.getLong(0), it.getString(1), it.getString(2), it.getLong(3), it.longOrNull(4)) } }

    fun createSmartPlaylist(name: String, rulesJson: String, createdAt: Long = now) =
        writableDatabase.insertOrThrow("smart_playlists", null, ContentValues().apply { put("name", name); put("rules_json", rulesJson); put("created_at", createdAt) })

    fun updateSmartPlaylist(id: Long, name: String, rulesJson: String) =
        writableDatabase.execSQL("UPDATE smart_playlists SET name=?, rules_json=? WHERE id=?", arrayOf<Any>(name, rulesJson, id))

    fun deleteSmartPlaylist(id: Long) = writableDatabase.execSQL("DELETE FROM smart_playlists WHERE id=?", arrayOf<Any>(id))

    // ---- playlists -----------------------------------------------------------------------------

    fun playlists(): List<Playlist> = readableDatabase.rawQuery(
        "SELECT p.id, p.name, COUNT(i.track_id), p.folder_id FROM playlists p LEFT JOIN playlist_items i ON i.playlist_id=p.id GROUP BY p.id ORDER BY p.name", null)
        .use { c -> c.rows { Playlist(it.getLong(0), it.getString(1), it.getInt(2), it.longOrNull(3)) } }

    fun createPlaylist(name: String) = writableDatabase.insertOrThrow("playlists", null, ContentValues().apply { put("name", name); put("created_at", now) })
    fun renamePlaylist(id: Long, name: String) = writableDatabase.execSQL("UPDATE playlists SET name=? WHERE id=?", arrayOf<Any>(name, id))
    fun deletePlaylist(id: Long) = writableDatabase.execSQL("DELETE FROM playlists WHERE id=?", arrayOf<Any>(id))
    fun playlistTracks(id: Long) = tracks("SELECT t.* FROM playlist_items i JOIN tracks t ON t.id=i.track_id WHERE i.playlist_id=? ORDER BY i.position", id.toString())
    fun setPlaylist(id: Long, trackIds: List<Long>) = transaction { db ->
        db.delete("playlist_items", "playlist_id=?", arrayOf(id.toString()))
        trackIds.forEachIndexed { i, t -> db.execSQL("INSERT INTO playlist_items VALUES(?,?,?)", arrayOf<Any>(id, i, t)) }
    }
    fun addToPlaylist(id: Long, trackIds: List<Long>) = setPlaylist(id, playlistTracks(id).map { it.id } + trackIds)

    // ---- playlist folders ----------------------------------------------------------------------

    fun playlistFolders(): List<PlaylistFolder> = readableDatabase.rawQuery("SELECT id, name FROM playlist_folders ORDER BY name", null)
        .use { c -> c.rows { PlaylistFolder(it.getLong(0), it.getString(1)) } }
    fun createPlaylistFolder(name: String) = writableDatabase.insertOrThrow("playlist_folders", null, ContentValues().apply { put("name", name) })
    fun renamePlaylistFolder(id: Long, name: String) = writableDatabase.execSQL("UPDATE playlist_folders SET name=? WHERE id=?", arrayOf<Any>(name, id))
    /** The playlists in it stay, outside any folder. */
    fun deletePlaylistFolder(id: Long) = writableDatabase.execSQL("DELETE FROM playlist_folders WHERE id=?", arrayOf<Any>(id))
    fun movePlaylist(id: Long, smart: Boolean, folder: Long?) =
        writableDatabase.execSQL("UPDATE ${if (smart) "smart_playlists" else "playlists"} SET folder_id=? WHERE id=?", arrayOf<Any?>(folder, id))

    // ---- bookmarks -----------------------------------------------------------------------------

    fun bookmarks(trackId: Long? = null): List<Bookmark> =
        readableDatabase.rawQuery("SELECT id, track_id, position_ms, name, created_at FROM bookmarks ${if (trackId != null) "WHERE track_id=$trackId" else ""} ORDER BY track_id, position_ms", null)
            .use { c -> c.rows { Bookmark(it.getLong(0), it.getLong(1), it.getLong(2), it.getString(3), it.getLong(4)) } }

    /** One mark for each place in a song; adding it again renames it. */
    fun addBookmark(trackId: Long, positionMs: Long, name: String, createdAt: Long = now) = transaction { db ->
        db.execSQL("DELETE FROM bookmarks WHERE track_id=? AND position_ms=?", arrayOf<Any>(trackId, positionMs))
        db.execSQL("INSERT INTO bookmarks(track_id,position_ms,name,created_at) SELECT id,?,?,? FROM tracks WHERE id=?", arrayOf<Any>(positionMs, name, createdAt, trackId))
    }
    fun deleteBookmark(id: Long) = writableDatabase.execSQL("DELETE FROM bookmarks WHERE id=?", arrayOf<Any>(id))

    // ---- lyrics the listener edited ------------------------------------------------------------

    fun ownLyrics(trackId: Long): String? = readableDatabase.rawQuery("SELECT text FROM own_lyrics WHERE track_id=?", arrayOf("$trackId")).use { if (it.moveToFirst()) it.getString(0) else null }
    fun allOwnLyrics(): Map<Long, Pair<String, Long>> = readableDatabase.rawQuery("SELECT track_id, text, saved_at FROM own_lyrics", null).use { c -> c.rows { it.getLong(0) to (it.getString(1) to it.getLong(2)) } }.toMap()

    /** Lyrics that were saved later stay. */
    fun setOwnLyrics(trackId: Long, text: String, savedAt: Long = now) = transaction { db ->
        db.execSQL("DELETE FROM own_lyrics WHERE track_id=? AND saved_at<=?", arrayOf<Any>(trackId, savedAt))
        db.execSQL("INSERT OR IGNORE INTO own_lyrics(track_id,text,saved_at) SELECT id,?,? FROM tracks WHERE id=?", arrayOf<Any>(text, savedAt, trackId))
    }
    fun deleteOwnLyrics(trackId: Long) = writableDatabase.execSQL("DELETE FROM own_lyrics WHERE track_id=?", arrayOf<Any>(trackId))

    // ---- queues set aside ----------------------------------------------------------------------

    fun savedQueues(): List<SavedQueue> = readableDatabase.rawQuery("SELECT id, name, track_ids, current_index, position_ms, updated_at FROM queues ORDER BY id", null)
        .use { c -> c.rows { q -> SavedQueue(q.getLong(0), q.getString(1), q.getString(2).split(',').mapNotNull { it.toLongOrNull() }, q.getInt(3), q.getLong(4), q.getLong(5)) } }
    fun createQueue(name: String) = writableDatabase.insertOrThrow("queues", null,
        ContentValues().apply { put("name", name); put("track_ids", ""); put("current_index", -1); put("position_ms", 0); put("updated_at", now) })
    fun saveQueue(id: Long, trackIds: List<Long>, index: Int, positionMs: Long) =
        writableDatabase.execSQL("UPDATE queues SET track_ids=?, current_index=?, position_ms=?, updated_at=? WHERE id=?", arrayOf<Any>(trackIds.joinToString(","), index, positionMs, now, id))
    fun renameQueue(id: Long, name: String) = writableDatabase.execSQL("UPDATE queues SET name=? WHERE id=?", arrayOf<Any>(name, id))
    fun deleteQueue(id: Long) = writableDatabase.execSQL("DELETE FROM queues WHERE id=?", arrayOf<Any>(id))

    companion object {
        /** Counts as a play once half the track, or four minutes, has been heard. */
        fun countsAsPlay(listenedMs: Long, durationMs: Long) = listenedMs >= 4 * 60_000 || (durationMs > 0 && listenedMs * 2 >= durationMs)
        /** Left early on purpose. Less than two seconds is only looking for a song. */
        fun countsAsSkip(listenedMs: Long, durationMs: Long) = listenedMs in 2000..30_000 && !countsAsPlay(listenedMs, durationMs)
    }
}
