import Foundation

/// 10-band RBJ peaking EQ matching `Dsp.cs` and `Dsp.kt` (`shared/testdata/core.json`).
public final class Equalizer {
    public static let frequencies: [Double] = [31.25, 62.5, 125.0, 250.0, 500.0, 1000.0, 2000.0, 4000.0, 8000.0, 16000.0]
    public static let bands = frequencies.count
    private static let q = 1.41

    private final class Coefficients {
        let active: Bool
        let preamp: Double
        let b0: [Double]
        let b1: [Double]
        let b2: [Double]
        let a1: [Double]
        let a2: [Double]

        init(active: Bool, preamp: Double, b0: [Double], b1: [Double], b2: [Double], a1: [Double], a2: [Double]) {
            self.active = active
            self.preamp = preamp
            self.b0 = b0
            self.b1 = b1
            self.b2 = b2
            self.a1 = a1
            self.a2 = a2
        }
    }

    private let rate: Int
    private let channels: Int
    private var z1: [Double]
    private var z2: [Double]
    private let lock = NSLock()
    private var current: Coefficients

    public init(rate: Int, channels: Int) {
        self.rate = rate
        self.channels = channels
        self.z1 = [Double](repeating: 0.0, count: Self.bands * channels)
        self.z2 = [Double](repeating: 0.0, count: Self.bands * channels)
        self.current = Self.build(rate: rate, enabled: false, preampDb: 0.0, gains: [Double](repeating: 0.0, count: Self.bands))
    }

    public func set(enabled: Bool, preampDb: Double, gainsDb: [Double]) {
        let padded = (0..<Self.bands).map { $0 < gainsDb.count ? gainsDb[$0] : 0.0 }
        let next = Self.build(rate: rate, enabled: enabled, preampDb: preampDb, gains: padded)
        lock.lock()
        current = next
        lock.unlock()
    }

    private static func build(rate: Int, enabled: Bool, preampDb: Double, gains: [Double]) -> Coefficients {
        var b0 = [Double](repeating: 0.0, count: bands)
        var b1 = [Double](repeating: 0.0, count: bands)
        var b2 = [Double](repeating: 0.0, count: bands)
        var a1 = [Double](repeating: 0.0, count: bands)
        var a2 = [Double](repeating: 0.0, count: bands)

        for i in 0..<bands {
            if frequencies[i] >= Double(rate) * 0.49 || abs(gains[i]) < 0.01 {
                b0[i] = 1.0
                continue
            }
            let a = pow(10.0, gains[i] / 40.0)
            let w = 2.0 * Double.pi * frequencies[i] / Double(rate)
            let alpha = sin(w) / (2.0 * q)
            let a0 = 1.0 + alpha / a
            b0[i] = (1.0 + alpha * a) / a0
            b1[i] = -2.0 * cos(w) / a0
            b2[i] = (1.0 - alpha * a) / a0
            a1[i] = b1[i]
            a2[i] = (1.0 - alpha / a) / a0
        }
        return Coefficients(active: enabled, preamp: pow(10.0, preampDb / 20.0), b0: b0, b1: b1, b2: b2, a1: a1, a2: a2)
    }

    public func process(_ samples: inout [Float], count: Int) {
        lock.lock()
        let c = current
        lock.unlock()
        guard c.active else { return }

        for ch in 0..<channels {
            for b in 0..<Self.bands {
                if c.b0[b] == 1.0 && c.b1[b] == 0.0 && c.a1[b] == 0.0 {
                    z1[ch * Self.bands + b] = 0.0
                    z2[ch * Self.bands + b] = 0.0
                }
            }
        }

        let n = min(count, samples.count)
        var i = 0
        while i < n {
            let first = (i % channels) * Self.bands
            var x = Double(samples[i]) * c.preamp
            for b in 0..<Self.bands {
                if c.b0[b] == 1.0 && c.b1[b] == 0.0 { continue }
                let s = first + b
                let y = c.b0[b] * x + z1[s]
                z1[s] = c.b1[b] * x - c.a1[b] * y + z2[s]
                z2[s] = c.b2[b] * x - c.a2[b] * y
                x = y
            }
            samples[i] = Float(x)
            i += 1
        }
    }
}

/// Instant-attack, slow-release peak limiter. Leaves audio below -0.1 dBFS untouched.
public final class Limiter {
    private static let ceiling: Float = 0.989
    private let channels: Int
    private let release: Float
    private var gain: Float = 1.0

    public init(rate: Int, channels: Int) {
        self.channels = channels
        self.release = Float(exp(-1.0 / (0.15 * Double(rate))))
    }

    public func process(_ samples: inout [Float], count: Int) {
        let n = min(count, samples.count)
        var i = 0
        while i + channels <= n {
            var peak: Float = 0.0
            for c in 0..<channels {
                peak = max(peak, abs(samples[i + c]))
            }
            gain = 1.0 - (1.0 - gain) * release
            if peak * gain > Self.ceiling {
                gain = Self.ceiling / peak
            }
            if gain < 0.99999 {
                for c in 0..<channels {
                    samples[i + c] *= gain
                }
            }
            i += channels
        }
    }
}

public struct ReplayGain: Sendable {
    public let trackDb: Double?
    public let trackPeak: Double?
    public let albumDb: Double?
    public let albumPeak: Double?

    public init(trackDb: Double? = nil, trackPeak: Double? = nil, albumDb: Double? = nil, albumPeak: Double? = nil) {
        self.trackDb = trackDb
        self.trackPeak = trackPeak
        self.albumDb = albumDb
        self.albumPeak = albumPeak
    }

    public func linear(mode: ReplayGainMode, preampDb: Double = 0.0) -> Float {
        if mode == .off { return 1.0 }
        let useAlbum = mode == .album && albumDb != nil
        guard let db = useAlbum ? albumDb : (trackDb ?? albumDb) else { return 1.0 }
        let peak = useAlbum ? albumPeak : (trackPeak ?? albumPeak)
        let gain = pow(10.0, (db + preampDb) / 20.0)
        if let peak, peak > 0 {
            return Float(min(gain, 1.0 / peak))
        }
        return Float(gain)
    }
}

/// Thread-safe circular stereo buffer feeding `AudioAnalyzer` from the audio render tap.
public final class AudioTap: @unchecked Sendable {
    public let capacity: Int
    private var left: [Float]
    private var right: [Float]
    private var writePos: Int = 0
    private var filled: Int = 0
    private let lock = NSLock()
    public private(set) var sampleRate: Int = 44100

    public init(capacity: Int = AudioAnalyzer.snapshotSize) {
        self.capacity = capacity
        self.left = [Float](repeating: 0, count: capacity)
        self.right = [Float](repeating: 0, count: capacity)
    }

    public func reset() {
        lock.lock()
        writePos = 0
        filled = 0
        for i in 0..<capacity { left[i] = 0; right[i] = 0 }
        lock.unlock()
    }

    public func write(leftPtr: UnsafePointer<Float>, rightPtr: UnsafePointer<Float>?, frameCount: Int, sampleRate: Int) {
        lock.lock()
        self.sampleRate = max(8000, sampleRate)
        let rPtr = rightPtr ?? leftPtr
        var pos = writePos
        if frameCount >= capacity {
            let start = frameCount - capacity
            for i in 0..<capacity {
                left[i] = leftPtr[start + i]
                right[i] = rPtr[start + i]
            }
            writePos = 0
            filled = capacity
        } else {
            for i in 0..<frameCount {
                left[pos] = leftPtr[i]
                right[pos] = rPtr[i]
                pos += 1
                if pos == capacity { pos = 0 }
            }
            writePos = pos
            filled = min(capacity, filled + frameCount)
        }
        lock.unlock()
    }

    public func read(into outLeft: inout [Float], outRight: inout [Float]) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        if filled == 0 { return false }
        let count = min(capacity, min(outLeft.count, outRight.count))
        let start = (writePos - count + capacity) % capacity
        let first = min(count, capacity - start)
        for i in 0..<first {
            outLeft[i] = left[start + i]
            outRight[i] = right[start + i]
        }
        let remain = count - first
        for i in 0..<remain {
            outLeft[first + i] = left[i]
            outRight[first + i] = right[i]
        }
        return true
    }
}

/// Ultra-low-overhead, zero-latency, zero-allocation real-time vocal attenuator (Apple Music Sing style).
/// Uses an exact-complementary 3-band TPT State-Variable Filter (180 Hz / 6800 Hz) with adaptive Mid/Side attenuation.
/// Mirrors `Dsp.cs` and `Dsp.kt`.
public final class VocalRemover: @unchecked Sendable {
    private let channels: Int
    private let a1Low: Double
    private let a2Low: Double
    private let a3Low: Double
    private let a1High: Double
    private let a2High: Double
    private let a3High: Double
    private let envAlpha: Double
    private let gainAlpha: Double

    private var ic1Low: Double = 0
    private var ic2Low: Double = 0
    private var ic1High: Double = 0
    private var ic2High: Double = 0
    private var eM: Double = 0
    private var eS: Double = 0
    private var currentGain: Double = 1.0

    public var enabled: Bool = false
    public var vocalLevel: Float = 1.0

    public init(rate: Int, channels: Int) {
        self.channels = max(1, channels)
        let sr = Double(max(8000, rate))
        let k = 2.0.squareRoot()

        let g1 = tan(Double.pi * min(180.0, sr * 0.45) / sr)
        a1Low = 1.0 / (1.0 + g1 * (g1 + k))
        a2Low = g1 * a1Low
        a3Low = g1 * a2Low

        let g2 = tan(Double.pi * min(6800.0, sr * 0.45) / sr)
        a1High = 1.0 / (1.0 + g2 * (g2 + k))
        a2High = g2 * a1High
        a3High = g2 * a2High

        envAlpha = 1.0 - exp(-1.0 / (0.015 * sr))
        gainAlpha = 1.0 - exp(-1.0 / (0.005 * sr))
    }

    public func set(enabled: Bool, vocalLevel: Float) {
        self.vocalLevel = min(1.0, max(0.0, vocalLevel))
        self.enabled = enabled
    }

    public func reset() {
        ic1Low = 0; ic2Low = 0
        ic1High = 0; ic2High = 0
        eM = 0; eS = 0
        currentGain = 1.0
    }

    /// Interleaved processing matching `Dsp.cs` and `Dsp.kt`.
    public func process(_ samples: inout [Float], count: Int) {
        let level = min(1.0, max(0.0, vocalLevel))
        if !enabled || level >= 0.999 { return }
        let n = min(count, samples.count)
        let minGain = 0.04 + 0.96 * Double(level)
        let ch = channels

        if ch >= 2 {
            var i = 0
            while i + ch <= n {
                let l = Double(samples[i])
                let r = Double(samples[i + 1])
                let (outL, outR) = stepStereo(l: l, r: r, minGain: minGain)
                samples[i] = Float(outL)
                samples[i + 1] = Float(outR)
                i += ch
            }
        } else {
            var i = 0
            while i < n {
                samples[i] = Float(stepMono(x: Double(samples[i]), minGain: minGain))
                i += 1
            }
        }
    }

    /// Zero-allocation non-interleaved render path for CoreAudio `AUAudioUnit`.
    public func processNonInterleaved(left: UnsafeMutablePointer<Float>, right: UnsafeMutablePointer<Float>?, frameCount: Int) {
        let level = min(1.0, max(0.0, vocalLevel))
        if !enabled || level >= 0.999 || frameCount <= 0 { return }
        let minGain = 0.04 + 0.96 * Double(level)

        if let right {
            for i in 0..<frameCount {
                let (outL, outR) = stepStereo(l: Double(left[i]), r: Double(right[i]), minGain: minGain)
                left[i] = Float(outL)
                right[i] = Float(outR)
            }
        } else {
            for i in 0..<frameCount {
                left[i] = Float(stepMono(x: Double(left[i]), minGain: minGain))
            }
        }
    }

    @inline(__always)
    private func stepStereo(l: Double, r: Double, minGain: Double) -> (Double, Double) {
        let m = 0.5 * (l + r)
        let s = 0.5 * (l - r)

        let v3Low = m - ic2Low
        let v1Low = a1Low * ic1Low + a2Low * v3Low
        let v2Low = ic2Low + a2Low * ic1Low + a3Low * v3Low
        ic1Low = 2.0 * v1Low - ic1Low
        ic2Low = 2.0 * v2Low - ic2Low
        let low = v2Low
        let rest = m - low

        let v3High = rest - ic2High
        let v1High = a1High * ic1High + a2High * v3High
        let v2High = ic2High + a2High * ic1High + a3High * v3High
        ic1High = 2.0 * v1High - ic1High
        ic2High = 2.0 * v2High - ic2High
        let vocal = v2High
        let air = rest - vocal

        eM += envAlpha * (vocal * vocal - eM)
        eS += envAlpha * (s * s - eS)
        let centerRatio = eM / (eM + eS + 1e-7)
        let targetGain = minGain + (1.0 - minGain) * 0.22 * (1.0 - centerRatio)
        currentGain += gainAlpha * (targetGain - currentGain)

        let mOut = low + vocal * currentGain + air * (0.35 + 0.65 * currentGain)
        let sOut = s * (1.0 + 0.18 * (1.0 - currentGain))
        return (mOut + sOut, mOut - sOut)
    }

    @inline(__always)
    private func stepMono(x: Double, minGain: Double) -> Double {
        let v3Low = x - ic2Low
        let v1Low = a1Low * ic1Low + a2Low * v3Low
        let v2Low = ic2Low + a2Low * ic1Low + a3Low * v3Low
        ic1Low = 2.0 * v1Low - ic1Low
        ic2Low = 2.0 * v2Low - ic2Low
        let low = v2Low
        let rest = x - low

        let v3High = rest - ic2High
        let v1High = a1High * ic1High + a2High * v3High
        let v2High = ic2High + a2High * ic1High + a3High * v3High
        ic1High = 2.0 * v1High - ic1High
        ic2High = 2.0 * v2High - ic2High
        let vocal = v2High
        let air = rest - vocal

        currentGain += gainAlpha * (minGain - currentGain)
        return low + vocal * (0.25 + 0.75 * currentGain) + air
    }
}
