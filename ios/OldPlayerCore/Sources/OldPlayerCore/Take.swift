import Foundation

/// What the camera picture of Selfie Sing can look like: a colour matrix, three rows of red, green, blue and an offset (0..1).
public struct SelfieEffect: Sendable {
    public let id: String
    public let chinese: String
    public let english: String
    public let matrix: [Double]
    public var title: String { Tr(chinese, english) }

    public static let all = [
        SelfieEffect(id: "none", chinese: "原色", english: "Original", matrix: [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0]),
        SelfieEffect(id: "mono", chinese: "黑白", english: "Mono", matrix: [0.35, 0.69, 0.13, -0.08, 0.35, 0.69, 0.13, -0.08, 0.35, 0.69, 0.13, -0.08]),
        SelfieEffect(id: "warm", chinese: "暖光", english: "Warm", matrix: [1.12, 0.04, 0, 0.02, 0.02, 1.02, 0, 0, 0, 0.02, 0.84, 0]),
        SelfieEffect(id: "cool", chinese: "冷光", english: "Cool", matrix: [0.86, 0.02, 0.04, 0, 0, 1.0, 0.04, 0, 0, 0.04, 1.14, 0.02])
    ]
}

/// Puts the song and the voice from the microphone together for a recording. Both come in pieces whenever they do; what goes
/// out follows the clock. Nothing for a while counts as silence, so that both stay in step with the picture.
/// A port of windows/OldPlayer.Core/Audio/Take.cs.
public final class TakeMixer: @unchecked Sendable {
    private static let lateSeconds = 0.35

    private struct Track {
        private var data: [Float] = []
        private var head = 0 // what lies before it has gone out
        var total = 0        // frames that came in, or stand for silence

        mutating func add(_ stereo: ArraySlice<Float>) {
            data.append(contentsOf: stereo)
            total += stereo.count / 2
        }

        mutating func silence(_ frames: Int) {
            guard frames > 0 else { return }
            data.append(contentsOf: repeatElement(0, count: frames * 2))
            total += frames
        }

        mutating func take(into stereo: inout [Float], gain: Float) {
            let count = min(data.count - head, stereo.count)
            for i in 0..<count { stereo[i] += data[head + i] * gain }
            head += count
            if head > 1 << 17 {
                data.removeFirst(head)
                head = 0
            }
        }
    }

    public let sampleRate: Int
    public var voiceGain: Float = 1.25
    private let lock = NSLock()
    private let limiter: Limiter
    private var music = Track()
    private var voice = Track()
    private var out = 0

    public init(sampleRate: Int) {
        self.sampleRate = sampleRate
        limiter = Limiter(rate: sampleRate, channels: 2)
    }

    /// The song as it was heard until now, `elapsed` seconds into the recording.
    public func addMusic(_ stereo: [Float], elapsed: Double) {
        lock.lock()
        defer { lock.unlock() }
        add(&music, stereo, elapsed)
    }

    /// What the microphone took up. Pass the time the last of it sounded.
    public func addVoice(_ stereo: [Float], elapsed: Double) {
        lock.lock()
        defer { lock.unlock() }
        add(&voice, stereo, elapsed)
    }

    private func add(_ t: inout Track, _ stereo: [Float], _ elapsed: Double) {
        // The first piece, and one after a pause, begins where it was heard.
        let frames = stereo.count / 2
        var begins = Int(elapsed * Double(sampleRate)) - frames
        var from = 0
        if t.total == 0, begins < 0 {
            from = min(-begins, frames) * 2
            begins = 0
        }
        if t.total == 0 || Double(begins - t.total) > Self.lateSeconds * Double(sampleRate) { t.silence(begins - t.total) }
        t.add(stereo[from...])
    }

    /// The next `frames`, once they can be complete: a little after they sounded.
    public func take(frames: Int, elapsed: Double) -> [Float]? {
        lock.lock()
        defer { lock.unlock() }
        let end = out + frames
        if Double(end) > (elapsed - Self.lateSeconds - 0.05) * Double(sampleRate) { return nil }
        var stereo = [Float](repeating: 0, count: frames * 2)
        music.silence(end - music.total)
        music.take(into: &stereo, gain: 1)
        voice.silence(end - voice.total)
        voice.take(into: &stereo, gain: voiceGain)
        out = end
        limiter.process(&stereo, count: stereo.count)
        return stereo
    }
}
