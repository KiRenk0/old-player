import Foundation
import SQLite3

private let SQLITE_TRANSIENT = unsafeBitCast(-1, to: sqlite3_destructor_type.self)

/// SQLite v4 library database matching Windows `LibraryDb.cs` and Android `LibraryDb.kt`.
public final class LibraryDb {
    public static let schemaVersion: Int32 = 5

    private var db: OpaquePointer?
    private let lock = NSRecursiveLock()

    public enum DbError: Error, CustomStringConvertible {
        case openFailed(String)
        case execFailed(String)
        case prepareFailed(String)
        case stepFailed(String)

        public var description: String {
            switch self {
            case .openFailed(let m), .execFailed(let m), .prepareFailed(let m), .stepFailed(let m):
                return m
            }
        }
    }

    public init(path: String) throws {
        var handle: OpaquePointer?
        let flags = SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE | SQLITE_OPEN_FULLMUTEX
        if sqlite3_open_v2(path, &handle, flags, nil) != SQLITE_OK {
            let msg = handle.map { String(cString: sqlite3_errmsg($0)) } ?? "open failed"
            sqlite3_close(handle)
            throw DbError.openFailed(msg)
        }
        self.db = handle
        try exec("PRAGMA journal_mode=WAL;")
        try exec("PRAGMA synchronous=NORMAL;")
        try exec("PRAGMA foreign_keys=ON;")
        try exec("PRAGMA temp_store=MEMORY;")
        try exec("PRAGMA cache_size=-16000;")
        try migrate()
        try exec("CREATE INDEX IF NOT EXISTS history_track_time ON history(track_id, played_at);")
        try exec("CREATE INDEX IF NOT EXISTS playlist_items_track ON playlist_items(track_id);")
        try exec("CREATE INDEX IF NOT EXISTS bookmarks_track ON bookmarks(track_id, position_ms);")
    }

    deinit {
        if let db { sqlite3_close(db) }
    }

    private func nowMs() -> Int64 {
        Int64(Date().timeIntervalSince1970 * 1000.0)
    }

    private func errorMessage() -> String {
        guard let db else { return "db closed" }
        return String(cString: sqlite3_errmsg(db))
    }

    private func exec(_ sql: String) throws {
        lock.lock()
        defer { lock.unlock() }
        var err: UnsafeMutablePointer<CChar>?
        let rc = sqlite3_exec(db, sql, nil, nil, &err)
        if rc != SQLITE_OK {
            let msg = err.map { String(cString: $0) } ?? errorMessage()
            sqlite3_free(err)
            throw DbError.execFailed("\(msg) [SQL: \(sql)]")
        }
    }

    private func userVersion() throws -> Int32 {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "PRAGMA user_version;", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        return sqlite3_step(stmt) == SQLITE_ROW ? sqlite3_column_int(stmt, 0) : 0
    }

    private func tableExists(_ name: String) throws -> Bool {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "SELECT 1 FROM sqlite_master WHERE type='table' AND name=? LIMIT 1;", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        bindText(stmt, 1, name)
        return sqlite3_step(stmt) == SQLITE_ROW
    }

    private func columnExists(table: String, column: String) throws -> Bool {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "PRAGMA table_info(\(table));", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        while sqlite3_step(stmt) == SQLITE_ROW {
            if let c = sqlite3_column_text(stmt, 1), String(cString: c) == column {
                return true
            }
        }
        return false
    }

    /// Everything but the songs. Tables that are already there keep the shape they have.
    private func createOtherTables() throws {
        try exec("""
        CREATE TABLE IF NOT EXISTS track_tags(
            track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE, name TEXT NOT NULL, value TEXT NOT NULL,
            PRIMARY KEY(track_id, name)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS playlist_folders(id INTEGER PRIMARY KEY, name TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, created_at INTEGER NOT NULL,
            folder_id INTEGER REFERENCES playlist_folders(id) ON DELETE SET NULL);
        CREATE TABLE IF NOT EXISTS smart_playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, rules_json TEXT NOT NULL, created_at INTEGER NOT NULL,
            folder_id INTEGER REFERENCES playlist_folders(id) ON DELETE SET NULL);
        CREATE TABLE IF NOT EXISTS playlist_items(
            playlist_id INTEGER NOT NULL REFERENCES playlists(id) ON DELETE CASCADE,
            position INTEGER NOT NULL,
            track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE,
            PRIMARY KEY(playlist_id, position));
        CREATE TABLE IF NOT EXISTS history(
            id INTEGER PRIMARY KEY,
            track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE,
            played_at INTEGER NOT NULL,
            listened_ms INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS history_time ON history(played_at);
        CREATE TABLE IF NOT EXISTS bookmarks(
            id INTEGER PRIMARY KEY, track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE,
            position_ms INTEGER NOT NULL, name TEXT NOT NULL, created_at INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS own_lyrics(track_id INTEGER PRIMARY KEY REFERENCES tracks(id) ON DELETE CASCADE, text TEXT NOT NULL, saved_at INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS queues(
            id INTEGER PRIMARY KEY, name TEXT NOT NULL, track_ids TEXT NOT NULL, current_index INTEGER NOT NULL,
            position_ms INTEGER NOT NULL, updated_at INTEGER NOT NULL);
        """)
    }

    private func addColumn(_ table: String, _ name: String, _ type: String) throws {
        if try columnExists(table: table, column: name) { return }
        try exec("ALTER TABLE \(table) ADD COLUMN \(name) \(type);")
    }

    private func migrate() throws {
        let current = try userVersion()
        let hasTracks = try tableExists("tracks")

        if !hasTracks {
            try exec("""
            CREATE TABLE tracks(
                id INTEGER PRIMARY KEY, uri TEXT NOT NULL, title TEXT NOT NULL, artist TEXT NOT NULL, album TEXT NOT NULL,
                album_artist TEXT NOT NULL, genre TEXT NOT NULL, composer TEXT NOT NULL, year INTEGER NOT NULL,
                track_no INTEGER NOT NULL, disc_no INTEGER NOT NULL, duration_ms INTEGER NOT NULL, codec TEXT NOT NULL,
                sample_rate INTEGER NOT NULL, bit_depth INTEGER NOT NULL, channels INTEGER NOT NULL, bit_rate INTEGER NOT NULL,
                cue_start_ms INTEGER NOT NULL, cue_end_ms INTEGER, track_gain REAL, track_peak REAL, album_gain REAL,
                album_peak REAL, size INTEGER NOT NULL, modified_at INTEGER NOT NULL, added_at INTEGER NOT NULL,
                play_count INTEGER NOT NULL DEFAULT 0, last_played_at INTEGER, rating INTEGER NOT NULL DEFAULT 0,
                lyric_offset_ms INTEGER NOT NULL DEFAULT 0, first_played_at INTEGER, skip_count INTEGER NOT NULL DEFAULT 0,
                resume_ms INTEGER NOT NULL DEFAULT 0,
                UNIQUE(uri, cue_start_ms));
            """)
            try createOtherTables()
            try exec("PRAGMA user_version = \(Self.schemaVersion);")
            return
        }

        if current < 2 {
            if !(try columnExists(table: "tracks", column: "lyric_offset_ms")) {
                try exec("ALTER TABLE tracks ADD COLUMN lyric_offset_ms INTEGER NOT NULL DEFAULT 0;")
            }
        }
        if current < 3 {
            try exec("CREATE TABLE IF NOT EXISTS smart_playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, rules_json TEXT NOT NULL, created_at INTEGER NOT NULL);")
        }
        if current < 4 {
            // All or nothing: a half-made version 4 would not be tried again.
            try inTransaction {
                try createOtherTables()
                try addColumn("tracks", "first_played_at", "INTEGER")
                try addColumn("tracks", "skip_count", "INTEGER NOT NULL DEFAULT 0")
                try addColumn("tracks", "resume_ms", "INTEGER NOT NULL DEFAULT 0")
                for table in ["playlists", "smart_playlists"] {
                    try addColumn(table, "folder_id", "INTEGER REFERENCES playlist_folders(id) ON DELETE SET NULL")
                }
                try exec("UPDATE tracks SET first_played_at=(SELECT MIN(played_at) FROM history WHERE track_id=tracks.id);")
                // Files are read once more at the next scan, for the tags that had no place until now.
                try exec("UPDATE tracks SET size=0, modified_at=0 WHERE uri LIKE 'file://%';")
                try exec("PRAGMA user_version = 4;")
            }
        }
        if current < 5 {
            try createOtherTables() // the lyrics the listener edited
            try exec("PRAGMA user_version = 5;")
        }
    }

    private func inTransaction<T>(_ body: () throws -> T) throws -> T {
        lock.lock()
        defer { lock.unlock() }
        try exec("BEGIN TRANSACTION;")
        do {
            let result = try body()
            try exec("COMMIT;")
            return result
        } catch {
            try? exec("ROLLBACK;")
            throw error
        }
    }

    private func query<T>(_ sql: String, bind: ((OpaquePointer?) -> Void)? = nil, read: (OpaquePointer?) -> T) throws -> [T] {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else { throw DbError.prepareFailed(errorMessage()) }
        defer { sqlite3_finalize(stmt) }
        bind?(stmt)
        var out: [T] = []
        while sqlite3_step(stmt) == SQLITE_ROW { out.append(read(stmt)) }
        return out
    }

    private func run(_ sql: String, bind: (OpaquePointer?) -> Void) throws {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else { throw DbError.prepareFailed(errorMessage()) }
        defer { sqlite3_finalize(stmt) }
        bind(stmt)
        if sqlite3_step(stmt) != SQLITE_DONE { throw DbError.stepFailed(errorMessage()) }
    }

    private func bindText(_ stmt: OpaquePointer?, _ idx: Int32, _ value: String) {
        sqlite3_bind_text(stmt, idx, value, -1, SQLITE_TRANSIENT)
    }

    private func bindOptionalDouble(_ stmt: OpaquePointer?, _ idx: Int32, _ value: Double?) {
        if let value { sqlite3_bind_double(stmt, idx, value) } else { sqlite3_bind_null(stmt, idx) }
    }

    private func bindOptionalInt64(_ stmt: OpaquePointer?, _ idx: Int32, _ value: Int64?) {
        if let value { sqlite3_bind_int64(stmt, idx, value) } else { sqlite3_bind_null(stmt, idx) }
    }

    private func colText(_ stmt: OpaquePointer?, _ idx: Int32) -> String {
        guard let c = sqlite3_column_text(stmt, idx) else { return "" }
        return String(cString: c)
    }

    private func colOptionalDouble(_ stmt: OpaquePointer?, _ idx: Int32) -> Double? {
        sqlite3_column_type(stmt, idx) == SQLITE_NULL ? nil : sqlite3_column_double(stmt, idx)
    }

    private func colOptionalInt64(_ stmt: OpaquePointer?, _ idx: Int32) -> Int64? {
        sqlite3_column_type(stmt, idx) == SQLITE_NULL ? nil : sqlite3_column_int64(stmt, idx)
    }

    private func readTrack(_ stmt: OpaquePointer?) -> Track {
        Track(
            id: sqlite3_column_int64(stmt, 0),
            uri: colText(stmt, 1),
            title: colText(stmt, 2),
            artist: colText(stmt, 3),
            album: colText(stmt, 4),
            albumArtist: colText(stmt, 5),
            genre: colText(stmt, 6),
            composer: colText(stmt, 7),
            year: Int(sqlite3_column_int(stmt, 8)),
            trackNo: Int(sqlite3_column_int(stmt, 9)),
            discNo: Int(sqlite3_column_int(stmt, 10)),
            durationMs: sqlite3_column_int64(stmt, 11),
            codec: colText(stmt, 12),
            sampleRate: Int(sqlite3_column_int(stmt, 13)),
            bitDepth: Int(sqlite3_column_int(stmt, 14)),
            channels: Int(sqlite3_column_int(stmt, 15)),
            bitRate: Int(sqlite3_column_int(stmt, 16)),
            cueStartMs: sqlite3_column_int64(stmt, 17),
            cueEndMs: colOptionalInt64(stmt, 18),
            trackGain: colOptionalDouble(stmt, 19),
            trackPeak: colOptionalDouble(stmt, 20),
            albumGain: colOptionalDouble(stmt, 21),
            albumPeak: colOptionalDouble(stmt, 22),
            size: sqlite3_column_int64(stmt, 23),
            modifiedAt: sqlite3_column_int64(stmt, 24),
            addedAt: sqlite3_column_int64(stmt, 25),
            playCount: Int(sqlite3_column_int(stmt, 26)),
            lastPlayedAt: colOptionalInt64(stmt, 27),
            rating: Int(sqlite3_column_int(stmt, 28)),
            lyricOffsetMs: Int(sqlite3_column_int(stmt, 29)),
            firstPlayedAt: colOptionalInt64(stmt, 30),
            skipCount: Int(sqlite3_column_int(stmt, 31)),
            resumeMs: sqlite3_column_int64(stmt, 32)
        )
    }

    private static let trackColumns = """
        id, uri, title, artist, album, album_artist, genre, composer, year, track_no, disc_no,
        duration_ms, codec, sample_rate, bit_depth, channels, bit_rate, cue_start_ms, cue_end_ms,
        track_gain, track_peak, album_gain, album_peak, size, modified_at, added_at,
        play_count, last_played_at, rating, lyric_offset_ms, first_played_at, skip_count, resume_ms
        """

    private func queryTracks(_ sql: String, bind: ((OpaquePointer?) -> Void)? = nil) throws -> [Track] {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        bind?(stmt)
        var results: [Track] = []
        while sqlite3_step(stmt) == SQLITE_ROW {
            results.append(readTrack(stmt))
        }
        let tags = try tagsOf(Set(results.map { $0.id }))
        if !tags.isEmpty {
            for i in results.indices { if let own = tags[results[i].id] { results[i].tags = own } }
        }
        return results
    }

    /// A short list does not need everybody's tags.
    private func tagsOf(_ ids: Set<Int64>) throws -> [Int64: TagSet] {
        if ids.isEmpty { return [:] }
        let only = ids.count <= 500 ? "WHERE track_id IN (\(ids.map { String($0) }.joined(separator: ",")))" : ""
        let rows = try query("SELECT track_id, name, value FROM track_tags \(only);") { stmt in
            (sqlite3_column_int64(stmt, 0), colText(stmt, 1), colText(stmt, 2))
        }
        var map: [Int64: [String: String]] = [:]
        for (id, name, value) in rows { map[id, default: [:]][name] = value }
        return map.mapValues { TagSet(stored: $0) }
    }

    public func allTracks() throws -> [Track] {
        try queryTracks("SELECT \(Self.trackColumns) FROM tracks;")
    }

    public func fingerprints() throws -> [String: (size: Int64, modifiedAt: Int64)] {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "SELECT uri, size, modified_at FROM tracks GROUP BY uri;", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        var out: [String: (size: Int64, modifiedAt: Int64)] = [:]
        while sqlite3_step(stmt) == SQLITE_ROW {
            out[colText(stmt, 0)] = (sqlite3_column_int64(stmt, 1), sqlite3_column_int64(stmt, 2))
        }
        return out
    }

    /// Replaces scanned metadata while preserving `id`, `added_at`, `play_count`, `last_played_at`,
    /// `rating`, `lyric_offset_ms`, first play, skips, the place to go on from, and previously measured ReplayGain values when incoming values are nil.
    public func upsert(_ tracks: [Track]) throws {
        guard !tracks.isEmpty else { return }
        try inTransaction {
            let grouped = Dictionary(grouping: tracks, by: \.uri)
            var pruneSingle: OpaquePointer?
            guard sqlite3_prepare_v2(db, "DELETE FROM tracks WHERE uri=? AND cue_start_ms <> 0;", -1, &pruneSingle, nil) == SQLITE_OK else {
                throw DbError.prepareFailed(errorMessage())
            }
            defer { sqlite3_finalize(pruneSingle) }
            for (uri, parts) in grouped {
                if parts.count == 1 && parts[0].cueStartMs == 0 {
                    sqlite3_reset(pruneSingle)
                    bindText(pruneSingle, 1, uri)
                    sqlite3_step(pruneSingle)
                } else {
                    let starts = parts.map { String($0.cueStartMs) }.joined(separator: ",")
                    var delStmt: OpaquePointer?
                    let delSql = "DELETE FROM tracks WHERE uri=? AND cue_start_ms NOT IN (\(starts));"
                    if sqlite3_prepare_v2(db, delSql, -1, &delStmt, nil) == SQLITE_OK {
                        bindText(delStmt, 1, uri)
                        sqlite3_step(delStmt)
                        sqlite3_finalize(delStmt)
                    }
                }
            }

            let updateSql = """
            UPDATE tracks SET
                title=?, artist=?, album=?, album_artist=?, genre=?, composer=?, year=?, track_no=?, disc_no=?,
                duration_ms=?, codec=?, sample_rate=?, bit_depth=?, channels=?, bit_rate=?, cue_end_ms=?,
                track_gain=COALESCE(?, track_gain), track_peak=COALESCE(?, track_peak),
                album_gain=COALESCE(?, album_gain), album_peak=COALESCE(?, album_peak),
                size=?, modified_at=?
            WHERE uri=? AND cue_start_ms=?;
            """
            let insertSql = """
            INSERT INTO tracks(
                uri, title, artist, album, album_artist, genre, composer, year, track_no, disc_no,
                duration_ms, codec, sample_rate, bit_depth, channels, bit_rate, cue_start_ms, cue_end_ms,
                track_gain, track_peak, album_gain, album_peak, size, modified_at, added_at
            ) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?);
            """

            var updStmt: OpaquePointer?
            var insStmt: OpaquePointer?
            guard sqlite3_prepare_v2(db, updateSql, -1, &updStmt, nil) == SQLITE_OK,
                  sqlite3_prepare_v2(db, insertSql, -1, &insStmt, nil) == SQLITE_OK else {
                sqlite3_finalize(updStmt)
                sqlite3_finalize(insStmt)
                throw DbError.prepareFailed(errorMessage())
            }
            defer {
                sqlite3_finalize(updStmt)
                sqlite3_finalize(insStmt)
            }

            var findIdStmt: OpaquePointer?
            var clearTagsStmt: OpaquePointer?
            var insTagStmt: OpaquePointer?
            guard sqlite3_prepare_v2(db, "SELECT id FROM tracks WHERE uri=? AND cue_start_ms=?;", -1, &findIdStmt, nil) == SQLITE_OK,
                  sqlite3_prepare_v2(db, "DELETE FROM track_tags WHERE track_id=?;", -1, &clearTagsStmt, nil) == SQLITE_OK,
                  sqlite3_prepare_v2(db, "INSERT INTO track_tags(track_id, name, value) VALUES (?, ?, ?);", -1, &insTagStmt, nil) == SQLITE_OK else {
                sqlite3_finalize(findIdStmt)
                sqlite3_finalize(clearTagsStmt)
                sqlite3_finalize(insTagStmt)
                throw DbError.prepareFailed(errorMessage())
            }
            defer {
                sqlite3_finalize(findIdStmt)
                sqlite3_finalize(clearTagsStmt)
                sqlite3_finalize(insTagStmt)
            }

            let now = nowMs()
            for t in tracks {
                sqlite3_reset(updStmt)
                bindText(updStmt, 1, t.title)
                bindText(updStmt, 2, t.artist)
                bindText(updStmt, 3, t.album)
                bindText(updStmt, 4, t.albumArtist)
                bindText(updStmt, 5, t.genre)
                bindText(updStmt, 6, t.composer)
                sqlite3_bind_int(updStmt, 7, Int32(t.year))
                sqlite3_bind_int(updStmt, 8, Int32(t.trackNo))
                sqlite3_bind_int(updStmt, 9, Int32(t.discNo))
                sqlite3_bind_int64(updStmt, 10, t.durationMs)
                bindText(updStmt, 11, t.codec)
                sqlite3_bind_int(updStmt, 12, Int32(t.sampleRate))
                sqlite3_bind_int(updStmt, 13, Int32(t.bitDepth))
                sqlite3_bind_int(updStmt, 14, Int32(t.channels))
                sqlite3_bind_int(updStmt, 15, Int32(t.bitRate))
                bindOptionalInt64(updStmt, 16, t.cueEndMs)
                bindOptionalDouble(updStmt, 17, t.trackGain)
                bindOptionalDouble(updStmt, 18, t.trackPeak)
                bindOptionalDouble(updStmt, 19, t.albumGain)
                bindOptionalDouble(updStmt, 20, t.albumPeak)
                sqlite3_bind_int64(updStmt, 21, t.size)
                sqlite3_bind_int64(updStmt, 22, t.modifiedAt)
                bindText(updStmt, 23, t.uri)
                sqlite3_bind_int64(updStmt, 24, t.cueStartMs)

                if sqlite3_step(updStmt) != SQLITE_DONE {
                    throw DbError.stepFailed(errorMessage())
                }
                if sqlite3_changes(db) == 0 {
                    sqlite3_reset(insStmt)
                    bindText(insStmt, 1, t.uri)
                    bindText(insStmt, 2, t.title)
                    bindText(insStmt, 3, t.artist)
                    bindText(insStmt, 4, t.album)
                    bindText(insStmt, 5, t.albumArtist)
                    bindText(insStmt, 6, t.genre)
                    bindText(insStmt, 7, t.composer)
                    sqlite3_bind_int(insStmt, 8, Int32(t.year))
                    sqlite3_bind_int(insStmt, 9, Int32(t.trackNo))
                    sqlite3_bind_int(insStmt, 10, Int32(t.discNo))
                    sqlite3_bind_int64(insStmt, 11, t.durationMs)
                    bindText(insStmt, 12, t.codec)
                    sqlite3_bind_int(insStmt, 13, Int32(t.sampleRate))
                    sqlite3_bind_int(insStmt, 14, Int32(t.bitDepth))
                    sqlite3_bind_int(insStmt, 15, Int32(t.channels))
                    sqlite3_bind_int(insStmt, 16, Int32(t.bitRate))
                    sqlite3_bind_int64(insStmt, 17, t.cueStartMs)
                    bindOptionalInt64(insStmt, 18, t.cueEndMs)
                    bindOptionalDouble(insStmt, 19, t.trackGain)
                    bindOptionalDouble(insStmt, 20, t.trackPeak)
                    bindOptionalDouble(insStmt, 21, t.albumGain)
                    bindOptionalDouble(insStmt, 22, t.albumPeak)
                    sqlite3_bind_int64(insStmt, 23, t.size)
                    sqlite3_bind_int64(insStmt, 24, t.modifiedAt)
                    sqlite3_bind_int64(insStmt, 25, t.addedAt > 0 ? t.addedAt : now)
                    if sqlite3_step(insStmt) != SQLITE_DONE {
                        throw DbError.stepFailed(errorMessage())
                    }
                }

                sqlite3_reset(findIdStmt)
                bindText(findIdStmt, 1, t.uri)
                sqlite3_bind_int64(findIdStmt, 2, t.cueStartMs)
                guard sqlite3_step(findIdStmt) == SQLITE_ROW else { continue }
                let id = sqlite3_column_int64(findIdStmt, 0)
                sqlite3_reset(clearTagsStmt)
                sqlite3_bind_int64(clearTagsStmt, 1, id)
                if sqlite3_step(clearTagsStmt) != SQLITE_DONE { throw DbError.stepFailed(errorMessage()) }
                for item in t.tags.items {
                    sqlite3_reset(insTagStmt)
                    sqlite3_bind_int64(insTagStmt, 1, id)
                    bindText(insTagStmt, 2, item.name)
                    bindText(insTagStmt, 3, item.value)
                    if sqlite3_step(insTagStmt) != SQLITE_DONE { throw DbError.stepFailed(errorMessage()) }
                }
            }
        }
    }

    /// A move must not replace a different library entry and its history.
    public func relocate(from: String, to: String) throws {
        try run("UPDATE tracks SET uri=? WHERE uri=?;") { stmt in
            bindText(stmt, 1, to)
            bindText(stmt, 2, from)
        }
    }

    public func remove(uris: [String]) throws {
        guard !uris.isEmpty else { return }
        try inTransaction {
            var stmt: OpaquePointer?
            guard sqlite3_prepare_v2(db, "DELETE FROM tracks WHERE uri=?;", -1, &stmt, nil) == SQLITE_OK else {
                throw DbError.prepareFailed(errorMessage())
            }
            defer { sqlite3_finalize(stmt) }
            for u in uris {
                sqlite3_reset(stmt)
                bindText(stmt, 1, u)
                sqlite3_step(stmt)
            }
        }
    }

    public func setRating(id: Int64, rating: Int) throws {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "UPDATE tracks SET rating=? WHERE id=?;", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        sqlite3_bind_int(stmt, 1, Int32(min(5, max(0, rating))))
        sqlite3_bind_int64(stmt, 2, id)
        if sqlite3_step(stmt) != SQLITE_DONE { throw DbError.stepFailed(errorMessage()) }
    }

    public func setLyricOffset(id: Int64, offsetMs: Int) throws {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "UPDATE tracks SET lyric_offset_ms=? WHERE id=?;", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        sqlite3_bind_int(stmt, 1, Int32(offsetMs))
        sqlite3_bind_int64(stmt, 2, id)
        if sqlite3_step(stmt) != SQLITE_DONE { throw DbError.stepFailed(errorMessage()) }
    }

    public func setResume(id: Int64, positionMs: Int64) throws {
        try run("UPDATE tracks SET resume_ms=? WHERE id=?;") { stmt in
            sqlite3_bind_int64(stmt, 1, max(0, positionMs))
            sqlite3_bind_int64(stmt, 2, id)
        }
    }

    /// Counts as a play once half the track, or four minutes, has been heard.
    public static func countsAsPlay(listenedMs: Int64, durationMs: Int64) -> Bool { listenedMs >= 240_000 || (durationMs > 0 && listenedMs * 2 >= durationMs) }
    /// Left early on purpose. Less than two seconds is only looking for a song.
    public static func countsAsSkip(listenedMs: Int64, durationMs: Int64) -> Bool {
        listenedMs >= 2000 && listenedMs <= 30_000 && !countsAsPlay(listenedMs: listenedMs, durationMs: durationMs)
    }

    public func recordSkip(id: Int64) throws {
        try run("UPDATE tracks SET skip_count=skip_count+1 WHERE id=?;") { sqlite3_bind_int64($0, 1, id) }
    }

    public func setGain(id: Int64, gain: Double, peak: Double) throws {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "UPDATE tracks SET track_gain=?, track_peak=? WHERE id=?;", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        sqlite3_bind_double(stmt, 1, gain)
        sqlite3_bind_double(stmt, 2, peak)
        sqlite3_bind_int64(stmt, 3, id)
        if sqlite3_step(stmt) != SQLITE_DONE { throw DbError.stepFailed(errorMessage()) }
    }

    public func setAlbumGain(ids: [Int64], gain: Double, peak: Double) throws {
        guard !ids.isEmpty else { return }
        try inTransaction {
            var stmt: OpaquePointer?
            guard sqlite3_prepare_v2(db, "UPDATE tracks SET album_gain=?, album_peak=? WHERE id=?;", -1, &stmt, nil) == SQLITE_OK else {
                throw DbError.prepareFailed(errorMessage())
            }
            defer { sqlite3_finalize(stmt) }
            for id in ids {
                sqlite3_reset(stmt)
                sqlite3_bind_double(stmt, 1, gain)
                sqlite3_bind_double(stmt, 2, peak)
                sqlite3_bind_int64(stmt, 3, id)
                if sqlite3_step(stmt) != SQLITE_DONE { throw DbError.stepFailed(errorMessage()) }
            }
        }
    }

    // MARK: - History & Stats

    public func recordPlay(id: Int64, listenedMs: Int64) throws {
        try inTransaction {
            var findIdStmt: OpaquePointer?
            var clearTagsStmt: OpaquePointer?
            var insTagStmt: OpaquePointer?
            guard sqlite3_prepare_v2(db, "SELECT id FROM tracks WHERE uri=? AND cue_start_ms=?;", -1, &findIdStmt, nil) == SQLITE_OK,
                  sqlite3_prepare_v2(db, "DELETE FROM track_tags WHERE track_id=?;", -1, &clearTagsStmt, nil) == SQLITE_OK,
                  sqlite3_prepare_v2(db, "INSERT INTO track_tags(track_id, name, value) VALUES (?, ?, ?);", -1, &insTagStmt, nil) == SQLITE_OK else {
                sqlite3_finalize(findIdStmt)
                sqlite3_finalize(clearTagsStmt)
                sqlite3_finalize(insTagStmt)
                throw DbError.prepareFailed(errorMessage())
            }
            defer {
                sqlite3_finalize(findIdStmt)
                sqlite3_finalize(clearTagsStmt)
                sqlite3_finalize(insTagStmt)
            }

            let now = nowMs()
            var stmt1: OpaquePointer?
            guard sqlite3_prepare_v2(db, "INSERT INTO history(track_id, played_at, listened_ms) SELECT ?1, ?2, ?3 WHERE EXISTS(SELECT 1 FROM tracks WHERE id=?1);", -1, &stmt1, nil) == SQLITE_OK else {
                throw DbError.prepareFailed(errorMessage())
            }
            defer { sqlite3_finalize(stmt1) }
            sqlite3_bind_int64(stmt1, 1, id)
            sqlite3_bind_int64(stmt1, 2, now)
            sqlite3_bind_int64(stmt1, 3, listenedMs)
            sqlite3_step(stmt1)

            var stmt2: OpaquePointer?
            guard sqlite3_prepare_v2(db, "UPDATE tracks SET play_count=play_count+1, last_played_at=?1, first_played_at=COALESCE(first_played_at, ?1) WHERE id=?2;", -1, &stmt2, nil) == SQLITE_OK else {
                throw DbError.prepareFailed(errorMessage())
            }
            defer { sqlite3_finalize(stmt2) }
            sqlite3_bind_int64(stmt2, 1, now)
            sqlite3_bind_int64(stmt2, 2, id)
            sqlite3_step(stmt2)
        }
    }

    public func recent(limit: Int = 100) throws -> [Track] {
        let cols = Self.trackColumns.split(separator: ",").map { "t.\($0.trimmingCharacters(in: .whitespaces))" }.joined(separator: ", ")
        return try queryTracks("""
            SELECT \(cols) FROM (SELECT track_id, MAX(played_at) p FROM history GROUP BY track_id) h
            JOIN tracks t ON t.id = h.track_id ORDER BY h.p DESC LIMIT ?;
            """) { stmt in
                sqlite3_bind_int(stmt, 1, Int32(limit))
            }
    }

    public func topPlayed(column: String, since: Int64, limit: Int = 10) throws -> [PlayStat] {
        guard ["artist", "album", "title", "genre"].contains(column) else { return [] }
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        let sql = """
        SELECT t.\(column), COUNT(*), SUM(h.listened_ms) FROM history h
        JOIN tracks t ON t.id = h.track_id
        WHERE h.played_at >= ? AND t.\(column) <> ''
        GROUP BY t.\(column) ORDER BY 2 DESC, 3 DESC LIMIT ?;
        """
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        sqlite3_bind_int64(stmt, 1, since)
        sqlite3_bind_int(stmt, 2, Int32(limit))
        var out: [PlayStat] = []
        while sqlite3_step(stmt) == SQLITE_ROW {
            out.append(PlayStat(name: colText(stmt, 0), plays: Int(sqlite3_column_int(stmt, 1)), listenedMs: sqlite3_column_int64(stmt, 2)))
        }
        return out
    }

    public func totals(since: Int64) throws -> (plays: Int, listenedMs: Int64) {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "SELECT COUNT(*), COALESCE(SUM(listened_ms), 0) FROM history WHERE played_at >= ?;", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        sqlite3_bind_int64(stmt, 1, since)
        if sqlite3_step(stmt) == SQLITE_ROW {
            return (Int(sqlite3_column_int(stmt, 0)), sqlite3_column_int64(stmt, 1))
        }
        return (0, 0)
    }

    // MARK: - Playlists

    public func allPlaylists() throws -> [Playlist] {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "SELECT id, name, created_at, folder_id FROM playlists ORDER BY name COLLATE NOCASE ASC;", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        var out: [Playlist] = []
        while sqlite3_step(stmt) == SQLITE_ROW {
            out.append(Playlist(id: sqlite3_column_int64(stmt, 0), name: colText(stmt, 1), createdAt: sqlite3_column_int64(stmt, 2), folderId: colOptionalInt64(stmt, 3)))
        }
        return out
    }

    @discardableResult
    public func createPlaylist(name: String) throws -> Int64 {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "INSERT INTO playlists(name, created_at) VALUES (?, ?);", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        bindText(stmt, 1, name)
        sqlite3_bind_int64(stmt, 2, nowMs())
        if sqlite3_step(stmt) != SQLITE_DONE { throw DbError.stepFailed(errorMessage()) }
        return sqlite3_last_insert_rowid(db)
    }

    public func renamePlaylist(id: Int64, name: String) throws {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "UPDATE playlists SET name=? WHERE id=?;", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        bindText(stmt, 1, name)
        sqlite3_bind_int64(stmt, 2, id)
        if sqlite3_step(stmt) != SQLITE_DONE { throw DbError.stepFailed(errorMessage()) }
    }

    public func deletePlaylist(id: Int64) throws {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "DELETE FROM playlists WHERE id=?;", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        sqlite3_bind_int64(stmt, 1, id)
        if sqlite3_step(stmt) != SQLITE_DONE { throw DbError.stepFailed(errorMessage()) }
    }

    public func playlistTracks(playlistId: Int64) throws -> [Track] {
        let cols = Self.trackColumns.split(separator: ",").map { "t.\($0.trimmingCharacters(in: .whitespaces))" }.joined(separator: ", ")
        return try queryTracks("""
            SELECT \(cols) FROM playlist_items pi
            JOIN tracks t ON t.id = pi.track_id
            WHERE pi.playlist_id = ?
            ORDER BY pi.position ASC;
            """) { stmt in
                sqlite3_bind_int64(stmt, 1, playlistId)
            }
    }

    public func setPlaylistTracks(playlistId: Int64, trackIds: [Int64]) throws {
        try inTransaction {
            var delStmt: OpaquePointer?
            guard sqlite3_prepare_v2(db, "DELETE FROM playlist_items WHERE playlist_id=?;", -1, &delStmt, nil) == SQLITE_OK else {
                throw DbError.prepareFailed(errorMessage())
            }
            defer { sqlite3_finalize(delStmt) }
            sqlite3_bind_int64(delStmt, 1, playlistId)
            sqlite3_step(delStmt)

            var insStmt: OpaquePointer?
            guard sqlite3_prepare_v2(db, "INSERT INTO playlist_items(playlist_id, position, track_id) VALUES (?, ?, ?);", -1, &insStmt, nil) == SQLITE_OK else {
                throw DbError.prepareFailed(errorMessage())
            }
            defer { sqlite3_finalize(insStmt) }
            for (pos, tid) in trackIds.enumerated() {
                sqlite3_reset(insStmt)
                sqlite3_bind_int64(insStmt, 1, playlistId)
                sqlite3_bind_int(insStmt, 2, Int32(pos))
                sqlite3_bind_int64(insStmt, 3, tid)
                sqlite3_step(insStmt)
            }
        }
    }

    public func addToPlaylist(playlistId: Int64, trackIds: [Int64]) throws {
        guard !trackIds.isEmpty else { return }
        try inTransaction {
            var maxStmt: OpaquePointer?
            var nextPos: Int32 = 0
            if sqlite3_prepare_v2(db, "SELECT COALESCE(MAX(position) + 1, 0) FROM playlist_items WHERE playlist_id=?;", -1, &maxStmt, nil) == SQLITE_OK {
                sqlite3_bind_int64(maxStmt, 1, playlistId)
                if sqlite3_step(maxStmt) == SQLITE_ROW {
                    nextPos = sqlite3_column_int(maxStmt, 0)
                }
                sqlite3_finalize(maxStmt)
            }
            var insStmt: OpaquePointer?
            guard sqlite3_prepare_v2(db, "INSERT INTO playlist_items(playlist_id, position, track_id) VALUES (?, ?, ?);", -1, &insStmt, nil) == SQLITE_OK else {
                throw DbError.prepareFailed(errorMessage())
            }
            defer { sqlite3_finalize(insStmt) }
            for tid in trackIds {
                sqlite3_reset(insStmt)
                sqlite3_bind_int64(insStmt, 1, playlistId)
                sqlite3_bind_int(insStmt, 2, nextPos)
                sqlite3_bind_int64(insStmt, 3, tid)
                sqlite3_step(insStmt)
                nextPos += 1
            }
        }
    }

    // MARK: - Smart Playlists

    public func allSmartPlaylists() throws -> [SmartPlaylist] {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "SELECT id, name, rules_json, created_at, folder_id FROM smart_playlists ORDER BY name COLLATE NOCASE ASC;", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        var out: [SmartPlaylist] = []
        while sqlite3_step(stmt) == SQLITE_ROW {
            out.append(SmartPlaylist(
                id: sqlite3_column_int64(stmt, 0),
                name: colText(stmt, 1),
                rulesJson: colText(stmt, 2),
                createdAt: sqlite3_column_int64(stmt, 3),
                folderId: colOptionalInt64(stmt, 4)
            ))
        }
        return out
    }

    @discardableResult
    public func createSmartPlaylist(name: String, rulesJson: String, createdAt: Int64? = nil) throws -> Int64 {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "INSERT INTO smart_playlists(name, rules_json, created_at) VALUES (?, ?, ?);", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        bindText(stmt, 1, name)
        bindText(stmt, 2, rulesJson)
        sqlite3_bind_int64(stmt, 3, createdAt ?? nowMs())
        if sqlite3_step(stmt) != SQLITE_DONE { throw DbError.stepFailed(errorMessage()) }
        return sqlite3_last_insert_rowid(db)
    }

    public func updateSmartPlaylist(id: Int64, name: String, rulesJson: String) throws {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "UPDATE smart_playlists SET name=?, rules_json=? WHERE id=?;", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        bindText(stmt, 1, name)
        bindText(stmt, 2, rulesJson)
        sqlite3_bind_int64(stmt, 3, id)
        if sqlite3_step(stmt) != SQLITE_DONE { throw DbError.stepFailed(errorMessage()) }
    }

    public func deleteSmartPlaylist(id: Int64) throws {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "DELETE FROM smart_playlists WHERE id=?;", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        sqlite3_bind_int64(stmt, 1, id)
        if sqlite3_step(stmt) != SQLITE_DONE { throw DbError.stepFailed(errorMessage()) }
    }

    // MARK: - Playlist folders

    public func playlistFolders() throws -> [PlaylistFolder] {
        try query("SELECT id, name FROM playlist_folders ORDER BY name COLLATE NOCASE ASC;") { stmt in
            PlaylistFolder(id: sqlite3_column_int64(stmt, 0), name: colText(stmt, 1))
        }
    }

    @discardableResult
    public func createPlaylistFolder(name: String) throws -> Int64 {
        lock.lock()
        defer { lock.unlock() }
        try run("INSERT INTO playlist_folders(name) VALUES (?);") { bindText($0, 1, name) }
        return sqlite3_last_insert_rowid(db)
    }

    public func renamePlaylistFolder(id: Int64, name: String) throws {
        try run("UPDATE playlist_folders SET name=? WHERE id=?;") { stmt in
            bindText(stmt, 1, name)
            sqlite3_bind_int64(stmt, 2, id)
        }
    }

    /// The playlists in it stay, outside any folder.
    public func deletePlaylistFolder(id: Int64) throws {
        try run("DELETE FROM playlist_folders WHERE id=?;") { sqlite3_bind_int64($0, 1, id) }
    }

    public func movePlaylist(id: Int64, smart: Bool, folder: Int64?) throws {
        try run("UPDATE \(smart ? "smart_playlists" : "playlists") SET folder_id=? WHERE id=?;") { stmt in
            bindOptionalInt64(stmt, 1, folder)
            sqlite3_bind_int64(stmt, 2, id)
        }
    }

    // MARK: - Bookmarks

    public func bookmarks(trackId: Int64? = nil) throws -> [Bookmark] {
        try query("SELECT id, track_id, position_ms, name, created_at FROM bookmarks WHERE ?1 IS NULL OR track_id=?1 ORDER BY track_id, position_ms;", bind: { stmt in
            self.bindOptionalInt64(stmt, 1, trackId)
        }, read: { stmt in
            Bookmark(id: sqlite3_column_int64(stmt, 0), trackId: sqlite3_column_int64(stmt, 1), positionMs: sqlite3_column_int64(stmt, 2),
                     name: colText(stmt, 3), createdAt: sqlite3_column_int64(stmt, 4))
        })
    }

    /// One mark for each place in a song; adding it again renames it.
    public func addBookmark(trackId: Int64, positionMs: Int64, name: String, createdAt: Int64? = nil) throws {
        try inTransaction {
            try run("DELETE FROM bookmarks WHERE track_id=? AND position_ms=?;") { stmt in
                sqlite3_bind_int64(stmt, 1, trackId)
                sqlite3_bind_int64(stmt, 2, positionMs)
            }
            try run("INSERT INTO bookmarks(track_id, position_ms, name, created_at) SELECT id, ?, ?, ? FROM tracks WHERE id=?;") { stmt in
                sqlite3_bind_int64(stmt, 1, positionMs)
                bindText(stmt, 2, name)
                sqlite3_bind_int64(stmt, 3, createdAt ?? nowMs())
                sqlite3_bind_int64(stmt, 4, trackId)
            }
        }
    }

    public func deleteBookmark(id: Int64) throws {
        try run("DELETE FROM bookmarks WHERE id=?;") { sqlite3_bind_int64($0, 1, id) }
    }

    // MARK: - Lyrics the listener edited

    public func ownLyrics(trackId: Int64) throws -> String? {
        try query("SELECT text FROM own_lyrics WHERE track_id=?;", bind: { sqlite3_bind_int64($0, 1, trackId) }, read: { colText($0, 0) }).first
    }

    public func allOwnLyrics() throws -> [Int64: (text: String, savedAt: Int64)] {
        let rows = try query("SELECT track_id, text, saved_at FROM own_lyrics;", bind: { _ in }, read: { (sqlite3_column_int64($0, 0), colText($0, 1), sqlite3_column_int64($0, 2)) })
        return Dictionary(rows.map { ($0.0, (text: $0.1, savedAt: $0.2)) }, uniquingKeysWith: { a, _ in a })
    }

    /// Lyrics that were saved later stay.
    public func setOwnLyrics(trackId: Int64, text: String, savedAt: Int64? = nil) throws {
        let at = savedAt ?? nowMs()
        try inTransaction {
            try run("DELETE FROM own_lyrics WHERE track_id=? AND saved_at<=?;") { stmt in
                sqlite3_bind_int64(stmt, 1, trackId)
                sqlite3_bind_int64(stmt, 2, at)
            }
            try run("INSERT OR IGNORE INTO own_lyrics(track_id, text, saved_at) SELECT id, ?, ? FROM tracks WHERE id=?;") { stmt in
                bindText(stmt, 1, text)
                sqlite3_bind_int64(stmt, 2, at)
                sqlite3_bind_int64(stmt, 3, trackId)
            }
        }
    }

    public func deleteOwnLyrics(trackId: Int64) throws {
        try run("DELETE FROM own_lyrics WHERE track_id=?;") { sqlite3_bind_int64($0, 1, trackId) }
    }

    // MARK: - Queues set aside

    public func savedQueues() throws -> [SavedQueue] {
        try query("SELECT id, name, track_ids, current_index, position_ms, updated_at FROM queues ORDER BY id;") { stmt in
            SavedQueue(id: sqlite3_column_int64(stmt, 0), name: colText(stmt, 1), trackIds: colText(stmt, 2).split(separator: ",").compactMap { Int64($0) },
                       index: Int(sqlite3_column_int(stmt, 3)), positionMs: sqlite3_column_int64(stmt, 4), updatedAt: sqlite3_column_int64(stmt, 5))
        }
    }

    @discardableResult
    public func createQueue(name: String) throws -> Int64 {
        lock.lock()
        defer { lock.unlock() }
        try run("INSERT INTO queues(name, track_ids, current_index, position_ms, updated_at) VALUES (?, '', -1, 0, ?);") { stmt in
            bindText(stmt, 1, name)
            sqlite3_bind_int64(stmt, 2, nowMs())
        }
        return sqlite3_last_insert_rowid(db)
    }

    public func saveQueue(id: Int64, trackIds: [Int64], index: Int, positionMs: Int64) throws {
        try run("UPDATE queues SET track_ids=?, current_index=?, position_ms=?, updated_at=? WHERE id=?;") { stmt in
            bindText(stmt, 1, trackIds.map { String($0) }.joined(separator: ","))
            sqlite3_bind_int(stmt, 2, Int32(index))
            sqlite3_bind_int64(stmt, 3, positionMs)
            sqlite3_bind_int64(stmt, 4, nowMs())
            sqlite3_bind_int64(stmt, 5, id)
        }
    }

    public func renameQueue(id: Int64, name: String) throws {
        try run("UPDATE queues SET name=? WHERE id=?;") { stmt in
            bindText(stmt, 1, name)
            sqlite3_bind_int64(stmt, 2, id)
        }
    }

    public func deleteQueue(id: Int64) throws {
        try run("DELETE FROM queues WHERE id=?;") { sqlite3_bind_int64($0, 1, id) }
    }

    // MARK: - History & Metadata Restore (Backup / Sync / Year Report)

    public func allHistory() throws -> [HistoryRow] {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "SELECT track_id, played_at, listened_ms FROM history ORDER BY played_at ASC;", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        var out: [HistoryRow] = []
        while sqlite3_step(stmt) == SQLITE_ROW {
            out.append(HistoryRow(
                trackId: sqlite3_column_int64(stmt, 0),
                playedAt: sqlite3_column_int64(stmt, 1),
                listenedMs: sqlite3_column_int64(stmt, 2)
            ))
        }
        return out
    }

    public func historyBetween(fromMs: Int64, toMs: Int64) throws -> [HistoryRow] {
        lock.lock()
        defer { lock.unlock() }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "SELECT track_id, played_at, listened_ms FROM history WHERE played_at >= ? AND played_at < ? ORDER BY played_at ASC;", -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        sqlite3_bind_int64(stmt, 1, fromMs)
        sqlite3_bind_int64(stmt, 2, toMs)
        var out: [HistoryRow] = []
        while sqlite3_step(stmt) == SQLITE_ROW {
            out.append(HistoryRow(
                trackId: sqlite3_column_int64(stmt, 0),
                playedAt: sqlite3_column_int64(stmt, 1),
                listenedMs: sqlite3_column_int64(stmt, 2)
            ))
        }
        return out
    }

    public func availableYears() throws -> [Int] {
        lock.lock()
        defer { lock.unlock() }
        var firstStmt: OpaquePointer?
        var nextStmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "SELECT MAX(played_at) FROM history;", -1, &firstStmt, nil) == SQLITE_OK,
              sqlite3_prepare_v2(db, "SELECT MAX(played_at) FROM history WHERE played_at < ?;", -1, &nextStmt, nil) == SQLITE_OK else {
            sqlite3_finalize(firstStmt)
            sqlite3_finalize(nextStmt)
            throw DbError.prepareFailed(errorMessage())
        }
        defer {
            sqlite3_finalize(firstStmt)
            sqlite3_finalize(nextStmt)
        }
        guard sqlite3_step(firstStmt) == SQLITE_ROW, sqlite3_column_type(firstStmt, 0) != SQLITE_NULL else {
            return []
        }
        let cal = Calendar.current
        var years: [Int] = []
        var currentMs: Int64? = sqlite3_column_int64(firstStmt, 0)
        while let ms = currentMs {
            let date = Date(timeIntervalSince1970: Double(ms) / 1000.0)
            let year = cal.component(.year, from: date)
            years.append(year)
            var cutoff: Int64
            if let startOfYear = cal.date(from: DateComponents(year: year, month: 1, day: 1)) {
                cutoff = Int64(startOfYear.timeIntervalSince1970 * 1000.0)
            } else {
                cutoff = ms - 1
            }
            if cutoff >= ms { cutoff = ms - 1 }
            sqlite3_reset(nextStmt)
            sqlite3_bind_int64(nextStmt, 1, cutoff)
            if sqlite3_step(nextStmt) == SQLITE_ROW && sqlite3_column_type(nextStmt, 0) != SQLITE_NULL {
                currentMs = sqlite3_column_int64(nextStmt, 0)
            } else {
                currentMs = nil
            }
        }
        return years
    }

    @discardableResult
    public func importHistory(_ rows: [HistoryRow]) throws -> Int {
        guard !rows.isEmpty else { return 0 }
        return try inTransaction {
            var existsStmt: OpaquePointer?
            var dupStmt: OpaquePointer?
            var insStmt: OpaquePointer?
            guard sqlite3_prepare_v2(db, "SELECT 1 FROM tracks WHERE id=? LIMIT 1;", -1, &existsStmt, nil) == SQLITE_OK,
                  sqlite3_prepare_v2(db, "SELECT 1 FROM history WHERE track_id=? AND played_at=? LIMIT 1;", -1, &dupStmt, nil) == SQLITE_OK,
                  sqlite3_prepare_v2(db, "INSERT INTO history(track_id, played_at, listened_ms) VALUES (?, ?, ?);", -1, &insStmt, nil) == SQLITE_OK else {
                sqlite3_finalize(existsStmt)
                sqlite3_finalize(dupStmt)
                sqlite3_finalize(insStmt)
                throw DbError.prepareFailed(errorMessage())
            }
            defer {
                sqlite3_finalize(existsStmt)
                sqlite3_finalize(dupStmt)
                sqlite3_finalize(insStmt)
            }
            var added = 0
            for h in rows {
                sqlite3_reset(existsStmt)
                sqlite3_bind_int64(existsStmt, 1, h.trackId)
                guard sqlite3_step(existsStmt) == SQLITE_ROW else { continue }

                sqlite3_reset(dupStmt)
                sqlite3_bind_int64(dupStmt, 1, h.trackId)
                sqlite3_bind_int64(dupStmt, 2, h.playedAt)
                if sqlite3_step(dupStmt) == SQLITE_ROW { continue }

                sqlite3_reset(insStmt)
                sqlite3_bind_int64(insStmt, 1, h.trackId)
                sqlite3_bind_int64(insStmt, 2, h.playedAt)
                sqlite3_bind_int64(insStmt, 3, h.listenedMs)
                if sqlite3_step(insStmt) == SQLITE_DONE { added += 1 }
            }
            return added
        }
    }

    public func restoreTrackMeta(id: Int64, rating: Int?, playCount: Int?, lastPlayedAt: Int64?, lyricOffsetMs: Int?,
                                 firstPlayedAt: Int64? = nil, skipCount: Int? = nil, resumeMs: Int64? = nil) throws {
        lock.lock()
        defer { lock.unlock() }
        let sql = """
        UPDATE tracks SET
            rating = CASE WHEN ? > 0 THEN ? ELSE rating END,
            play_count = MAX(play_count, ?),
            last_played_at = CASE WHEN ? IS NULL THEN last_played_at WHEN last_played_at IS NULL THEN ? ELSE MAX(last_played_at, ?) END,
            lyric_offset_ms = CASE WHEN ? <> 0 THEN ? ELSE lyric_offset_ms END,
            first_played_at = CASE WHEN ? IS NULL THEN first_played_at WHEN first_played_at IS NULL THEN ? ELSE MIN(first_played_at, ?) END,
            skip_count = MAX(skip_count, ?),
            resume_ms = CASE WHEN resume_ms = 0 THEN ? ELSE resume_ms END
        WHERE id = ?;
        """
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else {
            throw DbError.prepareFailed(errorMessage())
        }
        defer { sqlite3_finalize(stmt) }
        let r = Int32(min(5, max(0, rating ?? 0)))
        let pc = Int32(max(0, playCount ?? 0))
        let lo = Int32(lyricOffsetMs ?? 0)
        sqlite3_bind_int(stmt, 1, r)
        sqlite3_bind_int(stmt, 2, r)
        sqlite3_bind_int(stmt, 3, pc)
        bindOptionalInt64(stmt, 4, lastPlayedAt)
        bindOptionalInt64(stmt, 5, lastPlayedAt)
        bindOptionalInt64(stmt, 6, lastPlayedAt)
        sqlite3_bind_int(stmt, 7, lo)
        sqlite3_bind_int(stmt, 8, lo)
        bindOptionalInt64(stmt, 9, firstPlayedAt)
        bindOptionalInt64(stmt, 10, firstPlayedAt)
        bindOptionalInt64(stmt, 11, firstPlayedAt)
        sqlite3_bind_int(stmt, 12, Int32(max(0, skipCount ?? 0)))
        sqlite3_bind_int64(stmt, 13, max(0, resumeMs ?? 0))
        sqlite3_bind_int64(stmt, 14, id)
        if sqlite3_step(stmt) != SQLITE_DONE { throw DbError.stepFailed(errorMessage()) }
    }
}
