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
        let b10 = b1[0]; let b11 = b1[1]; let b12 = b1[2]
        let a10 = a1[0]; let a11 = a1[1]
        let a20 = a2[0]; let a21 = a2[1]
        var pk = peak
        var sm = sum
        var cnt = count
        let stp = step
        if channels == 2 {
            var z0 = z[0]; var z1 = z[1]; var z2 = z[2]; var z3 = z[3]
            var z4 = z[4]; var z5 = z[5]; var z6 = z[6]; var z7 = z[7]
            var i = 0
            let limit = n - 1
            while i < limit {
                let xl = Double(samples[i])
                let axl = abs(xl)
                if axl > pk { pk = axl }
                let yl = b10 * xl + z0
                z0 = b11 * xl - a10 * yl + z1
                z1 = b12 * xl - a11 * yl
                let wl = yl + z2
                z2 = -2.0 * yl - a20 * wl + z3
                z3 = yl - a21 * wl

                let xr = Double(samples[i + 1])
                let axr = abs(xr)
                if axr > pk { pk = axr }
                let yr = b10 * xr + z4
                z4 = b11 * xr - a10 * yr + z5
                z5 = b12 * xr - a11 * yr
                let wr = yr + z6
                z6 = -2.0 * yr - a20 * wr + z7
                z7 = yr - a21 * wr

                sm += wl * wl
                sm += wr * wr
                i += 2
                cnt += 1
                if cnt < stp { continue }
                steps.append(sm / Double(stp))
                sm = 0.0
                cnt = 0
            }
            z[0] = z0; z[1] = z1; z[2] = z2; z[3] = z3
            z[4] = z4; z[5] = z5; z[6] = z6; z[7] = z7
            peak = pk
            sum = sm
            count = cnt
            return
        }
        var i = 0
        while i + channels <= n {
            for c in 0..<channels {
                let x = Double(samples[i + c])
                let ax = abs(x)
                if ax > pk { pk = ax }
                let s = c * 4
                let y = b10 * x + z[s]
                z[s] = b11 * x - a10 * y + z[s + 1]
                z[s + 1] = b12 * x - a11 * y
                let w = y + z[s + 2]
                z[s + 2] = -2.0 * y - a20 * w + z[s + 3]
                z[s + 3] = y - a21 * w
                sm += w * w
            }
            i += channels
            cnt += 1
            if cnt < stp { continue }
            steps.append(sm / Double(stp))
            sm = 0.0
            cnt = 0
        }
        peak = pk
        sum = sm
        count = cnt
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
