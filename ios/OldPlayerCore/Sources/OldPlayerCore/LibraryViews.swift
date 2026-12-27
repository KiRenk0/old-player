import Foundation

/// How the listener wants the library shown. It only hides and groups: ratings and play counts of hidden songs stay.
/// The same as `LibraryViews.cs` / `LibraryViews.kt`.
public struct LibraryRules: Codable, Equatable, Sendable {
    public static let none = LibraryRules()
    /// Offered when splitting is switched on.
    public static let usualSeparators = [" / ", ";", "、", "&", "feat.", "ft."]

    /// What stands between two artists, such as "&" or "feat.". Names are left whole when empty.
    public var artistSeparators: [String]
    /// Names that hold a separator but are one artist, such as "Simon & Garfunkel".
    public var artistExceptions: [String]
    /// Whether "Rock / Pop" is listed under both.
    public var splitGenres: Bool
    public var excludedFolders: [String]
    /// Songs shorter than this are not shown; 0 shows all.
    public var shortestSeconds: Int

    public init(artistSeparators: [String] = [], artistExceptions: [String] = [], splitGenres: Bool = false, excludedFolders: [String] = [], shortestSeconds: Int = 0) {
        self.artistSeparators = artistSeparators
        self.artistExceptions = artistExceptions
        self.splitGenres = splitGenres
        self.excludedFolders = excludedFolders
        self.shortestSeconds = shortestSeconds
    }

    public func shows(_ t: Track) -> Bool {
        !(t.durationMs > 0 && t.durationMs < Int64(shortestSeconds) * 1000) && !excludes(t.uri)
    }

    public func excludes(_ uri: String) -> Bool {
        if excludedFolders.isEmpty { return false }
        let path = LibraryViews.path(of: uri).lowercased()
        return excludedFolders.contains { f in
            var folder = f.replacingOccurrences(of: "\\", with: "/").lowercased()
            while folder.hasSuffix("/") { folder.removeLast() }
            return !folder.isEmpty && path.hasPrefix(folder + "/")
        }
    }

    /// The artists named in one tag, in order and without repeats.
    public func split(_ names: String) -> [String] {
        let whole = names.isEmpty ? [] : [names]
        if artistSeparators.isEmpty { return whole }
        let text = Array(names)
        let exceptions = artistExceptions.map { Array($0) }
        let separators = artistSeparators.map { Array($0) }
        var parts: [String] = []
        func add(_ range: Range<Int>) {
            var part = text[range]
            while part.first == " " { part.removeFirst() }
            // "A (feat. B)" leaves half a pair of brackets on each side.
            while let last = part.last, last == " " || last == "(" || last == "[" || (last == ")" && !part.contains("(")) || (last == "]" && !part.contains("[")) { part.removeLast() }
            let name = String(part)
            if !name.isEmpty && !parts.contains(where: { $0.lowercased() == name.lowercased() }) { parts.append(name) }
        }
        var start = 0
        var i = 0
        while i < text.count {
            let one = Self.longest(in: text, at: i, of: exceptions)
            if one > 0 { i += one; continue }
            let gap = Self.longest(in: text, at: i, of: separators)
            if gap > 0 { add(start..<i); i += gap; start = i; continue }
            i += 1
        }
        add(start..<text.count)
        return parts.isEmpty ? whole : parts
    }

    /// Words only count where a word begins and ends: "ft" must not cut "Daft Punk".
    private static func longest(in s: [Character], at: Int, of words: [[Character]]) -> Int {
        func inWord(_ c: Character) -> Bool { c.isLetter || c.isNumber }
        var longest = 0
        for w in words {
            let end = at + w.count
            guard w.count > longest, end <= s.count, String(s[at..<end]).lowercased() == String(w).lowercased() else { continue }
            if inWord(w[0]) && at > 0 && inWord(s[at - 1]) { continue }
            if inWord(w[w.count - 1]) && end < s.count && inWord(s[end]) { continue }
            longest = w.count
        }
        return longest
    }
}

public enum Facet: String, CaseIterable, Codable, Sendable {
    case artist = "Artist", albumArtist = "AlbumArtist", album = "Album", genre = "Genre", composer = "Composer", year = "Year", decade = "Decade", format = "Format"

    public var title: String {
        switch self {
        case .artist: return Tr("艺术家", "Artist")
        case .albumArtist: return Tr("专辑艺术家", "Album artist")
        case .album: return Tr("专辑", "Album")
        case .genre: return Tr("流派", "Genre")
        case .composer: return Tr("作曲", "Composer")
        case .year: return Tr("年份", "Year")
        case .decade: return Tr("年代", "Decade")
        case .format: return Tr("格式", "Format")
        }
    }

    public func title(of key: String) -> String {
        if !key.isEmpty { return self == .decade ? Tr("\(key) 年代", "\(key)s") : key }
        switch self {
        case .artist, .albumArtist: return Tr("未知艺术家", "Unknown artist")
        case .album: return Tr("未知专辑", "Unknown album")
        case .genre: return Tr("未知流派", "Unknown genre")
        case .composer: return Tr("未知作曲", "Unknown composer")
        case .year, .decade: return Tr("未知年份", "Unknown year")
        case .format: return Tr("未知格式", "Unknown format")
        }
    }
}

/// Songs that share a value. The key is empty for songs that have none.
public struct FacetGroup: Sendable {
    public let key: String
    public let tracks: [Track]
}

/// The ways to look at the library. `shared/testdata/views.json` holds the answers all three ports must give.
public enum LibraryViews {
    /// Where a song is, in a form a listener can read. The app's own folder moves with every update, so it is left out.
    public static func path(of uri: String) -> String {
        guard uri.hasPrefix("file://") else { return uri.replacingOccurrences(of: "\\", with: "/") }
        let rest = String(uri.dropFirst(7))
        let path = rest.removingPercentEncoding ?? rest
        if path.contains("/Containers/Data/Application/"), let own = path.range(of: "/Documents/") { return String(path[path.index(after: own.lowerBound)...]) }
        return path
    }

    public static func values(of t: Track, facet: Facet, rules: LibraryRules) -> [String] {
        let owner = t.albumArtist.isEmpty ? t.artist : t.albumArtist
        let values: [String]
        switch facet {
        // Without separators names stay whole and go by the album's artist, as on the other ports.
        case .artist: values = rules.artistSeparators.isEmpty ? [owner] : rules.split(t.artist.isEmpty ? t.albumArtist : t.artist)
        case .albumArtist: values = [owner]
        case .album: values = [t.album]
        case .genre: values = rules.splitGenres ? t.genre.components(separatedBy: " / ").filter { !$0.isEmpty } : [t.genre]
        case .composer: values = rules.split(t.composer)
        case .year: values = [t.year > 0 ? String(t.year) : ""]
        case .decade: values = [t.year > 0 ? String(t.year / 10 * 10) : ""]
        case .format: values = [t.codec]
        }
        return values.isEmpty ? [""] : values
    }

    /// In order of name, songs without a value last. A song with several values is in several groups.
    public static func group(_ tracks: [Track], by facet: Facet, rules: LibraryRules) -> [FacetGroup] {
        var names: [String: String] = [:]
        var songs: [String: [Track]] = [:]
        for t in tracks {
            for value in values(of: t, facet: facet, rules: rules) {
                let key = value.lowercased()
                if names[key] == nil { names[key] = value }
                songs[key, default: []].append(t)
            }
        }
        return names.map { FacetGroup(key: $0.value, tracks: songs[$0.key] ?? []) }.sorted { a, b in
            if a.key.isEmpty != b.key.isEmpty { return b.key.isEmpty }
            return a.key.localizedStandardCompare(b.key) == .orderedAscending
        }
    }

    /// Songs that have one of the chosen values in every facet where something is chosen.
    public static func narrow(_ tracks: [Track], to chosen: [Facet: Set<String>], rules: LibraryRules) -> [Track] {
        let wanted = chosen.filter { !$0.value.isEmpty }.mapValues { Set($0.map { $0.lowercased() }) }
        return tracks.filter { t in
            wanted.allSatisfy { facet, keys in values(of: t, facet: facet, rules: rules).contains { keys.contains($0.lowercased()) } }
        }
    }
}

/// A folder with songs somewhere below it.
public final class FolderNode {
    public private(set) var name: String
    public let path: String
    public private(set) var folders: [FolderNode] = []
    public private(set) var tracks: [Track] = []
    public var allTracks: [Track] { folders.flatMap { $0.allTracks } + tracks }

    private init(name: String, path: String) {
        self.name = name
        self.path = path
    }

    /// The top holds no name; folders above the first one that matters are folded into its name.
    public static func tree(_ tracks: [Track]) -> FolderNode {
        let top = FolderNode(name: "", path: "")
        for t in tracks {
            let path = LibraryViews.path(of: t.uri)
            // The server's id belongs to the first step of src://id/…
            let head = path.hasPrefix("src://") ? "src://" : path.hasPrefix("/") ? "/" : ""
            var at = top
            for (i, step) in path.dropFirst(head.count).components(separatedBy: "/").dropLast().enumerated() {
                let name = i == 0 ? head + step : step
                if let next = at.folders.first(where: { $0.name.lowercased() == name.lowercased() }) {
                    at = next
                } else {
                    let next = FolderNode(name: name, path: i == 0 ? name : at.path + "/" + name)
                    at.folders.append(next)
                    at = next
                }
            }
            at.tracks.append(t)
        }
        top.folders = top.folders.map { $0.folded() }
        top.sort()
        return top
    }

    private func folded() -> FolderNode {
        var at = self
        var whole = name
        while at.tracks.isEmpty && at.folders.count == 1 {
            at = at.folders[0]
            whole += "/" + at.name
        }
        at.name = whole
        return at
    }

    private func sort() {
        folders.sort { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        folders.forEach { $0.sort() }
    }
}
