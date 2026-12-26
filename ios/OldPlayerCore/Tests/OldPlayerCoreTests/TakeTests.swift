import XCTest
@testable import OldPlayerCore

final class TakeTests: XCTestCase {
    func testSongAndVoiceStayWhereTheyWereHeard() {
        let m = TakeMixer(sampleRate: 48000)
        m.voiceGain = 1
        // The song from the start; the microphone wakes up after half a second; a pause of one second in the song.
        for i in 0..<300 {
            let now = Double(i + 1) * 0.01
            if i < 100 || i >= 200 { m.addMusic([Float](repeating: 0.25, count: 960), elapsed: now) }
            if i >= 50 { m.addVoice([Float](repeating: 0.5, count: 960), elapsed: now) }
        }
        var all: [Float] = []
        while let piece = m.take(frames: 1024, elapsed: 3.4) { all += piece }
        func at(_ s: Double) -> Float { all[Int(s * 48000) * 2] }
        XCTAssertEqual(at(0.25), 0.25, accuracy: 1e-3)
        XCTAssertEqual(at(0.75), 0.75, accuracy: 1e-3)
        XCTAssertEqual(at(1.5), 0.5, accuracy: 1e-3)
        XCTAssertEqual(at(2.5), 0.75, accuracy: 1e-3)
        XCTAssertTrue((2.9...3.0).contains(Double(all.count) / 96000))
    }

    func testNothingComesOutBeforeItCanBeComplete() {
        let m = TakeMixer(sampleRate: 48000)
        m.addMusic([Float](repeating: 0.1, count: 9600), elapsed: 0.1)
        XCTAssertNil(m.take(frames: 1024, elapsed: 0.1))
        XCTAssertNotNil(m.take(frames: 1024, elapsed: 1))
    }
}
