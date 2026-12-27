import SQLite3
import XCTest
@testable import OldPlayerCore

/// Checks `shared/testdata/query.json`, which the C# tests write and the Kotlin tests check too.
final class QueryTests: XCTestCase {
    private var data: [String: Any] = [:]
    private var songs: [Track] = []
    private var scene = FormatScene.plain
    private var now: Int64 = 0

    override func setUpWithError() throws {
        var root = URL(fileURLWithPath: #filePath)
        for _ in 0..<5 { root.deleteLastPathComponent() }
        let bytes = try Data(contentsOf: root.appendingPathComponent("shared/testdata/query.json"))
        data = try XCTUnwrap(JSONSerialization.jsonObject(with: bytes) as? [String: Any])
        now = try XCTUnwrap(data["now"] as? NSNumber).int64Value
        let minutes = try XCTUnwrap(data["zoneMinutes"] as? NSNumber).intValue
        scene = FormatScene(zone: TimeZone(secondsFromGMT: minutes * 60), extra: try XCTUnwrap(data["extra"] as? [String: String]))
        songs = try XCTUnwrap(data["tracks"] as? [[String: Any]]).map { o in
            func text(_ n: String) -> String { o[n] as? String ?? "" }
            func long(_ n: String) -> Int64? { (o[n] as? NSNumber)?.int64Value }
            func int(_ n: String) -> Int { (o[n] as? NSNumber)?.intValue ?? 0 }
            func double(_ n: String) -> Double? { (o[n] as? NSNumber)?.doubleValue }
            var t = Track(id: long("id") ?? 0, uri: text("uri"), title: text("title"), artist: text("artist"), album: text("album"))
            t.albumArtist = text("albumArtist"); t.genre = text("genre"); t.composer = text("composer")
            t.year = int("year"); t.trackNo = int("trackNo"); t.discNo = int("discNo"); t.durationMs = long("durationMs") ?? 0
            t.codec = text("codec"); t.sampleRate = int("sampleRate"); t.bitDepth = int("bitDepth"); t.channels = int("channels"); t.bitRate = int("bitRate")
            t.size = long("size") ?? 0; t.addedAt = long("addedAt") ?? 0; t.modifiedAt = long("modifiedAt") ?? 0
            t.playCount = int("playCount"); t.skipCount = int("skipCount"); t.rating = int("rating")
            t.firstPlayedAt = long("firstPlayedAt"); t.lastPlayedAt = long("lastPlayedAt")
            t.trackGain = double("trackGain"); t.albumGain = double("albumGain"); t.trackPeak = double("trackPeak")
            t.tags = TagSet(stored: o["tags"] as? [String: String] ?? [:])
            return t
        }
    }

    func testPatterns() throws {
        for c in try XCTUnwrap(data["formats"] as? [[String: Any]]) {
            let pattern = try XCTUnwrap(c["pattern"] as? String)
            let f = try? TitleFormat.parse(pattern)
            XCTAssertEqual(f == nil, c["error"] as? Bool, pattern)
            guard let f else { continue }
            XCTAssertEqual(songs.map { f.apply($0, scene: scene) }, c["results"] as? [String], pattern)
            XCTAssertEqual(songs.map { f.find($0, scene: scene) != nil }, c["found"] as? [Bool], pattern)
        }
    }

    func testSearches() throws {
        let names = TrackQuery.names(in: songs)
        for c in try XCTUnwrap(data["searches"] as? [[String: Any]]) {
            let text = try XCTUnwrap(c["text"] as? String)
            var kind = "plain"
            var ids: [Int64] = []
            switch TrackQuery.parse(text, tagNames: names, scene: scene) {
            case .plain: break
            case .failed: kind = "error"
            case .query(let q):
                kind = "query"
                ids = q.apply(songs, nowMs: now).map { $0.id }
            }
            XCTAssertEqual(kind, c["kind"] as? String, text)
            XCTAssertEqual(ids, (c["ids"] as? [NSNumber])?.map { $0.int64Value }, text)
        }
    }

    func testTags() throws {
        let c = try XCTUnwrap(data["tags"] as? [String: Any])
        let raw = try XCTUnwrap(c["raw"] as? [[String]]).map { ($0[0], $0[1]) }
        XCTAssertEqual(TagSet.from(raw).asDictionary, c["kept"] as? [String: String])
        XCTAssertEqual(ExtraTags.name(space: "id3", key: "TXXX", info: "Mood"), "Mood")
        XCTAssertEqual(ExtraTags.name(space: "itsk", key: "%A9cmt", info: nil) ?? "COMMENT", "COMMENT")
        XCTAssertEqual(ExtraTags.name(space: "itlk", key: "com.apple.iTunes.LABEL", info: nil), "LABEL")
        XCTAssertNil(ExtraTags.name(space: "id3", key: "TIT2", info: nil))
    }

    func testSmartListsCombineRulesWithASearch() {
        let spec = SmartSpec(rules: [SmartRule(field: "rating", op: ">=", value: "3")], query: "NOT artist IS queen SORT BY %year%")
        XCTAssertEqual(SmartPlaylistEngine.evaluate(tracks: songs, spec: spec, nowMs: now).map { $0.id }, [4, 2])
        XCTAssertEqual(SmartSpec.parse(spec.toJson()), spec)
        XCTAssertEqual(SmartSpec.parse("{\"matchAll\":true,\"rules\":[]}").query, "")
        XCTAssertTrue(SmartPlaylistEngine.evaluate(tracks: songs, spec: SmartSpec(query: "artist IS"), nowMs: now).isEmpty) // unfinished: nothing, not everything
        XCTAssertEqual(SmartPlaylistEngine.evaluate(tracks: songs, spec: SmartSpec(query: "epic"), nowMs: now).map { $0.id }, [1])
    }

    private func temporary(_ body: (String) throws -> Void) throws {
        let path = FileManager.default.temporaryDirectory.appendingPathComponent("op-\(UUID().uuidString).db").path
        defer { for end in ["", "-wal", "-shm"] { try? FileManager.default.removeItem(atPath: path + end) } }
        try body(path)
    }

    func testVersion3DatabasesKeepEverythingTheListenerMade() throws {
        try temporary { path in
            var raw: OpaquePointer?
            XCTAssertEqual(sqlite3_open(path, &raw), SQLITE_OK)
            let sql = """
            CREATE TABLE tracks(
                id INTEGER PRIMARY KEY, uri TEXT NOT NULL, title TEXT NOT NULL, artist TEXT NOT NULL, album TEXT NOT NULL,
                album_artist TEXT NOT NULL, genre TEXT NOT NULL, composer TEXT NOT NULL, year INTEGER NOT NULL,
                track_no INTEGER NOT NULL, disc_no INTEGER NOT NULL, duration_ms INTEGER NOT NULL, codec TEXT NOT NULL,
                sample_rate INTEGER NOT NULL, bit_depth INTEGER NOT NULL, channels INTEGER NOT NULL, bit_rate INTEGER NOT NULL,
                cue_start_ms INTEGER NOT NULL, cue_end_ms INTEGER, track_gain REAL, track_peak REAL, album_gain REAL,
                album_peak REAL, size INTEGER NOT NULL, modified_at INTEGER NOT NULL, added_at INTEGER NOT NULL,
                play_count INTEGER NOT NULL DEFAULT 0, last_played_at INTEGER, rating INTEGER NOT NULL DEFAULT 0,
                lyric_offset_ms INTEGER NOT NULL DEFAULT 0, UNIQUE(uri, cue_start_ms));
            CREATE TABLE playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, created_at INTEGER NOT NULL);
            CREATE TABLE smart_playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, rules_json TEXT NOT NULL, created_at INTEGER NOT NULL);
            CREATE TABLE playlist_items(playlist_id INTEGER NOT NULL REFERENCES playlists(id) ON DELETE CASCADE, position INTEGER NOT NULL,
                track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE, PRIMARY KEY(playlist_id, position));
            CREATE TABLE history(id INTEGER PRIMARY KEY, track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE, played_at INTEGER NOT NULL, listened_ms INTEGER NOT NULL);
            INSERT INTO tracks VALUES(7,'file:///a.mp3','A','B','C','','','',1999,1,1,1000,'MP3',44100,0,2,320,0,NULL,-3.5,0.9,NULL,NULL,55,66,77,12,2000,4,-250);
            INSERT INTO tracks VALUES(8,'media://item/1','N','B','C','','','',1999,1,1,1000,'MP3',44100,0,2,320,0,NULL,NULL,NULL,NULL,NULL,55,66,77,0,NULL,0,0);
            INSERT INTO playlists VALUES(3,'Mine',1);
            INSERT INTO playlist_items VALUES(3,0,8),(3,1,7);
            INSERT INTO smart_playlists VALUES(5,'Old','{}',1);
            INSERT INTO history VALUES(1,7,1500,900),(2,7,2000,900);
            PRAGMA user_version=3;
            """
            XCTAssertEqual(sqlite3_exec(raw, sql, nil, nil, nil), SQLITE_OK)
            sqlite3_close(raw)

            for _ in 0..<2 { // the second time nothing is left to do
                let db = try LibraryDb(path: path)
                let t = try XCTUnwrap(db.allTracks().first { $0.id == 7 })
                XCTAssertEqual([t.playCount, t.rating, t.lyricOffsetMs, Int(t.lastPlayedAt ?? 0), Int(t.firstPlayedAt ?? 0)], [12, 4, -250, 2000, 1500])
                XCTAssertEqual(t.trackGain, -3.5)
                XCTAssertEqual(t.size, 0) // read again
                XCTAssertEqual(try db.allTracks().first { $0.id == 8 }?.size, 55)
                XCTAssertEqual(try db.playlistTracks(playlistId: 3).map { $0.id }, [8, 7])
                XCTAssertEqual(try db.allSmartPlaylists().map { $0.name }, ["Old"])
                XCTAssertEqual(try db.allHistory().count, 2)
            }
            let db = try LibraryDb(path: path)
            var t = try XCTUnwrap(db.allTracks().first { $0.id == 7 })
            t.size = 99; t.tags = TagSet.from([("mood", "calm")]); t.skipCount = 50; t.resumeMs = 50
            try db.upsert([t])
            let after = try XCTUnwrap(db.allTracks().first { $0.id == 7 })
            XCTAssertEqual(after.tags["Mood"], "calm")
            XCTAssertEqual([Int(after.size), after.skipCount, Int(after.resumeMs), after.playCount], [99, 0, 0, 12])
        }
    }

    func testWhatVersion4AddsSurvivesABackup() throws {
        let a = try LibraryDb(path: ":memory:")
        let b = try LibraryDb(path: ":memory:")
        for db in [a, b] { try db.upsert(songs) }
        let id = try XCTUnwrap(a.allTracks().first { $0.title == "Yesterday" }).id
        try a.setResume(id: id, positionMs: 5000)
        try a.recordSkip(id: id)
        try a.addBookmark(trackId: id, positionMs: 1000, name: "solo")
        try a.addBookmark(trackId: id, positionMs: 1000, name: "bridge")
        try a.setOwnLyrics(trackId: id, text: "[00:01.00]mine", savedAt: 200)
        try a.setOwnLyrics(trackId: id, text: "older", savedAt: 100)
        try a.setOwnLyrics(trackId: 999, text: "nobody's")
        let folder = try a.createPlaylistFolder(name: "Trips")
        try a.movePlaylist(id: a.createPlaylist(name: "Car"), smart: false, folder: folder)
        try a.movePlaylist(id: a.createSmartPlaylist(name: "Loud", rulesJson: "{}"), smart: true, folder: folder)

        _ = try Backup.restore(db: b, data: Backup.parse(Backup.exportJson(db: a, settings: BackupSettings())))
        let got = try XCTUnwrap(b.allTracks().first { $0.title == "Yesterday" })
        XCTAssertEqual(got.resumeMs, 5000)
        XCTAssertEqual(got.skipCount, 1)
        XCTAssertEqual(try b.bookmarks(trackId: got.id).map { $0.name }, ["bridge"])
        XCTAssertEqual(try b.ownLyrics(trackId: got.id), "[00:01.00]mine")
        XCTAssertEqual(try b.allOwnLyrics().count, 1)
        let there = try XCTUnwrap(b.playlistFolders().first)
        XCTAssertEqual(there.name, "Trips")
        XCTAssertEqual(try b.allPlaylists().map { $0.folderId }, [there.id])
        XCTAssertEqual(try b.allSmartPlaylists().map { $0.folderId }, [there.id])
        try b.deletePlaylistFolder(id: there.id)
        XCTAssertEqual(try b.allPlaylists().map { $0.folderId }, [nil])

        let queue = try a.createQueue(name: "Later")
        try a.saveQueue(id: queue, trackIds: [3, 1, 3], index: 2, positionMs: 777)
        let saved = try XCTUnwrap(a.savedQueues().first)
        XCTAssertEqual(saved.trackIds, [3, 1, 3])
        XCTAssertEqual([saved.index, Int(saved.positionMs)], [2, 777])
        try a.remove(uris: [songs[3].uri])
        XCTAssertTrue(try a.bookmarks().isEmpty)
        XCTAssertTrue(try a.allOwnLyrics().isEmpty)
        try b.deleteOwnLyrics(trackId: got.id)
        XCTAssertNil(try b.ownLyrics(trackId: got.id))
    }
}
