import XCTest
@testable import OldPlayerCore

/// Checks `shared/testdata/sound-presets.json`, as the C# and Kotlin tests do.
final class SoundPresetTests: XCTestCase {
    func testPresetsAreReadAsOnTheOtherPorts() throws {
        var root = URL(fileURLWithPath: #filePath)
        for _ in 0..<5 { root.deleteLastPathComponent() }
        let bytes = try Data(contentsOf: root.appendingPathComponent("shared/testdata/sound-presets.json"))
        let data = try XCTUnwrap(JSONSerialization.jsonObject(with: bytes) as? [String: Any])
        let stored = try XCTUnwrap(String(data: JSONSerialization.data(withJSONObject: XCTUnwrap(data["stored"])), encoding: .utf8))
        let read = try XCTUnwrap(data["read"] as? NSArray)

        let presets = SoundPreset.read(stored)
        let written = SoundPreset.write(presets)
        XCTAssertEqual(try JSONSerialization.jsonObject(with: Data(written.utf8)) as? NSArray, read)
        XCTAssertEqual(SoundPreset.write(SoundPreset.read(written)), written)
        XCTAssertTrue(SoundPreset.read("").isEmpty)
        XCTAssertTrue(SoundPreset.read("{}").isEmpty)
        XCTAssertTrue(presets[1].matches(SoundPreset(name: "another name")))
        XCTAssertFalse(presets[0].matches(presets[1]))

        // This port keeps the parametric equaliser as text.
        var again = presets[0]
        again.peq = AutoEqParser.parse(AutoEqParser.write(presets[0].peq))
        XCTAssertTrue(again.matches(presets[0]))
    }

    func testMarkedSongComesNextAndOnlyOnce() {
        func song(_ id: Int64) -> Track { Track(id: id, uri: "file:///\(id).mp3", title: "\(id)", durationMs: 200_000) }
        let queue = PlaybackQueue()
        queue.setQueue((1...4).map(song))
        queue.mark(song(4))
        XCTAssertEqual(queue.peekNextIndex(), 3)
        XCTAssertEqual(queue.advance()?.track.id, 4)
        XCTAssertNil(queue.advance(), "4 was the last one, and the mark is used up")

        queue.setQueue((1...3).map(song))
        queue.shuffle = true
        queue.mark(song(9))
        XCTAssertEqual(queue.items.map(\.track.id), [1, 9, 2, 3])
        XCTAssertEqual(queue.advance()?.track.id, 9)
        XCTAssertNotEqual(queue.advance()?.track.id, 9)

        queue.repeatMode = .one
        queue.mark(song(9))
        XCTAssertEqual(queue.peekNextIndex(), queue.currentIndex, "one song again and again stays with it")
    }

    func testPlacesNearTheEndsAreNone() {
        let long = Track(id: 1, uri: "file:///a.mp3", durationMs: 30 * 60_000), short = Track(id: 2, uri: "file:///b.mp3", durationMs: 200_000)
        XCTAssertEqual([PlaceMemory.off, .long, .all].map { $0.remembers(long) }, [false, true, true])
        XCTAssertEqual([PlaceMemory.off, .long, .all].map { $0.remembers(short) }, [false, false, true])
        XCTAssertEqual([5_000, 60_000, 195_000].map { PlaceMemory.place($0, of: short) }, [0, 60_000, 0])
    }
}
