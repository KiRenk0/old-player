import Foundation

/// Which songs go on where they were left. The names are those of the other ports.
public enum PlaceMemory: String, CaseIterable, Identifiable, Sendable {
    case off = "Off", long = "Long", all = "All"

    public var id: String { rawValue }
    public var title: String {
        switch self {
        case .off: return Tr("关闭", "Off")
        case .long: return Tr("20 分钟以上的歌曲", "Songs of 20 minutes and more")
        case .all: return Tr("所有歌曲", "All songs")
        }
    }

    public func remembers(_ t: Track) -> Bool { t.id > 0 && self != .off && (self == .all || t.durationMs >= 20 * 60_000) }

    /// The first and the last ten seconds are no place to go on from.
    public static func place(_ ms: Int64, of t: Track) -> Int64 { ms > 10_000 && ms < t.durationMs - 10_000 ? ms : 0 }
}

/// Everything that shapes the sound, under a name: the chain and what both equalisers are set to.
public struct SoundPreset: Identifiable, Sendable {
    public var name: String
    public var effects: [EffectSpec]
    public var eqOn: Bool
    public var eqPreamp: Double
    public var eqGains: [Double]
    public var peqOn: Bool
    public var peq: ParametricProfile

    public var id: String { name }

    public init(name: String, effects: [EffectSpec] = EffectBook.usual, eqOn: Bool = false, eqPreamp: Double = 0, eqGains: [Double] = [Double](repeating: 0, count: 10),
                peqOn: Bool = false, peq: ParametricProfile = ParametricProfile(name: "", preampDb: 0, bands: [])) {
        self.name = name
        self.effects = effects
        self.eqOn = eqOn
        self.eqPreamp = eqPreamp
        self.eqGains = eqGains
        self.peqOn = peqOn
        self.peq = peq
    }

    /// Whether both sound the same, whatever they are called.
    public func matches(_ other: SoundPreset) -> Bool {
        func near(_ a: Double, _ b: Double) -> Bool { abs(a - b) < 1e-4 }
        return effects == other.effects && eqOn == other.eqOn && near(eqPreamp, other.eqPreamp)
            && eqGains.count == other.eqGains.count && zip(eqGains, other.eqGains).allSatisfy(near)
            && peqOn == other.peqOn && near(peq.preampDb, other.peq.preampDb) && peq.bands.count == other.peq.bands.count
            && zip(peq.bands, other.peq.bands).allSatisfy { a, b in
                a.kind == b.kind && a.enabled == b.enabled && near(a.frequency, b.frequency) && near(a.gainDb, b.gainDb) && near(a.q, b.q)
            }
    }

    /// The same text on all ports, so that a backup can move between them; `shared/testdata/sound-presets.json` checks it.
    public static func write(_ presets: [SoundPreset]) -> String {
        let all = presets.map { p -> [String: Any] in
            let effects = (try? JSONSerialization.jsonObject(with: Data(EffectBook.write(p.effects).utf8))) ?? []
            let bands = p.peq.bands.map { b -> [String: Any] in
                ["kind": b.kind.written, "freq": b.frequency, "gain": b.gainDb, "q": b.q, "on": b.enabled]
            }
            return ["name": p.name, "effects": effects, "eqOn": p.eqOn, "eqPreamp": p.eqPreamp, "eqGains": p.eqGains,
                    "peqOn": p.peqOn, "peqName": p.peq.name, "peqPreamp": p.peq.preampDb, "peqBands": bands]
        }
        guard let data = try? JSONSerialization.data(withJSONObject: all, options: [.sortedKeys]) else { return "[]" }
        return String(data: data, encoding: .utf8) ?? "[]"
    }

    /// What cannot be read has its usual value. A preset without a name is left out, and so is a second one of the same name.
    public static func read(_ json: String) -> [SoundPreset] {
        let all = (try? JSONSerialization.jsonObject(with: Data(json.utf8), options: [.fragmentsAllowed])) as? [Any] ?? []
        func number(_ v: Any?, _ usual: Double, _ least: Double, _ most: Double) -> Double {
            guard let n = (v as? NSNumber)?.doubleValue, n.isFinite else { return usual }
            return min(most, max(least, n))
        }
        var list: [SoundPreset] = []
        for item in all {
            guard let o = item as? [String: Any] else { continue }
            let name = (o["name"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            if name.isEmpty || list.contains(where: { $0.name == name }) { continue }
            let gains = o["eqGains"] as? [Any] ?? []
            let effects = (o["effects"] as? [Any]).flatMap { try? JSONSerialization.data(withJSONObject: $0) }.flatMap { String(data: $0, encoding: .utf8) } ?? "[]"
            let bands = (o["peqBands"] as? [Any] ?? []).compactMap { $0 as? [String: Any] }.compactMap { b -> ParametricBand? in
                let written = b["kind"] as? String ?? ""
                guard let kind = FilterKind.allWritten[written] else { return nil }
                return ParametricBand(kind: kind, frequency: number(b["freq"], 1000, 1, 200_000), gainDb: number(b["gain"], 0, -60, 60), q: number(b["q"], 0.707, 0.01, 100), enabled: b["on"] as? Bool ?? true)
            }
            list.append(SoundPreset(
                name: name, effects: EffectBook.read(effects), eqOn: o["eqOn"] as? Bool ?? false, eqPreamp: number(o["eqPreamp"], 0, -12, 12),
                eqGains: (0..<10).map { number($0 < gains.count ? gains[$0] : nil, 0, -12, 12) }, peqOn: o["peqOn"] as? Bool ?? false,
                peq: ParametricProfile(name: o["peqName"] as? String ?? "", preampDb: number(o["peqPreamp"], 0, -60, 60), bands: bands)
            ))
        }
        return list
    }
}

extension AutoEqParser {
    /// The text that `parse` reads the same profile from.
    public static func write(_ p: ParametricProfile) -> String {
        if p.bands.isEmpty && p.preampDb == 0 { return "" }
        let bands = p.bands.enumerated().map { i, b -> String in
            let kind = b.kind == .peaking ? "PK" : b.kind == .lowShelf ? "LSC" : "HSC"
            return String(format: "Filter %d: %@ %@ Fc %.6f Hz Gain %.6f dB Q %.6f", locale: Locale(identifier: "en_US_POSIX"), i + 1, b.enabled ? "ON" : "OFF", kind, b.frequency, b.gainDb, b.q)
        }
        return ([String(format: "Preamp: %.6f dB", locale: Locale(identifier: "en_US_POSIX"), p.preampDb)] + bands).joined(separator: "\n")
    }
}

extension FilterKind {
    /// The names of the other ports.
    static let allWritten: [String: FilterKind] = ["Peaking": .peaking, "LowShelf": .lowShelf, "HighShelf": .highShelf]
    var written: String { self == .peaking ? "Peaking" : self == .lowShelf ? "LowShelf" : "HighShelf" }
}
