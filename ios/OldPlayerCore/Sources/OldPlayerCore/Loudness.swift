import Foundation

/// Integrated loudness after EBU R128 / ITU-R BS.1770-4. Exact port of `Loudness.kt` / `Loudness.cs`.
public final class LoudnessMeter {
    public static let targetLufs = -18.0

    private let step: Int
    private let channels: Int
    private let b1: [Double]
    private let a1: [Double]
    private let a2: [Double]
    private var z: [Double]
    private var steps: [Double] = []
    private var sum = 0.0
    private var count = 0
    public private(set) var peak = 0.0

    public init(rate: Int, channels: Int) {
        self.step = rate / 10
        self.channels = channels
        self.z = [Double](repeating: 0.0, count: channels * 4)

        var k = tan(Double.pi * 1681.974450955533 / Double(rate))
        let q = 0.7071752369554196
        let vh = pow(10.0, 3.999843853973347 / 20.0)
        let vb = pow(vh, 0.4996667741545416)
        var a0 = 1.0 + k / q + k * k
        self.b1 = [
            (vh + vb * k / q + k * k) / a0,
            2.0 * (k * k - vh) / a0,
            (vh - vb * k / q + k * k) / a0
        ]
        self.a1 = [
            2.0 * (k * k - 1.0) / a0,
            (1.0 - k / q + k * k) / a0
        ]

        k = tan(Double.pi * 38.13547087602444 / Double(rate))
        let q2 = 0.5003270373238773
        a0 = 1.0 + k / q2 + k * k
        self.a2 = [
            2.0 * (k * k - 1.0) / a0,
            (1.0 - k / q2 + k * k) / a0
        ]
    }

    public func add(_ samples: [Float], size: Int) {
        let n = min(size, samples.count)
        var i = 0
        while i + channels <= n {
            for c in 0..<channels {
                let x = Double(samples[i + c])
                peak = max(peak, abs(x))
                let s = c * 4
                let y = b1[0] * x + z[s]
                z[s] = b1[1] * x - a1[0] * y + z[s + 1]
                z[s + 1] = b1[2] * x - a1[1] * y
                let w = y + z[s + 2]
                z[s + 2] = -2.0 * y - a2[0] * w + z[s + 3]
                z[s + 3] = y - a2[1] * w
                sum += w * w
            }
            i += channels
            count += 1
            if count < step { continue }
            steps.append(sum / Double(step))
            sum = 0.0
            count = 0
        }
    }

    private func blocks() -> [Double] {
        guard steps.count >= 4 else { return [] }
        var out: [Double] = []
        out.reserveCapacity(steps.count - 3)
        for i in 3..<steps.count {
            let s0 = steps[i]
            let s1 = steps[i - 1]
            let s2 = steps[i - 2]
            let s3 = steps[i - 3]
            out.append((s0 + s1 + s2 + s3) * 0.25)
        }
        return out
    }

    private static func lufs(_ energy: Double) -> Double {
        -0.691 + 10.0 * log10(energy)
    }

    public static func integrated(_ parts: [LoudnessMeter]) -> Double? {
        let all = parts.flatMap { $0.blocks() }.filter { $0 > 0.0 && lufs($0) > -70.0 }
        guard !all.isEmpty else { return nil }
        let avg = all.reduce(0.0, +) / Double(all.count)
        let gate = lufs(avg) - 10.0
        let gated = all.filter { lufs($0) > gate }
        guard !gated.isEmpty else { return nil }
        return lufs(gated.reduce(0.0, +) / Double(gated.count))
    }
}
