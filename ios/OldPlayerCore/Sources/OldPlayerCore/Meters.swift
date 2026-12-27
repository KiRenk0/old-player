import Foundation

/// Normalised peak buckets for a song's waveform progress bar.
public enum WaveformPeaks {
    public static let defaultBuckets = 160

    public static func fromSamples(_ interleaved: [Float], channels: Int, buckets: Int = defaultBuckets) -> [Float] {
        guard buckets > 0 else { return [] }
        var output = [Float](repeating: 0, count: buckets)
        guard channels > 0, interleaved.count >= channels else { return output }
        let frames = interleaved.count / channels
        for f in 0..<frames {
            let bucket = min(buckets - 1, Int((Int64(f) * Int64(buckets)) / Int64(frames)))
            var peak: Float = 0
            let offset = f * channels
            for c in 0..<channels {
                let value = abs(interleaved[offset + c])
                if value > peak { peak = value }
            }
            if peak > output[bucket] { output[bucket] = peak }
        }
        normalise(&output)
        return output
    }

    public static func normalise(_ buckets: inout [Float]) {
        var maxVal: Float = 0
        for v in buckets where v > maxVal { maxVal = v }
        guard maxVal > 1e-6 else { return }
        for i in buckets.indices { buckets[i] = min(1, max(0, buckets[i] / maxVal)) }
    }
}

public final class WaveformBuilder {
    private let totalFrames: Int64
    private var data: [Float]
    private var cursor: Int64 = 0

    public init(totalFrames: Int64, buckets: Int = WaveformPeaks.defaultBuckets) {
        self.totalFrames = max(1, totalFrames)
        self.data = [Float](repeating: 0, count: max(1, buckets))
    }

    public func add(_ interleaved: [Float], channels: Int) {
        guard channels > 0 else { return }
        let frames = interleaved.count / channels
        for f in 0..<frames {
            let idx = cursor + Int64(f)
            let bucket = min(data.count - 1, Int((idx * Int64(data.count)) / totalFrames))
            var peak: Float = 0
            let offset = f * channels
            for c in 0..<channels {
                let value = abs(interleaved[offset + c])
                if value > peak { peak = value }
            }
            if peak > data[bucket] { data[bucket] = peak }
        }
        cursor += Int64(frames)
    }

    public func build() -> [Float] {
        var copy = data
        WaveformPeaks.normalise(&copy)
        return copy
    }
}

public struct MeterFrame: Sendable {
    public let vuLeft: Float
    public let vuRight: Float
    public let vuLeftDb: Float
    public let vuRightDb: Float
    public let peakLeft: Float
    public let peakRight: Float
    public let holdLeft: Float
    public let holdRight: Float
    public let clipLeft: Bool
    public let clipRight: Bool
    public let spectrum: [Float]
    public let spectrumPeaks: [Float]
    public let spectrogram: [Float]
    public let spectrogramHead: Int
}

/// Studio-style stereo VU/Peak meter, 48-band logarithmic spectrum and 96-column spectrogram history.
public final class MeterAnalyser {
    public static let spectrumBands = 48
    public static let spectrogramColumns = 96
    private static let vuTau = 0.30
    private static let holdSeconds = 0.6
    private static let holdDecayDbPerSec = 18.0
    private static let clipLatchSeconds = 1.5
    private static let clipThreshold = 0.995

    private var spectrum = [Float](repeating: 0, count: spectrumBands)
    private var spectrumPeaks = [Float](repeating: 0, count: spectrumBands)
    private var spectrogram = [Float](repeating: 0, count: spectrogramColumns * spectrumBands)
    private var re = [Double](repeating: 0, count: 512)
    private var im = [Double](repeating: 0, count: 512)
    private let window: [Float]
    private var head = 0

    private var vuLeft = 0.0, vuRight = 0.0
    private var peakLeft = 0.0, peakRight = 0.0
    private var holdLeft = 0.0, holdRight = 0.0
    private var holdTimerL = 0.0, holdTimerR = 0.0
    private var clipTimerL = 0.0, clipTimerR = 0.0

    public init() {
        self.window = (0..<512).map { i in Float(0.5 - 0.5 * cos(2.0 * .pi * Double(i) / 511.0)) }
    }

    public func reset() {
        vuLeft = 0; vuRight = 0; peakLeft = 0; peakRight = 0
        holdLeft = 0; holdRight = 0; holdTimerL = 0; holdTimerR = 0
        clipTimerL = 0; clipTimerR = 0
        spectrum = [Float](repeating: 0, count: Self.spectrumBands)
        spectrumPeaks = [Float](repeating: 0, count: Self.spectrumBands)
        spectrogram = [Float](repeating: 0, count: Self.spectrogramColumns * Self.spectrumBands)
        head = 0
    }

    public func step(left: [Float], right: [Float], sampleRate: Int, dt dtRaw: Double, freeze: Bool = false) -> MeterFrame {
        if freeze { return snapshot() }
        let dt = min(0.25, max(0.001, dtRaw))
        let alpha = 1.0 - exp(-dt / Self.vuTau)
        vuLeft += (min(1.0, rms(left)) - vuLeft) * alpha
        vuRight += (min(1.0, rms(right)) - vuRight) * alpha

        stepPeak(raw: peak(left), dt: dt, peak: &peakLeft, hold: &holdLeft, holdTimer: &holdTimerL, clipTimer: &clipTimerL)
        stepPeak(raw: peak(right), dt: dt, peak: &peakRight, hold: &holdRight, holdTimer: &holdTimerR, clipTimer: &clipTimerR)

        if left.count >= 64 { stepSpectrum(left: left, right: right, sampleRate: max(8000, sampleRate), dt: dt) }
        return snapshot()
    }

    public func snapshot() -> MeterFrame {
        MeterFrame(
            vuLeft: Float(vuLeft), vuRight: Float(vuRight), vuLeftDb: toDb(vuLeft), vuRightDb: toDb(vuRight),
            peakLeft: Float(peakLeft), peakRight: Float(peakRight), holdLeft: Float(holdLeft), holdRight: Float(holdRight),
            clipLeft: clipTimerL > 0, clipRight: clipTimerR > 0,
            spectrum: spectrum, spectrumPeaks: spectrumPeaks, spectrogram: spectrogram, spectrogramHead: head
        )
    }

    private func stepPeak(raw rawIn: Double, dt: Double, peak: inout Double, hold: inout Double, holdTimer: inout Double, clipTimer: inout Double) {
        let raw = min(1.0, max(0.0, rawIn))
        peak = raw >= peak ? raw : max(raw, peak * exp(-dt * 6.0))
        if raw >= hold {
            hold = raw; holdTimer = Self.holdSeconds
        } else if holdTimer > 0 {
            holdTimer = max(0, holdTimer - dt)
        } else {
            let holdDb = 20.0 * log10(max(hold, 1e-5)) - Self.holdDecayDbPerSec * dt
            hold = holdDb <= -60.0 ? 0.0 : pow(10.0, holdDb / 20.0)
        }
        clipTimer = raw >= Self.clipThreshold ? Self.clipLatchSeconds : max(0, clipTimer - dt)
    }

    private func stepSpectrum(left: [Float], right: [Float], sampleRate: Int, dt: Double) {
        let n = 512
        let srcLen = min(left.count, right.count)
        for i in 0..<n {
            let s: Float = i < srcLen ? (left[srcLen - 1 - min(srcLen - 1, n - 1 - i)] + right[srcLen - 1 - min(srcLen - 1, n - 1 - i)]) * 0.5 : 0
            re[i] = Double(s * window[i])
            im[i] = 0
        }
        fft(&re, &im)
        let half = n / 2
        let minHz = 40.0
        let maxHz = min(16000.0, Double(sampleRate) * 0.45)
        let decay = Float(dt * 1.8)
        let colOffset = head * Self.spectrumBands
        for b in 0..<Self.spectrumBands {
            let from = minHz * pow(maxHz / minHz, Double(b) / Double(Self.spectrumBands)) * Double(n) / Double(sampleRate)
            let to = minHz * pow(maxHz / minHz, Double(b + 1) / Double(Self.spectrumBands)) * Double(n) / Double(sampleRate)
            let lo = min(half - 1, max(1, Int(from)))
            let hi = min(half - 1, max(lo, Int(ceil(to))))
            var maxMag = 0.0
            for k in lo...hi {
                let mag = sqrt(re[k] * re[k] + im[k] * im[k]) / (Double(n) * 0.25)
                if mag > maxMag { maxMag = mag }
            }
            let db = 20.0 * log10(maxMag + 1e-9) + 5.0 * log10(1.0 + Double(b) / 8.0)
            let norm = Float(min(1.0, max(0.0, (db + 68.0) / 68.0)))
            spectrum[b] = norm > spectrum[b] ? norm : max(norm, spectrum[b] - decay)
            spectrumPeaks[b] = spectrum[b] >= spectrumPeaks[b] ? spectrum[b] : max(spectrum[b], spectrumPeaks[b] - Float(dt * 0.45))
            spectrogram[colOffset + b] = norm
        }
        head = (head + 1) % Self.spectrogramColumns
    }

    private func rms(_ samples: [Float]) -> Double {
        guard !samples.isEmpty else { return 0 }
        var sum = 0.0
        for s in samples { sum += Double(s) * Double(s) }
        return sqrt(sum / Double(samples.count))
    }

    private func peak(_ samples: [Float]) -> Double {
        var maxVal: Float = 0
        for s in samples { let v = abs(s); if v > maxVal { maxVal = v } }
        return Double(maxVal)
    }

    private func toDb(_ v: Double) -> Float { Float(20.0 * log10(max(v, 1e-5))) }

    private func fft(_ re: inout [Double], _ im: inout [Double]) {
        let n = re.count
        var j = 0
        for i in 1..<n {
            var bit = n >> 1
            while (j & bit) != 0 { j ^= bit; bit >>= 1 }
            j ^= bit
            if i < j { re.swapAt(i, j); im.swapAt(i, j) }
        }
        var len = 2
        while len <= n {
            let ang = -2.0 * .pi / Double(len)
            let wr = cos(ang), wi = sin(ang)
            var i = 0
            while i < n {
                var cr = 1.0, ci = 0.0
                for k in 0..<(len / 2) {
                    let a = i + k, b = a + len / 2
                    let tr = re[b] * cr - im[b] * ci
                    let ti = re[b] * ci + im[b] * cr
                    re[b] = re[a] - tr; im[b] = im[a] - ti
                    re[a] += tr; im[a] += ti
                    let ncr = cr * wr - ci * wi
                    ci = cr * wi + ci * wr
                    cr = ncr
                }
                i += len
            }
            len <<= 1
        }
    }
}
