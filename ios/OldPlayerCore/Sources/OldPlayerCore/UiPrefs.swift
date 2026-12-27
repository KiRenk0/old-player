import Foundation

public enum MeterMode: String, CaseIterable, Codable, Sendable {
    case off = "Off"
    case vuPeak = "VuPeak"
    case spectrum = "Spectrum"
    case spectrogram = "Spectrogram"
    case all = "All"
}

public enum WmpPanelId {
    public static let nav = "nav"
    public static let main = "main"
    public static let queue = "queue"
    public static let meters = "meters"
    public static let all = [nav, main, queue, meters]
}

public struct WmpPanelSpec: Codable, Equatable, Sendable {
    public var id: String
    public var visible: Bool
    public var dock: String
    public var order: Int

    public init(id: String, visible: Bool, dock: String, order: Int) {
        self.id = id; self.visible = visible; self.dock = dock; self.order = order
    }
}

public struct WmpLayout: Equatable, Sendable {
    private static let allowedDocks: Set<String> = ["left", "right", "top", "bottom", "center"]
    public let panels: [WmpPanelSpec]

    public init(panels: [WmpPanelSpec]) { self.panels = Self.normalise(panels) }

    public static var `default`: WmpLayout {
        WmpLayout(panels: [
            WmpPanelSpec(id: WmpPanelId.nav, visible: true, dock: "left", order: 0),
            WmpPanelSpec(id: WmpPanelId.main, visible: true, dock: "center", order: 1),
            WmpPanelSpec(id: WmpPanelId.queue, visible: true, dock: "right", order: 2),
            WmpPanelSpec(id: WmpPanelId.meters, visible: false, dock: "bottom", order: 3),
        ])
    }

    public var isDefault: Bool { panels == Self.default.panels }

    public func get(_ id: String) -> WmpPanelSpec {
        panels.first(where: { $0.id == id }) ?? Self.default.panels.first(where: { $0.id == id })!
    }

    public func toggle(_ id: String, visible: Bool) -> WmpLayout {
        WmpLayout(panels: panels.map { $0.id == id ? WmpPanelSpec(id: $0.id, visible: id == WmpPanelId.main || visible, dock: $0.dock, order: $0.order) : $0 })
    }

    public func setDock(_ id: String, dock: String) -> WmpLayout {
        guard id != WmpPanelId.main else { return self }
        let d = Self.allowedDocks.contains(dock) ? dock : "bottom"
        return WmpLayout(panels: panels.map { $0.id == id ? WmpPanelSpec(id: $0.id, visible: $0.visible, dock: d, order: $0.order) : $0 })
    }

    public func move(_ id: String, delta: Int) -> WmpLayout {
        var list = panels.sorted { $0.order < $1.order }
        guard let i = list.firstIndex(where: { $0.id == id }) else { return self }
        let j = min(list.count - 1, max(0, i + delta))
        if i == j { return self }
        let item = list.remove(at: i)
        list.insert(item, at: j)
        return WmpLayout(panels: list.enumerated().map { WmpPanelSpec(id: $0.element.id, visible: $0.element.visible, dock: $0.element.dock, order: $0.offset) })
    }

    public func write() -> String {
        guard let data = try? JSONEncoder().encode(panels), let str = String(data: data, encoding: .utf8) else { return "[]" }
        return str
    }

    public static func parse(_ json: String?) -> WmpLayout {
        guard let json, !json.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              let data = json.data(using: .utf8),
              let parsed = try? JSONDecoder().decode([WmpPanelSpec].self, from: data),
              !parsed.isEmpty else { return .default }
        return WmpLayout(panels: parsed)
    }

    private static func normalise(_ source: [WmpPanelSpec]) -> [WmpPanelSpec] {
        let defaults: [String: WmpPanelSpec] = [
            WmpPanelId.nav: WmpPanelSpec(id: WmpPanelId.nav, visible: true, dock: "left", order: 0),
            WmpPanelId.main: WmpPanelSpec(id: WmpPanelId.main, visible: true, dock: "center", order: 1),
            WmpPanelId.queue: WmpPanelSpec(id: WmpPanelId.queue, visible: true, dock: "right", order: 2),
            WmpPanelId.meters: WmpPanelSpec(id: WmpPanelId.meters, visible: false, dock: "bottom", order: 3),
        ]
        var kept: [WmpPanelSpec] = []
        var seen: Set<String> = []
        for p in source.sorted(by: { $0.order < $1.order }) {
            guard let def = defaults[p.id], seen.insert(p.id).inserted else { continue }
            let isMain = p.id == WmpPanelId.main
            let dock = isMain ? "center" : (allowedDocks.contains(p.dock) ? p.dock : def.dock)
            kept.append(WmpPanelSpec(id: p.id, visible: isMain || p.visible, dock: dock, order: kept.count))
        }
        for id in WmpPanelId.all where seen.insert(id).inserted {
            let def = defaults[id]!
            kept.append(WmpPanelSpec(id: def.id, visible: def.visible, dock: def.dock, order: kept.count))
        }
        return kept
    }
}

public struct LookPrefs: Codable, Equatable, Sendable {
    public var coverColor: Bool
    public var backgroundPath: String
    public var backgroundOpacity: Double
    public var backgroundBlur: Double
    public var customFont: String
    public var darkMode: Bool
    public var immersiveMode: Bool
    public var lowSpecMode: Bool

    public init(
        coverColor: Bool = false, backgroundPath: String = "", backgroundOpacity: Double = 0.28,
        backgroundBlur: Double = 12, customFont: String = "", darkMode: Bool = false,
        immersiveMode: Bool = false, lowSpecMode: Bool = false
    ) {
        self.coverColor = coverColor; self.backgroundPath = backgroundPath; self.backgroundOpacity = backgroundOpacity
        self.backgroundBlur = backgroundBlur; self.customFont = customFont; self.darkMode = darkMode
        self.immersiveMode = immersiveMode; self.lowSpecMode = lowSpecMode
    }

    public var isDefault: Bool {
        !coverColor && backgroundPath.isEmpty && customFont.isEmpty && !darkMode && !immersiveMode && !lowSpecMode
    }
}

public struct SongMenuConfig: Codable, Equatable, Sendable {
    public var order: [String]
    public var hidden: [String]

    public init(order: [String] = [], hidden: [String] = []) { self.order = order; self.hidden = hidden }
    public static let `default` = SongMenuConfig()

    public func resolve(_ all: [String]) -> [String] {
        let known = Set(all), hiddenSet = Set(hidden)
        var seen = Set<String>(), result: [String] = []
        for id in order where known.contains(id) && !hiddenSet.contains(id) && seen.insert(id).inserted { result.append(id) }
        for id in all where !hiddenSet.contains(id) && seen.insert(id).inserted { result.append(id) }
        return result
    }

    public func write() -> String {
        guard let data = try? JSONEncoder().encode(self), let str = String(data: data, encoding: .utf8) else { return "{}" }
        return str
    }

    public static func parse(_ json: String?) -> SongMenuConfig {
        guard let json, let data = json.data(using: .utf8), let cfg = try? JSONDecoder().decode(SongMenuConfig.self, from: data) else { return .default }
        return cfg
    }
}

public enum HeadsetAction: String, Codable, CaseIterable, Sendable {
    case playPause, next, previous, toggleFavorite, seekForward10, seekBack10, volumeUp, volumeDown, addBookmark, toggleSing, none
}

public enum HeadsetTap: Sendable { case single, double, triple, longPress }

public struct HeadsetButtons: Codable, Equatable, Sendable {
    public var single: HeadsetAction
    public var double: HeadsetAction
    public var triple: HeadsetAction
    public var longPress: HeadsetAction

    public init(single: HeadsetAction = .playPause, double: HeadsetAction = .next, triple: HeadsetAction = .previous, longPress: HeadsetAction = .none) {
        self.single = single; self.double = double; self.triple = triple; self.longPress = longPress
    }
}

public final class HeadsetTapDetector {
    public static let multiTapWindowMs: Int64 = 380
    public static let longPressMs: Int64 = 600
    private var isDown = false, longFired = false
    private var downAt: Int64 = 0, lastUpAt: Int64 = 0
    private var pending = 0

    public init() {}

    public func down(atMs: Int64) -> HeadsetTap? {
        isDown = true; longFired = false; downAt = atMs
        return nil
    }

    public func up(atMs: Int64) -> HeadsetTap? {
        guard isDown else { return nil }
        isDown = false
        if longFired { return nil }
        if atMs - downAt >= Self.longPressMs { pending = 0; return .longPress }
        pending += 1; lastUpAt = atMs
        if pending >= 3 { pending = 0; return .triple }
        return nil
    }

    public func tick(atMs: Int64) -> HeadsetTap? {
        if isDown && !longFired && atMs - downAt >= Self.longPressMs {
            longFired = true; pending = 0; return .longPress
        }
        if !isDown && pending > 0 && atMs - lastUpAt >= Self.multiTapWindowMs {
            let taps = pending; pending = 0
            return taps >= 3 ? .triple : (taps == 2 ? .double : .single)
        }
        return nil
    }
}

public struct CommandEntry: Identifiable, Sendable {
    public let id: String
    public let titleZh: String
    public let titleEn: String
    public let categoryZh: String
    public let categoryEn: String
    public let keywords: String
    public let shortcut: String

    public init(id: String, titleZh: String, titleEn: String, categoryZh: String, categoryEn: String, keywords: String = "", shortcut: String = "") {
        self.id = id; self.titleZh = titleZh; self.titleEn = titleEn
        self.categoryZh = categoryZh; self.categoryEn = categoryEn; self.keywords = keywords; self.shortcut = shortcut
    }
}

public enum CommandSearch {
    public static func rank(_ entries: [CommandEntry], query: String?) -> [CommandEntry] {
        let q = (query ?? "").trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if q.isEmpty { return entries }
        let tokens = q.split(separator: " ").map(String.init)
        var scored: [(Int, Int, CommandEntry)] = []
        for (i, e) in entries.enumerated() {
            var total = 0, allMatch = true
            for tok in tokens {
                let s = score(e, tok)
                if s <= 0 { allMatch = false; break }
                total += s
            }
            if allMatch { scored.append((total, i, e)) }
        }
        return scored.sorted { $0.0 != $1.0 ? $0.0 > $1.0 : $0.1 < $1.1 }.map(\.2)
    }

    private static func score(_ e: CommandEntry, _ tok: String) -> Int {
        let zh = e.titleZh.lowercased(), en = e.titleEn.lowercased()
        if en == tok || zh == tok { return 100 }
        if en.hasPrefix(tok) || zh.hasPrefix(tok) { return 80 }
        if en.contains(tok) || zh.contains(tok) { return 60 }
        let seps = CharacterSet(charactersIn: " -_&/")
        let initials = en.components(separatedBy: seps).compactMap(\.first).map(String.init).joined()
        if initials.contains(tok) { return 50 }
        if e.keywords.lowercased().contains(tok) { return 40 }
        if e.categoryZh.lowercased().contains(tok) || e.categoryEn.lowercased().contains(tok) { return 25 }
        return 0
    }
}
