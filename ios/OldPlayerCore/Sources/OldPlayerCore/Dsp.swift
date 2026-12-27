import Foundation

/// 10-band RBJ peaking EQ matching `Dsp.cs` and `Dsp.kt` (`shared/testdata/core.json`).
public final class Equalizer {
    public static let frequencies: [Double] = [31.25, 62.5, 125.0, 250.0, 500.0, 1000.0, 2000.0, 4000.0, 8000.0, 16000.0]
    public static let bands = frequencies.count
    private static let q = 1.41

    private final class Coefficients {
        let active: Bool
        let preamp: Double
        let activeCount: Int
        let activeIndex: [Int]
        let b0: [Double]
        let b1: [Double]
        let b2: [Double]
        let a1: [Double]
        let a2: [Double]

        init(active: Bool, preamp: Double, activeCount: Int, activeIndex: [Int], b0: [Double], b1: [Double], b2: [Double], a1: [Double], a2: [Double]) {
            self.active = active
            self.preamp = preamp
            self.activeCount = activeCount
            self.activeIndex = activeIndex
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
    private var bufL = [Double](repeating: 0.0, count: 128)
    private var bufR = [Double](repeating: 0.0, count: 128)
    private let lock = NSLock()
    private var current: Coefficients
    private var lastCoeff: Coefficients?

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
        var idx: [Int] = []
        var b0: [Double] = []
        var b1: [Double] = []
        var b2: [Double] = []
        var a1: [Double] = []
        var a2: [Double] = []
        idx.reserveCapacity(bands)
        b0.reserveCapacity(bands)
        b1.reserveCapacity(bands)
        b2.reserveCapacity(bands)
        a1.reserveCapacity(bands)
        a2.reserveCapacity(bands)

        for i in 0..<bands {
            if frequencies[i] >= Double(rate) * 0.49 || abs(gains[i]) < 0.01 {
                continue
            }
            let a = pow(10.0, gains[i] / 40.0)
            let w = 2.0 * Double.pi * frequencies[i] / Double(rate)
            let alpha = sin(w) / (2.0 * q)
            let a0 = 1.0 + alpha / a
            let bb1 = -2.0 * cos(w) / a0
            idx.append(i)
            b0.append((1.0 + alpha * a) / a0)
            b1.append(bb1)
            b2.append((1.0 - alpha * a) / a0)
            a1.append(bb1)
            a2.append((1.0 - alpha / a) / a0)
        }
        return Coefficients(active: enabled, preamp: pow(10.0, preampDb / 20.0), activeCount: idx.count, activeIndex: idx, b0: b0, b1: b1, b2: b2, a1: a1, a2: a2)
    }

    public func process(_ samples: inout [Float], count: Int) {
        let frames = min(count, samples.count) / channels
        samples.withUnsafeMutableBufferPointer { if let base = $0.baseAddress { run(base, frames: frames) } }
    }

    public var isActive: Bool {
        lock.lock()
        defer { lock.unlock() }
        return current.active
    }

    /// Interleaved, in place.
    public func run(_ samples: UnsafeMutablePointer<Float>, frames: Int) {
        lock.lock()
        let c = current
        lock.unlock()
        guard c.active, frames > 0 else { return }

        let active = c.activeCount
        if lastCoeff !== c {
            for ch in 0..<channels {
                let chBase = ch * Self.bands
                for b in 0..<Self.bands {
                    if !c.activeIndex.contains(b) {
                        z1[chBase + b] = 0.0
                        z2[chBase + b] = 0.0
                    }
                }
            }
            lastCoeff = c
        }

        let preamp = c.preamp
        if active == 0 {
            if preamp == 1.0 { return }
            let n = frames * channels
            for i in 0..<n { samples[i] = Float(Double(samples[i]) * preamp) }
            return
        }

        if channels == 2 {
            var offset = 0
            while offset < frames {
                let len = min(128, frames - offset)
                let sBase = offset << 1
                for i in 0..<len {
                    let k = sBase + (i << 1)
                    bufL[i] = Double(samples[k]) * preamp
                    bufR[i] = Double(samples[k + 1]) * preamp
                }
                for b in 0..<active {
                    let b0 = c.b0[b]; let b1 = c.b1[b]; let b2 = c.b2[b]
                    let a1 = c.a1[b]; let a2 = c.a2[b]
                    let sl = c.activeIndex[b]
                    let sr = Self.bands + sl
                    var z1l = z1[sl]; var z2l = z2[sl]
                    var z1r = z1[sr]; var z2r = z2[sr]
                    for i in 0..<len {
                        let x = bufL[i]
                        let y = b0 * x + z1l
                        z1l = b1 * x - a1 * y + z2l
                        z2l = b2 * x - a2 * y
                        bufL[i] = y

                        let rx = bufR[i]
                        let ry = b0 * rx + z1r
                        z1r = b1 * rx - a1 * ry + z2r
                        z2r = b2 * rx - a2 * ry
                        bufR[i] = ry
                    }
                    z1[sl] = z1l; z2[sl] = z2l
                    z1[sr] = z1r; z2[sr] = z2r
                }
                for i in 0..<len {
                    let k = sBase + (i << 1)
                    samples[k] = Float(bufL[i])
                    samples[k + 1] = Float(bufR[i])
                }
                offset += len
            }
            return
        }

        let n = frames * channels
        var i = 0
        while i < n {
            let chBase = (i % channels) * Self.bands
            var x = Double(samples[i]) * preamp
            for b in 0..<active {
                let s = chBase + c.activeIndex[b]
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
        let frames = min(count, samples.count) / channels
        samples.withUnsafeMutableBufferPointer { if let base = $0.baseAddress { run(base, frames: frames) } }
    }

    /// Interleaved, in place.
    public func run(_ samples: UnsafeMutablePointer<Float>, frames: Int) {
        var g = gain
        let r = release
        let n = frames * channels
        if channels == 2 {
            var i = 0
            let limit = n - 1
            while i < limit {
                let l = samples[i]
                let ri = samples[i + 1]
                let peak = max(abs(l), abs(ri))
                g = 1.0 - (1.0 - g) * r
                if peak * g > Self.ceiling {
                    g = Self.ceiling / peak
                }
                if g < 0.99999 {
                    samples[i] = l * g
                    samples[i + 1] = ri * g
                }
                i += 2
            }
            gain = g
            return
        }
        var i = 0
        while i + channels <= n {
            var peak: Float = 0.0
            for c in 0..<channels {
                peak = max(peak, abs(samples[i + c]))
            }
            g = 1.0 - (1.0 - g) * r
            if peak * g > Self.ceiling {
                g = Self.ceiling / peak
            }
            if g < 0.99999 {
                for c in 0..<channels {
                    samples[i + c] *= g
                }
            }
            i += channels
        }
        gain = g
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
