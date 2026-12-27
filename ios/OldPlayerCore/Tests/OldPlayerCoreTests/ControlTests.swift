import XCTest
@testable import OldPlayerCore

/// Fades, repeated parts, silence and smart joins of `SongStream`. The same cases as `ControlTests.cs` and `ControlTest.kt`.
final class ControlTests: XCTestCase {
    private static let rate = 48000

    private final class Sound: PcmSource {
        private let frames: Int
        private let sample: (Int) -> Float
        private var at = 0
        init(_ seconds: Double, _ sample: @escaping (Int) -> Float) {
            frames = Int(seconds * Double(ControlTests.rate))
            self.sample = sample
        }
        var seconds: Double { Double(frames) / Double(ControlTests.rate) }
        func seek(to seconds: Double) { at = min(frames, max(0, Int((seconds * Double(ControlTests.rate)).rounded()))) }
        func read(into buffer: UnsafeMutablePointer<Float>, frames wanted: Int) throws -> Int {
            let n = min(wanted, frames - at)
            for f in 0..<max(0, n) {
                buffer[f * 2] = sample(at + f)
                buffer[f * 2 + 1] = buffer[f * 2]
            }
            at += max(0, n)
            return max(0, n)
        }
    }

    private func item(_ id: Int64, _ seconds: Double, follows: Bool = false, _ sample: @escaping (Int) -> Float) -> StreamItem {
        StreamItem(track: Track(id: id, uri: "file:///\(id)"), follows: follows) { _ in Sound(seconds, sample) }
    }

    private func stream(_ others: [StreamItem] = []) -> SongStream {
        var rest = others
        return SongStream(rate: Self.rate, next: { _ in rest.isEmpty ? nil : rest.removeFirst() }, cutter: { _ in throw CocoaError(.featureUnsupported) })
    }

    /// Takes what comes, about ten times as fast as a real sound card. The main queue goes on meanwhile.
    private func hear(_ s: SongStream, frames wanted: Int = .max, until end: () -> Bool = { false }) -> [Float] {
        var heard: [Float] = []
        var left = [Float](repeating: 0, count: 480), right = left
        let deadline = Date(timeIntervalSinceNow: 30)
        while heard.count < wanted, !end(), Date() < deadline {
            s.render(&left, &right, frames: 480)
            heard += left
            RunLoop.main.run(until: Date(timeIntervalSinceNow: 0.001))
        }
        return heard
    }
    private func toTheEnd(_ s: SongStream, _ first: StreamItem) throws -> [Float] {
        var done = false
        s.onFinished = { done = true }
        try s.play(first)
        let heard = hear(s) { done }
        XCTAssertTrue(done)
        return Array(heard.drop { $0 == 0 })
    }
    private func ramp(_ frame: Int) -> Float { 0.1 + Float(frame) / 4e6 }
    private func frame(_ v: Float) -> Int { Int(((v - 0.1) * 4e6).rounded()) }
    private func jump(_ a: [Float]) -> Float { zip(a, a.dropFirst()).map { abs($0 - $1) }.max() ?? 0 }

    func testAPartRepeatsWithoutAGapUntilItIsLetGo() throws {
        let s = stream()
        var done = false
        s.onFinished = { done = true }
        let song = item(1, 4, ramp)
        try s.play(song)
        XCTAssertFalse(s.setLoop(from: 1, to: 1.01))
        XCTAssertTrue(s.setLoop(from: 1, to: 1.5))
        try s.play(song, from: 1)
        let heard = Array(hear(s, frames: 4 * Self.rate).drop { $0 == 0 })
        for i in 0..<3 * Self.rate where frame(heard[i]) != Self.rate + i % (Self.rate / 2) { return XCTFail("\(i): \(frame(heard[i]))") }
        XCTAssertEqual(s.loopRange?.to, 1.5)
        s.clearLoop()
        let rest = hear(s) { done }
        XCTAssertEqual(rest.last { $0 != 0 }.map(frame), 4 * Self.rate - 1)
    }

    func testPausesAndJumpsFade() throws {
        let s = stream()
        s.setFade(seconds: 0.1)
        let song = item(1, 30) { _ in 0.5 }
        try s.play(song)
        var heard = Array(hear(s, frames: Self.rate).drop { $0 == 0 })
        s.pause()
        heard += hear(s, frames: Self.rate / 4)
        XCTAssertEqual(heard.last, 0)
        let place = s.position()
        _ = hear(s, frames: 4800)
        XCTAssertEqual(s.position(), place)
        s.resume()
        heard += hear(s, frames: Self.rate / 2)
        XCTAssertEqual(heard.last, 0.5)
        try s.play(song, from: 10)
        heard += hear(s, frames: Self.rate)
        XCTAssertEqual(heard.last, 0.5)
        s.stop()
        heard += hear(s, frames: Self.rate / 4)
        XCTAssertEqual(heard.last, 0)
        XCTAssertLessThan(jump(heard), 0.001)
    }

    func testLongSilenceIsShortened() throws {
        let s = stream(), rate = Self.rate
        s.setSkipsSilence(true)
        let heard = try toTheEnd(s, item(1, 5) { i in i < rate || i >= 4 * rate ? 0.1 + Float(i) / 4e6 : 0 })
        let again = try XCTUnwrap(heard[rate...].firstIndex { $0 != 0 })
        XCTAssertTrue((rate / 2...rate / 2 + 200).contains(again - rate), "\(again)")
        XCTAssertEqual(heard.last { $0 != 0 }.map(frame), 5 * rate - 1)
    }

    func testSongsThatFollowEachOtherAreNotCrossfadedWhenSmart() throws {
        for follows in [true, false] {
            let s = stream([item(2, 2, follows: follows) { _ in 0.5 }])
            s.setCrossfade(seconds: 1)
            s.setSmartCrossfade(true)
            let heard = try toTheEnd(s, item(1, 2) { _ in 0.25 })
            let length = try XCTUnwrap(heard.lastIndex { $0 != 0 }) + 1
            XCTAssertEqual(Double(length), (follows ? 4 : 3) * Double(Self.rate), accuracy: 2100)
            XCTAssertEqual(heard.allSatisfy { [0, 0.25, 0.5].contains($0) }, follows)
        }
    }

    func testEffectsAreHeardAndNoneChangesNothing() throws {
        XCTAssertEqual(try toTheEnd(stream(), item(1, 1, ramp)).prefix(Self.rate).map(frame), Array(0..<Self.rate))
        let s = stream()
        s.effects.set([EffectSpec(.echo).with("delay", 500).with("mix", 100)])
        s.equalizer.set(enabled: true, preampDb: -6.0206, gainsDb: [])
        let heard = try toTheEnd(s, item(1, 1) { _ in 0.2 })
        XCTAssertEqual(heard[1000], 0.1, accuracy: 1e-4)
        XCTAssertEqual(heard[Self.rate * 3 / 4], 0.2, accuracy: 1e-4)
        XCTAssertEqual(s.effects.active(equalizer: true, parametric: false), [.equalizer, .echo])
    }
}
