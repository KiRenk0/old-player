import XCTest
@testable import OldPlayerCore

/// Checks shared/testdata/readings.json, which the C# tests write and check too.
final class ReadingTests: XCTestCase {
    private var shared: URL { (0..<5).reduce(URL(fileURLWithPath: #filePath)) { u, _ in u.deletingLastPathComponent() }.appendingPathComponent("shared") }

    override func setUp() { Readings.use(shared.appendingPathComponent("readings/readings.dat")) }

    private func answers() throws -> [String: Any] {
        try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: shared.appendingPathComponent("testdata/readings.json"))) as? [String: Any])
    }

    func testLines() throws {
        let data = try answers()
        for language in ["japanese", "others"] {
            for l in try XCTUnwrap(data[language] as? [[String: Any]]) {
                let text = try XCTUnwrap(l["text"] as? String)
                let want = try XCTUnwrap(l["pieces"] as? [[Any]]).map { "\($0[0]),\($0[1]),\($0[2])" }
                XCTAssertEqual(Readings.of(text, japanese: language == "japanese").map { "\($0.start),\($0.length),\($0.text)" }, want, text)
            }
        }
    }

    func testSongs() throws {
        func got(_ l: LyricLine?) -> String { l.map { l in "\(l.startMs) \(l.endMs) \(l.text) " + l.words.map { "\($0.startMs),\($0.endMs),\($0.text)" }.joined(separator: "|") } ?? "none" }
        func want(_ any: Any?) throws -> String {
            guard let o = any as? [String: Any] else { return "none" }
            return "\(o["start"]!) \(o["end"]!) \(o["text"]!) " + (try XCTUnwrap(o["words"] as? [[Any]])).map { "\($0[0]),\($0[1]),\($0[2])" }.joined(separator: "|")
        }
        for song in try XCTUnwrap(try answers()["songs"] as? [[String: Any]]) {
            let lines = Readings.add(LyricParser.parse(try XCTUnwrap(song["text"] as? String)), chinese: song["chinese"] as? Bool ?? false).lines
            let wanted = try XCTUnwrap(song["lines"] as? [[String: Any]])
            XCTAssertEqual(lines.count, wanted.count)
            for (l, w) in zip(lines, wanted) {
                XCTAssertEqual(l.translation, w["translation"] as? String, l.text)
                XCTAssertEqual(l.roman, w["roman"] as? String, l.text)
                XCTAssertEqual(got(l.reading), try want(w["reading"]), l.text)
                XCTAssertEqual(got(l.background?.reading), try want(w["background"]), l.text)
            }
        }
    }
}
