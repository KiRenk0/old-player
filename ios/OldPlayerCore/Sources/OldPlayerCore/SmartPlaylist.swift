import Foundation

public struct SmartRule: Equatable, Codable, Sendable {
    public var field: String
    public var op: String
    public var value: String

    public init(field: String, op: String, value: String) {
        self.field = field
        self.op = op
        self.value = value
    }
}

public struct SmartSpec: Equatable, Codable, Sendable {
    public var matchAll: Bool
    public var rules: [SmartRule]
    public var sortBy: String
    public var sortDesc: Bool
    public var limit: Int
    /// A `TrackQuery` the songs must match as well.
    public var query: String

    public init(matchAll: Bool = true, rules: [SmartRule] = [], sortBy: String = "", sortDesc: Bool = false, limit: Int = 0, query: String = "") {
        self.matchAll = matchAll
        self.rules = rules
        self.sortBy = sortBy
        self.sortDesc = sortDesc
        self.limit = limit
        self.query = query
    }

    public func toJson() -> String {
        let obj: [String: Any] = [
            "matchAll": matchAll,
            "rules": rules.map { ["field": $0.field, "op": $0.op, "value": $0.value] },
            "sortBy": sortBy,
            "sortDesc": sortDesc,
            "limit": limit,
            "query": query
        ]
        guard let data = try? JSONSerialization.data(withJSONObject: obj, options: []),
              let str = String(data: data, encoding: .utf8) else {
            return "{\"matchAll\":true,\"rules\":[]}"
        }
        return str
    }

    public static func parse(_ json: String) -> SmartSpec {
        guard let data = json.data(using: .utf8),
              let o = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            return SmartSpec(matchAll: true, rules: [])
        }
        let rawRules = (o["rules"] as? [[String: Any]]) ?? []
        let rules = rawRules.map { r in
            SmartRule(
                field: (r["field"] as? String) ?? "",
                op: (r["op"] as? String) ?? "",
                value: (r["value"] as? String) ?? ""
            )
        }
        return SmartSpec(
            matchAll: (o["matchAll"] as? Bool) ?? true,
            rules: rules,
            sortBy: (o["sortBy"] as? String) ?? "",
            sortDesc: (o["sortDesc"] as? Bool) ?? false,
            limit: (o["limit"] as? Int) ?? 0,
            query: (o["query"] as? String) ?? ""
        )
    }
}

/// Exact port of `SmartPlaylist.kt` / `SmartPlaylist.cs`.
public enum SmartPlaylistEngine {
    private static let dayMs: Double = 86_400_000.0

    public struct FieldInfo: Identifiable, Sendable {
        public let field: String
        public let zh: String
        public let en: String
        public let numeric: Bool
        public var id: String { field }
        public var title: String { Tr(zh, en) }
    }

    public static let fields: [FieldInfo] = [
        FieldInfo(field: "rating", zh: "星级 (0-5)", en: "Rating (0-5)", numeric: true),
        FieldInfo(field: "year", zh: "年份", en: "Year", numeric: true),
        FieldInfo(field: "not_played_days", zh: "未播放天数", en: "Days not played", numeric: true),
        FieldInfo(field: "played_days", zh: "最近播放天数", en: "Played within days", numeric: true),
        FieldInfo(field: "play_count", zh: "播放次数", en: "Play count", numeric: true),
        FieldInfo(field: "added_days", zh: "添加天数", en: "Added within days", numeric: true),
        FieldInfo(field: "duration_sec", zh: "时长（秒）", en: "Length (sec)", numeric: true),
        FieldInfo(field: "genre", zh: "流派", en: "Genre", numeric: false),
        FieldInfo(field: "artist", zh: "艺术家", en: "Artist", numeric: false),
        FieldInfo(field: "album", zh: "专辑", en: "Album", numeric: false),
        FieldInfo(field: "title", zh: "标题", en: "Title", numeric: false),
    ]

    public static let numericOps: [(op: String, label: String)] = [
        (">=", "≥"), ("<=", "≤"), (">", ">"), ("<", "<"), ("==", "="), ("!=", "≠")
    ]

    public static let textOps: [(op: String, label: String)] = [
        ("contains", "包含 / contains"), ("==", "等于 / is"), ("!=", "不等于 / is not")
    ]

    public static func isNumeric(_ field: String) -> Bool {
        fields.contains { $0.field == field && $0.numeric }
    }

    public static func evaluate(tracks: [Track], spec: SmartSpec, nowMs: Int64 = Int64(Date().timeIntervalSince1970 * 1000.0)) -> [Track] {
        let ruled: [Track]
        if spec.rules.isEmpty {
            ruled = tracks
        } else {
            ruled = tracks.filter { t in
                if spec.matchAll {
                    return spec.rules.allSatisfy { matches(track: t, rule: $0, nowMs: nowMs) }
                } else {
                    return spec.rules.contains { matches(track: t, rule: $0, nowMs: nowMs) }
                }
            }
        }

        let found = TrackQuery.find(spec.query, in: ruled, nowMs: nowMs)
        let filtered = found.tracks

        let sorted: [Track]
        switch spec.sortBy {
        case "" where found.sorted:
            sorted = filtered
        case "title":
            sorted = filtered.sorted {
                let cmp = $0.displayTitle.lowercased() < $1.displayTitle.lowercased()
                return spec.sortDesc ? ($0.displayTitle.lowercased() > $1.displayTitle.lowercased()) : cmp
            }
        case "artist":
            sorted = filtered.sorted {
                let a = $0.displayArtist.lowercased()
                let b = $1.displayArtist.lowercased()
                return spec.sortDesc ? (a > b) : (a < b)
            }
        case "year":
            sorted = filtered.sorted { a, b in
                let aZero = a.year == 0
                let bZero = b.year == 0
                if aZero != bZero { return !aZero }
                return spec.sortDesc ? (a.year > b.year) : (a.year < b.year)
            }
        case "added":
            sorted = filtered.sorted { spec.sortDesc ? ($0.addedAt > $1.addedAt) : ($0.addedAt < $1.addedAt) }
        case "plays":
            sorted = filtered.sorted { spec.sortDesc ? ($0.playCount > $1.playCount) : ($0.playCount < $1.playCount) }
        case "rating":
            sorted = filtered.sorted { spec.sortDesc ? ($0.rating > $1.rating) : ($0.rating < $1.rating) }
        default:
            sorted = filtered.sorted { a, b in
                let arA = a.displayArtist.lowercased(), arB = b.displayArtist.lowercased()
                if arA != arB { return arA < arB }
                let alA = a.displayAlbum.lowercased(), alB = b.displayAlbum.lowercased()
                if alA != alB { return alA < alB }
                return a.trackNo < b.trackNo
            }
        }

        if spec.limit > 0 && sorted.count > spec.limit {
            return Array(sorted.prefix(spec.limit))
        }
        return sorted
    }

    public static func matches(track t: Track, rule r: SmartRule, nowMs: Int64) -> Bool {
        if isNumeric(r.field) {
            guard let target = Double(r.value.trimmingCharacters(in: .whitespaces)) else { return false }
            switch r.field {
            case "year":
                if (r.op == "<" || r.op == "<=") && t.year == 0 { return false }
                return compare(Double(t.year), op: r.op, target: target)
            case "rating":
                return compare(Double(t.rating), op: r.op, target: target)
            case "play_count":
                return compare(Double(t.playCount), op: r.op, target: target)
            case "duration_sec":
                return compare(Double(t.durationMs) / 1000.0, op: r.op, target: target)
            case "not_played_days":
                guard let last = t.lastPlayedAt else {
                    return r.op == ">=" || r.op == ">" || r.op == "!="
                }
                return compare(Double(nowMs - last) / dayMs, op: r.op, target: target)
            case "played_days":
                guard let last = t.lastPlayedAt else { return false }
                return compare(Double(nowMs - last) / dayMs, op: r.op, target: target)
            case "added_days":
                return compare(Double(nowMs - t.addedAt) / dayMs, op: r.op, target: target)
            default:
                return false
            }
        }

        let text: String
        switch r.field {
        case "genre": text = t.genre
        case "artist": text = t.artist.isEmpty ? t.albumArtist : t.artist
        case "album": text = t.album
        case "title": text = t.displayTitle
        default: text = ""
        }
        let needle = r.value.trimmingCharacters(in: .whitespaces)
        switch r.op {
        case "contains": return text.range(of: needle, options: .caseInsensitive) != nil
        case "==": return text.trimmingCharacters(in: .whitespaces).caseInsensitiveCompare(needle) == .orderedSame
        case "!=": return text.trimmingCharacters(in: .whitespaces).caseInsensitiveCompare(needle) != .orderedSame
        default: return false
        }
    }

    private static func compare(_ actual: Double, op: String, target: Double) -> Bool {
        switch op {
        case ">=": return actual >= target
        case "<=": return actual <= target
        case ">": return actual > target
        case "<": return actual < target
        case "==": return abs(actual - target) < 1e-6
        case "!=": return abs(actual - target) >= 1e-6
        default: return false
        }
    }
}

public enum SmartPlaylistPresets {
    public struct Preset: Identifiable, Sendable {
        public let zh: String
        public let en: String
        public let spec: SmartSpec
        public var id: String { en }
        public var title: String { Tr(zh, en) }
    }

    public static let all: [Preset] = [
        Preset(zh: "三十天没听过", en: "Not played in 30 days", spec: SmartSpec(matchAll: true, rules: [SmartRule(field: "not_played_days", op: ">=", value: "30")], sortBy: "added", sortDesc: true)),
        Preset(zh: "评分四星以上", en: "Rated 4+ stars", spec: SmartSpec(matchAll: true, rules: [SmartRule(field: "rating", op: ">=", value: "4")], sortBy: "rating", sortDesc: true)),
        Preset(zh: "2000 年以前", en: "Before 2000", spec: SmartSpec(matchAll: true, rules: [SmartRule(field: "year", op: "<", value: "2000")], sortBy: "year", sortDesc: false)),
        Preset(zh: "最常听", en: "Most played", spec: SmartSpec(matchAll: true, rules: [SmartRule(field: "play_count", op: ">=", value: "5")], sortBy: "plays", sortDesc: true, limit: 50)),
    ]
}
