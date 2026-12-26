import XCTest
@testable import OldPlayerCore

/// Validates Swift `OldPlayerCore` against `shared/testdata/core.json` (same ground truth as Windows and Android).
final class SharedDataTests: XCTestCase {
    private func repoRoot() -> URL {
        // ios/OldPlayerCore/Tests/OldPlayerCoreTests/SharedDataTests.swift -> repo root
        URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
    }

    private func loadCoreJson() throws -> [String: Any] {
        let url = repoRoot().appendingPathComponent("shared/testdata/core.json")
        let data = try Data(contentsOf: url)
        return try XCTUnwrap(JSONSerialization.jsonObject(with: data) as? [String: Any])
    }

    private func noise(_ count: Int) -> [Float] {
        var s: Int32 = 12345
        return (0..<count).map { _ in
            s = s &* 1664525 &+ 1013904223
            return Float(s) / 2147483648.0
        }
    }

    private func hexBytes(_ hex: String) -> [UInt8] {
        var out: [UInt8] = []
        let chars = Array(hex)
        var i = 0
        while i + 1 < chars.count {
            let pair = String(chars[i...i + 1])
            if let b = UInt8(pair, radix: 16) { out.append(b) }
            i += 2
        }
        return out
    }

    func testLyrics() throws {
        let data = try loadCoreJson()
        let cases = try XCTUnwrap(data["lyrics"] as? [[String: Any]])
        for (n, c) in cases.enumerated() {
            let doc = LyricParser.parse(try XCTUnwrap(c["text"] as? String))
            XCTAssertEqual(doc.synced, c["synced"] as? Bool, "case \(n) synced")
            let wantLines = try XCTUnwrap(c["lines"] as? [[String: Any]])
            XCTAssertEqual(doc.lines.count, wantLines.count, "case \(n) line count")
            for (i, want) in wantLines.enumerated() {
                let got = doc.lines[i]
                XCTAssertEqual(got.startMs, want["start"] as? Int, "case \(n) line \(i) start")
                XCTAssertEqual(got.endMs, want["end"] as? Int, "case \(n) line \(i) end")
                XCTAssertEqual(got.text, want["text"] as? String, "case \(n) line \(i) text")
                let wantTrans = (want["translation"] is NSNull) ? nil : (want["translation"] as? String)
                XCTAssertEqual(got.translation, wantTrans, "case \(n) line \(i) translation")

                check(got.words, want["words"], "case \(n) line \(i)")
                XCTAssertEqual(got.right, want["right"] as? Bool, "case \(n) line \(i) right")
                let back = want["background"] as? [String: Any]
                XCTAssertEqual(got.background?.startMs, back?["start"] as? Int, "case \(n) line \(i) background")
                XCTAssertEqual(got.background?.endMs, back?["end"] as? Int, "case \(n) line \(i) background")
                XCTAssertEqual(got.background?.text, back?["text"] as? String, "case \(n) line \(i) background")
                if let back { check(got.background?.words ?? [], back["words"], "case \(n) line \(i) background") }
            }
        }
    }

    private func check(_ got: [LyricWord], _ want: Any?, _ place: String) {
        let want = (want as? [[String: Any]]) ?? []
        XCTAssertEqual(got.count, want.count, "\(place) words count")
        for (g, w) in zip(got, want) {
            XCTAssertEqual(g.startMs, w["start"] as? Int, "\(place) word start")
            XCTAssertEqual(g.endMs, w["end"] as? Int, "\(place) word end")
            XCTAssertEqual(g.text, w["text"] as? String, "\(place) word text")
        }
    }

    private func near(_ got: [Double], _ want: Any?, _ place: String) throws {
        let want = try XCTUnwrap(want as? [NSNumber], place).map(\.doubleValue)
        XCTAssertEqual(got.count, want.count, place)
        for (g, w) in zip(got, want) { XCTAssertEqual(g, w, accuracy: 0.0015, place) }
    }

    func testLyricMotion() throws {
        let want = try XCTUnwrap(try loadCoreJson()["motion"] as? [String: Any])
        let d = LyricParser.parse(try XCTUnwrap(want["text"] as? String))
        let m = LyricMotion()
        m.lay(d, heights: [60, 40, 40, 80, 40])
        let frames = try XCTUnwrap(want["frames"] as? [[String: Any]])
        var ms = 4000.0
        for n in 0..<700 {
            if n == 500 { ms = 5200 }
            if n == 600 { m.browse(by: 35) }
            m.step(0.016, ms: (ms / 20).rounded(.down) * 20, speed: 1, view: 400, em: 30, browsing: n >= 600 && n < 640)
            ms += 16
            if n % 23 != 0 { continue }
            let f = frames[n / 23]
            XCTAssertEqual(m.current, f["current"] as? Int, "frame \(n)")
            XCTAssertEqual(m.now, try XCTUnwrap(f["now"] as? NSNumber).doubleValue, accuracy: 0.0015, "frame \(n)")
            try near([m.dots.y, m.dots.scale, m.dots.progress], f["dots"], "frame \(n) dots")
            let rows = try XCTUnwrap(f["rows"] as? [Any])
            for i in 0..<5 { try near([m.y(i), m.active(i), m.opacity(i), m.blur(i)], rows[i], "frame \(n) row \(i)") }
        }

        let words = d.lines[0].karaokeWords()
        let full = [50.0, 40, 45], bare = [44.0, 34, 45]
        for side in ["left", "right"] {
            let rows = try XCTUnwrap(want[side] as? [Any])
            for (i, p) in LyricFlow.place(full: full, bare: bare, width: 100, right: side == "right").enumerated() {
                try near([Double(p.row), p.x, p.width], rows[i], "\(side) \(i)")
            }
        }
        for e in try XCTUnwrap(want["edges"] as? [[NSNumber]]) {
            let got = LyricFlow.edge(words, LyricFlow.place(full: full, bare: bare, width: 100, right: false), ms: e[0].doubleValue, soft: 8)
            try near([e[0].doubleValue, Double(got.row), got.x], e, "edge \(e[0])")
        }
        for e in try XCTUnwrap(want["poses"] as? [[NSNumber]]) {
            let got = LyricFlow.pose(words[0], last: false, letter: 2, of: 5, ms: e[0].doubleValue)
            try near([e[0].doubleValue, got.rise, got.scale, got.glow], e, "pose \(e[0])")
        }
    }

    func testCue() throws {
        let data = try loadCoreJson()
        let want = try XCTUnwrap(data["cue"] as? [String: Any])
        let got = CueSheet.parse(try XCTUnwrap(want["text"] as? String))
        XCTAssertEqual(got.album, want["album"] as? String)
        XCTAssertEqual(got.albumArtist, want["albumArtist"] as? String)
        XCTAssertEqual(got.genre, want["genre"] as? String)
        XCTAssertEqual(got.year, want["year"] as? Int)

        let tracks = try XCTUnwrap(want["tracks"] as? [[String: Any]])
        XCTAssertEqual(got.tracks.count, tracks.count)
        for (i, t) in got.tracks.enumerated() {
            let w = tracks[i]
            XCTAssertEqual(t.file, w["file"] as? String)
            XCTAssertEqual(t.number, w["number"] as? Int)
            XCTAssertEqual(t.title, w["title"] as? String)
            XCTAssertEqual(t.artist, w["artist"] as? String)
            XCTAssertEqual(t.start, try XCTUnwrap(w["start"] as? Double), accuracy: 1e-6)
            if w["end"] is NSNull {
                XCTAssertNil(t.end)
            } else {
                XCTAssertEqual(try XCTUnwrap(t.end), try XCTUnwrap(w["end"] as? Double), accuracy: 1e-6)
            }
        }
    }

    func testEncodings() throws {
        let data = try loadCoreJson()
        let list = try XCTUnwrap(data["encodings"] as? [[String: Any]])
        for entry in list {
            let bytes = hexBytes(try XCTUnwrap(entry["bytes"] as? String))
            XCTAssertEqual(TextFile.decode(bytes), entry["text"] as? String)
        }
    }

    func testDsp() throws {
        let data = try loadCoreJson()
        let want = try XCTUnwrap(data["dsp"] as? [String: Any])

        var filtered = noise(9600)
        let eq = Equalizer(rate: 48000, channels: 2)
        eq.set(enabled: true, preampDb: -3.0, gainsDb: [6.0, -4.0, 3.0, 0.0, 5.0, -12.0, 2.0, 0.0, 8.0, -6.0])
        eq.process(&filtered, count: filtered.count)

        var limited = noise(9600).map { $0 * 3.0 }
        let limiter = Limiter(rate: 48000, channels: 2)
        limiter.process(&limited, count: limited.count)

        let wantEq = try XCTUnwrap(want["equalizer"] as? [Double])
        let wantLim = try XCTUnwrap(want["limiter"] as? [Double])
        for i in 0..<64 {
            XCTAssertEqual(Double(filtered[i * 149]), wantEq[i], accuracy: 1e-5, "eq[\(i)]")
            XCTAssertEqual(Double(limited[i * 149]), wantLim[i], accuracy: 1e-5, "lim[\(i)]")
        }

        let meter = LoudnessMeter(rate: 44100, channels: 2)
        let scaled = noise(44100 * 4).map { $0 * 0.2 }
        meter.add(scaled, size: scaled.count)
        let integrated = try XCTUnwrap(LoudnessMeter.integrated([meter]))
        XCTAssertEqual(integrated, try XCTUnwrap(want["loudness"] as? Double), accuracy: 1e-4)
        XCTAssertEqual(meter.peak, try XCTUnwrap(want["peak"] as? Double), accuracy: 1e-6)
    }
}
