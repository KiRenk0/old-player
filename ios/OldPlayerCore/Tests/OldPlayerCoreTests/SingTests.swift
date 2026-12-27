import CVoice
import XCTest
@testable import OldPlayerCore

final class SingTests: XCTestCase {
    private let shared = URL(fileURLWithPath: #filePath)
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        .deletingLastPathComponent().deletingLastPathComponent().appendingPathComponent("shared")

    /// Counts upwards from `first`, one step a frame, so any seam shows.
    private final class Ramp: PcmSource {
        let frames: Int, first: Int
        var at = 0
        init(_ frames: Int, _ first: Int) { self.frames = frames; self.first = first }
        var seconds: Double { Double(frames) / 48000 }
        func seek(to seconds: Double) { at = Int(seconds * 48000) }
        func read(into buffer: UnsafeMutablePointer<Float>, frames wanted: Int) throws -> Int {
            let n = min(wanted, frames - at)
            for f in 0..<n {
                buffer[f * 2] = Float(first + at + f + 1) / 1e6
                buffer[f * 2 + 1] = buffer[f * 2]
            }
            at += n
            return n
        }
    }

    /// Half of everything is the voice, so whatever is put together from two different places shows.
    private final class Half: VoiceCutter {
        let hop = 1115
        var window: Int { 4 * hop }
        func reset() {}
        func run(_ mix: UnsafePointer<Float>, first: Int, count: Int, voice: UnsafeMutablePointer<Float>) {
            for i in 0..<count * hop * 2 { voice[i] = mix[first * hop * 2 + i] / 2 }
        }
    }

    private func track(_ id: Int64) -> Track { Track(id: id, uri: "file:///\(id)") }

    /// Plays everything on a sound card about ten times as fast as a real one and returns what was heard.
    private func hear(_ stream: SongStream, _ first: StreamItem, from: Double = 0) throws -> [Float] {
        let done = expectation(description: "finished")
        stream.onFinished = { done.fulfill() }
        try stream.play(first, from: from)
        let card = Card(stream)
        card.start()
        wait(for: [done], timeout: 240) // the build servers are slow at times
        stream.setSing(false, level: 1)
        return card.end()
    }

    private final class Card: Thread, @unchecked Sendable {
        private let stream: SongStream
        private let lock = NSLock()
        private var heard: [Float] = []
        init(_ stream: SongStream) { self.stream = stream }
        override func main() {
            var left = [Float](repeating: 0, count: 480), right = left
            while !isCancelled {
                stream.render(&left, &right, frames: 480)
                lock.lock()
                heard.append(contentsOf: left.filter { $0 != 0 })
                lock.unlock()
                Thread.sleep(forTimeInterval: 0.001)
            }
        }
        func end() -> [Float] {
            cancel()
            lock.lock()
            defer { lock.unlock() }
            return heard
        }
    }

    func testTheNetworkAnswersLikeOnnxRuntime() throws {
        let model = try Data(contentsOf: shared.appendingPathComponent("sing/voice.bin"))
        let json = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: shared.appendingPathComponent("testdata/voice.json"))) as? [String: Any])
        var mags = [Float](repeating: 0, count: 2 * 64 * 1024), mask = mags
        for c in 0..<2 {
            for t in 0..<64 {
                for f in 0..<1024 {
                    let wave = sin(0.013 * Double(f + 1) * (1 + 0.3 * Double(c)) + 0.21 * Double(t))
                    mags[(c * 64 + t) * 1024 + f] = Float(40 * abs(wave) * exp(-Double(f) / 220))
                }
            }
        }
        XCTAssertEqual(model.withUnsafeBytes { op_voice_mask($0.baseAddress!, $0.count, mags, &mask) }, 1)
        let at = try XCTUnwrap(json["at"] as? [[Int]]), want = try XCTUnwrap(json["mask"] as? [Double])
        XCTAssertEqual(want.count, 120)
        for (p, w) in zip(at, want) {
            XCTAssertEqual(Double(mask[(p[0] * 64 + p[1]) * 1024 + p[2]]), w, accuracy: 1e-3)
        }
    }

    func testSongsJoinWithoutAGap() throws {
        var started: [Int64] = []
        let second = StreamItem(track: track(2)) { _ in Ramp(100_000, 100_000) }
        let stream = SongStream(rate: 48000, next: { $0.id == 1 ? second : nil }, cutter: { _ in Half() })
        stream.onStarted = { t, _ in started.append(t.id) }
        let heard = try hear(stream, StreamItem(track: track(1)) { _ in Ramp(100_000, 0) })
        XCTAssertEqual(heard.map { Int(($0 * 1e6).rounded()) }, Array(1...200_000))
        XCTAssertEqual(started, [2])
    }

    func testACuePartIsCutExactly() throws {
        let stream = SongStream(rate: 48000, next: { _ in nil }, cutter: { _ in Half() })
        let heard = try hear(stream, StreamItem(track: track(1), start: 0.5, end: 1) { _ in Ramp(100_000, 0) }, from: 0.1)
        XCTAssertEqual(heard.map { Int(($0 * 1e6).rounded()) }, Array(28_801...48_000))
    }

    func testCrossfadeOverlaps() throws {
        let second = StreamItem(track: track(2)) { _ in Ramp(96_000, 0) }
        let stream = SongStream(rate: 48000, next: { $0.id == 1 ? second : nil }, cutter: { _ in Half() })
        stream.setCrossfade(seconds: 0.5)
        let heard = try hear(stream, StreamItem(track: track(1)) { _ in Ramp(96_000, 0) })
        XCTAssertTrue((168_000...170_100).contains(heard.count), "\(heard.count)")
    }

    /// A sine that never pauses.
    private final class Tone: PcmSource {
        let frames: Int, step: Double
        var at = 0
        init(_ frames: Int, _ step: Double) { (self.frames, self.step) = (frames, step) }
        var seconds: Double { Double(frames) / 48000 }
        static func value(_ i: Int, _ step: Double) -> Float { Float(0.2 + 0.1 * sin(Double(i) * step)) }
        func seek(to seconds: Double) { at = Int(seconds * 48000) }
        func read(into buffer: UnsafeMutablePointer<Float>, frames wanted: Int) throws -> Int {
            let n = min(wanted, frames - at)
            for f in 0..<max(0, n) { (buffer[2 * f], buffer[2 * f + 1]) = (Self.value(at + f, step), Self.value(at + f, step)) }
            at += n
            return n
        }
    }

    func testATransitionIsPlayedToTheSample() throws {
        let length = 45 * 48000, cut = 30 * 48000, resume = 5 * 48000
        let second = StreamItem(track: track(2), mix: MixInfo(album: "x", number: 2)) { _ in Tone(length, 0.03) }
        let stream = SongStream(rate: 48000, next: { $0.id == 1 ? second : nil }, cutter: { _ in Half() })
        var started: [Int64] = []
        stream.onStarted = { t, _ in started.append(t.id) }
        stream.setMixer { first, second, rate, joined, _ in
            // What is handed over must be what the stream itself reads.
            XCTAssertTrue(joined)
            XCTAssertEqual(first.from + first.samples.count / 2, length)
            XCTAssertEqual(first.samples[0], Tone.value(first.from, 0.01), accuracy: 1e-6)
            XCTAssertEqual(second.samples[154], Tone.value(77, 0.03), accuracy: 1e-6)
            return Transition(cut: cut, samples: [Float](repeating: 0.4, count: 4 * rate), resume: resume, places: stride(from: 0, to: 2 * rate, by: 2048).map { Transition.Place(at: $0, second: $0 >= rate, itemFrame: $0) })
        }
        let heard = try hear(stream, StreamItem(track: track(1), mix: MixInfo(album: "x", number: 1)) { _ in Tone(length, 0.01) })
        XCTAssertEqual(heard.count, cut + 2 * 48000 + length - resume)
        guard heard.count == cut + 2 * 48000 + length - resume else { return }
        for i in stride(from: 0, to: cut, by: 911) { XCTAssertEqual(heard[i], Tone.value(i, 0.01), accuracy: 1e-5) }
        for i in stride(from: 0, to: 2 * 48000, by: 911) { XCTAssertEqual(heard[cut + i], 0.4, accuracy: 1e-5) }
        for i in stride(from: 0, to: length - resume, by: 911) { XCTAssertEqual(heard[cut + 2 * 48000 + i], Tone.value(resume + i, 0.03), accuracy: 1e-5) }
        XCTAssertEqual(started, [2])
    }

    func testRealSongsAreJoinedOnTheBeat() throws {
        // Drums at 120 and 124 a minute; native/mix-check.cpp looks at the decisions in full.
        func drums(_ bpm: Double) -> [Float] {
            (0..<(40 * 44100)).flatMap { i -> [Float] in
                let since = (Double(i) / 44100).truncatingRemainder(dividingBy: 60 / bpm)
                let v = Float(0.5 * sin(2 * .pi * 60 * since) * exp(-since * 14) + 0.05 * sin(Double(i) * 0.03))
                return [v, v]
            }
        }
        let made = SmartMix.mixer(model: nil)(MixPiece(samples: drums(120), from: 1000), MixPiece(samples: drums(124), from: 0), 44100, false, MixStop())
        let t = try XCTUnwrap(made)
        XCTAssertTrue(t.onBeat)
        XCTAssertEqual(t.bpm.first, 120, accuracy: 0.2)
        XCTAssertEqual(t.bpm.second, 124, accuracy: 0.2)
        XCTAssertTrue(t.samples.allSatisfy { $0.isFinite })
    }

    func testTheVoiceStaysInStepWithTheMusic() throws {
        let second = StreamItem(track: track(2)) { _ in Ramp(300_000, 300_000) }
        let stream = SongStream(rate: 48000, next: { $0.id == 1 ? second : nil }, cutter: { _ in Half() })
        stream.setSing(true, level: 0)
        let heard = try hear(stream, StreamItem(track: track(1)) { _ in Ramp(300_000, 0) })
        XCTAssertEqual(heard.count, 600_000)
        let worst = heard.enumerated().map { abs($1 * 2e6 - Float($0 + 1)) }.max() ?? 1
        XCTAssertLessThan(worst, 0.2)
    }

    func testAVoiceAtFullVolumeChangesNothing() throws {
        let stream = SongStream(rate: 48000, next: { _ in nil }, cutter: { _ in Half() })
        stream.setSing(true, level: 1)
        let heard = try hear(stream, StreamItem(track: track(1)) { _ in Ramp(200_000, 0) })
        XCTAssertEqual(heard.map { Int(($0 * 1e6).rounded()) }, Array(1...200_000))
    }

    func testTheModelKeepsUpAndKeepsTheOtherEarSilent() throws {
        let cutter = try NativeVoiceCutter(model: shared.appendingPathComponent("sing/voice.bin"), rate: 48000)
        let span = 63 * cutter.hop + cutter.window
        var mix = [Float](repeating: 0, count: span * 2), voice = [Float](repeating: 0, count: 64 * cutter.hop * 2)
        for i in 0..<span { mix[2 * i] = Float(0.3 * sin(Double(i) * 0.05) + 0.2 * sin(Double(i) * 0.1)) }
        let begun = Date()
        cutter.run(mix, first: 20, count: 32, voice: &voice)
        print("voice: \(Int(Date().timeIntervalSince(begun) * 1000)) ms for \(32 * cutter.hop * 1000 / 48000) ms of music")
        XCTAssertTrue(voice.allSatisfy { $0.isFinite })
        XCTAssertLessThan(stride(from: 1, to: voice.count, by: 2).map { abs(voice[$0]) }.max() ?? 1, 1e-3)
    }
}
