import Foundation

public enum FilterKind: String, Codable, Sendable {
    case peaking
    case lowShelf
    case highShelf
}

public struct ParametricBand: Equatable, Codable, Sendable {
    public let kind: FilterKind
    public let frequency: Double
    public let gainDb: Double
    public let q: Double
    public let enabled: Bool

    public init(kind: FilterKind, frequency: Double, gainDb: Double, q: Double, enabled: Bool = true) {
        self.kind = kind
        self.frequency = frequency
        self.gainDb = gainDb
        self.q = q
        self.enabled = enabled
    }
}

public struct ParametricProfile: Equatable, Codable, Sendable {
    public let name: String
    public let preampDb: Double
    public let bands: [ParametricBand]

    public init(name: String, preampDb: Double, bands: [ParametricBand]) {
        self.name = name
        self.preampDb = preampDb
        self.bands = bands
    }
}

/// Parses EqualizerAPO / AutoEq ParametricEQ.txt profiles. Exact port of `AutoEqParser` in `Dsp.kt`.
public enum AutoEqParser {
    private static let preampRegex = try! NSRegularExpression(pattern: #"[-+]?\d+(?:\.\d+)?"#)
    private static let filterRegex = try! NSRegularExpression(
        pattern: #"Filter\s+\d*\s*:\s*(ON|OFF)\s+(PK|PEQ|LSC|LSQ|LS|HSC|HSQ|HS)\s+Fc\s+([\d.]+)\s*Hz\s+Gain\s+([-+]?[\d.]+)\s*dB(?:\s+Q\s+([\d.]+))?"#,
        options: [.caseInsensitive]
    )

    public static func parse(_ text: String, fallbackName: String = "AutoEq") -> ParametricProfile {
        var preamp = 0.0
        var bands: [ParametricBand] = []
        let normalized = text.replacingOccurrences(of: "\r\n", with: "\n").replacingOccurrences(of: "\r", with: "\n")

        for raw in normalized.split(separator: "\n", omittingEmptySubsequences: false) {
            let line = raw.trimmingCharacters(in: .whitespaces)
            if line.isEmpty || line.hasPrefix("#") { continue }
            let ns = line as NSString
            let range = NSRange(location: 0, length: ns.length)

            if line.lowercased().hasPrefix("preamp:") {
                if let m = preampRegex.firstMatch(in: line, range: range),
                   let val = Double(ns.substring(with: m.range)) {
                    preamp = val
                }
                continue
            }

            guard let m = filterRegex.firstMatch(in: line, range: range) else { continue }
            let enabled = ns.substring(with: m.range(at: 1)).caseInsensitiveCompare("ON") == .orderedSame
            let typeStr = ns.substring(with: m.range(at: 2)).uppercased()
            let kind: FilterKind
            switch typeStr {
            case "LS", "LSC", "LSQ": kind = .lowShelf
            case "HS", "HSC", "HSQ": kind = .highShelf
            default: kind = .peaking
            }
            guard let fc = Double(ns.substring(with: m.range(at: 3))),
                  let gain = Double(ns.substring(with: m.range(at: 4))) else { continue }
            let q: Double
            if m.range(at: 5).location != NSNotFound, let parsedQ = Double(ns.substring(with: m.range(at: 5))) {
                q = parsedQ
            } else {
                q = 0.707
            }
            bands.append(ParametricBand(kind: kind, frequency: fc, gainDb: gain, q: q, enabled: enabled))
        }

        return ParametricProfile(name: fallbackName, preampDb: preamp, bands: bands)
    }
}
