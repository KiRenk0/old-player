import XCTest
@testable import OldPlayerCore

/// Checks `shared/testdata/views.json`, which the C# tests write and the Kotlin tests check too. Its songs are those of `query.json`.
final class ViewsTests: XCTestCase {
    private var data: [String: Any] = [:]
    private var songs: [Track] = []
    private var rules = LibraryRules.none

    override func setUpWithError() throws {
        var root = URL(fileURLWithPath: #filePath)
        for _ in 0..<5 { root.deleteLastPathComponent() }
        func read(_ name: String) throws -> [String: Any] {
            let bytes = try Data(contentsOf: root.appendingPathComponent("shared/testdata/\(name).json"))
            return try XCTUnwrap(JSONSerialization.jsonObject(with: bytes) as? [String: Any])
        }
        data = try read("views")
        songs = try XCTUnwrap(try read("query")["tracks"] as? [[String: Any]]).map { o in
            func text(_ n: String) -> String { o[n] as? String ?? "" }
            var t = Track(id: (o["id"] as? NSNumber)?.int64Value ?? 0, uri: text("uri"), title: text("title"), artist: text("artist"), album: text("album"))
            t.albumArtist = text("albumArtist"); t.genre = text("genre"); t.composer = text("composer"); t.codec = text("codec")
            t.year = (o["year"] as? NSNumber)?.intValue ?? 0
            t.durationMs = (o["durationMs"] as? NSNumber)?.int64Value ?? 0
            return t
        }
        func list(_ n: String) throws -> [String] { try XCTUnwrap(data[n] as? [String]) }
        rules = LibraryRules(artistSeparators: try list("separators"), artistExceptions: try list("exceptions"), splitGenres: true, excludedFolders: try list("excluded"),
            shortestSeconds: try XCTUnwrap(data["shortestSeconds"] as? NSNumber).intValue)
    }

    private func ids(_ value: Any?) -> [Int64]? { (value as? [NSNumber])?.map { $0.int64Value } }

    func testArtistsAreSplit() throws {
        for c in try XCTUnwrap(data["split"] as? [[String: Any]]) {
            let text = try XCTUnwrap(c["text"] as? String)
            XCTAssertEqual(rules.split(text), c["parts"] as? [String], text)
        }
    }

    func testSomeSongsAreHidden() {
        XCTAssertEqual(songs.filter { rules.shows($0) }.map { $0.id }, ids(data["shown"]))
        let own = "file:///var/mobile/Containers/Data/Application/1F-2/Documents/My%20Music/a.mp3"
        XCTAssertEqual(LibraryViews.path(of: own), "Documents/My Music/a.mp3")
        XCTAssertTrue(LibraryRules(excludedFolders: ["Documents/My Music"]).excludes(own))
    }

    func testGroups() throws {
        for (name, by) in [("plain", LibraryRules.none), ("ruled", rules)] {
            let answers = try XCTUnwrap(data[name] as? [String: [String: [NSNumber]]])
            for facet in Facet.allCases {
                let got = Dictionary(uniqueKeysWithValues: LibraryViews.group(songs, by: facet, rules: by).map { ($0.key, $0.tracks.map { $0.id }) })
                XCTAssertEqual(got, answers[facet.rawValue]?.mapValues { $0.map { $0.int64Value } }, "\(name) \(facet)")
            }
        }
        XCTAssertEqual(LibraryViews.group(songs, by: .album, rules: rules).last?.key, "")
    }

    func testNarrowing() throws {
        for c in try XCTUnwrap(data["narrow"] as? [[String: Any]]) {
            var chosen: [Facet: Set<String>] = [:]
            for (name, values) in try XCTUnwrap(c["chosen"] as? [String: [String]]) { chosen[try XCTUnwrap(Facet(rawValue: name))] = Set(values) }
            XCTAssertEqual(LibraryViews.narrow(songs, to: chosen, rules: rules).map { $0.id }, ids(c["ids"]), "\(chosen)")
        }
    }

    func testFolders() throws {
        func check(_ wanted: [String: Any], _ got: FolderNode) throws {
            XCTAssertEqual(got.name, wanted["name"] as? String)
            XCTAssertEqual(got.path, wanted["path"] as? String)
            XCTAssertEqual(got.tracks.map { $0.id }, ids(wanted["ids"]), got.path)
            let below = try XCTUnwrap(wanted["folders"] as? [[String: Any]])
            XCTAssertEqual(got.folders.count, below.count, got.path)
            for (w, g) in zip(below, got.folders.sorted { $0.name < $1.name }) { try check(w, g) }
        }
        try check(try XCTUnwrap(data["folders"] as? [String: Any]), FolderNode.tree(songs))
    }
}
