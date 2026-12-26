import XCTest
@testable import OldPlayerCore

final class Phase2Tests: XCTestCase {
    private func repoRoot() -> URL {
        URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
    }

    private func tempUrl(_ ext: String) -> URL {
        FileManager.default.temporaryDirectory.appendingPathComponent("op-p2-\(UUID().uuidString).\(ext)")
    }

    func testSmartPlaylistsAndDbPersistence() throws {
        let dbUrl = tempUrl("db")
        defer { try? FileManager.default.removeItem(at: dbUrl) }
        let db = try LibraryDb(path: dbUrl.path)

        let nowMs = Int64(Date().timeIntervalSince1970 * 1000.0)
        let oldPlayed = nowMs - 45 * 86_400_000
        let t1 = Track(uri: "file:///a.flac", title: "Alpha", artist: "Beatles", album: "Old", genre: "Rock", year: 1969, durationMs: 200_000, codec: "FLAC", addedAt: nowMs, playCount: 10, lastPlayedAt: oldPlayed, rating: 5)
        let t2 = Track(uri: "file:///b.mp3", title: "Beta", artist: "Artist B", album: "New", genre: "Pop", year: 2022, durationMs: 180_000, codec: "MP3", addedAt: nowMs, playCount: 2, lastPlayedAt: nowMs, rating: 3)
        try db.upsert([t1, t2])
        let all = try db.allTracks()
        try db.setRating(id: all[0].id, rating: 5)
        try db.restoreTrackMeta(id: all[0].id, rating: 5, playCount: 10, lastPlayedAt: oldPlayed, lyricOffsetMs: 0)
        try db.restoreTrackMeta(id: all[1].id, rating: 3, playCount: 2, lastPlayedAt: nowMs, lyricOffsetMs: 0)
        let loaded = try db.allTracks()

        let spec = SmartSpec(matchAll: true, rules: [
            SmartRule(field: "year", op: "<", value: "2000"),
            SmartRule(field: "rating", op: ">=", value: "4"),
            SmartRule(field: "genre", op: "contains", value: "rock")
        ], sortBy: "rating", sortDesc: true)

        let json = spec.toJson()
        let reparsed = SmartSpec.parse(json)
        XCTAssertEqual(reparsed, spec)

        let hits = SmartPlaylistEngine.evaluate(tracks: loaded, spec: reparsed, nowMs: nowMs)
        XCTAssertEqual(hits.map(\.title), ["Alpha"])

        let spId = try db.createSmartPlaylist(name: "Classics", rulesJson: json)
        let sps = try db.allSmartPlaylists()
        XCTAssertEqual(sps.count, 1)
        XCTAssertEqual(sps[0].id, spId)
        try db.updateSmartPlaylist(id: spId, name: "Classic Rock", rulesJson: json)
        XCTAssertEqual(try db.allSmartPlaylists()[0].name, "Classic Rock")
        try db.deleteSmartPlaylist(id: spId)
        XCTAssertTrue(try db.allSmartPlaylists().isEmpty)
        XCTAssertEqual(SmartPlaylistPresets.all.count, 4)
    }

    func testM3uExportParseAndMatch() {
        let t1 = Track(id: 1, uri: "file:///music/hello.flac", title: "Hello", artist: "Adele", album: "25", durationMs: 295_000)
        let t2 = Track(id: 2, uri: "file:///music/sky.mp3", title: "Sky", artist: "Band", album: "One", durationMs: 180_000)
        let m3uText = M3u.export([t1, t2])
        let entries = M3u.parse(m3uText)
        XCTAssertEqual(entries.count, 2)
        let result = M3u.match(entries: entries, library: [t1, t2])
        XCTAssertEqual(result.matched.map(\.id), [1, 2])
        XCTAssertEqual(result.total, 2)

        // Match relocated file by filename & artist/title hint
        let movedEntries = M3u.parse("#EXTM3U\n#EXTINF:295,Adele - Hello\n/other/folder/hello.flac\n")
        XCTAssertEqual(M3u.match(entries: movedEntries, library: [t1, t2]).matched.map(\.id), [1])
    }

    func testDuplicateFinder() {
        let lossy = Track(id: 1, uri: "file:///a.mp3", title: "Same", artist: "Artist", durationMs: 200_000, codec: "MP3", bitRate: 320, size: 8_000_000)
        let lossless = Track(id: 2, uri: "file:///a.flac", title: "Same", artist: "Artist", durationMs: 200_500, codec: "FLAC", sampleRate: 44100, bitDepth: 16, size: 25_000_000)
        let unique = Track(id: 3, uri: "file:///b.mp3", title: "Other", artist: "Artist", durationMs: 150_000, codec: "MP3", size: 4_000_000)
        let groups = DuplicateFinder.find([lossy, lossless, unique])
        XCTAssertEqual(groups.count, 1)
        XCTAssertEqual(groups[0].recommended.id, 2) // FLAC preferred
    }

    func testBackupExportParseAndRestore() throws {
        let db1Url = tempUrl("db")
        let db2Url = tempUrl("db")
        defer {
            try? FileManager.default.removeItem(at: db1Url)
            try? FileManager.default.removeItem(at: db2Url)
        }
        let db1 = try LibraryDb(path: db1Url.path)
        let t = Track(uri: "file:///music/song.flac", title: "Song", artist: "Singer", album: "LP", durationMs: 210_000, codec: "FLAC")
        try db1.upsert([t])
        let id1 = try db1.allTracks()[0].id
        try db1.setRating(id: id1, rating: 4)
        try db1.setLyricOffset(id: id1, offsetMs: -300)
        try db1.recordPlay(id: id1, listenedMs: 120_000)
        let pid = try db1.createPlaylist(name: "Roadtrip")
        try db1.setPlaylistTracks(playlistId: pid, trackIds: [id1])
        try db1.createSmartPlaylist(name: "Loved", rulesJson: SmartPlaylistPresets.all[1].spec.toJson())

        let settings = BackupSettings(skin: "wmp9", viz: "alchemy", language: "zh", eqEnabled: true, eqGains: [1, 2, 0, 0, 0, 0, 0, 0, 0, 0], vizLowRes: true, wheelHapticIntensity: 0.8)
        let json = try Backup.exportJson(db: db1, settings: settings)
        let parsed = try Backup.parse(json)
        XCTAssertEqual(parsed.settings.skin, "wmp9")
        XCTAssertEqual(parsed.settings.vizLowRes, true)
        XCTAssertEqual(parsed.settings.wheelHapticIntensity, 0.8)

        let db2 = try LibraryDb(path: db2Url.path)
        try db2.upsert([t])
        let res = try Backup.restore(db: db2, data: parsed)
        XCTAssertEqual(res.tracksMatched, 1)
        XCTAssertEqual(res.playlistsRestored, 1)
        XCTAssertEqual(res.smartPlaylistsRestored, 1)
        XCTAssertEqual(res.historyAdded, 1)

        // Restoring again should deduplicate history and smart playlists.
        let res2 = try Backup.restore(db: db2, data: parsed)
        XCTAssertEqual(res2.historyAdded, 0)
        XCTAssertEqual(res2.smartPlaylistsRestored, 0)
    }

    func testYearReport() throws {
        let dbUrl = tempUrl("db")
        defer { try? FileManager.default.removeItem(at: dbUrl) }
        let db = try LibraryDb(path: dbUrl.path)
        let t = Track(uri: "file:///y.mp3", title: "Track Y", artist: "Artist Y", album: "Album Y", genre: "Jazz", durationMs: 180_000)
        try db.upsert([t])
        let id = try db.allTracks()[0].id
        try db.recordPlay(id: id, listenedMs: 180_000)
        let year = Calendar.current.component(.year, from: Date())
        let report = try YearReport.build(db: db, year: year)
        XCTAssertEqual(report.totalPlays, 1)
        XCTAssertEqual(report.totalMs, 180_000)
        XCTAssertEqual(report.uniqueTracks, 1)
        XCTAssertEqual(report.uniqueArtists, 1)
        XCTAssertEqual(report.topGenre, "Jazz")
    }

    func testWebDavSyncMergeAndMockSync() async throws {
        let dbUrl = tempUrl("db")
        defer { try? FileManager.default.removeItem(at: dbUrl) }
        let db = try LibraryDb(path: dbUrl.path)
        let t = Track(uri: "file:///sync.flac", title: "SyncSong", artist: "SyncArt", album: "Alb", durationMs: 180_000)
        try db.upsert([t])
        let tid = try db.allTracks()[0].id
        try db.recordPlay(id: tid, listenedMs: 100_000)

        let remoteMeta = BackupTrackMeta(ref: .from(try db.allTracks()[0]), rating: 5, playCount: 8, lastPlayedAt: Int64(Date().timeIntervalSince1970 * 1000.0) + 1000, lyricOffsetMs: 250)
        let remotePl = BackupPlaylist(name: "CloudList", createdAt: 100, items: [.from(try db.allTracks()[0])])
        let remoteSnap = SyncSnapshot(format: WebDavSync.formatName, version: 1, updatedAt: 100, tracks: [remoteMeta], playlists: [remotePl], smartPlaylists: [], history: [])
        let remoteJson = try WebDavSync.serialize(remoteSnap)

        var uploaded: String?
        let summary = try await WebDavSync.sync(
            db: db,
            folderUrl: "https://example.com/dav",
            user: "u",
            password: "p",
            get: { _ in remoteJson },
            put: { _, body in uploaded = body }
        )
        XCTAssertEqual(summary.tracksMerged, 1)
        XCTAssertEqual(summary.playlistsMerged, 1)
        XCTAssertNotNil(uploaded)
        let updated = try db.allTracks()[0]
        XCTAssertEqual(updated.rating, 5)
        XCTAssertEqual(updated.playCount, 8)
        XCTAssertEqual(updated.lyricOffsetMs, 250)
    }

    func testLastFmSignAndOfflineQueue() async throws {
        let sig = LastFmClient.sign(params: ["method": "auth.getMobileSession", "api_key": "k", "username": "u", "password": "p", "format": "json"], apiSecret: "secret")
        XCTAssertEqual(sig.count, 32)
        // Expected md5("api_keykmethodauth.getMobileSessionpasswordpusernameusecret")
        XCTAssertEqual(sig, LastFmClient.sign(params: ["username": "u", "password": "p", "api_key": "k", "method": "auth.getMobileSession"], apiSecret: "secret"))

        let qUrl = tempUrl("json")
        defer { try? FileManager.default.removeItem(at: qUrl) }
        let scrobbler = LastFmScrobbler(queueUrl: qUrl)
        let t = Track(uri: "file:///s.mp3", title: "Title", artist: "Artist", durationMs: 200_000)
        scrobbler.enqueue(track: t, startedAtSec: 1700000000)
        XCTAssertEqual(scrobbler.pendingCount, 1)

        let cfg = LastFmConfig(enabled: true, nowPlaying: false, apiKey: "k", apiSecret: "s", username: "u", sessionKey: "sk")
        let res = await scrobbler.flush(config: cfg) { _, batch in batch.count }
        XCTAssertEqual(res.submitted, 1)
        XCTAssertEqual(res.remaining, 0)
    }

    func testAutoEqParser() {
        let txt = """
        Preamp: -6.2 dB
        Filter 1: ON LSC Fc 105 Hz Gain 4.5 dB Q 0.70
        Filter 2: ON PK Fc 1200 Hz Gain -3.2 dB Q 2.10
        Filter 3: OFF PK Fc 3000 Hz Gain 2.0 dB Q 1.00
        Filter 4: ON HSC Fc 10000 Hz Gain -1.5 dB Q 0.70
        """
        let profile = AutoEqParser.parse(txt, fallbackName: "HD600")
        XCTAssertEqual(profile.name, "HD600")
        XCTAssertEqual(profile.preampDb, -6.2, accuracy: 1e-6)
        XCTAssertEqual(profile.bands.count, 4)
        XCTAssertEqual(profile.bands[0].kind, .lowShelf)
        XCTAssertEqual(profile.bands[1].kind, .peaking)
        XCTAssertFalse(profile.bands[2].enabled)
        XCTAssertEqual(profile.bands[3].kind, .highShelf)
    }

    func testZipReaderRejectsTraversal() {
        // Invalid short data
        XCTAssertThrowsError(try ZipReader.readEntries(from: Data([1, 2, 3])))
        // Minimal valid STORED zip containing a single file "hello.txt" with content "hi"
        let zip = makeStoredZip(name: "hello.txt", content: Data("hi".utf8))
        let entries = try? ZipReader.readEntries(from: zip)
        XCTAssertEqual(entries?.count, 1)
        XCTAssertEqual(entries?.first?.name, "hello.txt")
        XCTAssertEqual(entries?.first?.data, Data("hi".utf8))

        // Zip-slip path must be rejected
        let badZip = makeStoredZip(name: "../evil.js", content: Data("bad".utf8))
        XCTAssertThrowsError(try ZipReader.readEntries(from: badZip))
    }

    func testPluginSandboxWithSharedTestData() throws {
        let root = repoRoot()
        let apiJs = try String(contentsOf: root.appendingPathComponent("shared/plugin-api.js"), encoding: .utf8)
        let manifestJson = try String(contentsOf: root.appendingPathComponent("shared/testdata/plugin/plugin.json"), encoding: .utf8)
        let mainJs = try String(contentsOf: root.appendingPathComponent("shared/testdata/plugin/main.js"), encoding: .utf8)

        let manifest = try PluginManifest.parse(json: manifestJson)
        XCTAssertEqual(manifest.effects.count, 1)
        XCTAssertEqual(manifest.eqPresets.count, 1)

        final class MockHost: PluginRuntimeHost {
            var messages: [String] = []
            var logs: [String] = []
            var storage: [String: String] = [:]
            var controls: [String] = []
            var opened: [String] = []
            let sampleTrack = Track(id: 1, uri: "file:///song.mp3", title: "Song", artist: "Art", durationMs: 120_000)

            func log(level: String, text: String) { logs.append("\(level):\(text)") }
            func currentState() -> (track: Track?, playing: Bool, positionMs: Int64) { (sampleTrack, true, 5000) }
            func control(action: String, ms: Int64) { controls.append("\(action):\(ms)") }
            func message(_ text: String) { messages.append(text) }
            func openUrl(_ url: String) { opened.append(url) }
            func settingsDictionary() -> [String: Any] { ["server": "https://api.example.test", "token": "tok", "loud": true] }
            func languageCode() -> String { "en" }
            func appVersion() -> String { "1.8" }
            func loadStorage(key: String) -> String? { storage[key] }
            func saveStorage(key: String, value: String?) { storage[key] = value }
            func httpRequest(method: String, url: String, headers: [String: String], body: String?) -> PluginHttpResponse {
                PluginHttpResponse(status: 200, text: #"{"lyrics":"[00:01.00]Hello"}"#)
            }
            func findLibraryTracks(filter: [String: Any]) -> [Track] { [] }
            func createLibraryPlaylist(name: String, trackIds: [Int64]) -> Int64 { 0 }
        }

        let host = MockHost()
        let sandbox = try PluginSandbox(manifest: manifest, apiScript: apiJs, mainScript: mainJs, host: host)
        XCTAssertTrue(sandbox.description.lyrics)
        XCTAssertEqual(sandbox.description.commands.count, 2)

        sandbox.emitEvent(name: "track", data: PluginSandbox.trackDict(host.sampleTrack))
        sandbox.emitEvent(name: "state", data: ["playing": true])
        sandbox.emitEvent(name: "played", data: ["track": PluginSandbox.trackDict(host.sampleTrack), "startedAt": 1000, "listenedMs": 60000])
        XCTAssertTrue(host.messages.contains { $0.hasPrefix("track 1: Song") })
        XCTAssertTrue(host.messages.contains("state true"))
        XCTAssertTrue(host.messages.contains("played Song 1000 60000 total 1"))

        XCTAssertNil(sandbox.runCommand(index: 0, tracks: [host.sampleTrack]))
        XCTAssertTrue(host.controls.contains("seek:1234"))
        XCTAssertTrue(host.controls.contains("next:0"))
        XCTAssertEqual(host.opened.first, "https://example.org/?q=Song")

        // Failing command surfaces error without crashing host
        XCTAssertNotNil(sandbox.runCommand(index: 1, tracks: [host.sampleTrack]))

        // Lyrics lookup via mock HTTP works; file:// is blocked.
        XCTAssertEqual(sandbox.findLyrics(track: host.sampleTrack), "[00:01.00]Hello")
        XCTAssertNil(sandbox.findLyrics(track: Track(uri: "file:///x.mp3", title: "file")))
        XCTAssertNil(sandbox.findLyrics(track: Track(uri: "file:///y.mp3", title: "never")))

        // Also validate real repository plugins parse cleanly.
        let auroraJson = try String(contentsOf: root.appendingPathComponent("plugins/aurora/plugin.json"), encoding: .utf8)
        let aurora = try PluginManifest.parse(json: auroraJson)
        XCTAssertEqual(aurora.effects.count, 3)
        XCTAssertEqual(aurora.eqPresets.count, 2)

        let webSearchJson = try String(contentsOf: root.appendingPathComponent("plugins/web-search/plugin.json"), encoding: .utf8)
        let webSearch = try PluginManifest.parse(json: webSearchJson)
        XCTAssertEqual(webSearch.id, "web-search")
    }

    private func makeStoredZip(name: String, content: Data) -> Data {
        func u16(_ v: UInt16) -> [UInt8] { [UInt8(v & 0xFF), UInt8((v >> 8) & 0xFF)] }
        func u32(_ v: UInt32) -> [UInt8] { [UInt8(v & 0xFF), UInt8((v >> 8) & 0xFF), UInt8((v >> 16) & 0xFF), UInt8((v >> 24) & 0xFF)] }
        let nameBytes = [UInt8](name.utf8)
        let contentBytes = [UInt8](content)
        var local: [UInt8] = []
        local += u32(0x04034b50) + u16(20) + u16(0) + u16(0) + u16(0) + u16(0)
        local += u32(0) + u32(UInt32(contentBytes.count)) + u32(UInt32(contentBytes.count))
        local += u16(UInt16(nameBytes.count)) + u16(0) + nameBytes + contentBytes
        var cd: [UInt8] = []
        cd += u32(0x02014b50) + u16(20) + u16(20) + u16(0) + u16(0) + u16(0) + u16(0)
        cd += u32(0) + u32(UInt32(contentBytes.count)) + u32(UInt32(contentBytes.count))
        cd += u16(UInt16(nameBytes.count)) + u16(0) + u16(0) + u16(0) + u16(0) + u32(0) + u32(0) + nameBytes
        var eocd: [UInt8] = []
        eocd += u32(0x06054b50) + u16(0) + u16(0) + u16(1) + u16(1)
        eocd += u32(UInt32(cd.count)) + u32(UInt32(local.count)) + u16(0)
        return Data(local + cd + eocd)
    }
}
