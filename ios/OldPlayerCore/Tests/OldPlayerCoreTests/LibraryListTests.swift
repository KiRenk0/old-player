import XCTest
@testable import OldPlayerCore

final class LibraryListTests: XCTestCase {
    private func song(_ id: Int64, _ title: String, _ artist: String, _ genre: String) -> Track {
        var t = Track(id: id, uri: "/m/\(genre)/\(id).flac", title: title, artist: artist, album: "A")
        t.genre = genre
        t.durationMs = 200_000
        return t
    }
    private lazy var songs = [song(1, "Alpha", "Ann", "Rock"), song(2, "Beta", "Bob", "Rock"), song(3, "Delta", "Ann", "Jazz"), song(4, "Gamma", "Cleo", "Jazz")]

    func testColumnsListWhatTheOnesBeforeLeave() throws {
        func filter(_ chosen: [Facet: Set<String>]) -> (tracks: [Track], columns: [FilterColumn]) { LibraryList.filter(songs, by: [.genre, .artist], chosen: chosen, rules: .none) }
        var got = filter([.genre: ["jazz"]])
        XCTAssertEqual(got.tracks.map(\.id), [3, 4])
        XCTAssertEqual(got.columns[1].values.map(\.count), [2, 1, 1])
        got = filter([.genre: ["rock"], .artist: ["cleo"]]) // not there at the moment
        XCTAssertEqual(got.tracks.map(\.id), [1, 2])
        XCTAssertTrue(got.columns[1].chosen.isEmpty)

        let column = filter([.genre: ["jazz"]]).columns[0]
        let rock = try XCTUnwrap(column.values.first { $0.key == "rock" })
        let jazz = try XCTUnwrap(column.values.first { $0.key == "jazz" })
        XCTAssertEqual(LibraryList.choose(rock, in: column, adding: false), ["rock"])
        XCTAssertEqual(LibraryList.choose(rock, in: column, adding: true), ["rock", "jazz"])
        XCTAssertEqual(LibraryList.choose(jazz, in: column, adding: false), [])
        XCTAssertEqual(LibraryList.choose(column.values[0], in: column, adding: false), [])
    }

    func testGroupsComeTogetherAndKeepTheirPlaces() throws {
        let blocks = LibraryList.blocks(songs, by: try TitleFormat.parse("%artist%"))
        XCTAssertEqual(blocks.map(\.title), ["Ann", "Bob", "Cleo"])
        XCTAssertEqual(blocks.map(\.start), [0, 2, 3])
        XCTAssertEqual(blocks[0].tracks.map(\.id), [1, 3])
        XCTAssertNil(LibraryList.blocks(songs, by: nil)[0].title)
        XCTAssertTrue(LibraryList.blocks([], by: nil).isEmpty)
    }

    func testSkipsAreNeitherPlaysNorSearching() {
        XCTAssertEqual([1999, 2000, 30_000, 30_001].map { LibraryDb.countsAsSkip(listenedMs: $0, durationMs: 300_000) }, [false, true, true, false])
        XCTAssertFalse(LibraryDb.countsAsSkip(listenedMs: 5000, durationMs: 10_000)) // half of it was heard
    }

    func testTheCarFollowsTheRules() throws {
        let db = try LibraryDb(path: FileManager.default.temporaryDirectory.appendingPathComponent("rules-\(UUID().uuidString).db").path)
        try db.upsert([song(0, "Alpha", "Ann & Bob", "Rock / Pop"), song(0, "Beta", "Bob", "Rock")].enumerated().map { i, t in
            var t = t
            t.uri = "/m/\(i).flac"
            return t
        })
        let rules = LibraryRules(artistSeparators: ["&"], splitGenres: true)
        let artists = CarPlayBrowser.children(db: db, parentId: CarPlayBrowser.artistsId, rules: rules)
        XCTAssertEqual(artists.map(\.title), ["Ann", "Bob"])
        XCTAssertEqual(CarPlayBrowser.children(db: db, parentId: artists[1].id, rules: rules).count, 2)
        XCTAssertEqual(CarPlayBrowser.children(db: db, parentId: CarPlayBrowser.genresId, rules: rules).map(\.title), ["Pop", "Rock"])
        XCTAssertEqual(CarPlayBrowser.children(db: db, parentId: CarPlayBrowser.artistsId).map(\.title), ["Ann & Bob", "Bob"])
        XCTAssertTrue(CarPlayBrowser.children(db: db, parentId: CarPlayBrowser.songsId, rules: LibraryRules(shortestSeconds: 300)).isEmpty)
    }
}
