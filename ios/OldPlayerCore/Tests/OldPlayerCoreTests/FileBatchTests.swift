import XCTest
@testable import OldPlayerCore

final class FileBatchTests: XCTestCase {
    private let preset = ConvertPreset(name: "FLAC")
    private let fm = FileManager.default
    private var root: URL!
    private var source: URL!
    private var song: Track { Track(uri: source.absoluteString, title: "Test") }

    override func setUpWithError() throws {
        root = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try fm.createDirectory(at: root, withIntermediateDirectories: true)
        source = root.appendingPathComponent("input.wav")
        let writer = try MediaEncoder(source, format: "Wav", rate: 44100, channels: 1, bits: 16, quality: "")
        let x = (0..<88200).map { Float($0 % 32767) / 32768 }
        try writer.write(x, count: x.count)
        try writer.finish()
    }
    override func tearDownWithError() throws { if let root { try fm.removeItem(at: root) } }

    func testChangedCopyAndCollisionAreProtected() throws {
        let step = try XCTUnwrap(FileBatch.plan([song], operation: .copy, root: root, pattern: "../out/%title%", preset: preset).first)
        XCTAssertEqual(step.to.lastPathComponent, "Test.wav")
        let undo = try XCTUnwrap(FileBatch.apply(step, db: nil, preset: preset, sound: nil))
        let original = try Data(contentsOf: source)
        var changed = original
        changed[100] ^= 1
        try changed.write(to: step.to)
        XCTAssertThrowsError(try FileBatch.undo(undo, db: nil))
        XCTAssertThrowsError(try FileBatch.apply(step, db: nil, preset: preset, sound: nil))
        XCTAssertEqual(try Data(contentsOf: step.to), changed)
        XCTAssertEqual(try Data(contentsOf: source), original)
    }

    func testNewFileAtPreviewedPathIsNotDeleted() throws {
        let step = try XCTUnwrap(FileBatch.plan([song], operation: .remove, root: root, pattern: "", preset: preset).first)
        let newer = Data([7, 8, 9])
        try newer.write(to: source, options: .atomic)
        XCTAssertThrowsError(try FileBatch.apply(step, db: nil, preset: preset, sound: nil))
        XCTAssertEqual(try Data(contentsOf: source), newer)
    }

    func testMoveKeepsTrackIdRatingAndLyrics() throws {
        let db = try LibraryDb(path: ":memory:")
        try db.upsert([song])
        let id = try XCTUnwrap(db.allTracks().first?.id)
        try db.setRating(id: id, rating: 5)
        try db.setOwnLyrics(trackId: id, text: "test")
        let step = try XCTUnwrap(FileBatch.plan([song], operation: .move, root: root, pattern: "out/%title%", preset: preset).first)
        let token = try XCTUnwrap(FileBatch.apply(step, db: db, preset: preset, sound: nil))
        XCTAssertFalse(fm.fileExists(atPath: source.path))
        XCTAssertEqual(try db.allTracks().first?.uri, step.to.absoluteString)
        try FileBatch.undo(token, db: db)
        let restored = try XCTUnwrap(db.allTracks().first)
        XCTAssertEqual(restored.id, id)
        XCTAssertEqual(restored.rating, 5)
        XCTAssertEqual(try db.ownLyrics(trackId: id), "test")
        XCTAssertEqual(restored.uri, song.uri)
    }

    func testCueAndLosslessReadback() throws {
        var p = preset
        p.merge = true
        var a = song, b = song
        a.cueEndMs = 1000; b.cueStartMs = 1000
        let step = try XCTUnwrap(FileBatch.plan([a, b], operation: .convert, root: root, pattern: "%title%", preset: p).first)
        _ = try FileBatch.apply(step, db: nil, preset: p, sound: nil)
        let cue = try String(contentsOf: step.to.deletingPathExtension().appendingPathExtension("cue"), encoding: .utf8)
        XCTAssertTrue(cue.contains("INDEX 01 00:01:00"))
        XCTAssertTrue(try AudioJobs.compare(song, Track(uri: step.to.absoluteString)).identical)
        XCTAssertFalse(try AudioJobs.compare(a, b).identical)
        _ = try AudioJobs.check(step.to)
    }
}
