import Foundation
import simd

/// Turns heard audio into the 1024x2 RGBA float texture consumed by all Old Player shaders.
/// Exact port of `AudioAnalyzer.kt` / `AudioAnalyzer.cs`.
public final class AudioAnalyzer {
    public static let points = 1024
    public static let maxBars = 128
    private static let fftSize = points * 2
    public static let snapshotSize = fftSize

    private var left = [Float](repeating: 0, count: fftSize)
    private var right = [Float](repeating: 0, count: fftSize)
    private var re = [Double](repeating: 0, count: fftSize)
    private var im = [Double](repeating: 0, count: fftSize)
    private let window: [Float]
    private let turnRe: [Double]
    private let turnIm: [Double]
    private let freqLift: [Double]
    private let bitRevA: [Int]
    private let bitRevB: [Int]
    private var specL = [Float](repeating: 0, count: points)
    private var specR = [Float](repeating: 0, count: points)
    private var bars = [Float](repeating: 0, count: maxBars)
    private var peak = [Float](repeating: 0, count: maxBars)
    private var peakSpeed = [Float](repeating: 0, count: maxBars)
    private var barLo = [Int](repeating: 0, count: maxBars)
    private var barHi = [Int](repeating: 0, count: maxBars)
    private var barIdx = [Int](repeating: 0, count: maxBars)
    private var barFrac = [Float](repeating: 0, count: maxBars)
    private var barInterp = [Bool](repeating: false, count: maxBars)
    private var cachedRate = 0
    private var cachedBars = 0
    private var softL = [Float](repeating: 0, count: points)
    private var softR = [Float](repeating: 0, count: points)
    private var work = [Float](repeating: 0, count: points + 64)
    private var copy = [Float](repeating: 0, count: points + 64)
    private var bassAverage: Float = 0
    private var sinceBeat: Double = 0
    private var silence: Double = 0

    /// RGBA float texture, 1024 x 2; layout documented in `shared/shaders/common.glsl`.
    public var texture = [Float](repeating: 0, count: points * 2 * 4)
    public private(set) var bass: Float = 0
    public private(set) var mid: Float = 0
    public private(set) var treble: Float = 0
    public private(set) var level: Float = 0
    public private(set) var beat: Float = 0
    /// True after ~4s of silence so the renderer can pause.
    public private(set) var idle: Bool = false

    public init() {
        let n = Self.fftSize
        self.window = (0..<n).map { Float(0.5 - 0.5 * cos(2.0 * Double.pi * Double($0) / Double(n - 1))) }
        self.turnRe = (0..<(n / 2)).map { cos(-2.0 * Double.pi * Double($0) / Double(n)) }
        self.turnIm = (0..<(n / 2)).map { sin(-2.0 * Double.pi * Double($0) / Double(n)) }
        self.freqLift = (0..<Self.points).map { 6.0 * log10(1.0 + Double($0) / 24.0) + 72.0 }
        var aList: [Int] = []
        var bList: [Int] = []
        aList.reserveCapacity(n / 2)
        bList.reserveCapacity(n / 2)
        var j = 0
        for i in 1..<n {
            var bit = n >> 1
            while (j & bit) != 0 {
                j ^= bit
                bit >>= 1
            }
            j ^= bit
            if i < j {
                aList.append(i)
                bList.append(j)
            }
        }
        self.bitRevA = aList
        self.bitRevB = bList
    }

    public func update(source: (_ left: inout [Float], _ right: inout [Float]) -> Bool, sampleRate: Int, barCount: Int, elapsed: Double) {
        let dt = min(0.1, max(0.001, elapsed))
        let count = min(Self.maxBars, max(8, barCount))
        if !source(&left, &right) {
            for i in 0..<Self.fftSize { left[i] = 0; right[i] = 0 }
        }

        for i in 0..<Self.fftSize {
            re[i] = Double(left[i] * window[i])
            im[i] = Double(right[i] * window[i])
        }
        fft()
        let keep = Float(exp(-dt * 14.0))
        for k in 1..<Self.points {
            let n = Self.fftSize - k
            specL[k] = max(scale(re: (re[k] + re[n]) / 2.0, im: (im[k] - im[n]) / 2.0, k: k), specL[k] * keep)
            specR[k] = max(scale(re: (im[k] + im[n]) / 2.0, im: (re[n] - re[k]) / 2.0, k: k), specR[k] * keep)
        }
        updateBars(rate: sampleRate, count: count, dt: dt)
        updateBands(rate: sampleRate, dt: dt)
        fillTexture(count: count, dt: dt)

        let anyPeak = (0..<count).contains { peak[$0] > 0.004 }
        let silent = level < 0.002 && !anyPeak
        silence = silent ? silence + dt : 0.0
        idle = silence > 4.0
    }

    private func scale(re: Double, im: Double, k: Int) -> Float {
        let v = (20.0 * log10(sqrt(re * re + im * im) * (1.0 / (Double(Self.fftSize) / 4.0)) + 1e-9) + freqLift[k]) * (1.0 / 72.0)
        return v <= 0.0 ? 0.0 : (v >= 1.0 ? 1.0 : Float(v))
    }

    private func both(_ k: Int) -> Float { max(specL[k], specR[k]) }

    private func ensureBarMap(rate: Int, count: Int) {
        if rate == cachedRate && count == cachedBars { return }
        cachedRate = rate
        cachedBars = count
        let low = 40.0
        let ratio = min(16000.0, Double(rate) * 0.45) / low
        let fScale = Double(Self.fftSize) / Double(rate)
        for b in 0..<count {
            let from = low * pow(ratio, Double(b) / Double(count)) * fScale
            let to = low * pow(ratio, Double(b + 1) / Double(count)) * fScale
            if to - from < 1.5 {
                let c = min(Double(Self.points - 2), max(1.0, (from + to) * 0.5))
                let idx = Int(c)
                barInterp[b] = true
                barIdx[b] = idx
                barFrac[b] = Float(c - Double(idx))
            } else {
                barInterp[b] = false
                barLo[b] = max(1, Int(from))
                barHi[b] = min(Self.points - 1, Int(to))
            }
        }
    }

    private func updateBars(rate: Int, count: Int, dt: Double) {
        ensureBarMap(rate: rate, count: count)
        let fall = Float(dt * 1.9)
        let accel = Float(dt * 1.6)
        let fdt = Float(dt)
        for b in 0..<count {
            var v: Float = 0
            if barInterp[b] {
                let idx = barIdx[b]
                let f = barFrac[b]
                v = both(idx) * (1 - f) + both(idx + 1) * f
            } else {
                let lo = barLo[b]
                let hi = barHi[b]
                if lo <= hi {
                    for k in lo...hi {
                        let bk = both(k)
                        if bk > v { v = bk }
                    }
                }
            }
            v = min(1.0, max(0.0, (v - 0.18) / 0.78))
            v *= v * (3 - 2 * v) * 0.35 + 0.65

            bars[b] = v > bars[b] ? v : max(v, bars[b] - fall)
            if bars[b] >= peak[b] {
                peak[b] = bars[b]
                peakSpeed[b] = -0.25
            } else {
                peakSpeed[b] += accel
                peak[b] = max(0, peak[b] - max(0, peakSpeed[b]) * fdt)
            }
        }
    }

    private func average(from: Double, to: Double, rate: Int) -> Float {
        let a = max(1, Int(from * Double(Self.fftSize) / Double(rate)))
        let b = min(Self.points - 1, max(a, Int(to * Double(Self.fftSize) / Double(rate))))
        var total: Float = 0
        for k in a...b { total += (specL[k] + specR[k]) / 2 }
        return total / Float(b - a + 1)
    }

    private func updateBands(rate: Int, dt: Double) {
        let ease = Float(1.0 - exp(-dt * 18.0))
        let now = average(from: 30.0, to: 150.0, rate: rate)
        bass += (now - bass) * ease
        mid += (average(from: 300.0, to: 2500.0, rate: rate) - mid) * ease
        treble += (average(from: 4000.0, to: 12000.0, rate: rate) - treble) * ease
        var sum = 0.0
        for i in (Self.fftSize - Self.points)..<Self.fftSize {
            sum += Double(left[i] * left[i] + right[i] * right[i])
        }
        let rms = min(1.0, max(0.0, Float(sqrt(sum / Double(2 * Self.points))) * 2.6))
        level += (rms - level) * ease

        sinceBeat += dt
        beat *= Float(exp(-dt * 5.0))
        if now > 0.35 && now > bassAverage * 1.12 && sinceBeat > 0.22 {
            beat = 1.0
            sinceBeat = 0.0
        }
        bassAverage += (now - bassAverage) * Float(1.0 - exp(-dt * 1.6))
    }

    private func soften(_ source: [Float], start: Int, target: inout [Float], ease: Float) {
        let half = 16
        let invWindow: Float = 1.0 / Float(half * 2)
        for i in 0..<work.count {
            let idx = min(Self.fftSize - 1, max(0, start - 32 + i))
            work[i] = source[idx]
        }
        for _ in 0..<2 {
            copy = work
            var sum: Float = 0
            for i in 0..<(half * 2) { sum += copy[i] }
            for i in half..<(work.count - half) {
                work[i] = sum * invWindow
                sum += copy[i + half] - copy[i - half]
            }
        }
        for i in 0..<Self.points {
            target[i] += (tanh(work[i + 32] * 1.8) - target[i]) * ease
        }
    }

    private func fillTexture(count: Int, dt: Double) {
        var start = Self.fftSize - Self.points
        var i = start
        while i >= Self.fftSize - Self.points - 699 && i > 0 {
            if left[i - 1] + right[i - 1] < 0 && left[i] + right[i] >= 0 {
                start = i
                break
            }
            i -= 1
        }
        let ease = Float(1.0 - exp(-dt * 16.0))
        soften(left, start: start, target: &softL, ease: ease)
        soften(right, start: start, target: &softR, ease: ease)
        let row = Self.points * 4
        for idx in 0..<Self.points {
            texture[idx * 4] = min(1, max(-1, left[start + idx]))
            texture[idx * 4 + 1] = min(1, max(-1, right[start + idx]))
            texture[idx * 4 + 2] = specL[idx]
            texture[idx * 4 + 3] = specR[idx]
            let b = idx * count / Self.points
            texture[row + idx * 4] = bars[b]
            texture[row + idx * 4 + 1] = peak[b]
            texture[row + idx * 4 + 2] = softL[idx]
            texture[row + idx * 4 + 3] = softR[idx]
        }
    }

    private func fft() {
        let n = Self.fftSize
        for i in 0..<bitRevA.count {
            re.swapAt(bitRevA[i], bitRevB[i])
            im.swapAt(bitRevA[i], bitRevB[i])
        }
        var len = 2
        while len <= n {
            let skip = n / len
            let half = len >> 1
            var i = 0
            while i < n {
                for k in 0..<half {
                    let a = i + k
                    let b = a + half
                    let tw = k * skip
                    let cr = turnRe[tw]
                    let ci = turnIm[tw]
                    let tr = re[b] * cr - im[b] * ci
                    let ti = re[b] * ci + im[b] * cr
                    re[b] = re[a] - tr
                    im[b] = im[a] - ti
                    re[a] += tr
                    im[a] += ti
                }
                i += len
            }
            len <<= 1
        }
    }
}

// MARK: - Presets & Alchemy Director

public struct VizLine: Sendable {
    public let a: SIMD4<Float>
    public let b: SIMD4<Float>
    public let ink: SIMD4<Float>
}

public struct VizPreset: Identifiable, Sendable {
    public let id: String
    public let groupZh: String
    public let groupEn: String
    public let nameZh: String
    public let nameEn: String
    public let kind: String
    public let back: SIMD3<Float>
    public let sink: Float
    public let look: SIMD4<Float>
    public let bars: SIMD4<Float>
    public let warpA: SIMD4<Float>
    public let warpB: SIMD4<Float>
    public let warpC: SIMD4<Float>
    public let fade: SIMD4<Float>
    public let place: SIMD4<Float>
    public let maxBlend: Bool
    public let palette: [SIMD3<Float>]
    public let lines: [VizLine]

    public var fullName: String { Tr("\(groupZh)：\(nameZh)", "\(groupEn): \(nameEn)") }
    public var shortName: String { Tr(nameZh, nameEn) }
    public var barCount: Int { Int(bars.x) }
}

public struct AlchemyWarp: Sendable {
    public let name: String
    public let a: SIMD4<Float>
    public let b: SIMD4<Float>
    public let c: SIMD4<Float>
    public let fade: SIMD4<Float>
    public let place: SIMD4<Float>
    public let sink: Float
}

public struct AlchemyBook: Sendable {
    public let shortest: Double
    public let longest: Double
    public let blend: Double
    public let warps: [AlchemyWarp]
    public let casts: [[VizLine]]

    public init(shortest: Double, longest: Double, blend: Double, warps: [AlchemyWarp], casts: [[VizLine]]) {
        self.shortest = shortest
        self.longest = longest
        self.blend = blend
        self.warps = warps
        self.casts = casts
    }
}

public struct VizBook: Sendable {
    public let alchemy: AlchemyBook
    public let presets: [VizPreset]

    public init(alchemy: AlchemyBook, presets: [VizPreset]) {
        self.alchemy = alchemy
        self.presets = presets
    }

    public static func load(json: String) throws -> VizBook {
        guard let data = json.data(using: .utf8),
              let root = try JSONSerialization.jsonObject(with: data) as? [String: Any],
              let al = root["alchemy"] as? [String: Any],
              let rawPresets = root["presets"] as? [[String: Any]] else {
            throw NSError(domain: "VizBook", code: 1, userInfo: [NSLocalizedDescriptionKey: "Invalid viz-presets.json"])
        }

        let seconds = (al["sceneSeconds"] as? [Double]) ?? [7, 14]
        let blend = (al["blendSeconds"] as? Double) ?? 1.6
        let warps = ((al["warps"] as? [[String: Any]]) ?? []).map { w in
            AlchemyWarp(
                name: (w["name"] as? String) ?? "",
                a: vec4(w["a"], default: SIMD4(1, 0, 0, 0)),
                b: vec4(w["b"], default: SIMD4(0, 1, 0, 1)),
                c: vec4(w["c"], default: SIMD4(0, 0, 1, 0)),
                fade: vec4(w["fade"], default: SIMD4(0.985, 0, 0.04, 0)),
                place: vec4(w["place"], default: .zero),
                sink: Float((w["sink"] as? Double) ?? 0.004)
            )
        }
        let casts = ((al["casts"] as? [[[String: Any]]]) ?? []).map { group in
            group.map(parseLine)
        }
        let presets = rawPresets.map(parsePreset)
        return VizBook(alchemy: AlchemyBook(shortest: seconds[0], longest: seconds[1], blend: blend, warps: warps, casts: casts), presets: presets)
    }

    private static func vec4(_ raw: Any?, default def: SIMD4<Float>) -> SIMD4<Float> {
        guard let arr = raw as? [NSNumber], arr.count >= 4 else { return def }
        return SIMD4(arr[0].floatValue, arr[1].floatValue, arr[2].floatValue, arr[3].floatValue)
    }

    private static func color(_ hex: String) -> SIMD3<Float> {
        let s = hex.hasPrefix("#") ? String(hex.dropFirst()) : hex
        guard let v = UInt32(s, radix: 16) else { return SIMD3(1, 1, 1) }
        return SIMD3(Float((v >> 16) & 255) / 255.0, Float((v >> 8) & 255) / 255.0, Float(v & 255) / 255.0)
    }

    private static func parseLine(_ o: [String: Any]) -> VizLine {
        VizLine(
            a: vec4(o["a"], default: .zero),
            b: vec4(o["b"], default: .zero),
            ink: vec4(o["ink"], default: .zero)
        )
    }

    public static func parsePreset(_ p: [String: Any]) -> VizPreset {
        let palHex = (p["palette"] as? [String]) ?? ["#ffffff", "#ffffff", "#ffffff", "#ffffff"]
        let palette = (0..<4).map { color($0 < palHex.count ? palHex[$0] : "#ffffff") }
        let lines = ((p["lines"] as? [[String: Any]]) ?? []).map(parseLine)
        return VizPreset(
            id: (p["id"] as? String) ?? "",
            groupZh: (p["group"] as? String) ?? "",
            groupEn: (p["groupEn"] as? String) ?? "",
            nameZh: (p["name"] as? String) ?? "",
            nameEn: (p["nameEn"] as? String) ?? "",
            kind: (p["kind"] as? String) ?? "bars",
            back: color((p["back"] as? String) ?? "#000000"),
            sink: Float((p["sink"] as? Double) ?? 0.0),
            look: vec4(p["look"], default: SIMD4(1.5, 0.3, 0.5, 0)),
            bars: vec4(p["bars"], default: SIMD4(64, 0.25, 0, 0)),
            warpA: vec4(p["warpA"], default: SIMD4(1, 0, 0, 0)),
            warpB: vec4(p["warpB"], default: SIMD4(0, 1, 0, 1)),
            warpC: vec4(p["warpC"], default: SIMD4(0, 0, 1, 0)),
            fade: vec4(p["fade"], default: SIMD4(0.95, 0, 0, 0.002)),
            place: vec4(p["place"], default: .zero),
            maxBlend: (p["max"] as? Bool) ?? false,
            palette: palette,
            lines: lines
        )
    }
}

public struct VizFrame: Sendable {
    public let warpA: SIMD4<Float>
    public let warpB: SIMD4<Float>
    public let warpC: SIMD4<Float>
    public let fade: SIMD4<Float>
    public let place: SIMD4<Float>
    public let look: SIMD4<Float>
    public let anchor: SIMD4<Float>
    public let back: SIMD3<Float>
    public let sink: Float
    public let palette: [SIMD3<Float>]
    public let lines: [VizLine]
    public let maxBlend: Bool

    public init(preset p: VizPreset) {
        self.warpA = p.warpA
        self.warpB = p.warpB
        self.warpC = p.warpC
        self.fade = p.fade
        self.place = p.place
        self.look = p.look
        self.anchor = .zero
        self.back = p.back
        self.sink = p.sink
        self.palette = p.palette
        self.lines = p.lines
        self.maxBlend = p.maxBlend
    }

    public init(warpA: SIMD4<Float>, warpB: SIMD4<Float>, warpC: SIMD4<Float>, fade: SIMD4<Float>, place: SIMD4<Float>, look: SIMD4<Float>, anchor: SIMD4<Float>, back: SIMD3<Float>, sink: Float, palette: [SIMD3<Float>], lines: [VizLine], maxBlend: Bool) {
        self.warpA = warpA
        self.warpB = warpB
        self.warpC = warpC
        self.fade = fade
        self.place = place
        self.look = look
        self.anchor = anchor
        self.back = back
        self.sink = sink
        self.palette = palette
        self.lines = lines
        self.maxBlend = maxBlend
    }
}

public final class AlchemyDirector {
    private let book: AlchemyBook
    private var state: UInt64
    private var from: AlchemyWarp?
    private var to: AlchemyWarp?
    private var cast: [VizLine] = []
    private var age: Double = 0
    private var length: Double = 0
    private var time: Double = 0
    private var hueFrom = [Double](repeating: 0, count: 4)
    private var hueTo = [Double](repeating: 0, count: 4)
    private var backFrom: Double = 0
    private var backTo: Double = 0
    private var anchorSeed: Double = 0

    public init(book: AlchemyBook, seed: UInt64 = 42) {
        self.book = book
        self.state = seed == 0 ? 1 : seed
    }

    private func nextDouble() -> Double {
        state = state &* 6364136223846793005 &+ 1442695040888963407
        return Double(state >> 11) / Double(1 << 53)
    }

    private func nextInt(_ count: Int) -> Int {
        guard count > 1 else { return 0 }
        return Int(nextDouble() * Double(count)) % count
    }

    public func next(dt: Double, beat: Float) -> VizFrame {
        time += dt
        age += dt
        if to == nil || age > length || (age > book.shortest && beat > 0.98) {
            newScene()
        }
        let a = from!
        let b = to!
        var k = Float(min(1.0, max(0.0, age / book.blend)))
        k = k * k * (3 - 2 * k)
        func mix(_ x: SIMD4<Float>, _ y: SIMD4<Float>) -> SIMD4<Float> { x + (y - x) * k }
        func hue(_ i: Int) -> Double { hueFrom[i] + (hueTo[i] - hueFrom[i]) * Double(k) + time * 0.012 }
        let back = hsv(hue(0), 0.55, backFrom + (backTo - backFrom) * Double(k))
        let wander = time * 0.23 + anchorSeed
        return VizFrame(
            warpA: mix(a.a, b.a),
            warpB: mix(a.b, b.b),
            warpC: b.c,
            fade: mix(a.fade, b.fade),
            place: mix(a.place, b.place),
            look: SIMD4(0, 0, 0.15, 0),
            anchor: SIMD4(Float(0.10 * sin(wander * 1.7)), Float(0.07 * cos(wander * 1.3)), 0, 0),
            back: back,
            sink: a.sink + (b.sink - a.sink) * k,
            palette: [back, hsv(hue(1), 0.72, 0.95), hsv(hue(2), 0.80, 0.85), hsv(hue(3), 0.60, 1.0)],
            lines: cast,
            maxBlend: false
        )
    }

    private func newScene() {
        var nextIdx = nextInt(book.warps.count)
        if book.warps.count > 1, let toName = to?.name, book.warps[nextIdx].name == toName {
            nextIdx = (nextIdx + 1) % book.warps.count
        }
        let nextWarp = book.warps[nextIdx]
        from = to ?? nextWarp
        to = nextWarp
        cast = book.casts.isEmpty ? [] : book.casts[nextInt(book.casts.count)]
        length = book.shortest + nextDouble() * (book.longest - book.shortest)
        anchorSeed = nextDouble() * 6.28
        hueTo.enumerated().forEach { hueFrom[$0.offset] = $0.element }
        let h = nextDouble()
        hueTo[0] = h
        for i in 1...3 {
            hueTo[i] = h + 0.18 + 0.20 * Double(i) + nextDouble() * 0.12
        }
        if time <= age {
            hueFrom = hueTo
        }
        backFrom = backTo
        backTo = nextDouble() < 0.35 ? 0.0 : 0.18 + nextDouble() * 0.30
        age = 0
    }

    private func hsv(_ h: Double, _ s: Double, _ v: Double) -> SIMD3<Float> {
        func f(_ n: Double) -> Float {
            let k = (n + (h - floor(h)) * 6.0).truncatingRemainder(dividingBy: 6.0)
            return Float(v - v * s * min(1.0, max(0.0, min(k, 4.0 - k))))
        }
        return SIMD3(f(5), f(3), f(1))
    }
}

public enum VizQuality {
    public static func renderSize(width: Int, height: Int, lowRes: Bool) -> (width: Int, height: Int) {
        guard lowRes, width >= 2, height >= 2 else { return (width, height) }
        let shortEdge = Float(min(width, height))
        let scale = min(0.45, 200.0 / shortEdge)
        let rw = min(width, max(min(64, width), Int((Float(width) * scale).rounded())))
        let rh = min(height, max(min(64, height), Int((Float(height) * scale).rounded())))
        return (rw, rh)
    }
}
