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

/// Lightweight NLMS adaptive acoustic echo canceller for speaker bleed during Selfie Sing recording.
/// A port of windows/OldPlayer.Core/Audio/Take.cs.
public final class EchoCanceller: @unchecked Sendable {
    public let taps: Int
    private var weights: [Float]
    private var ref: [Float]
    private var pos = 0
    private let step: Float
    private let eps: Float
    private let leakage: Float
    private var refEnergy: Float = 0
    private var micEnergy: Float = 0

    public init(taps: Int = 256, step: Float = 0.35, eps: Float = 1e-4, leakage: Float = 0.99995) {
        let n = max(8, taps)
        self.taps = n
        self.weights = [Float](repeating: 0, count: n)
        self.ref = [Float](repeating: 0, count: n)
        self.step = min(1.0, max(0.01, step))
        self.eps = max(1e-7, eps)
        self.leakage = min(1.0, max(0.99, leakage))
    }

    public func reset() {
        for i in 0..<weights.count { weights[i] = 0; ref[i] = 0 }
        pos = 0
        refEnergy = 0
        micEnergy = 0
    }

    public func process(voiceStereo: inout [Float], referenceStereo: [Float]) {
        let frames = min(voiceStereo.count, referenceStereo.count) / 2
        let n = weights.count
        for i in 0..<frames {
            let x = 0.5 * (referenceStereo[2 * i] + referenceStereo[2 * i + 1])
            let d = 0.5 * (voiceStereo[2 * i] + voiceStereo[2 * i + 1])
            ref[pos] = x

            var y: Float = 0
            var power: Float = 0
            for k in 0..<n {
                var idx = pos - k
                if idx < 0 { idx += n }
                let rk = ref[idx]
                y += weights[k] * rk
                power += rk * rk
            }
            if !y.isFinite { y = 0 }
            let e = d - y

            refEnergy = 0.995 * refEnergy + 0.005 * x * x
            micEnergy = 0.995 * micEnergy + 0.005 * d * d
            if power > eps {
                let mu = micEnergy > 4 * refEnergy + 1e-5 ? step * 0.05 : step
                let gain = mu * e / (power + eps)
                for k in 0..<n {
                    var idx = pos - k
                    if idx < 0 { idx += n }
                    let w = weights[k] * leakage + gain * ref[idx]
                    weights[k] = w.isFinite ? min(2, max(-2, w)) : 0
                }
            }

            voiceStereo[2 * i] = min(1.5, max(-1.5, voiceStereo[2 * i] - y))
            voiceStereo[2 * i + 1] = min(1.5, max(-1.5, voiceStereo[2 * i + 1] - y))
            pos += 1
            if pos >= n { pos = 0 }
        }
    }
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
    public var echoCancellation = false
    private let lock = NSLock()
    private let limiter: Limiter
    private let aec: EchoCanceller
    private var music = Track()
    private var voice = Track()
    private var out = 0

    public init(sampleRate: Int) {
        self.sampleRate = sampleRate
        limiter = Limiter(rate: sampleRate, channels: 2)
        aec = EchoCanceller(taps: sampleRate >= 32000 ? 512 : 256)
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
        voice.silence(end - voice.total)
        if echoCancellation {
            var m = [Float](repeating: 0, count: frames * 2)
            var v = [Float](repeating: 0, count: frames * 2)
            music.take(into: &m, gain: 1)
            voice.take(into: &v, gain: 1)
            aec.process(voiceStereo: &v, referenceStereo: m)
            for i in 0..<stereo.count { stereo[i] = m[i] + v[i] * voiceGain }
        } else {
            music.take(into: &stereo, gain: 1)
            voice.take(into: &stereo, gain: voiceGain)
        }
        out = end
        limiter.process(&stereo, count: stereo.count)
        return stereo
    }
}
