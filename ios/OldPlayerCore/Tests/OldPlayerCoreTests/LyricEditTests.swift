import XCTest
@testable import OldPlayerCore

/// Checks `shared/testdata/lyric-edit.json`, which the C# tests write and the Kotlin tests check too.
final class LyricEditTests: XCTestCase {
    private func data() throws -> [String: Any] {
        var root = URL(fileURLWithPath: #filePath)
        for _ in 0..<5 { root.deleteLastPathComponent() }
        let bytes = try Data(contentsOf: root.appendingPathComponent("shared/testdata/lyric-edit.json"))
        return try XCTUnwrap(JSONSerialization.jsonObject(with: bytes) as? [String: Any])
    }

    func testLyricSwitchesAcceptOldNamesButPreferCurrentValues() throws {
        let old = try Backup.parse(#"{"format":"oldplayer-backup","version":1,"exportedAt":1,"settings":{"lyricRoman":false,"lyricTranslation":false},"tracks":[],"playlists":[],"smartPlaylists":[],"history":[]}"#).settings
        XCTAssertEqual(old.showReading, false)
        XCTAssertEqual(old.showTranslation, false)
        let both = try Backup.parse(#"{"format":"oldplayer-backup","version":1,"exportedAt":1,"settings":{"lyricRoman":false,"showReading":true,"showTranslation":false,"lyricTranslation":true},"tracks":[],"playlists":[],"smartPlaylists":[],"history":[]}"#).settings
        XCTAssertEqual(both.showReading, true)
        XCTAssertEqual(both.showTranslation, false)
    }

    func testTextsAreReadAndWrittenAsOnWindows() throws {
        for c in try XCTUnwrap(data()["texts"] as? [[String: Any]]) {
            let d = LyricParser.parse(try XCTUnwrap(c["text"] as? String))
            XCTAssertEqual(d.lines.map(\.roman), try XCTUnwrap(c["romans"] as? [Any]).map { $0 as? String })
            XCTAssertEqual(d.lines.map(\.translation), try XCTUnwrap(c["translations"] as? [Any]).map { $0 as? String })
            XCTAssertEqual(LyricWriter.lrc(d, words: false, head: [("ti", "Title]"), ("ar", "")]), c["lrc"] as? String)
            XCTAssertEqual(LyricWriter.lrc(d, words: true), c["words"] as? String)
        }
    }

    func testAHandTimesTheSame() throws {
        for h in try XCTUnwrap(data()["hands"] as? [[String: Any]]) {
            let text = try XCTUnwrap(h["text"] as? String)
            var e = LyricEditor(LyricParser.parse(text))
            let after = try XCTUnwrap(h["after"] as? [[Int]])
            for (i, s) in try XCTUnwrap(h["steps"] as? [[Any]]).enumerated() {
                func n(_ k: Int) -> Int { s[k] as? Int ?? .min }
                func t(_ k: Int) -> String { s[k] as? String ?? "?" }
                switch t(0) {
                case "tap": e.tap(n(1))
                case "stop": e.stop(n(1))
                case "undo": e.undo()
                case "byWord": e.setByWord(n(1) == 1)
                case "select": e.select(n(1))
                case "move": e.move(n(1), by: n(2))
                case "moveAll": e.moveAll(by: n(1))
                case "text": e.setText(n(1), t(2))
                case "extras": e.setExtras(n(1), translation: t(2), roman: t(3), right: n(4) == 1)
                case "insert": e.insert(at: n(1), t(2))
                case "remove": e.remove(n(1))
                case "clear": e.clear()
                case "replace": e.replace(t(1))
                default: XCTFail(t(0))
                }
                XCTAssertEqual([e.line, e.word, e.missing, e.canSave ? 1 : 0], after[i], "\(s) of \(text)")
            }
            XCTAssertEqual(LyricWriter.lrc(e.document(), words: true), h["result"] as? String)
            let end = e.lines
            e.moveAll(by: 10)
            XCTAssertTrue(e.undo())
            XCTAssertEqual(e.lines, end)
        }
    }

    func testRowsStandInTheMiddle() throws {
        let places = try XCTUnwrap(data()["places"] as? [[Double]])
        for (want, align) in zip(places, [0, 0.5, 1]) {
            let got = LyricFlow.place(full: [50, 40, 45], bare: [44, 34, 45], width: 100, align: align).map(\.x)
            for (a, b) in zip(got, want) { XCTAssertEqual(a, b, accuracy: 1e-9) }
        }
    }
}
