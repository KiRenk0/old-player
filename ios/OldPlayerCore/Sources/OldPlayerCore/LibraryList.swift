import Foundation

/// One line of a filter column. The key is nil for "all".
public struct FilterValue: Identifiable, Sendable {
    public let key: String?
    public let title: String
    public let count: Int

    public var id: String { key.map { "=" + $0 } ?? "all" }
}

public struct FilterColumn: Identifiable, Sendable {
    public let facet: Facet
    public let values: [FilterValue]
    public let chosen: Set<String>

    public var id: String { facet.rawValue }

    public func isChosen(_ value: FilterValue) -> Bool {
        if let key = value.key { return chosen.contains(key) }
        return chosen.isEmpty
    }
}

/// Songs under one heading. `start` is where they begin in the whole list; the title is nil when nothing is grouped.
public struct SongBlock: Identifiable, Sendable {
    public let start: Int
    public let title: String?
    public let tracks: [Track]

    public var id: Int { start }
}

/// Filters and groups for a list of songs, without the screen.
public enum LibraryList {
    /// Each column lists what the columns before it leave. A choice that is not there at the moment is passed over, not forgotten.
    public static func filter(_ all: [Track], by facets: [Facet], chosen: [Facet: Set<String>], rules: LibraryRules) -> (tracks: [Track], columns: [FilterColumn]) {
        var left = all
        var columns: [FilterColumn] = []
        for facet in facets {
            let groups = LibraryViews.group(left, by: facet, rules: rules)
            let keys = Set(groups.map { $0.key.lowercased() })
            let on = (chosen[facet] ?? []).intersection(keys)
            var values = [FilterValue(key: nil, title: Tr("全部（\(groups.count)）", "All (\(groups.count))"), count: left.count)]
            for g in groups { values.append(FilterValue(key: g.key.lowercased(), title: facet.title(of: g.key), count: g.tracks.count)) }
            columns.append(FilterColumn(facet: facet, values: values, chosen: on))
            if !on.isEmpty { left = LibraryViews.narrow(left, to: [facet: on], rules: rules) }
        }
        return (left, columns)
    }

    /// A tap picks one value and a second tap lets go; `adding` adds to what is picked or takes it away.
    public static func choose(_ value: FilterValue, in column: FilterColumn, adding: Bool) -> Set<String> {
        guard let key = value.key else { return [] }
        if adding { return column.chosen.contains(key) ? column.chosen.subtracting([key]) : column.chosen.union([key]) }
        return column.chosen == [key] ? [] : [key]
    }

    /// Brings the songs of a group together, so that they play in the order they are shown.
    public static func blocks(_ songs: [Track], by format: TitleFormat?) -> [SongBlock] {
        guard let format else { return songs.isEmpty ? [] : [SongBlock(start: 0, title: nil, tracks: songs)] }
        var order: [String] = []
        var groups: [String: [Track]] = [:]
        for t in songs {
            let name = format.apply(t)
            if groups[name] == nil { order.append(name) }
            groups[name, default: []].append(t)
        }
        var start = 0
        return order.map { name in
            let own = groups[name] ?? []
            defer { start += own.count }
            return SongBlock(start: start, title: name.isEmpty ? Tr("（无）", "(none)") : name, tracks: own)
        }
    }
}
