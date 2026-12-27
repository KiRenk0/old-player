import XCTest
@testable import OldPlayerCore

/// `tools.json` uses the input tracks from `query.json`, exactly as in ToolsTests.cs and ToolsTest.kt.
final class ToolsTests: XCTestCase {
    private typealias Object = [String: Any]
    private var data: Object = [:]
    private var songs: [Track] = []

    override func setUpWithError() throws {
        var root = URL(fileURLWithPath: #filePath)
        for _ in 0..<5 { root.deleteLastPathComponent() }
        func load(_ name: String) throws -> Object {
            let bytes = try Data(contentsOf: root.appendingPathComponent("shared/testdata/\(name).json"))
            return try XCTUnwrap(JSONSerialization.jsonObject(with: bytes) as? Object)
        }
        data = try load("tools")
        let query = try load("query")
        songs = try XCTUnwrap(query["tracks"] as? [Object]).map { o in
            func text(_ n: String) -> String { o[n] as? String ?? "" }
            func long(_ n: String) -> Int64 { (o[n] as? NSNumber)?.int64Value ?? 0 }
            var song = Track(id: long("id"), uri: text("uri"), title: text("title"), artist: text("artist"), album: text("album"), albumArtist: text("albumArtist"),
                             genre: text("genre"), composer: text("composer"), year: Int(long("year")), trackNo: Int(long("trackNo")), discNo: Int(long("discNo")),
                             durationMs: long("durationMs"), codec: text("codec"), sampleRate: Int(long("sampleRate")), channels: Int(long("channels")))
            song.tags = TagSet(stored: o["tags"] as? [String: String] ?? [:])
            return song
        }
    }

    func testPaths() throws {
        let names = try XCTUnwrap(data["names"] as? Object)
        let patterns = try XCTUnwrap(names["patterns"] as? [String])
        let answers = try XCTUnwrap(names["answers"] as? [[String]])
        XCTAssertEqual(patterns.count, answers.count)
        for (p, expected) in zip(patterns, answers) {
            let f = try TitleFormat.parse(p)
            XCTAssertEqual(songs.map { FileNames.build($0, f, extra: ["list_index": "07"]) }, expected, p)
        }
        for pair in try XCTUnwrap(data["clean"] as? [[String]]) { XCTAssertEqual(FileNames.clean(pair[0]), pair[1]) }
        let taken: Set<String> = ["/a/x.flac", "/a/x (2).flac", "/a.b/c"]
        XCTAssertEqual(FileNames.free("/a/x.flac", taken: taken.contains), "/a/x (3).flac")
        XCTAssertEqual(FileNames.free("/a.b/c", taken: taken.contains), "/a.b/c (2)")
        let song = Track(uri: "file:///a/Title%201.mp3", artist: "AC/DC")
        XCTAssertEqual(FileNames.build(song, try TitleFormat.parse("%artist%/%filename%")), "AC_DC/Title 1")
    }

    func testTagScripts() throws {
        for c in try XCTUnwrap(data["scripts"] as? [Object]) {
            let script = try XCTUnwrap(c["script"] as? String)
            let steps = TagScript.read(script)
            let changes = try TagScript.run(songs, steps)
            let result = changes.map { "\($0.track.id) \($0.field): \($0.old) -> \($0.new)" }
            XCTAssertEqual(result, c["changes"] as? [String], script)
            XCTAssertEqual(TagScript.read(TagScript.write(steps)), steps)
        }
        for c in try XCTUnwrap(data["guesses"] as? [[String]]) {
            let found = try NameGuess.parse(c[0]).read(c[1])
            XCTAssertEqual(found?.map { "\($0.0)=\($0.1)" }.joined(separator: "|") ?? "none", c[2], c[0])
        }
        let invalid: [TagStep] = [.init(.set, text: "x"), .init(.set, field: "*", text: "x"), .init(.set, field: "TITLE", text: "$nosuch()"),
                                  .init(.replace, field: "TITLE"), .init(.guess, text: "no fields"), .init(.guess, text: "%open")]
        for step in invalid { XCTAssertThrowsError(try TagScript.run(songs, [step])) }
        let song = Track(uri: "x", trackGain: -3.25, trackPeak: 0.9)
        XCTAssertEqual(TagFields.gainTags(song), ["REPLAYGAIN_TRACK_GAIN": "-3.25 dB", "REPLAYGAIN_TRACK_PEAK": "0.900000"])
    }

    func testFormatsAndPresets() throws {
        let rates = try XCTUnwrap(data["rates"] as? [Int])
        let formats = try XCTUnwrap(data["formats"] as? [Object])
        XCTAssertEqual(formats.compactMap { $0["name"] as? String }, FileFormat.allCases.map(\.rawValue))
        var specs: [String] = []
        func source(_ rate: Int, _ channels: Int, _ bits: Int) -> ConvertSource {
            ConvertSource(codec: "x", sampleRate: rate, channels: channels, bitDepth: bits, isDsd: bits == 1, isLossless: bits != 0)
        }
        let sources = [source(44100, 2, 16), source(96000, 6, 24), source(48000, 2, 0), source(2822400, 2, 1), source(192000, 1, 32), source(44100, 2, 20)]
        for (f, row) in zip(FileFormat.allCases, formats) {
            XCTAssertEqual(f.shown, row["shown"] as? String)
            XCTAssertEqual(f.ending, row["ending"] as? String)
            XCTAssertEqual(f.qualities, row["qualities"] as? [String])
            XCTAssertEqual(f.bits, row["bits"] as? [Int])
            XCTAssertEqual(rates.map(f.fitRate), row["rates"] as? [Int])
            let preset = ConvertPreset(name: "x", format: f)
            for s in sources {
                let e = preset.specFor(s), exact = preset.isExact(s, changesSound: false)
                let a = "\(f.rawValue) \(s.sampleRate)/\(s.channels)/\(s.bitDepth)"
                let b = "\(e.rate)/\(e.channels)/\(e.bits)/\(e.quality)"
                specs.append("\(a) -> \(b) " + (exact ? "exact" : "changed"))
            }
        }
        XCTAssertEqual(specs, data["specs"] as? [String])
        for pair in try XCTUnwrap(data["presets"] as? [[String]]) {
            let parsed = ConvertPreset.read(pair[0])
            XCTAssertEqual(parsed, ConvertPreset.read(pair[1]))
            let actual = try JSONSerialization.jsonObject(with: Data(ConvertPreset.write(parsed).utf8)) as? NSArray
            let expected = try JSONSerialization.jsonObject(with: Data(pair[1].utf8)) as? NSArray
            XCTAssertEqual(actual, expected)
        }
    }

    func testCueAndBlindTest() throws {
        let text = CueSheet.write(file: "a \"b\".flac", album: "Album", albumArtist: "Band", genre: "Rock", year: 1999,
                                  tracks: [("One", "Band", 0.0), ("Two \"2\"", "", 201.4), ("", "Guest", 6000.0133)])
        XCTAssertEqual(text, data["cue"] as? String)
        XCTAssertEqual(CueSheet.parse(text).tracks.count, 3)
        for c in try XCTUnwrap(data["chances"] as? [[NSNumber]]) {
            XCTAssertEqual(AbxTest.chanceOf(c[0].intValue, c[1].intValue), c[2].doubleValue, accuracy: 1e-9)
        }
        var turns = [true, false, false, true, true]
        let test = AbxTest { turns.removeFirst() }
        for answer in [true, true, false, true] { test.answer(answer) }
        XCTAssertEqual(test.right, 3); XCTAssertEqual(test.rounds, 4)
        XCTAssertEqual(test.chance, 5.0/16, accuracy: 1e-9)
    }

    func testLookupReplies() throws {
        let queries = [TagLookup.queryFor("Queen", "Hot \"Space\"", 11), TagLookup.queryFor(" ", "a\\b", 0), TagLookup.queryFor("", "", 3),
                       TagLookup.songQueryFor("x", " y "), TagLookup.songQueryFor("", "y")]
        XCTAssertEqual(queries, data["queries"] as? [String])
        let replies = try XCTUnwrap(data["replies"] as? [String: String])
        func hit(_ h: ReleaseHit) -> String { [h.id, h.title, h.artist, h.date, h.country, h.format, String(h.tracks), String(h.score)].joined(separator: "|") }
        XCTAssertEqual(TagLookup.hits(replies["releases"] ?? "").map(hit), data["hits"] as? [String])
        XCTAssertEqual(TagLookup.songHits(replies["songs"] ?? "").map(hit), data["songHits"] as? [String])
        let r = try XCTUnwrap(TagLookup.readRelease(replies["release"] ?? ""))
        let album = [r.id, r.groupId, r.title, r.artist, r.artistId, r.date, r.country, r.label, r.catalogNumber, r.barcode, r.genre]
        XCTAssertEqual(album.joined(separator: "|"), data["release"] as? String)
        let tracks = r.tracks.map { t in [String(t.disc), String(t.no), t.title, t.artist, String(t.lengthMs), t.recordingId, t.trackId].joined(separator: "|") }
        XCTAssertEqual(tracks, data["tracks"] as? [String])
        let tags = r.tracks.map { t -> String in
            let fields = TagLookup.tagsOf(r, t)
            return fields.keys.sorted().map { "\($0)=\(fields[$0] ?? "")" }.joined(separator: "|")
        }
        XCTAssertEqual(tags, data["tags"] as? [String])
        XCTAssertEqual(TagLookup.match(songs, r), data["match"] as? [Int])
        let expected = try XCTUnwrap(data["likeness"] as? [[NSNumber]])
        XCTAssertEqual(expected.count, songs.count)
        for (song, row) in zip(songs, expected) {
            XCTAssertEqual(row.count, r.tracks.count)
            for (track, score) in zip(r.tracks, row) { XCTAssertEqual(TagLookup.likeness(song, track), score.doubleValue, accuracy: 1e-6) }
        }
        let hits = try TagLookup.readSound(replies["sound"] ?? "")
        let sound = hits.map { [$0.id, String($0.score), $0.recordingId, $0.title, $0.artist, $0.releaseIds.joined(separator: ",")].joined(separator: "|") }
        XCTAssertEqual(sound, data["sound"] as? [String])
        XCTAssertThrowsError(try TagLookup.readSound(#"{"status":"error","error":{"message":"invalid API key"}}"#))
        XCTAssertThrowsError(try TagLookup.readSound("<html>"))
        XCTAssertNil(TagLookup.readRelease("{}")); XCTAssertTrue(TagLookup.hits("[1]").isEmpty)
    }

    func testLookupRequiresConsent() async throws {
        let client = TagLookup()
        do { _ = try await client.search(artist: "", album: "", tracks: 0); XCTFail("Network lookup was allowed") }
        catch let error as PatternError { XCTAssertFalse(error.message.isEmpty) }
        do { _ = try await client.bySound(key: "test", fingerprint: "test", seconds: 2); XCTFail("AcoustID was allowed") }
        catch let error as PatternError { XCTAssertFalse(error.message.isEmpty) }
    }
}
