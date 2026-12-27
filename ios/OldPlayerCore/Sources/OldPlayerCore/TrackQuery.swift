import Foundation

/// A search with conditions, such as `artist IS Queen AND NOT %rating% LESS 4 SORT BY %date%`. Keywords are in capitals. Text
/// that names no field is an ordinary search and is left to the caller. The same language as `TrackQuery.cs` / `TrackQuery.kt`.
public final class TrackQuery {
    fileprivate typealias Test = (Track, Int64) -> Bool

    private let test: Test
    private let sort: TitleFormat?
    private let descending: Bool
    private let scene: FormatScene

    fileprivate init(test: @escaping Test, sort: TitleFormat?, descending: Bool, scene: FormatScene) {
        self.test = test
        self.sort = sort
        self.descending = descending
        self.scene = scene
    }

    public static func now() -> Int64 { Int64(Date().timeIntervalSince1970 * 1000.0) }

    public var sorts: Bool { sort != nil }
    public func matches(_ t: Track, nowMs: Int64 = TrackQuery.now()) -> Bool { test(t, nowMs) }

    /// The matching songs, in the order the search asks for or else as they came.
    public func apply(_ tracks: [Track], nowMs: Int64 = TrackQuery.now()) -> [Track] {
        let hits = tracks.filter { test($0, nowMs) }
        guard let sort else { return hits }
        return Self.sort(hits, by: sort, descending: descending, scene: scene)
    }

    /// Numbers come before text, and songs without a value come last whichever way it runs.
    public static func sort(_ tracks: [Track], by format: TitleFormat, descending: Bool, scene: FormatScene = .plain) -> [Track] {
        struct Key {
            let place: Int
            let group: Int
            let number: Double
            let text: String
        }
        let keys: [Key] = tracks.enumerated().map { place, t in
            guard let text = format.find(t, scene: scene) else { return Key(place: place, group: 2, number: 0, text: "") }
            if let n = number(text, whole: true) { return Key(place: place, group: 0, number: n, text: text.lowercased()) }
            return Key(place: place, group: 1, number: 0, text: text.lowercased())
        }
        return keys.sorted { a, b in
            if a.group != b.group {
                if a.group == 2 || b.group == 2 { return b.group == 2 }
                return descending ? a.group > b.group : a.group < b.group
            }
            if a.number != b.number { return descending ? a.number > b.number : a.number < b.number }
            if a.text != b.text { return descending ? a.text > b.text : a.text < b.text }
            return a.place < b.place
        }.map { tracks[$0.place] }
    }

    /// Names of the extra tags that occur, so that they can be searched without percent signs.
    public static func names(in tracks: [Track]) -> Set<String> {
        var names: Set<String> = []
        for t in tracks where t.tags.count > 0 { for name in t.tags.asDictionary.keys { names.insert(name.lowercased()) } }
        return names
    }

    public enum Parsed {
        /// Ordinary words.
        case plain
        case query(TrackQuery)
        /// A search that is not finished or makes no sense, with a message for the user.
        case failed(String)
    }

    public static func parse(_ text: String, tagNames: Set<String> = [], scene: FormatScene = .plain) -> Parsed {
        let reader = Reader(text, tagNames, scene)
        if !reader.isQuery { return .plain }
        do {
            return .query(try reader.all())
        } catch {
            return .failed((error as? PatternError)?.message ?? error.localizedDescription)
        }
    }

    /// For places that always hold a search: ordinary words look in every field, and one that makes no sense finds nothing.
    public static func find(_ text: String, in tracks: [Track], nowMs: Int64 = TrackQuery.now(), scene: FormatScene = .plain) -> (tracks: [Track], sorted: Bool) {
        let words = text.trimmingCharacters(in: .whitespacesAndNewlines)
        if words.isEmpty { return (tracks, false) }
        switch parse(text, tagNames: names(in: tracks), scene: scene) {
        case .query(let q): return (q.apply(tracks, nowMs: nowMs), q.sorts)
        case .failed: return ([], false)
        case .plain: return (tracks.filter { anywhere($0, words) }, false)
        }
    }

    fileprivate static func has(_ text: String?, _ part: String) -> Bool {
        guard let text else { return false }
        return part.isEmpty || text.range(of: part, options: .caseInsensitive) != nil
    }
    fileprivate static func same(_ a: String, _ b: String) -> Bool {
        a.trimmingCharacters(in: .whitespacesAndNewlines).caseInsensitiveCompare(b) == .orderedSame
    }
    public static func anywhere(_ t: Track, _ part: String) -> Bool {
        has(t.title, part) || has(t.artist, part) || has(t.album, part) || has(t.albumArtist, part) || has(t.genre, part) || has(t.composer, part)
            || (t.tags.count > 0 && t.tags.asDictionary.values.contains { has($0, part) })
    }

    /// Reads "12", "-3.5" and "4:05" (as seconds). Unless the whole text must be a number, whatever follows is ignored.
    static func number(_ text: String, whole: Bool) -> Double? {
        let s = Array(text.trimmingCharacters(in: CharacterSet(charactersIn: " ")).unicodeScalars)
        func digit(_ i: Int) -> Double? { i < s.count && TitleFormat.isDigit(s[i]) ? Double(s[i].value - 48) : nil }
        let negative = s.first == "-"
        var i = negative ? 1 : 0
        let from = i
        var n = 0.0
        while let d = digit(i) { n = n * 10 + d; i += 1 }
        if i == from { return nil }
        while i < s.count, s[i] == ":", let tens = digit(i + 1), let ones = digit(i + 2) { n = n * 60 + tens * 10 + ones; i += 3 }
        if i < s.count, s[i] == ".", digit(i + 1) != nil {
            i += 1
            var place = 0.1
            while let d = digit(i) { n += d * place; place /= 10; i += 1 }
        }
        if whole && i < s.count { return nil }
        return negative ? -n : n
    }

    /// The stretch of time meant by "2010", "2010-05", "2010-05-03" or a day with a time, up to but not including the second moment.
    static func span(_ text: String, zone: TimeZone) -> (from: Int64, to: Int64)? {
        let parts = text.trimmingCharacters(in: .whitespacesAndNewlines).split(omittingEmptySubsequences: false, whereSeparator: { "- :T".contains($0) }).map(String.init)
        guard parts.count <= 6, parts[0].count == 4 else { return nil }
        var n = [1, 1, 1, 0, 0, 0]
        for (i, p) in parts.enumerated() {
            guard !p.isEmpty, p.count <= 4, TitleFormat.allDigits(p), let v = Int(p) else { return nil }
            n[i] = v
        }
        guard (1...9998).contains(n[0]), (1...12).contains(n[1]), n[2] >= 1, n[3] <= 23, n[4] <= 59, n[5] <= 59 else { return nil }
        let leap = (n[0] % 4 == 0 && n[0] % 100 != 0) || n[0] % 400 == 0
        let days = [31, leap ? 29 : 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31]
        guard n[2] <= days[n[1] - 1] else { return nil }
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = zone
        let units: [Calendar.Component] = [.year, .month, .day, .hour, .minute, .second]
        guard let from = calendar.date(from: DateComponents(year: n[0], month: n[1], day: n[2], hour: n[3], minute: n[4], second: n[5])),
              let to = calendar.date(byAdding: units[parts.count - 1], value: 1, to: from) else { return nil }
        func ms(_ d: Date) -> Int64 { Int64((d.timeIntervalSince1970 * 1000.0).rounded()) }
        return (ms(from), ms(to))
    }

    // MARK: - Reading

    private enum Kind { case word, quoted, field, open, close }
    private struct Token: Equatable {
        let kind: Kind
        let text: String
    }

    private struct Getter {
        let get: (Track) -> String?
        let time: String?
        let zeroWhenMissing: Bool
    }

    private final class Reader {
        private static let operators: Set<String> = ["HAS", "IS", "GREATER", "LESS", "EQUAL", "PRESENT", "MISSING", "BEFORE", "AFTER", "SINCE", "DURING"]
        private static let units: [String: Double] = [
            "SECOND": 1000, "MINUTE": 60_000, "HOUR": 3_600_000, "DAY": 86_400_000, "WEEK": 604_800_000, "MONTH": 2_592_000_000, "YEAR": 31_536_000_000
        ]

        private var tokens: [Token] = []
        private let tagNames: Set<String>
        private let scene: FormatScene
        private let zone: TimeZone
        private var at = 0
        private(set) var isQuery = false

        init(_ text: String, _ tagNames: Set<String>, _ scene: FormatScene) {
            self.tagNames = tagNames
            self.scene = scene
            self.zone = scene.zone ?? .current
            let s = Array(text)
            var i = 0
            while i < s.count {
                let c = s[i]
                if c.isWhitespace { i += 1; continue }
                if c == "(" || c == ")" {
                    tokens.append(Token(kind: c == "(" ? .open : .close, text: String(c)))
                    i += 1
                    continue
                }
                if c == "\"" || c == "%", let end = s[(i + 1)...].firstIndex(of: c) {
                    tokens.append(Token(kind: c == "\"" ? .quoted : .field, text: String(s[(i + 1)..<end])))
                    i = end + 1
                    continue
                }
                let from = i
                while i < s.count, !s[i].isWhitespace, s[i] != "(", s[i] != ")" { i += 1 }
                tokens.append(Token(kind: .word, text: String(s[from..<i])))
            }
            isQuery = looks()
        }

        private func isWord(_ i: Int, _ word: String) -> Bool { i < tokens.count && tokens[i].kind == .word && tokens[i].text == word }
        private func isOperator(_ i: Int) -> Bool { i < tokens.count && tokens[i].kind == .word && Self.operators.contains(tokens[i].text) }
        private func sortAt(_ i: Int) -> Int {
            if !isWord(i, "SORT") { return 0 }
            if isWord(i + 1, "BY") { return 2 }
            return (isWord(i + 1, "ASCENDING") || isWord(i + 1, "DESCENDING")) && isWord(i + 2, "BY") ? 3 : 0
        }
        private func ends(_ i: Int) -> Bool {
            i >= tokens.count || tokens[i].kind == .open || tokens[i].kind == .close || isWord(i, "AND") || isWord(i, "OR") || isWord(i, "NOT") || sortAt(i) > 0
        }
        private func words(_ from: Int, _ to: Int) -> String { tokens[from..<to].map { $0.text }.joined(separator: " ") }
        private func namesField(_ from: Int, _ to: Int) -> Bool {
            if to <= from { return false }
            if to - from == 1 && (tokens[from].kind == .field || tokens[from].kind == .quoted || isWord(from, "*")) { return true }
            guard tokens[from..<to].allSatisfy({ $0.kind == .word }) else { return false }
            let name = words(from, to).lowercased()
            return TitleFields.isKnown(name) || tagNames.contains(name)
        }

        private func looks() -> Bool {
            var start = 0
            for i in tokens.indices {
                let skip = sortAt(i)
                if skip > 0 && i + skip < tokens.count { return true }
                if ends(i) { start = i + 1 } else if isOperator(i) && namesField(start, i) { return true }
            }
            return false
        }

        func all() throws -> TrackQuery {
            let test: Test
            if tokens.isEmpty || sortAt(0) > 0 { test = { _, _ in true } } else { test = try or() }
            var sort: TitleFormat?
            var descending = false
            let skip = sortAt(at)
            if skip > 0 {
                descending = isWord(at + 1, "DESCENDING")
                at += skip
                sort = try pattern(at, tokens.count)
                at = tokens.count
            }
            if at < tokens.count { throw PatternError(Tr("看不懂“\(tokens[at].text)”", "“\(tokens[at].text)” makes no sense here")) }
            return TrackQuery(test: test, sort: sort, descending: descending, scene: scene)
        }

        private func or() throws -> Test {
            var left = try and()
            while isWord(at, "OR") {
                at += 1
                let a = left
                let b = try and()
                left = { t, now in a(t, now) || b(t, now) }
            }
            return left
        }

        private func and() throws -> Test {
            var left = try not()
            while isWord(at, "AND") {
                at += 1
                let a = left
                let b = try not()
                left = { t, now in a(t, now) && b(t, now) }
            }
            return left
        }

        private func not() throws -> Test {
            if isWord(at, "NOT") {
                at += 1
                let inner = try not()
                return { t, now in !inner(t, now) }
            }
            if at < tokens.count && tokens[at].kind == .open {
                at += 1
                let inner = try or()
                if at >= tokens.count || tokens[at].kind != .close { throw PatternError(Tr("缺少“)”", "Missing “)”")) }
                at += 1
                return inner
            }
            return try term()
        }

        private func term() throws -> Test {
            let from = at
            while !ends(at) && !isOperator(at) { at += 1 }
            if !isOperator(at) || at == from {
                while !ends(at) { at += 1 }
                if at == from { throw PatternError(Tr("缺少条件", "A condition is missing")) }
                let part = words(from, at)
                if part == "ALL" { return { _, _ in true } }
                return { t, _ in TrackQuery.anywhere(t, part) }
            }
            let to = at
            let op = tokens[at].text
            at += 1
            let field = try getter(from, to)
            let get = field.get
            if op == "PRESENT" { return { t, _ in get(t) != nil } }
            if op == "MISSING" { return { t, _ in get(t) == nil } }

            let start = at
            while !ends(at) { at += 1 }
            if start == at { throw PatternError(Tr("\(op) 后面缺少内容", "Something is missing after \(op)")) }
            let value = words(start, at)
            switch op {
            case "HAS":
                if isWord(from, "*") && to - from == 1 { return { t, _ in TrackQuery.anywhere(t, value) } }
                return { t, _ in TrackQuery.has(get(t), value) }
            case "IS":
                return { t, _ in
                    guard let v = get(t) else { return false }
                    return TrackQuery.same(v, value) || v.components(separatedBy: " / ").contains { TrackQuery.same($0, value) }
                }
            case "GREATER", "LESS", "EQUAL":
                guard let than = TrackQuery.number(value, whole: true) else { throw PatternError(Tr("“\(value)”不是数字", "“\(value)” is not a number")) }
                let zero = field.zeroWhenMissing
                return { t, _ in
                    let read: Double?
                    if let v = get(t) { read = TrackQuery.number(v, whole: false) } else { read = zero ? 0 : nil }
                    guard let n = read else { return false }
                    return op == "GREATER" ? n > than : op == "LESS" ? n < than : abs(n - than) < 1e-6
                }
            default:
                break
            }
            let zone = self.zone
            let time = field.time
            let moment: (Track) -> Int64? = { t in
                if let time { return TitleFields.timeOf(t, time) }
                guard let v = get(t) else { return nil }
                return TrackQuery.span(v, zone: zone)?.from
            }
            if op == "DURING" && isWord(start, "LAST") { return try last(start + 1, moment) }
            guard let span = TrackQuery.span(value, zone: zone) else {
                throw PatternError(Tr("“\(value)”不是日期，应当像 2024-05-31 这样写", "“\(value)” is not a date; write it like 2024-05-31"))
            }
            switch op {
            case "BEFORE": return { t, _ in moment(t).map { $0 < span.from } ?? false }
            case "AFTER": return { t, _ in moment(t).map { $0 >= span.to } ?? false }
            case "SINCE": return { t, _ in moment(t).map { $0 >= span.from } ?? false }
            default: return { t, _ in moment(t).map { $0 >= span.from && $0 < span.to } ?? false }
            }
        }

        private func last(_ from: Int, _ moment: @escaping (Track) -> Int64?) throws -> Test {
            let parts = tokens[from..<at].map { $0.text }
            let count: Double? = parts.count == 2 ? TrackQuery.number(parts[0], whole: true) : parts.count == 1 ? 1 : nil
            var name = parts.last ?? ""
            while name.hasSuffix("S") { name.removeLast() }
            guard let count, let unit = Self.units[name] else { throw PatternError(Tr("LAST 后面应当像 2 WEEKS 这样写", "Write LAST like LAST 2 WEEKS")) }
            let length = Int64(min(count * unit, 1e17))
            return { t, now in moment(t).map { $0 >= now - length } ?? false }
        }

        /// A bare name asks for the stored tag, percent signs and quotes for what a pattern would show.
        private func getter(_ from: Int, _ to: Int) throws -> Getter {
            let name = words(from, to).trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
            let scene = self.scene
            if tokens[from].kind == .quoted && to - from == 1 && !TitleFields.isKnown(name) {
                let format = try pattern(from, to)
                // Text a function chose, as in $if(%x%,new,old), counts as there although it is not itself a field.
                let computes = words(from, to).contains("$")
                return Getter(get: { t in
                    if let v = format.find(t, scene: scene) { return v }
                    if !computes { return nil }
                    let text = format.apply(t, scene: scene)
                    return text.isEmpty || text == "?" ? nil : text
                }, time: nil, zeroWhenMissing: false)
            }
            let time = TitleFields.isTime(name) ? name : nil
            let zero = name == "play_count" || name == "skip_count" || name == "rating"
            if tokens[from].kind == .field {
                return Getter(get: { t in TitleFields.find(t, name, scene) }, time: time, zeroWhenMissing: zero)
            }
            return Getter(get: { t in TitleFields.raw(t, name, zone: scene.zone) }, time: time, zeroWhenMissing: zero)
        }

        private func pattern(_ from: Int, _ to: Int) throws -> TitleFormat {
            if from >= to { throw PatternError(Tr("缺少排序依据", "What to sort by is missing")) }
            let text = words(from, to)
            if tokens[from].kind == .quoted { return try TitleFormat.parse(TitleFormat.isPattern(text) ? text : "%\(text)%") }
            if tokens[from..<to].allSatisfy({ $0.kind == .word }) { return try TitleFormat.parse("%\(text)%") }
            return try TitleFormat.parse(tokens[from..<to].map { $0.kind == .field ? "%\($0.text)%" : $0.text }.joined(separator: " "))
        }
    }
}
