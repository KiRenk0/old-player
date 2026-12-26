import XCTest
@testable import OldPlayerCore

final class Phase3Tests: XCTestCase {
    private func repoRoot() -> URL {
        URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
    }

    private func tempUrl(_ ext: String) -> URL {
        FileManager.default.temporaryDirectory.appendingPathComponent("op-p3-\(UUID().uuidString).\(ext)")
    }

    func testAllEightSkinsAndAlbumGain() throws {
        XCTAssertEqual(SkinId.allCases.map(\.rawValue), ["iphone", "ipod", "wmp9", "wmp10", "wmp11", "wmp12", "winamp", "zune"])

        let dbUrl = tempUrl("db")
        defer { try? FileManager.default.removeItem(at: dbUrl) }
        let db = try LibraryDb(path: dbUrl.path)
        try db.upsert([
            Track(uri: "file:///a1.flac", title: "A1", album: "LP"),
            Track(uri: "file:///a2.flac", title: "A2", album: "LP")
        ])
        let ids = try db.allTracks().map(\.id)
        try db.setAlbumGain(ids: ids, gain: -6.5, peak: 0.92)
        let after = try db.allTracks()
        for t in after {
            XCTAssertEqual(try XCTUnwrap(t.albumGain), -6.5, accuracy: 1e-6)
            XCTAssertEqual(try XCTUnwrap(t.albumPeak), 0.92, accuracy: 1e-6)
        }
    }

    func testOnlineCoversCacheAndMbidParsing() async {
        let mbid = OnlineCovers.parseMbid(json: #"{"release-groups":[{"id":"12345678-abcd-efgh-ijkl-123456789012"}]}"#)
        XCTAssertEqual(mbid, "12345678-abcd-efgh-ijkl-123456789012")
        XCTAssertNil(OnlineCovers.parseMbid(json: "not json"))

        let cacheDir = FileManager.default.temporaryDirectory.appendingPathComponent("op-covers-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: cacheDir) }
        let track = Track(uri: "file:///c.mp3", title: "T", artist: "Artist", album: "Album")
        let key1 = OnlineCovers.cacheKey(for: track)
        XCTAssertEqual(key1.count, 40) // SHA-1 hex

        var calls = 0
        let fakeJpg = Data([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10])
        let first = await OnlineCovers.shared.find(track: track, cacheFolder: cacheDir) { _, _ in
            calls += 1
            return fakeJpg
        }
        let second = await OnlineCovers.shared.find(track: track, cacheFolder: cacheDir) { _, _ in
            calls += 1
            return Data()
        }
        XCTAssertEqual(first, fakeJpg)
        XCTAssertEqual(second, fakeJpg)
        XCTAssertEqual(calls, 1) // cached hit!

        // Negative miss cache
        let missTrack = Track(uri: "file:///m.mp3", title: "M", artist: "Nobody", album: "Missing")
        var missCalls = 0
        let m1 = await OnlineCovers.shared.find(track: missTrack, cacheFolder: cacheDir) { _, _ in
            missCalls += 1
            return nil
        }
        let m2 = await OnlineCovers.shared.find(track: missTrack, cacheFolder: cacheDir) { _, _ in
            missCalls += 1
            return fakeJpg
        }
        XCTAssertNil(m1)
        XCTAssertNil(m2)
        XCTAssertEqual(missCalls, 1) // cached miss!
    }

    func testPluginCatalogParsingAndVersionCompare() throws {
        let json = try String(contentsOf: repoRoot().appendingPathComponent("plugins/catalog.json"), encoding: .utf8)
        let entries = try PluginCatalog.parse(json: json)
        XCTAssertEqual(entries.count, 3)
        XCTAssertTrue(entries.contains { $0.id == "aurora" })
        XCTAssertTrue(entries.contains { $0.id == "web-search" })
        XCTAssertTrue(entries.contains { $0.id == "listenbrainz" })

        XCTAssertEqual(PluginCatalog.compareVersions("1.10", "1.2"), 1)
        XCTAssertEqual(PluginCatalog.compareVersions("1.0.0", "1.0"), 0)
        XCTAssertEqual(PluginCatalog.compareVersions("0.9", "1.0"), -1)

        let auroraManifest = PluginManifest(
            api: 1, id: "aurora", name: "极光", nameEn: "Aurora",
            version: "0.9", author: "Old Player", about: "", aboutEn: "",
            hosts: [], permissions: [], settings: [], effects: [], eqPresets: [], themes: []
        )
        let auroraEntry = try XCTUnwrap(entries.first { $0.id == "aurora" })
        XCTAssertEqual(PluginCatalog.statusOf(entry: auroraEntry, installed: []), .notInstalled)
        XCTAssertEqual(PluginCatalog.statusOf(entry: auroraEntry, installed: [auroraManifest]), .updateAvailable)
    }

    func testUpdatesParseCompareAndRead() throws {
        XCTAssertEqual(Updates.parse("v1.8"), [1, 8, 0])
        XCTAssertEqual(Updates.parse("1.7.1"), [1, 7, 1])
        XCTAssertNil(Updates.parse("invalid"))
        XCTAssertTrue(Updates.isNewer("v1.9", than: "1.8"))
        XCTAssertFalse(Updates.isNewer("v1.8", than: "1.8.0"))

        let fakeSha = String(repeating: "a", count: 64)
        let payload = """
        {
          "tag_name": "v1.9",
          "html_url": "https://github.com/KiRenk0/old-player/releases/tag/v1.9",
          "assets": [
            {
              "name": "OldPlayer-1.9-ios-arm64-unsigned.ipa",
              "browser_download_url": "https://github.com/KiRenk0/old-player/releases/download/v1.9/OldPlayer-1.9-ios-arm64-unsigned.ipa",
              "size": 950000,
              "digest": "sha256:\(fakeSha)"
            }
          ]
        }
        """
        let rel = try Updates.read(json: payload, ending: "-ios-arm64-unsigned.ipa")
        XCTAssertEqual(rel.version, "1.9")
        XCTAssertEqual(rel.sha256, fakeSha)
        XCTAssertEqual(rel.size, 950000)

        XCTAssertThrowsError(try Updates.read(json: payload, ending: ".apk"))
    }

    func testLocalStatsSnapshot() {
        let now: Int64 = 1_767_225_600_000 // fixed epoch
        let day: Int64 = 86_400_000
        let t1 = Track(id: 1, uri: "file:///1.flac", title: "One", artist: "ArtA", album: "Alb1", genre: "Rock")
        let t2 = Track(id: 2, uri: "file:///2.mp3", title: "Two", artist: "ArtB", album: "Alb2", genre: "Jazz")
        let hist = [
            HistoryRow(trackId: 1, playedAt: now - 1 * day, listenedMs: 180_000),
            HistoryRow(trackId: 1, playedAt: now - 2 * day, listenedMs: 180_000),
            HistoryRow(trackId: 2, playedAt: now - 15 * day, listenedMs: 120_000),
            HistoryRow(trackId: 2, playedAt: now - 120 * day, listenedMs: 120_000)
        ]

        let s7 = LocalStats.summarize(tracks: [t1, t2], allHistory: hist, range: .days7, nowMs: now)
        XCTAssertEqual(s7.periodPlays, 2)
        XCTAssertEqual(s7.uniqueTracks, 1)
        XCTAssertEqual(s7.uniqueArtists, 1)
        XCTAssertEqual(s7.activeDays, 2)
        XCTAssertEqual(s7.allTimePlays, 4)
        XCTAssertEqual(s7.topGenres.first?.name, "Rock")

        let s30 = LocalStats.summarize(tracks: [t1, t2], allHistory: hist, range: .days30, nowMs: now)
        XCTAssertEqual(s30.periodPlays, 3)
        XCTAssertEqual(s30.uniqueTracks, 2)
        XCTAssertEqual(s30.uniqueArtists, 2)
    }

    func testDlnaXmlSoapAndRange() throws {
        let xml = """
        <root><device>
          <friendlyName>Living Room Speaker</friendlyName>
          <UDN>uuid:abc-123</UDN>
          <serviceList><service>
            <serviceType>urn:schemas-upnp-org:service:AVTransport:1</serviceType>
            <controlURL>/upnp/control/avtransport</controlURL>
          </service></serviceList>
        </device></root>
        """
        let dev = try XCTUnwrap(DlnaCaster.parseDeviceXml(locationUrl: "http://192.168.1.50:49152/desc.xml", xml: xml))
        XCTAssertEqual(dev.name, "Living Room Speaker")
        XCTAssertEqual(dev.controlUrl, "http://192.168.1.50:49152/upnp/control/avtransport")

        let track = Track(uri: "file:///s.flac", title: "A & B", artist: "Art", album: "Alb")
        let soap = DlnaCaster.buildSetUriSoap(mediaUrl: "http://192.168.1.10:8080/tok/s.flac", track: track, mimeType: "audio/flac")
        XCTAssertTrue(soap.contains("SetAVTransportURI"))
        // DIDL-Lite XML is escaped once, then escaped again inside SOAP <CurrentURIMetaData>.
        XCTAssertTrue(soap.contains("A &amp;amp; B"))

        XCTAssertEqual(DlnaCaster.mimeTypeFor("song.flac"), "audio/flac")
        XCTAssertEqual(DlnaCaster.mimeTypeFor("song.mp3"), "audio/mpeg")
        XCTAssertEqual(DlnaCaster.parseRange(header: "bytes=0-99", total: 1000)?.start, 0)
        XCTAssertEqual(DlnaCaster.parseRange(header: "bytes=0-99", total: 1000)?.end, 99)
        XCTAssertEqual(DlnaCaster.parseRange(header: "bytes=500-", total: 1000)?.end, 999)
        XCTAssertEqual(DlnaCaster.parseRange(header: "bytes=-200", total: 1000)?.start, 800)
        XCTAssertNil(DlnaCaster.parseRange(header: "bytes=2000-3000", total: 1000))
    }

    func testMediaLibraryUriAndDbIsolation() throws {
        let pid: UInt64 = 12345678901234567890
        let uri = MediaLibraryUri.make(persistentId: pid)
        XCTAssertEqual(uri, "media://item/12345678901234567890")
        XCTAssertTrue(MediaLibraryUri.isMediaLibrary(uri))
        XCTAssertEqual(MediaLibraryUri.parse(uri), pid)

        for bad in ["file:///a.mp3", "src://id/a.mp3", "media://item/", "media://item/abc", "media://item/-1", "media://item/123/extra"] {
            XCTAssertNil(MediaLibraryUri.parse(bad), "Expected nil for \(bad)")
        }

        let dbUrl = tempUrl("db")
        defer { try? FileManager.default.removeItem(at: dbUrl) }
        let db = try LibraryDb(path: dbUrl.path)
        try db.upsert([
            Track(uri: "file:///local.flac", title: "Local"),
            Track(uri: "src://srv/remote.mp3", title: "Remote"),
            Track(uri: uri, title: "Synced", artist: "Artist", codec: "M4A")
        ])

        let fetched = try XCTUnwrap(db.allTracks().first { $0.uri == uri })
        XCTAssertEqual(fetched.title, "Synced")
        try db.setRating(id: fetched.id, rating: 4)
        XCTAssertEqual(try db.allTracks().first { $0.uri == uri }?.rating, 4)

        try db.remove(uris: [uri])
        let remaining = try db.allTracks().map(\.uri)
        XCTAssertEqual(Set(remaining), ["file:///local.flac", "src://srv/remote.mp3"])
    }

    func testCarPlayBrowserTreeSearchAndQueue() throws {
        let prevLang = AppLang.isEnglish
        defer { AppLang.isEnglish = prevLang }

        let dbUrl = tempUrl("db")
        defer { try? FileManager.default.removeItem(at: dbUrl) }
        let db = try LibraryDb(path: dbUrl.path)
        try db.upsert([
            Track(uri: "file:///a1.flac", title: "Alpha", artist: "Band", album: "First LP", genre: "Rock", trackNo: 1, discNo: 1, durationMs: 100_000),
            Track(uri: "file:///a2.flac", title: "Beta", artist: "Band", album: "First LP", genre: "Rock", trackNo: 2, discNo: 1, durationMs: 120_000),
            Track(uri: "file:///b1.mp3", title: "Gamma", artist: "Solo", album: "Second", genre: "", trackNo: 1, discNo: 1, durationMs: 90_000)
        ])
        let all = try db.allTracks()
        let alpha = try XCTUnwrap(all.first { $0.title == "Alpha" })
        let beta = try XCTUnwrap(all.first { $0.title == "Beta" })
        try db.setRating(id: alpha.id, rating: 5)
        try db.recordPlay(id: beta.id, listenedMs: 120_000)
        let pid = try db.createPlaylist(name: "Drive Mix")
        try db.setPlaylistTracks(playlistId: pid, trackIds: [beta.id, alpha.id])
        let favRule = SmartSpec(matchAll: true, rules: [SmartRule(field: "rating", op: ">=", value: "4")]).toJson()
        _ = try db.createSmartPlaylist(name: "Top Rated", rulesJson: favRule)

        // Bilingual root labels
        AppLang.isEnglish = true
        let rootEn = CarPlayBrowser.children(db: db, parentId: CarPlayBrowser.rootId)
        XCTAssertEqual(rootEn.map(\.id), ["recent", "favorites", "albums", "artists", "songs", "genres", "playlists"])
        XCTAssertEqual(rootEn.first?.title, "Recently Played")

        AppLang.isEnglish = false
        let rootZh = CarPlayBrowser.children(db: db, parentId: CarPlayBrowser.rootId)
        XCTAssertEqual(rootZh.first?.title, "最近播放")

        // Recent & Favorites
        let recent = CarPlayBrowser.children(db: db, parentId: CarPlayBrowser.recentId)
        XCTAssertEqual(recent.map(\.title), ["Beta"])
        let favs = CarPlayBrowser.children(db: db, parentId: CarPlayBrowser.favoritesId)
        XCTAssertEqual(favs.map(\.title), ["Alpha"])

        // Songs with limit clamping
        let songsAll = CarPlayBrowser.children(db: db, parentId: CarPlayBrowser.songsId)
        XCTAssertEqual(songsAll.map(\.title), ["Alpha", "Beta", "Gamma"])
        let songsLimited = CarPlayBrowser.children(db: db, parentId: CarPlayBrowser.songsId, limit: 2)
        XCTAssertEqual(songsLimited.count, 2)

        // Albums drill-down and queue resolution
        let albums = CarPlayBrowser.children(db: db, parentId: CarPlayBrowser.albumsId)
        XCTAssertEqual(albums.count, 2)
        let firstAlbum = try XCTUnwrap(albums.first { $0.title == "First LP" })
        XCTAssertNotNil(firstAlbum.coverTrack)
        let albumSongs = CarPlayBrowser.children(db: db, parentId: firstAlbum.id)
        XCTAssertEqual(albumSongs.map(\.title), ["Alpha", "Beta"])
        let resolved = try XCTUnwrap(CarPlayBrowser.resolveQueue(db: db, mediaId: albumSongs[1].id))
        XCTAssertEqual(resolved.tracks.map(\.title), ["Alpha", "Beta"])
        XCTAssertEqual(resolved.startIndex, 1)

        // Artists & Genres
        let artists = CarPlayBrowser.children(db: db, parentId: CarPlayBrowser.artistsId)
        XCTAssertEqual(artists.count, 2)
        let band = try XCTUnwrap(artists.first { $0.title == "Band" })
        XCTAssertEqual(CarPlayBrowser.children(db: db, parentId: band.id).count, 2)

        let genres = CarPlayBrowser.children(db: db, parentId: CarPlayBrowser.genresId)
        XCTAssertEqual(genres.count, 2)
        let unknownGenre = try XCTUnwrap(genres.first { $0.title == "未知流派" })
        XCTAssertEqual(CarPlayBrowser.children(db: db, parentId: unknownGenre.id).map(\.title), ["Gamma"])

        // Playlists & Smart Playlists
        let pls = CarPlayBrowser.children(db: db, parentId: CarPlayBrowser.playlistsId)
        XCTAssertEqual(pls.count, 2)
        let mixNode = try XCTUnwrap(pls.first { $0.kind == .playlist })
        XCTAssertEqual(CarPlayBrowser.children(db: db, parentId: mixNode.id).map(\.title), ["Beta", "Alpha"])
        let smartNode = try XCTUnwrap(pls.first { $0.kind == .smartPlaylist })
        XCTAssertEqual(CarPlayBrowser.children(db: db, parentId: smartNode.id).map(\.title), ["Alpha"])

        // Search & search queue resolution
        let found = CarPlayBrowser.search(db: db, query: "alph")
        XCTAssertEqual(found.map(\.title), ["Alpha"])
        let searchQueue = try XCTUnwrap(CarPlayBrowser.resolveQueue(db: db, mediaId: found[0].id))
        XCTAssertEqual(searchQueue.tracks.map(\.title), ["Alpha"])
        XCTAssertEqual(searchQueue.startIndex, 0)
        XCTAssertEqual(CarPlayBrowser.search(db: db, query: "   ").count, 0)

        // Direct numeric fallback
        let direct = try XCTUnwrap(CarPlayBrowser.resolveQueue(db: db, mediaId: "\(beta.id)"))
        XCTAssertEqual(direct.tracks.map(\.title), ["Beta"])
        XCTAssertEqual(direct.startIndex, 0)
    }

    func testVocalRemoverAndKaraokeLyrics() throws {
        let sr = 48000
        let frames = sr / 2
        var stereo = [Float](repeating: 0, count: frames * 2)
        for i in 0..<frames {
            let v = Float(0.5 * sin(2.0 * Double.pi * 1000.0 * Double(i) / Double(sr)))
            stereo[i * 2] = v
            stereo[i * 2 + 1] = v
        }

        // Bypass check
        var bypassed = stereo
        let vr = VocalRemover(rate: sr, channels: 2)
        vr.set(enabled: false, vocalLevel: 0.0)
        vr.process(&bypassed, count: bypassed.count)
        XCTAssertEqual(bypassed, stereo)

        // Centered 1kHz vocal attenuation (> 14 dB)
        var cut = stereo
        vr.set(enabled: true, vocalLevel: 0.0)
        vr.process(&cut, count: cut.count)
        func rmsDb(_ arr: [Float], startFrame: Int) -> Double {
            var sum = 0.0
            let n = max(1, arr.count - startFrame * 2)
            for i in (startFrame * 2)..<arr.count { sum += Double(arr[i] * arr[i]) }
            return 20.0 * log10(max(1e-9, (sum / Double(n)).squareRoot()))
        }
        XCTAssertGreaterThan(rmsDb(stereo, startFrame: sr / 6) - rmsDb(cut, startFrame: sr / 6), 14.0)

        // Bass preservation at 80 Hz (< 2 dB loss)
        var bass = [Float](repeating: 0, count: frames * 2)
        for i in 0..<frames {
            let v = Float(0.5 * sin(2.0 * Double.pi * 80.0 * Double(i) / Double(sr)))
            bass[i * 2] = v
            bass[i * 2 + 1] = v
        }
        var bassCut = bass
        let vrBass = VocalRemover(rate: sr, channels: 2)
        vrBass.set(enabled: true, vocalLevel: 0.0)
        vrBass.process(&bassCut, count: bassCut.count)
        XCTAssertLessThan(rmsDb(bass, startFrame: sr / 6) - rmsDb(bassCut, startFrame: sr / 6), 2.0)

        // Karaoke tokenization & countdown
        let cjk = LyricParser.parse("[00:05.00]晴天故事里\n[00:10.00]再见")
        let tokens = cjk.lines[0].karaokeWords()
        XCTAssertEqual(tokens.count, 5)
        XCTAssertEqual(tokens.map(\.text).joined(), cjk.lines[0].text)
        XCTAssertEqual(cjk.lines[0].karaokeProgress(ms: 5000), 0.0, accuracy: 1e-6)
        XCTAssertGreaterThan(cjk.lines[0].karaokeProgress(ms: 7500), 0.3)
        XCTAssertEqual(cjk.lines[0].karaokeProgress(ms: 10000), 1.0, accuracy: 1e-6)
        let cd = cjk.countdownState(ms: 1200)
        XCTAssertTrue(cd.active)
        XCTAssertEqual(cd.nextLineIndex, 0)
        XCTAssertEqual(cd.remainingMs, 3800)

        // BackupSettings round-trip
        let dbUrl = tempUrl("db")
        defer { try? FileManager.default.removeItem(at: dbUrl) }
        let db = try LibraryDb(path: dbUrl.path)
        let json = try Backup.exportJson(db: db, settings: BackupSettings(lyricStyle: LyricStyle.retroKaraoke.rawValue))
        let parsed = try Backup.parse(json)
        XCTAssertEqual(parsed.settings.lyricStyle, LyricStyle.retroKaraoke.rawValue)
    }
}
