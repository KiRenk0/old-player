import CoreFoundation
import Foundation

/// File names, formats and conversion presets use the same rules on all three platforms.
public enum FileNames {
    private static let reserved = Set(["CON", "PRN", "AUX", "NUL"] + (1...9).flatMap { ["COM\($0)", "LPT\($0)"] })
    private static let invalid = CharacterSet(charactersIn: "<>:\"/\\|?*")

    public static func build(_ song: Track, _ format: TitleFormat, extra: [String: String] = [:]) -> String {
        let path = format.apply(song, scene: FormatScene(extra: extra, names: true))
        return TitleFields.pathParts(path).map(clean).filter { !$0.isEmpty }.joined(separator: "/")
    }

    /// Leave space for an extension and collision suffixes. Dot components never escape the selected folder.
    public static func clean(_ text: String) -> String {
        var name = ""
        var bytes = 0
        for scalar in text.trimmingCharacters(in: CharacterSet(charactersIn: " ")).unicodeScalars {
            let c: Unicode.Scalar = scalar.value < 32 || scalar.value == 127 || invalid.contains(scalar) ? "_" : scalar
            bytes += String(c).utf8.count
            if bytes > 200 { break }
            name.unicodeScalars.append(c)
        }
        while name.last == " " || name.last == "." { name.removeLast() }
        return reserved.contains(name.prefix(while: { $0 != "." }).uppercased()) ? "_" + name : name
    }

    public static func free(_ path: String, taken: (String) -> Bool) -> String {
        guard taken(path) else { return path }
        let start = path.lastIndex(where: { $0 == "/" || $0 == "\\" }).map { path.index(after: $0) } ?? path.startIndex
        let dot = path.lastIndex(of: ".").flatMap { $0 > start ? $0 : nil } ?? path.endIndex
        var number = 2
        while true {
            let other = "\(path[..<dot]) (\(number))\(path[dot...])"
            if !taken(other) { return other }
            number += 1
        }
    }
}

public enum FileFormat: String, CaseIterable, Codable, Sendable {
    case flac = "Flac", alac = "Alac", wav = "Wav", wavPack = "WavPack", mp3 = "Mp3", aac = "Aac", opus = "Opus", vorbis = "Vorbis"
    public var shown: String {
        switch self {
        case .flac, .alac, .wav, .aac, .mp3: return rawValue.uppercased()
        case .vorbis: return "Ogg Vorbis"
        default: return rawValue
        }
    }
    public var ending: String {
        switch self {
        case .alac, .aac: return ".m4a"
        case .wavPack: return ".wv"
        case .vorbis: return ".ogg"
        default: return "." + rawValue.lowercased()
        }
    }
    public var isLossless: Bool { [.flac, .alac, .wav, .wavPack].contains(self) }
    public var bits: [Int] { isLossless ? (self == .wav || self == .wavPack ? [16, 24, 32] : [16, 24]) : [] }
    /// The first entry is the default. L specifies compression effort, V and Q the encoder's own quality scales.
    public var qualities: [String] {
        switch self {
        case .flac: return ["L8", "L0", "L5", "L12"]
        case .wavPack: return ["L1", "L0", "L3", "L6"]
        case .mp3: return ["V0", "V2", "V4", "320", "256", "192", "128"]
        case .aac: return ["256", "320", "192", "160", "128", "96"]
        case .opus: return ["160", "256", "192", "128", "96", "64"]
        case .vorbis: return ["Q6", "Q10", "Q8", "Q5", "Q3", "Q0"]
        default: return [""]
        }
    }
    public func quality(_ wanted: String) -> String { qualities.contains(wanted) ? wanted : qualities[0] }
    public func fitRate(_ rate: Int) -> Int {
        let cd = rate % 44100 == 0
        switch self {
        case .vorbis: return rate > 192000 ? (cd ? 176400 : 192000) : rate
        case .flac, .alac: return min(rate, cd ? 352800 : 384000)
        case .opus: return 48000
        case .mp3, .aac:
            let rates = [8000, 11025, 12000, 16000, 22050, 24000, 32000, 44100, 48000] + (self == .aac ? [64000, 88200, 96000] : [])
            if rates.contains(rate) { return rate }
            if let even = rates.last(where: { $0 >= 44100 && rate % $0 == 0 }) { return even }
            return rates.first(where: { $0 >= rate }) ?? rates[rates.count - 1]
        default: return rate
        }
    }
}

public struct ConvertSource: Sendable {
    public let codec: String
    public let sampleRate, channels, bitDepth: Int
    public let isDsd, isLossless: Bool
    public init(codec: String, sampleRate: Int, channels: Int, bitDepth: Int, isDsd: Bool, isLossless: Bool) {
        self.codec = codec; self.sampleRate = sampleRate; self.channels = channels; self.bitDepth = bitDepth
        self.isDsd = isDsd; self.isLossless = isLossless
    }
}

public struct EncodeSpec: Equatable, Sendable {
    public let format: FileFormat
    public let rate, channels, bits: Int
    public let quality: String
    public init(format: FileFormat, rate: Int, channels: Int, bits: Int, quality: String) {
        self.format = format; self.rate = rate; self.channels = channels; self.bits = bits; self.quality = quality
    }
}

public enum WhenExists: String, CaseIterable, Codable, Sendable { case skip = "Skip", number = "Number", replace = "Replace" }

public struct ConvertPreset: Hashable, Sendable {
    public var name: String
    public var format: FileFormat
    public var quality: String
    public var bits = 0, rate = 0, channels = 0
    public var pattern = "[%tracknumber% - ]%title%"
    public var tags = true, cover = true, effects = false, merge = false
    public var gain = ReplayGainMode.off
    public var exists = WhenExists.skip

    public init(name: String, format: FileFormat = .flac, quality: String = "") {
        self.name = name; self.format = format; self.quality = quality
    }
    public static let usual: [ConvertPreset] = [
        .init(name: "FLAC"), .init(name: "ALAC", format: .alac), .init(name: "MP3 V0", format: .mp3, quality: "V0"),
        .init(name: "MP3 320", format: .mp3, quality: "320"), .init(name: "AAC 256", format: .aac, quality: "256"),
        .init(name: "Opus 160", format: .opus, quality: "160"), .init(name: "WAV", format: .wav)
    ]

    public func specFor(_ source: ConvertSource) -> EncodeSpec {
        let targetRate = format.fitRate(rate > 0 ? rate : (source.isDsd ? 176400 : source.sampleRate))
        let count = min(format == .mp3 ? 2 : 8, max(1, channels > 0 ? channels : source.channels))
        let depth: Int
        if !format.isLossless { depth = 0 }
        else if format.bits.contains(bits) { depth = bits }
        else if source.isDsd { depth = 24 }
        else if source.bitDepth <= 16 { depth = 16 }
        else { depth = source.bitDepth > 24 && format.bits.contains(32) ? 32 : 24 }
        return EncodeSpec(format: format, rate: targetRate, channels: count, bits: depth, quality: format.quality(quality))
    }

    /// Float PCM preserves at most 24 significant integer bits.
    public func isExact(_ source: ConvertSource, changesSound: Bool) -> Bool {
        let spec = specFor(source)
        return !changesSound && gain == .off && source.isLossless && !source.isDsd && format.isLossless
            && spec.rate == source.sampleRate && spec.channels == source.channels && spec.bits >= source.bitDepth
            && source.bitDepth > 0 && (source.bitDepth <= 24 || source.codec.hasPrefix("pcm_f32"))
    }

    public static func write(_ presets: [ConvertPreset]) -> String {
        let rows: [[String: Any]] = presets.map { p in
            ["name": p.name, "format": p.format.rawValue, "quality": p.quality, "bits": p.bits, "rate": p.rate, "channels": p.channels,
             "pattern": p.pattern, "tags": p.tags, "cover": p.cover, "effects": p.effects, "gain": p.gain.rawValue.capitalized, "merge": p.merge, "exists": p.exists.rawValue]
        }
        guard let data = try? JSONSerialization.data(withJSONObject: rows, options: [.sortedKeys, .withoutEscapingSlashes]) else { return "[]" }
        return String(decoding: data, as: UTF8.self)
    }

    public static func read(_ json: String) -> [ConvertPreset] {
        guard let list = try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? [Any] else { return [] }
        var used = Set<String>()
        var result: [ConvertPreset] = []
        for case let row as [String: Any] in list {
            func text(_ key: String) -> String { row[key] as? String ?? "" }
            func number(_ key: String, _ max: Int) -> Int {
                guard let n = row[key] as? NSNumber, CFGetTypeID(n) != CFBooleanGetTypeID(), n.doubleValue >= 0, n.doubleValue <= Double(max) else { return 0 }
                return n.intValue
            }
            func flag(_ key: String, _ fallback: Bool) -> Bool {
                guard let n = row[key] as? NSNumber, CFGetTypeID(n) == CFBooleanGetTypeID() else { return fallback }
                return n.boolValue
            }
            let name = text("name").trimmingCharacters(in: .whitespacesAndNewlines)
            guard !name.isEmpty, let format = FileFormat(rawValue: text("format")), used.insert(name).inserted else { continue }
            var p = ConvertPreset(name: name, format: format, quality: format.quality(text("quality")))
            let bits = number("bits", 32)
            if format.bits.contains(bits) { p.bits = bits }
            p.rate = number("rate", 384000); p.channels = number("channels", 8)
            if !text("pattern").isEmpty { p.pattern = text("pattern") }
            p.tags = flag("tags", true); p.cover = flag("cover", true); p.effects = flag("effects", false); p.merge = flag("merge", false)
            p.gain = ReplayGainMode.allCases.first { $0.rawValue.capitalized == text("gain") } ?? .off
            p.exists = WhenExists(rawValue: text("exists")) ?? .skip
            result.append(p)
        }
        return result
    }
}

public final class AbxTest {
    public private(set) var xIsA: Bool
    public private(set) var rounds = 0, right = 0
    private let draw: () -> Bool
    public init(draw: @escaping () -> Bool = { Bool.random() }) { self.draw = draw; xIsA = draw() }
    public func answer(_ saysA: Bool) {
        rounds += 1
        if saysA == xIsA { right += 1 }
        xIsA = draw()
    }
    public var chance: Double { Self.chanceOf(right, rounds) }
    /// Upper binomial tail. Start at the mode to avoid underflow for long tests.
    public static func chanceOf(_ right: Int, _ rounds: Int) -> Double {
        guard right > 0 else { return 1 }
        guard rounds >= right else { return 0 }
        let middle = rounds / 2
        var all = 1.0, tail = middle >= right ? 1.0 : 0.0, weight = 1.0
        for i in stride(from: middle, to: 0, by: -1) {
            weight *= Double(i) / Double(rounds - i + 1)
            all += weight
            if i - 1 >= right { tail += weight }
        }
        weight = 1
        for i in middle..<rounds {
            weight *= Double(rounds - i) / Double(i + 1)
            all += weight
            if i + 1 >= right { tail += weight }
        }
        return tail / all
    }
}
