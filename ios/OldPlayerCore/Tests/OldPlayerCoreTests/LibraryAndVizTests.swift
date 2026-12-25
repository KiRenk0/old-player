import XCTest
import SQLite3
@testable import OldPlayerCore

final class LibraryAndVizTests: XCTestCase {
    private func repoRoot() -> URL {
        URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
    }

    private func tempDbUrl() -> URL {
        FileManager.default.temporaryDirectory.appendingPathComponent("oldplayer-test-\(UUID().uuidString).db")
    }

    func testLibraryDbUpsertPlaylistsAndStats() throws {
        let url = tempDbUrl()
        defer { try? FileManager.default.removeItem(at: url) }

        let db = try LibraryDb(path: url.path)
        let track = Track(
            uri: "file:///music/one.flac",
            title: "One",
            artist: "Artist A",
            album: "Album 1",
            year: 2005,
            trackNo: 1,
            durationMs: 180_000,
            codec: "FLAC",
            sampleRate: 44100,
            bitDepth: 16,
            channels: 2,
            size: 12345,
            modifiedAt: 100
        )
        try db.upsert([track])
        let loaded = try db.allTracks()
        XCTAssertEqual(loaded.count, 1)
        let id = loaded[0].id

        try db.setRating(id: id, rating: 5)
        try db.setLyricOffset(id: id, offsetMs: -250)
        try db.recordPlay(id: id, listenedMs: 120_000)

        // Rescan upsert must preserve rating, lyricOffsetMs, playCount, and id.
        var updated = track
        updated.title = "One Remastered"
        updated.modifiedAt = 200
        try db.upsert([updated])

        let after = try db.allTracks()
        XCTAssertEqual(after.count, 1)
        XCTAssertEqual(after[0].id, id)
        XCTAssertEqual(after[0].title, "One Remastered")
        XCTAssertEqual(after[0].rating, 5)
        XCTAssertEqual(after[0].lyricOffsetMs, -250)
        XCTAssertEqual(after[0].playCount, 1)

        let pid = try db.createPlaylist(name: "Favorites")
        try db.addToPlaylist(playlistId: pid, trackIds: [id])
        XCTAssertEqual(try db.allPlaylists().count, 1)
        XCTAssertEqual(try db.playlistTracks(playlistId: pid).map(\.id), [id])

        let totals = try db.totals(since: 0)
        XCTAssertEqual(totals.plays, 1)
        XCTAssertEqual(totals.listenedMs, 120_000)
        XCTAssertEqual(try db.recent(limit: 10).map(\.id), [id])
    }

    func testLibraryDbMigrationFromV1() throws {
        let url = tempDbUrl()
        defer { try? FileManager.default.removeItem(at: url) }

        var raw: OpaquePointer?
        XCTAssertEqual(sqlite3_open(url.path, &raw), SQLITE_OK)
        let v1Sql = """
        CREATE TABLE tracks(
            id INTEGER PRIMARY KEY, uri TEXT NOT NULL, title TEXT NOT NULL, artist TEXT NOT NULL, album TEXT NOT NULL,
            album_artist TEXT NOT NULL, genre TEXT NOT NULL, composer TEXT NOT NULL, year INTEGER NOT NULL,
            track_no INTEGER NOT NULL, disc_no INTEGER NOT NULL, duration_ms INTEGER NOT NULL, codec TEXT NOT NULL,
            sample_rate INTEGER NOT NULL, bit_depth INTEGER NOT NULL, channels INTEGER NOT NULL, bit_rate INTEGER NOT NULL,
            cue_start_ms INTEGER NOT NULL, cue_end_ms INTEGER, track_gain REAL, track_peak REAL, album_gain REAL,
            album_peak REAL, size INTEGER NOT NULL, modified_at INTEGER NOT NULL, added_at INTEGER NOT NULL,
            play_count INTEGER NOT NULL DEFAULT 0, last_played_at INTEGER, rating INTEGER NOT NULL DEFAULT 0,
            UNIQUE(uri, cue_start_ms));
        CREATE TABLE playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, created_at INTEGER NOT NULL);
        CREATE TABLE playlist_items(playlist_id INTEGER NOT NULL, position INTEGER NOT NULL, track_id INTEGER NOT NULL, PRIMARY KEY(playlist_id, position));
        CREATE TABLE history(id INTEGER PRIMARY KEY, track_id INTEGER NOT NULL, played_at INTEGER NOT NULL, listened_ms INTEGER NOT NULL);
        INSERT INTO tracks(uri,title,artist,album,album_artist,genre,composer,year,track_no,disc_no,duration_ms,codec,sample_rate,bit_depth,channels,bit_rate,cue_start_ms,size,modified_at,added_at,play_count,rating)
        VALUES('file:///old.mp3','Old','A','B','','','',1999,1,1,1000,'MP3',44100,16,2,320,0,10,10,10,7,4);
        PRAGMA user_version = 1;
        """
        XCTAssertEqual(sqlite3_exec(raw, v1Sql, nil, nil, nil), SQLITE_OK)
        sqlite3_close(raw)

        let db = try LibraryDb(path: url.path)
        let tracks = try db.allTracks()
        XCTAssertEqual(tracks.count, 1)
        XCTAssertEqual(tracks[0].playCount, 7)
        XCTAssertEqual(tracks[0].rating, 4)
        XCTAssertEqual(tracks[0].lyricOffsetMs, 0)
    }

    func testVizBookAndQuality() throws {
        let vizUrl = repoRoot().appendingPathComponent("shared/viz-presets.json")
        let vizJson = try String(contentsOf: vizUrl, encoding: .utf8)
        let book = try VizBook.load(json: vizJson)
        XCTAssertEqual(book.presets.count, 14)
        XCTAssertEqual(book.alchemy.warps.count, 10)
        XCTAssertEqual(book.alchemy.casts.count, 8)

        let eqUrl = repoRoot().appendingPathComponent("shared/eq-presets.json")
        let eqJson = try String(contentsOf: eqUrl, encoding: .utf8)
        let eqPresets = try EqPreset.load(json: eqJson)
        XCTAssertEqual(eqPresets.count, 10)

        let hd = VizQuality.renderSize(width: 1080, height: 1920, lowRes: false)
        XCTAssertEqual(hd.width, 1080)
        XCTAssertEqual(hd.height, 1920)
        let low = VizQuality.renderSize(width: 1080, height: 1920, lowRes: true)
        XCTAssertLessThanOrEqual(low.width, 200)
        XCTAssertLessThan(low.height, 1920)
    }

    func testAudioAnalyzerIdleAndSignal() {
        let analyzer = AudioAnalyzer()
        for _ in 0..<60 {
            analyzer.update(source: { _, _ in false }, sampleRate: 44100, barCount: 64, elapsed: 0.1)
        }
        XCTAssertTrue(analyzer.idle)

        let tone = (0..<AudioAnalyzer.snapshotSize).map { Float(sin(2.0 * Double.pi * 440.0 * Double($0) / 44100.0)) * 0.7 }
        analyzer.update(source: { l, r in
            l = tone
            r = tone
            return true
        }, sampleRate: 44100, barCount: 64, elapsed: 0.016)
        XCTAssertFalse(analyzer.idle)
        XCTAssertGreaterThan(analyzer.level, 0.2)
    }

    func testPlaybackQueue() {
        let q = PlaybackQueue()
        let tracks = (1...3).map { Track(id: Int64($0), uri: "file:///\($0).mp3", title: "T\($0)") }
        q.setQueue(tracks, startIndex: 0)
        XCTAssertEqual(q.current?.track.id, 1)
        q.move(from: 2, to: 1)
        XCTAssertEqual(q.items.map(\.track.id), [1, 3, 2])
        q.sleepStopAfterTrack = true
        XCTAssertNil(q.peekNextIndex(manual: false))
        XCTAssertEqual(q.peekNextIndex(manual: true), 1)
        XCTAssertNil(q.advance(manual: false))
        XCTAssertFalse(q.sleepStopAfterTrack)
        q.repeatMode = .all
        XCTAssertEqual(q.advance(manual: false)?.track.id, 3)
        XCTAssertEqual(q.advance(manual: false)?.track.id, 2)
        XCTAssertEqual(q.advance(manual: false)?.track.id, 1)
    }
}
