import Foundation

/// A setting of an effect. `step` 1 with a range of 0 to 1 is a switch.
public struct EffectValue: Identifiable, Sendable {
    public let name: String
    public let zh: String
    public let en: String
    public let least: Double
    public let most: Double
    public let usual: Double
    public let step: Double
    public let unit: String

    public var id: String { name }
    public var label: String { Tr(zh, en) }
    public var isSwitch: Bool { step == 1 && least == 0 && most == 1 }

    init(_ name: String, _ zh: String, _ en: String, _ least: Double, _ most: Double, _ usual: Double, _ step: Double, _ unit: String = "") {
        self.name = name
        self.zh = zh
        self.en = en
        self.least = least
        self.most = most
        self.usual = usual
        self.step = step
        self.unit = unit
    }
}

/// What effects there are. The same names and ranges on all ports.
public enum EffectKind: String, CaseIterable, Codable, Sendable {
    case equalizer = "Equalizer", parametric = "Parametric", channels = "Channels", crossfeed = "Crossfeed", compressor = "Compressor"
    case echo = "Echo", reverb = "Reverb", convolution = "Convolution", limiter = "Limiter"

    public var title: String {
        switch self {
        case .equalizer: return Tr("均衡器", "Equaliser")
        case .parametric: return Tr("参数均衡器", "Parametric equaliser")
        case .channels: return Tr("声道", "Channels")
        case .crossfeed: return Tr("耳机串音", "Headphone crossfeed")
        case .compressor: return Tr("压缩", "Compressor")
        case .echo: return Tr("回声", "Echo")
        case .reverb: return Tr("混响", "Reverb")
        case .convolution: return Tr("卷积（房间校正）", "Convolution (room correction)")
        case .limiter: return Tr("预读限幅", "Look-ahead limiter")
        }
    }

    /// The two equalisers have pages of their own, and there is one of each.
    public var isFixed: Bool { self == .equalizer || self == .parametric }
    public var values: [EffectValue] { Self.all[self] ?? [] }

    private static let all: [EffectKind: [EffectValue]] = [
        .channels: [
            EffectValue("balance", "左右平衡", "Balance", -100, 100, 0, 1, "%"),
            EffectValue("width", "声场宽度", "Stereo width", 0, 200, 100, 1, "%"),
            EffectValue("swap", "左右互换", "Swap left and right", 0, 1, 0, 1),
            EffectValue("fold", "环绕声合成立体声", "Fold surround into stereo", 0, 1, 0, 1)
        ],
        .crossfeed: [
            EffectValue("amount", "程度", "Amount", 0, 100, 60, 1, "%"),
            EffectValue("cutoff", "频率上限", "Up to", 300, 2000, 700, 10, "Hz")
        ],
        .compressor: [
            EffectValue("threshold", "阈值", "Threshold", -60, 0, -20, 0.5, "dB"),
            EffectValue("ratio", "比例", "Ratio", 1, 20, 3, 0.1, ":1"),
            EffectValue("attack", "启动", "Attack", 0.1, 200, 10, 0.1, "ms"),
            EffectValue("release", "释放", "Release", 10, 2000, 200, 10, "ms"),
            EffectValue("makeup", "补偿增益", "Make-up gain", 0, 24, 0, 0.5, "dB")
        ],
        .echo: [
            EffectValue("delay", "间隔", "Delay", 20, 1000, 300, 10, "ms"),
            EffectValue("feedback", "重复", "Feedback", 0, 90, 35, 1, "%"),
            EffectValue("mix", "音量", "Level", 0, 100, 30, 1, "%")
        ],
        .reverb: [
            EffectValue("room", "房间大小", "Room size", 0, 100, 50, 1, "%"),
            EffectValue("damping", "高频衰减", "Damping", 0, 100, 50, 1, "%"),
            EffectValue("mix", "音量", "Level", 0, 100, 25, 1, "%")
        ],
        .convolution: [
            EffectValue("gain", "增益", "Gain", -30, 12, 0, 0.5, "dB"),
            EffectValue("mix", "比例", "Mix", 0, 100, 100, 1, "%")
        ],
        .limiter: [
            EffectValue("gain", "输入增益", "Input gain", 0, 24, 0, 0.5, "dB"),
            EffectValue("ceiling", "上限", "Ceiling", -12, 0, -1, 0.1, "dB"),
            EffectValue("release", "释放", "Release", 10, 1000, 150, 10, "ms")
        ]
    ]
}

/// One link of the chain as it is stored. Values that are missing have their usual size.
public struct EffectSpec: Equatable, Sendable {
    public var kind: EffectKind
    public var on: Bool
    public var values: [String: Double]
    public var file: String

    public init(_ kind: EffectKind, on: Bool = true, values: [String: Double] = [:], file: String = "") {
        self.kind = kind
        self.on = on
        self.values = values
        self.file = file
    }

    public subscript(name: String) -> Double {
        guard let v = kind.values.first(where: { $0.name == name }) else { return 0 }
        guard let n = values[name], n.isFinite else { return v.usual }
        return min(v.most, max(v.least, n))
    }

    public func with(_ name: String, _ value: Double) -> EffectSpec {
        var copy = self
        copy.values[name] = value
        return copy
    }
}

public enum EffectBook {
    public static let most = 16
    public static let usual = [EffectSpec(.equalizer), EffectSpec(.parametric)]

    /// Exactly one of each equaliser; one that is missing goes where it always was, at the beginning.
    public static func tidy(_ chain: [EffectSpec]) -> [EffectSpec] {
        var list: [EffectSpec] = []
        for e in chain where list.count < most && !(e.kind.isFixed && list.contains(where: { $0.kind == e.kind })) {
            list.append(e.kind.isFixed ? EffectSpec(e.kind) : e)
        }
        if !list.contains(where: { $0.kind == .parametric }) {
            let after = list.firstIndex { $0.kind == .equalizer }
            list.insert(EffectSpec(.parametric), at: after.map { $0 + 1 } ?? 0)
        }
        if !list.contains(where: { $0.kind == .equalizer }) { list.insert(EffectSpec(.equalizer), at: 0) }
        return list
    }

    public static func write(_ chain: [EffectSpec]) -> String {
        let all = chain.map { e -> [String: Any] in
            var o: [String: Any] = ["kind": e.kind.rawValue, "on": e.on]
            if !e.values.isEmpty { o["values"] = e.values }
            if !e.file.isEmpty { o["file"] = e.file }
            return o
        }
        guard let data = try? JSONSerialization.data(withJSONObject: all, options: [.sortedKeys]) else { return "[]" }
        return String(data: data, encoding: .utf8) ?? "[]"
    }

    /// Leaves out what it does not know, so a chain of a later version still opens.
    public static func read(_ json: String) -> [EffectSpec] {
        let all = (try? JSONSerialization.jsonObject(with: Data(json.utf8), options: [.fragmentsAllowed])) as? [Any] ?? []
        var list: [EffectSpec] = []
        for item in all {
            guard let o = item as? [String: Any], let name = o["kind"] as? String, let kind = EffectKind(rawValue: name) else { continue }
            let map = o["values"] as? [String: Any] ?? [:]
            var values: [String: Double] = [:]
            for v in kind.values {
                guard let n = (map[v.name] as? NSNumber)?.doubleValue, n.isFinite else { continue }
                values[v.name] = min(v.most, max(v.least, n))
            }
            list.append(EffectSpec(kind, on: o["on"] as? Bool ?? true, values: values, file: o["file"] as? String ?? ""))
        }
        return tidy(list)
    }
}

/// Works on interleaved samples in place, on the audio thread. `EffectChain` sees to it that `set` does not come in between.
public protocol Effect: AnyObject {
    func set(_ s: EffectSpec)
    func process(_ x: UnsafeMutablePointer<Float>, frames: Int)
    /// Forgets what is still ringing, before other music begins.
    func reset()
}

/// The effects in the listener's order. An effect that stays in the chain keeps its state when others move, come or go.
/// The same sums as `Effects.cs` and `Effects.kt`; `shared/testdata/effects.json` checks all three.
public final class EffectChain: @unchecked Sendable {
    public typealias Fixed = (_ samples: UnsafeMutablePointer<Float>, _ frames: Int) -> Void
    private struct Link {
        let kind: EffectKind
        let effect: Effect?
        let file: String
    }

    private let rate: Int
    private let channels: Int
    private let equalizer: Fixed
    private let parametric: Fixed
    private let impulse: (_ file: String, _ rate: Int) -> [[Float]]?
    private let setting = NSLock()
    private let lock = NSLock() // held while a piece is worked on, and for a moment when something changes
    private var links = [Link(kind: .equalizer, effect: nil, file: ""), Link(kind: .parametric, effect: nil, file: "")]

    public init(rate: Int, channels: Int, equalizer: @escaping Fixed, parametric: @escaping Fixed, impulse: @escaping (_ file: String, _ rate: Int) -> [[Float]]? = { _, _ in nil }) {
        self.rate = rate
        self.channels = channels
        self.equalizer = equalizer
        self.parametric = parametric
        self.impulse = impulse
    }

    /// May take a while when an impulse response has to be read, so not on the audio thread.
    public func set(_ chain: [EffectSpec]) {
        setting.lock()
        defer { setting.unlock() }
        var old = links // only this function changes them
        var made: [(link: Link, spec: EffectSpec)] = []
        for spec in EffectBook.tidy(chain) where spec.on || spec.kind.isFixed {
            if spec.kind.isFixed {
                made.append((Link(kind: spec.kind, effect: nil, file: ""), spec))
            } else if let kept = old.firstIndex(where: { $0.kind == spec.kind && $0.file == spec.file }) {
                made.append((old.remove(at: kept), spec))
            } else if let effect = create(spec) {
                made.append((Link(kind: spec.kind, effect: effect, file: spec.file), spec))
            }
        }
        lock.lock()
        for m in made { m.link.effect?.set(m.spec) }
        links = made.map { $0.link }
        lock.unlock()
    }

    private func create(_ s: EffectSpec) -> Effect? {
        switch s.kind {
        case .equalizer, .parametric: return nil
        case .channels: return ChannelEffect(channels: channels)
        case .crossfeed: return Crossfeed(rate: rate, channels: channels)
        case .compressor: return Compressor(rate: rate, channels: channels)
        case .echo: return Echo(rate: rate, channels: channels)
        case .reverb: return Reverb(rate: rate, channels: channels)
        case .limiter: return LookAheadLimiter(rate: rate, channels: channels)
        case .convolution:
            guard !s.file.isEmpty, let sound = impulse(s.file, rate), let first = sound.first, !first.isEmpty else { return nil }
            return Convolver(channels: channels, impulse: sound)
        }
    }

    public func reset() {
        lock.lock()
        for l in links { l.effect?.reset() }
        lock.unlock()
    }

    /// What changes the sound at the moment, in its order.
    public func active(equalizer: Bool, parametric: Bool) -> [EffectKind] {
        lock.lock()
        defer { lock.unlock() }
        return links.map(\.kind).filter { $0 == .equalizer ? equalizer : $0 == .parametric ? parametric : true }
    }

    /// Whether there is any effect besides the two equalisers.
    public var hasEffects: Bool {
        lock.lock()
        defer { lock.unlock() }
        return links.contains { $0.effect != nil }
    }

    public func process(_ x: UnsafeMutablePointer<Float>, frames: Int) {
        lock.lock()
        defer { lock.unlock() }
        for l in links {
            if let effect = l.effect { effect.process(x, frames: frames) } else if l.kind == .equalizer { equalizer(x, frames) } else { parametric(x, frames) }
        }
    }
}

/// Balance, width and order of the two sides, and surround folded into them. Other channels pass unless they are folded.
public final class ChannelEffect: Effect {
    private let channels: Int
    private var left: Float = 1, right: Float = 1, width: Float = 1
    private var swaps = false, folds = false

    public init(channels: Int) { self.channels = channels }

    public func set(_ s: EffectSpec) {
        let balance = s["balance"] / 100
        left = Float(min(1, 1 - balance))
        right = Float(min(1, 1 + balance))
        width = Float(s["width"] / 100)
        swaps = s["swap"] >= 0.5
        folds = s["fold"] >= 0.5
    }

    public func reset() {}

    public func process(_ x: UnsafeMutablePointer<Float>, frames: Int) {
        if channels < 2 { return }
        let half: Float = 0.70710678
        let fold = folds && channels >= 6
        for f in 0..<frames {
            let p = x + f * channels
            var l = p[0], r = p[1]
            if fold {
                // Left, right, centre, bass, then pairs. The bass channel is left out, as is usual, and the sum is kept from getting louder.
                l += half * p[2]
                r += half * p[2]
                var c = 4
                while c + 1 < channels {
                    l += half * p[c]
                    r += half * p[c + 1]
                    c += 2
                }
                let scale = 1 / (1 + half * Float(channels / 2 - 1))
                l *= scale
                r *= scale
                for k in 2..<channels { p[k] = 0 }
            }
            if swaps { swap(&l, &r) }
            let mid = 0.5 * (l + r), side = 0.5 * (l - r) * width
            p[0] = (mid + side) * left
            p[1] = (mid - side) * right
        }
    }
}

/// Lets each ear hear some bass of the other side, as with loudspeakers. What is in the middle stays exactly as it was.
public final class Crossfeed: Effect {
    private let rate: Int, channels: Int
    private var share = 0.0, smooth = 1.0, low = 0.0

    public init(rate: Int, channels: Int) {
        self.rate = rate
        self.channels = channels
    }

    public func set(_ s: EffectSpec) {
        share = s["amount"] / 200
        smooth = 1 - exp(-2 * Double.pi * s["cutoff"] / Double(rate))
    }

    public func reset() { low = 0 }

    public func process(_ x: UnsafeMutablePointer<Float>, frames: Int) {
        if channels < 2 { return }
        for f in 0..<frames {
            let p = x + f * channels
            low += smooth * (Double(p[1]) - Double(p[0]) - low)
            if abs(low) < 1e-18 { low = 0 }
            let add = share * low
            p[0] = Float(Double(p[0]) + add)
            p[1] = Float(Double(p[1]) - add)
        }
    }
}

/// Turns down what is louder than the threshold. All channels move together, so the picture does not wander.
public final class Compressor: Effect {
    private let rate: Int, channels: Int
    private var threshold = 0.0, slope = 0.0, attack = 1.0, release = 1.0, makeup = 0.0
    private var reduction = 0.0 // in dB, 0 or below

    public init(rate: Int, channels: Int) {
        self.rate = rate
        self.channels = channels
    }

    private func speed(_ ms: Double) -> Double { 1 - exp(-1000 / (ms * Double(rate))) }

    public func set(_ s: EffectSpec) {
        threshold = s["threshold"]
        slope = 1 - 1 / s["ratio"]
        attack = speed(s["attack"])
        release = speed(s["release"])
        makeup = s["makeup"]
    }

    public func reset() { reduction = 0 }

    public func process(_ x: UnsafeMutablePointer<Float>, frames: Int) {
        for f in 0..<frames {
            let p = x + f * channels
            var peak: Float = 0
            for c in 0..<channels { peak = max(peak, abs(p[c])) }
            let over = peak > 1e-6 ? 20 * log10(Double(peak)) - threshold : 0
            let target = over > 0 ? -over * slope : 0
            reduction += (target < reduction ? attack : release) * (target - reduction)
            let gain = Float(pow(10, (reduction + makeup) / 20))
            for c in 0..<channels { p[c] *= gain }
        }
    }
}

public final class Echo: Effect {
    private let rate: Int, channels: Int, length: Int
    private var line: [Float]
    private var at = 0, delay = 1
    private var feedback: Float = 0, mix: Float = 0

    public init(rate: Int, channels: Int) {
        self.rate = rate
        self.channels = channels
        length = rate + 1 // the longest delay is a second
        line = [Float](repeating: 0, count: length * channels)
    }

    public func set(_ s: EffectSpec) {
        delay = max(1, Int(s["delay"] * Double(rate) / 1000))
        feedback = Float(s["feedback"] / 100)
        mix = Float(s["mix"] / 100)
    }

    public func reset() { for i in line.indices { line[i] = 0 } }

    public func process(_ x: UnsafeMutablePointer<Float>, frames: Int) {
        line.withUnsafeMutableBufferPointer { line in
            for f in 0..<frames {
                let p = x + f * channels
                var from = at - delay
                if from < 0 { from += length }
                for c in 0..<channels {
                    let old = line[from * channels + c]
                    let keep = p[c] + old * feedback
                    line[at * channels + c] = abs(keep) < 1e-15 ? 0 : keep
                    p[c] += old * mix
                }
                at += 1
                if at == length { at = 0 }
            }
        }
    }
}

/// Eight damped combs and four all-passes a side, after Schroeder and Moorer, with the lengths of the public domain "Freeverb".
public final class Reverb: Effect {
    /// Several delay lines in one piece of memory.
    private struct Lines {
        var memory: [Float]
        let start: [Int]
        let length: [Int]
        var at: [Int]

        init(_ lengths: [Int], rate: Int) {
            // The right side is a little longer.
            length = (lengths + lengths.map { $0 + 23 }).map { max(1, $0 * rate / 44100) }
            var starts: [Int] = []
            var total = 0
            for n in length {
                starts.append(total)
                total += n
            }
            start = starts
            memory = [Float](repeating: 0, count: total)
            at = [Int](repeating: 0, count: length.count)
        }

        mutating func clear() { for i in memory.indices { memory[i] = 0 } }
    }

    private let channels: Int
    private var combs: Lines, passes: Lines
    private var low = [Float](repeating: 0, count: 16)
    private var feedback: Float = 0, damp: Float = 0, mix: Float = 0

    public init(rate: Int, channels: Int) {
        self.channels = channels
        combs = Lines([1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617], rate: rate)
        passes = Lines([556, 441, 341, 225], rate: rate)
    }

    public func set(_ s: EffectSpec) {
        feedback = Float(0.7 + 0.28 * s["room"] / 100)
        damp = Float(0.4 * s["damping"] / 100)
        mix = Float(s["mix"] / 100)
    }

    public func reset() {
        combs.clear()
        passes.clear()
        for i in low.indices { low[i] = 0 }
    }

    public func process(_ x: UnsafeMutablePointer<Float>, frames: Int) {
        let sides = min(2, channels)
        for f in 0..<frames {
            let p = x + f * channels
            let input = (sides == 2 ? p[0] + p[1] : 2 * p[0]) * 0.015
            for side in 0..<sides {
                var sum: Float = 0
                for n in side * 8..<side * 8 + 8 {
                    let i = combs.start[n] + combs.at[n]
                    let old = combs.memory[i]
                    sum += old
                    let v = old * (1 - damp) + low[n] * damp
                    low[n] = abs(v) < 1e-15 ? 0 : v
                    combs.memory[i] = input + low[n] * feedback
                    combs.at[n] = combs.at[n] + 1 == combs.length[n] ? 0 : combs.at[n] + 1
                }
                for n in side * 4..<side * 4 + 4 {
                    let i = passes.start[n] + passes.at[n]
                    let old = passes.memory[i]
                    let keep = sum + old * 0.5
                    passes.memory[i] = abs(keep) < 1e-15 ? 0 : keep
                    sum = old - sum
                    passes.at[n] = passes.at[n] + 1 == passes.length[n] ? 0 : passes.at[n] + 1
                }
                p[side] += sum * mix * 3
            }
        }
    }
}

/// Never lets a sample above the ceiling: it sees peaks 5 ms ahead and turns the music down smoothly before they come.
/// The gain is the average over those 5 ms of the lowest gain any peak in reach needs, which can never be above what the peak itself needs.
public final class LookAheadLimiter: Effect {
    private let rate: Int, channels: Int, reach: Int
    private var line: [Float]
    private var held: [Double]
    private var least: [Double] // the lowest needed gains still in reach
    private var leastAt: [Int]
    private var frame = 0, first = 0, last = 0 // first..<last is what `least` holds
    private var level = 1.0, sum: Double
    private var gain: Float = 1
    private var ceiling = 1.0, release = 1.0

    public init(rate: Int, channels: Int) {
        self.rate = rate
        self.channels = channels
        reach = max(1, rate / 200) + 1
        line = [Float](repeating: 0, count: reach * channels)
        held = [Double](repeating: 1, count: reach)
        least = [Double](repeating: 0, count: reach + 1)
        leastAt = [Int](repeating: 0, count: reach + 1)
        sum = Double(reach)
    }

    public func set(_ s: EffectSpec) {
        gain = Float(pow(10, s["gain"] / 20))
        ceiling = pow(10, s["ceiling"] / 20)
        release = 1 - exp(-1000 / (s["release"] * Double(rate)))
    }

    public func reset() {
        for i in line.indices { line[i] = 0 }
        for i in held.indices { held[i] = 1 }
        frame = 0
        first = 0
        last = 0
        level = 1
        sum = Double(reach)
    }

    public func process(_ x: UnsafeMutablePointer<Float>, frames: Int) {
        let size = reach + 1
        for f in 0..<frames {
            let p = x + f * channels
            var peak: Float = 0
            for c in 0..<channels {
                p[c] *= gain
                peak = max(peak, abs(p[c]))
            }
            let need = Double(peak) > ceiling ? ceiling / Double(peak) : 1
            while last > first && least[(last - 1) % size] >= need { last -= 1 }
            least[last % size] = need
            leastAt[last % size] = frame
            last += 1
            if leastAt[first % size] <= frame - reach { first += 1 }
            level = min(least[first % size], level + release * (1 - level))
            let at = frame % reach
            sum += level - held[at]
            held[at] = level
            let now = Float(sum / Double(reach))
            let next = (frame + 1) % reach // written `reach - 1` frames ago
            for c in 0..<channels {
                line[at * channels + c] = p[c]
                p[c] = line[next * channels + c] * now
            }
            frame += 1
        }
    }
}

/// Convolution with an impulse response, in blocks of 512 frames by FFT. The sound comes out one block (about 10 ms) later.
/// A response with one channel goes to all; otherwise each side has its own.
public final class Convolver: Effect {
    public static let block = 512
    private static let size = block * 2, bins = block + 1

    private let channels: Int, parts: Int
    private let fourier = Fourier(size: Convolver.size)
    private var re: [Float], im: [Float] // spectra of the response: [(channel * parts + part) * bins + bin]
    private var pastRe: [Float], pastIm: [Float]
    private var input: [Float], output: [Float]
    private var workRe = [Double](repeating: 0, count: Convolver.size), workIm = [Double](repeating: 0, count: Convolver.size)
    private var sumRe = [Double](repeating: 0, count: Convolver.bins), sumIm = [Double](repeating: 0, count: Convolver.bins)
    private var at = 0, part = 0
    private var wet: Float = 1, dry: Float = 0

    public init(channels: Int, impulse: [[Float]]) {
        let block = Self.block, size = Self.size, bins = Self.bins
        self.channels = channels
        parts = (impulse[0].count + block - 1) / block
        let empty = [Float](repeating: 0, count: channels * parts * bins)
        re = empty
        im = empty
        pastRe = empty
        pastIm = empty
        input = [Float](repeating: 0, count: channels * size)
        output = [Float](repeating: 0, count: channels * block)
        for c in 0..<channels {
            let sound = impulse[min(c, impulse.count - 1)]
            for p in 0..<parts {
                for i in 0..<size {
                    workRe[i] = i < block && p * block + i < sound.count ? Double(sound[p * block + i]) : 0
                    workIm[i] = 0
                }
                fourier.run(&workRe, &workIm, back: false)
                for b in 0..<bins {
                    re[(c * parts + p) * bins + b] = Float(workRe[b])
                    im[(c * parts + p) * bins + b] = Float(workIm[b])
                }
            }
        }
    }

    public func set(_ s: EffectSpec) {
        wet = Float(pow(10, s["gain"] / 20) * s["mix"] / 100)
        dry = Float(1 - s["mix"] / 100)
    }

    public func reset() {
        for i in pastRe.indices {
            pastRe[i] = 0
            pastIm[i] = 0
        }
        for i in input.indices { input[i] = 0 }
        for i in output.indices { output[i] = 0 }
        at = 0
    }

    public func process(_ x: UnsafeMutablePointer<Float>, frames: Int) {
        let block = Self.block, size = Self.size
        for f in 0..<frames {
            let p = x + f * channels
            for c in 0..<channels {
                let sample = p[c]
                p[c] = output[c * block + at] * wet + input[c * size + at] * dry // the older half of `input` is the music one block ago
                input[c * size + block + at] = sample
            }
            at += 1
            if at == block {
                at = 0
                turn()
            }
        }
    }

    private func turn() {
        let block = Self.block, size = Self.size, bins = Self.bins
        for c in 0..<channels {
            for i in 0..<size {
                workRe[i] = Double(input[c * size + i])
                workIm[i] = 0
            }
            fourier.run(&workRe, &workIm, back: false)
            let here = c * parts * bins
            for b in 0..<bins {
                pastRe[here + part * bins + b] = Float(workRe[b])
                pastIm[here + part * bins + b] = Float(workIm[b])
                sumRe[b] = 0
                sumIm[b] = 0
            }
            multiply(from: here)
            for b in 0..<bins {
                workRe[b] = sumRe[b]
                workIm[b] = sumIm[b]
            }
            for b in bins..<size {
                workRe[b] = sumRe[size - b]
                workIm[b] = -sumIm[size - b]
            }
            fourier.run(&workRe, &workIm, back: true)
            for i in 0..<block {
                output[c * block + i] = Float(workRe[block + i])
                input[c * size + i] = input[c * size + block + i]
            }
        }
        part = (part + 1) % parts
    }

    /// The part that takes the time, so without checks of every index.
    private func multiply(from here: Int) {
        let bins = Self.bins, parts = self.parts, part = self.part
        pastRe.withUnsafeBufferPointer { ar in
            pastIm.withUnsafeBufferPointer { ai in
                re.withUnsafeBufferPointer { hr in
                    im.withUnsafeBufferPointer { hi in
                        sumRe.withUnsafeMutableBufferPointer { sr in
                            sumIm.withUnsafeMutableBufferPointer { si in
                                for p in 0..<parts {
                                    let past = here + (part - p + parts) % parts * bins, own = here + p * bins
                                    for b in 0..<bins {
                                        sr[b] += Double(ar[past + b] * hr[own + b] - ai[past + b] * hi[own + b])
                                        si[b] += Double(ar[past + b] * hi[own + b] + ai[past + b] * hr[own + b])
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

/// A plain radix-2 FFT that works in place without allocating.
public final class Fourier {
    private let size: Int
    private let order: [Int]
    private let cosines: [Double], sines: [Double]

    public init(size: Int) {
        self.size = size
        var places = [Int](repeating: 0, count: size)
        var j = 0
        for i in 1..<size {
            var bit = size >> 1
            while j & bit != 0 {
                j ^= bit
                bit >>= 1
            }
            j ^= bit
            places[i] = j
        }
        order = places
        cosines = (0..<size / 2).map { cos(2 * Double.pi * Double($0) / Double(size)) }
        sines = (0..<size / 2).map { sin(2 * Double.pi * Double($0) / Double(size)) }
    }

    public func run(_ re: inout [Double], _ im: inout [Double], back: Bool) {
        re.withUnsafeMutableBufferPointer { re in
            im.withUnsafeMutableBufferPointer { im in
                for i in 1..<size where order[i] > i {
                    let o = order[i], r = re[i], m = im[i]
                    re[i] = re[o]
                    im[i] = im[o]
                    re[o] = r
                    im[o] = m
                }
                var half = 1
                while half < size {
                    let step = size / (2 * half)
                    var start = 0
                    while start < size {
                        for k in 0..<half {
                            let wr = cosines[k * step], wi = back ? sines[k * step] : -sines[k * step]
                            let a = start + k, b = a + half
                            let tr = re[b] * wr - im[b] * wi, ti = re[b] * wi + im[b] * wr
                            re[b] = re[a] - tr
                            im[b] = im[a] - ti
                            re[a] += tr
                            im[a] += ti
                        }
                        start += 2 * half
                    }
                    half *= 2
                }
                if back {
                    for i in 0..<size {
                        re[i] /= Double(size)
                        im[i] /= Double(size)
                    }
                }
            }
        }
    }
}

/// Any number of peaking and shelving filters (RBJ cookbook), for headphone corrections. The same sums as `ParametricEqualizer` in `Dsp.cs` and `Dsp.kt`.
public final class ParametricEqualizer: @unchecked Sendable {
    private struct Filter {
        var b0 = 1.0, b1 = 0.0, b2 = 0.0, a1 = 0.0, a2 = 0.0
    }

    private let rate: Int, channels: Int
    private let lock = NSLock()
    private var active = false
    private var preamp: Float = 1
    private var filters: [Filter] = []
    private var z1: [Double] = [], z2: [Double] = []

    public init(rate: Int, channels: Int) {
        self.rate = rate
        self.channels = channels
    }

    public func set(enabled: Bool, preampDb: Double, bands: [ParametricBand]) {
        let made = bands.filter { $0.enabled && $0.frequency > 0 && $0.frequency < Double(rate) * 0.49 && $0.q > 0 && abs($0.gainDb) >= 0.01 }.map { filter($0) }
        lock.lock()
        defer { lock.unlock() }
        if made.count != filters.count {
            z1 = [Double](repeating: 0, count: made.count * channels)
            z2 = z1
        }
        filters = made
        active = enabled && !made.isEmpty
        preamp = Float(pow(10, preampDb / 20))
    }

    private func filter(_ band: ParametricBand) -> Filter {
        let a = pow(10, band.gainDb / 40), w = 2 * Double.pi * band.frequency / Double(rate)
        let c = cos(w), alpha = sin(w) / (2 * band.q), sq = 2 * a.squareRoot() * alpha
        let b0: Double, b1: Double, b2: Double, a0: Double, a1: Double, a2: Double
        switch band.kind {
        case .lowShelf:
            b0 = a * ((a + 1) - (a - 1) * c + sq)
            b1 = 2 * a * ((a - 1) - (a + 1) * c)
            b2 = a * ((a + 1) - (a - 1) * c - sq)
            a0 = (a + 1) + (a - 1) * c + sq
            a1 = -2 * ((a - 1) + (a + 1) * c)
            a2 = (a + 1) + (a - 1) * c - sq
        case .highShelf:
            b0 = a * ((a + 1) + (a - 1) * c + sq)
            b1 = -2 * a * ((a - 1) + (a + 1) * c)
            b2 = a * ((a + 1) + (a - 1) * c - sq)
            a0 = (a + 1) - (a - 1) * c + sq
            a1 = 2 * ((a - 1) - (a + 1) * c)
            a2 = (a + 1) - (a - 1) * c - sq
        case .peaking:
            b0 = 1 + alpha * a
            b1 = -2 * c
            b2 = 1 - alpha * a
            a0 = 1 + alpha / a
            a1 = b1
            a2 = 1 - alpha / a
        }
        return Filter(b0: b0 / a0, b1: b1 / a0, b2: b2 / a0, a1: a1 / a0, a2: a2 / a0)
    }

    public var isActive: Bool {
        lock.lock()
        defer { lock.unlock() }
        return active
    }

    public func process(_ x: UnsafeMutablePointer<Float>, frames: Int) {
        lock.lock()
        defer { lock.unlock() }
        if !active { return }
        let count = filters.count
        for i in 0..<frames * channels {
            let channel = i % channels
            var v = Double(x[i] * preamp)
            for f in 0..<count {
                let c = filters[f], s = channel * count + f
                let y = c.b0 * v + z1[s]
                z1[s] = c.b1 * v - c.a1 * y + z2[s]
                z2[s] = c.b2 * v - c.a2 * y
                v = y
            }
            x[i] = Float(v)
        }
    }
}
