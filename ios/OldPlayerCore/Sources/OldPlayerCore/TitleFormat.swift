import Foundation

/// What a pattern may look at besides the song itself. `extra` holds fields only the caller knows, such as the place in a
/// list; they win over the song's.
public struct FormatScene: Sendable {
    public var zone: TimeZone?
    public var extra: [String: String]
    /// A slash in an artist's name must not create a folder.
    public var names: Bool

    public init(zone: TimeZone? = nil, extra: [String: String] = [:], names: Bool = false) {
        self.zone = zone
        self.extra = extra
        self.names = names
    }

    fileprivate func field(_ name: String, _ value: String) -> String {
        guard names, name != "path", name != "__path" else { return value }
        return value.replacingOccurrences(of: " / ", with: ", ").replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "\\", with: "_")
    }

    public static let plain = FormatScene()
}

/// A pattern or a search that cannot be understood, with a message for the user.
public struct PatternError: Error, LocalizedError {
    public let message: String
    public init(_ message: String) { self.message = message }
    public var errorDescription: String? { message }
}

/// Builds text from a song: `%field%`, `[shown only if a field inside exists]`, `$function(a,b)` and `'plain text'`. The same
/// language as `TitleFormat.cs` / `TitleFormat.kt`; `shared/testdata/query.json` keeps all three honest. Characters are
/// counted as code points.
public final class TitleFormat {
    fileprivate struct Value {
        var text: String
        var found: Bool
        static let nothing = Value(text: "", found: false)
        static let unknown = Value(text: "?", found: false)
    }
    fileprivate final class Run {
        let track: Track
        let scene: FormatScene
        var kept: [String: Value] = [:]
        init(_ track: Track, _ scene: FormatScene) { self.track = track; self.scene = scene }
    }
    fileprivate typealias Node = (Run) -> Value
    fileprivate struct Function {
        let least: Int
        let most: Int
        let call: (Run, [Node]) -> Value
    }

    private let root: Node
    private init(root: @escaping Node) { self.root = root }

    public func apply(_ t: Track, scene: FormatScene = .plain) -> String { root(Run(t, scene)).text }

    /// Nil when no field of the pattern was found.
    public func find(_ t: Track, scene: FormatScene = .plain) -> String? {
        let v = root(Run(t, scene))
        return v.found ? v.text : nil
    }

    /// Whether text uses this language at all, rather than the older {title} marks.
    public static func isPattern(_ text: String) -> Bool { text.contains("%") || text.contains("$") }

    public static func parse(_ text: String) throws -> TitleFormat {
        let reader = Reader(text)
        return TitleFormat(root: try reader.all())
    }

    // MARK: - Reading

    private final class Reader {
        private let s: [Unicode.Scalar]
        private var at = 0

        init(_ text: String) {
            // Line breaks only lay the pattern out, and lines starting with // are remarks.
            var lines: [[Unicode.Scalar]] = [[]]
            for c in text.unicodeScalars where c != "\r" {
                if c == "\n" { lines.append([]) } else { lines[lines.count - 1].append(c) }
            }
            s = lines.filter { !($0.count >= 2 && $0[0] == "/" && $0[1] == "/") }.flatMap { $0 }
        }

        func all() throws -> Node {
            let node = try sequence([])
            if at < s.count { throw PatternError(Tr("多余的“\(s[at])”", "Unexpected “\(s[at])”")) }
            return node
        }

        /// Reads up to one of `ends`. Round brackets inside function arguments may be nested.
        private func sequence(_ ends: [Unicode.Scalar]) throws -> Node {
            var parts: [Node] = []
            var plain = String.UnicodeScalarView()
            var depth = 0
            let inCall = ends.contains(",")
            func close() {
                if plain.isEmpty { return }
                let value = Value(text: String(plain), found: false)
                parts.append({ _ in value })
                plain = String.UnicodeScalarView()
            }
            while at < s.count {
                let c = s[at]
                if depth == 0 && ends.contains(c) { break }
                at += 1
                switch c {
                case "'":
                    if at < s.count && s[at] == "'" { plain.append("'"); at += 1 }
                    else { plain.append(contentsOf: try until("'").unicodeScalars) }
                case "%":
                    close()
                    let name = try until("%").trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
                    parts.append({ run in
                        guard let v = TitleFields.find(run.track, name, run.scene) else { return .unknown }
                        return Value(text: run.scene.field(name, v), found: true)
                    })
                case "[":
                    close()
                    let inner = try sequence(["]"])
                    try expect("]")
                    parts.append({ run in
                        let v = inner(run)
                        return v.found ? v : .nothing
                    })
                case "]":
                    throw PatternError(Tr("多余的“]”", "Unexpected “]”"))
                case "$":
                    close()
                    parts.append(try call())
                default:
                    if inCall && c == "(" { depth += 1 }
                    if inCall && c == ")" { depth -= 1 }
                    plain.append(c)
                }
            }
            close()
            if parts.count == 1 { return parts[0] }
            let all = parts
            return { run in
                var text = ""
                var found = false
                for p in all {
                    let v = p(run)
                    text += v.text
                    found = found || v.found
                }
                return Value(text: text, found: found)
            }
        }

        private func call() throws -> Node {
            var letters = String.UnicodeScalarView()
            while at < s.count, isNamePart(s[at]) { letters.append(s[at]); at += 1 }
            let name = String(letters).lowercased()
            guard let f = TitleFormat.functions[name] else {
                throw PatternError(Tr("没有名为 $\(name) 的函数", "There is no function $\(name)"))
            }
            try expect("(")
            var args: [Node] = []
            if at < s.count && s[at] == ")" {
                at += 1
            } else {
                while true {
                    args.append(try sequence([",", ")"]))
                    if at >= s.count { throw PatternError(Tr("缺少“)”", "Missing “)”")) }
                    let c = s[at]
                    at += 1
                    if c == ")" { break }
                }
            }
            if args.count < f.least || args.count > f.most {
                throw PatternError(Tr("$\(name) 的参数个数不对", "Wrong number of arguments for $\(name)"))
            }
            let fixed = args
            return { run in f.call(run, fixed) }
        }

        private func isNamePart(_ c: Unicode.Scalar) -> Bool {
            (c >= "a" && c <= "z") || (c >= "A" && c <= "Z") || (c >= "0" && c <= "9") || c == "_"
        }

        private func until(_ end: Unicode.Scalar) throws -> String {
            var text = String.UnicodeScalarView()
            while at < s.count {
                let c = s[at]
                at += 1
                if c == end { return String(text) }
                text.append(c)
            }
            throw PatternError(Tr("缺少“\(end)”", "Missing “\(end)”"))
        }

        private func expect(_ c: Unicode.Scalar) throws {
            if at >= s.count || s[at] != c { throw PatternError(Tr("缺少“\(c)”", "Missing “\(c)”")) }
            at += 1
        }
    }

    // MARK: - Functions

    private static let many = 64
    private static let longestText = 10_000
    private static let functions: [String: Function] = build()

    private static func build() -> [String: Function] {
        var all: [String: Function] = [:]
        func add(_ name: String, _ least: Int, _ most: Int, _ f: @escaping (Run, [Node]) -> Value) {
            all[name] = Function(least: least, most: most, call: f)
        }
        // Text in, text out; whether a field was found follows the first argument.
        func text(_ name: String, _ least: Int, _ most: Int, _ f: @escaping ([String]) -> String) {
            add(name, least, most) { run, a in
                let values = a.map { $0(run) }
                return Value(text: f(values.map { $0.text }), found: values.first?.found ?? false)
            }
        }
        func number(_ name: String, _ f: @escaping (Int64, Int64) -> Int64) {
            add(name, 2, many) { run, a in
                let values = a.map { $0(run) }
                var n = int(values[0].text)
                for v in values.dropFirst() { n = f(n, int(v.text)) }
                return Value(text: String(n), found: values.contains { $0.found })
            }
        }
        func test(_ name: String, _ least: Int, _ most: Int, _ f: @escaping ([Value]) -> Bool) {
            add(name, least, most) { run, a in Value(text: "", found: f(a.map { $0(run) })) }
        }
        func orNothing(_ a: [Node], _ i: Int, _ run: Run) -> Value { i < a.count ? a[i](run) : .nothing }

        // choosing
        add("if", 2, 3) { run, a in a[0](run).found ? a[1](run) : orNothing(a, 2, run) }
        add("if2", 2, 2) { run, a in
            let v = a[0](run)
            return v.found ? v : a[1](run)
        }
        add("if3", 1, many) { run, a in
            for n in a.dropLast() {
                let v = n(run)
                if v.found { return v }
            }
            return a[a.count - 1](run)
        }
        add("ifequal", 3, 4) { run, a in int(a[0](run).text) == int(a[1](run).text) ? a[2](run) : orNothing(a, 3, run) }
        add("ifgreater", 3, 4) { run, a in int(a[0](run).text) > int(a[1](run).text) ? a[2](run) : orNothing(a, 3, run) }
        add("iflonger", 3, 4) { run, a in Int64(length(a[0](run).text)) > int(a[1](run).text) ? a[2](run) : orNothing(a, 3, run) }
        add("select", 2, many) { run, a in
            let i = int(a[0](run).text)
            return i >= 1 && i < Int64(a.count) ? a[Int(i)](run) : .nothing
        }
        test("and", 1, many) { v in v.allSatisfy { $0.found } }
        test("or", 1, many) { v in v.contains { $0.found } }
        test("not", 1, 1) { v in !v[0].found }
        test("xor", 2, many) { v in v.filter { $0.found }.count % 2 == 1 }
        test("greater", 2, 2) { v in int(v[0].text) > int(v[1].text) }
        test("strcmp", 2, 2) { v in v[0].text == v[1].text }
        test("stricmp", 2, 2) { v in v[0].text.lowercased() == v[1].text.lowercased() }
        test("longer", 2, 2) { v in length(v[0].text) > length(v[1].text) }

        // arithmetic, whole numbers only; the others wrap around, so this must not trap
        number("add") { $0 &+ $1 }
        number("sub") { $0 &- $1 }
        number("mul") { $0 &* $1 }
        number("div") { x, y in y == 0 ? 0 : x.dividedReportingOverflow(by: y).partialValue }
        number("mod") { x, y in y == 0 ? 0 : x.remainderReportingOverflow(dividingBy: y).partialValue }
        number("max") { max($0, $1) }
        number("min") { min($0, $1) }
        text("muldiv", 3, 3) { a in
            let by = int(a[2])
            return String(by == 0 ? 0 : (int(a[0]) &* int(a[1])).dividedReportingOverflow(by: by).partialValue)
        }

        // text
        text("len", 1, 1) { a in String(length(a[0])) }
        text("upper", 1, 1) { a in a[0].uppercased() }
        text("lower", 1, 1) { a in a[0].lowercased() }
        text("caps", 1, 1) { a in caps(a[0], lowerRest: true) }
        text("caps2", 1, 1) { a in caps(a[0], lowerRest: false) }
        text("trim", 1, 1) { a in a[0].trimmingCharacters(in: CharacterSet(charactersIn: " ")) }
        text("left", 2, 2) { a in cut(a[0], 0, int(a[1])) }
        text("cut", 2, 2) { a in cut(a[0], 0, int(a[1])) }
        text("right", 2, 2) { a in
            let n = Int64(length(a[0]))
            return cut(a[0], n - clamp(int(a[1]), 0, n), n)
        }
        text("substr", 3, 3) { a in cut(a[0], int(a[1]) - 1, int(a[2]) - max(0, int(a[1]) - 1)) }
        text("pad", 2, 3) { a in a[0] + fill(a[0], int(a[1]), a.count > 2 ? a[2] : "") }
        text("pad_right", 2, 3) { a in fill(a[0], int(a[1]), a.count > 2 ? a[2] : "") + a[0] }
        text("padcut", 2, 3) { a in
            let c = cut(a[0], 0, int(a[1]))
            return c + fill(c, int(a[1]), a.count > 2 ? a[2] : "")
        }
        text("num", 2, 2) { a in
            let n = int(a[0])
            let width = Int(clamp(int(a[1]), 0, 100))
            return n < 0 ? "-" + zeros(-n, width - 1) : zeros(n, width)
        }
        text("replace", 3, many) { a in
            var s = a[0]
            var i = 1
            while i + 1 < a.count {
                if !a[i].isEmpty { s = cut(s.replacingOccurrences(of: a[i], with: a[i + 1], options: .literal), 0, Int64(longestText)) }
                i += 2
            }
            return s
        }
        text("repeat", 2, 2) { a in a[0].isEmpty ? "" : String(repeating: a[0], count: Int(clamp(int(a[1]), 0, Int64(longestText / a[0].utf16.count)))) }
        text("insert", 3, 3) { a in
            let n = Int64(length(a[0]))
            let at = clamp(int(a[2]), 0, n)
            return cut(a[0], 0, at) + a[1] + cut(a[0], at, n)
        }
        text("abbr", 1, 2) { a in
            if a.count > 1 && Int64(length(a[0])) <= int(a[1]) { return a[0] }
            let breaks: [Unicode.Scalar] = [" ", "(", ")", "[", "]", "/", ",", "-"]
            return a[0].unicodeScalars.split(whereSeparator: { breaks.contains($0) }).map { part -> String in
                let word = String(String.UnicodeScalarView(part))
                return allDigits(word) ? word : cut(word, 0, 1)
            }.joined()
        }
        text("longest", 1, many) { a in a.dropFirst().reduce(a[0]) { length($1) > length($0) ? $1 : $0 } }
        text("shortest", 1, many) { a in a.dropFirst().reduce(a[0]) { length($1) < length($0) ? $1 : $0 } }
        text("stripprefix", 1, many) { a in
            guard let n = prefixLength(a) else { return a[0] }
            return cut(a[0], n + 1, Int64(length(a[0])))
        }
        text("swapprefix", 1, many) { a in
            guard let n = prefixLength(a) else { return a[0] }
            return cut(a[0], n + 1, Int64(length(a[0]))) + ", " + cut(a[0], 0, n)
        }
        text("roman", 1, 1) { a in roman(int(a[0])) }
        add("char", 1, 1) { run, a in
            let code = int(a[0](run).text)
            guard code > 0, code <= 0x10FFFF, let scalar = Unicode.Scalar(UInt32(code)) else { return .nothing }
            return Value(text: String(Character(scalar)), found: false)
        }
        add("tab", 0, 1) { run, a in
            Value(text: String(repeating: "\t", count: a.isEmpty ? 1 : Int(clamp(int(a[0](run).text), 0, 100))), found: false)
        }
        add("crlf", 0, 0) { _, _ in Value(text: "\n", found: false) }
        func place(_ name: String, _ find: @escaping ([Unicode.Scalar], [Unicode.Scalar]) -> Int?) {
            add(name, 2, 2) { run, a in
                let s = Array(a[0](run).text.unicodeScalars)
                let x = Array(a[1](run).text.unicodeScalars)
                let at = x.isEmpty ? nil : find(s, x)
                return Value(text: String((at ?? -1) + 1), found: at != nil)
            }
        }
        place("strstr") { s, x in
            if x.count > s.count { return nil }
            return (0...(s.count - x.count)).first { from in s[from..<(from + x.count)].elementsEqual(x) }
        }
        place("strchr") { s, x in s.firstIndex(of: x[0]) }
        place("strrchr") { s, x in s.lastIndex(of: x[0]) }

        // paths and dates
        text("filename", 1, 1) { a in TitleFields.bare(TitleFields.nameOf(a[0])) }
        text("ext", 1, 1) { a in
            let name = TitleFields.nameOf(a[0])
            guard let dot = name.lastIndex(of: ".") else { return "" }
            return String(name[name.index(after: dot)...])
        }
        text("directory", 1, 2) { a in
            let parts = TitleFields.pathParts(a[0])
            let up = a.count > 1 ? int(a[1]) : 1
            return up >= 1 && up < Int64(parts.count) ? parts[parts.count - 1 - Int(up)] : ""
        }
        text("directory_path", 1, 1) { a in
            guard let slash = a[0].lastIndex(where: { $0 == "/" || $0 == "\\" }) else { return "" }
            return String(a[0][..<slash])
        }
        text("year", 1, 1) { a in datePart(a[0], 0, 4) }
        text("month", 1, 1) { a in datePart(a[0], 5, 2) }
        text("day_of_month", 1, 1) { a in datePart(a[0], 8, 2) }
        text("date", 1, 1) { a in cut(a[0], 0, 10) }
        text("time", 1, 1) { a in cut(a[0], 11, Int64(longestText)) }

        // several values in one tag, and variables
        add("meta", 1, 2) { run, a in
            let parts = TitleFields.values(run.track, a[0](run).text).map { run.scene.field("", $0) }
            if a.count == 1 { return parts.isEmpty ? .unknown : Value(text: parts.joined(separator: ", "), found: true) }
            let i = int(a[1](run).text)
            return i >= 0 && i < Int64(parts.count) ? Value(text: parts[Int(i)], found: true) : .unknown
        }
        add("meta_num", 1, 1) { run, a in
            let n = TitleFields.values(run.track, a[0](run).text).count
            return Value(text: String(n), found: n > 0)
        }
        add("meta_sep", 2, 3) { run, a in
            let parts = TitleFields.values(run.track, a[0](run).text).map { run.scene.field("", $0) }
            let between = a[1](run).text
            if parts.isEmpty { return .unknown }
            if a.count < 3 || parts.count < 2 { return Value(text: parts.joined(separator: between), found: true) }
            return Value(text: parts.dropLast().joined(separator: between) + a[2](run).text + parts[parts.count - 1], found: true)
        }
        add("meta_test", 1, many) { run, a in Value(text: "", found: a.allSatisfy { !TitleFields.values(run.track, $0(run).text).isEmpty }) }
        add("info", 1, 1) { run, a in
            let name = a[0](run).text.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
            guard let v = TitleFields.find(run.track, name, run.scene) else { return .unknown }
            return Value(text: run.scene.field(name, v), found: true)
        }
        add("put", 2, 2) { run, a in
            let name = a[0](run).text
            let v = a[1](run)
            run.kept[name] = v
            return v
        }
        add("puts", 2, 2) { run, a in
            let name = a[0](run).text
            let v = a[1](run)
            run.kept[name] = v
            return Value(text: "", found: v.found)
        }
        add("get", 1, 1) { run, a in run.kept[a[0](run).text] ?? .nothing }
        return all
    }

    private static func length(_ s: String) -> Int { s.unicodeScalars.count }
    private static func clamp(_ n: Int64, _ low: Int64, _ high: Int64) -> Int64 { min(max(n, low), high) }
    static func isDigit(_ c: Unicode.Scalar) -> Bool { c >= "0" && c <= "9" }
    static func allDigits(_ s: String) -> Bool { s.unicodeScalars.allSatisfy(isDigit) }

    /// The whole number text starts with, or 0.
    static func int(_ text: String) -> Int64 {
        let s = Array(text.unicodeScalars.drop(while: { $0 == " " }))
        guard let first = s.first else { return 0 }
        var n: Int64 = 0
        for c in s.dropFirst(first == "-" || first == "+" ? 1 : 0).prefix(15) {
            guard isDigit(c) else { break }
            n = n * 10 + Int64(c.value - 48)
        }
        return first == "-" ? -n : n
    }

    private static func cut(_ s: String, _ from: Int64, _ count: Int64) -> String {
        let scalars = s.unicodeScalars
        let n = Int64(scalars.count)
        let a = clamp(from, 0, n)
        let b = min(n, a + clamp(count, 0, n))
        return String(String.UnicodeScalarView(scalars.dropFirst(Int(a)).prefix(Int(b - a))))
    }

    private static func fill(_ s: String, _ width: Int64, _ with: String) -> String {
        String(repeating: with.isEmpty ? " " : cut(with, 0, 1), count: Int(clamp(width - Int64(length(s)), 0, 1000)))
    }

    private static func zeros(_ n: Int64, _ width: Int) -> String {
        let s = String(n)
        return String(repeating: "0", count: max(0, width - s.count)) + s
    }

    static func caps(_ s: String, lowerRest: Bool) -> String {
        let breaks = Set(" /\\()[]{}-_.,;:!?\"&+".unicodeScalars)
        var text = ""
        var inWord = false
        for c in s.unicodeScalars {
            let one = String(Character(c))
            text += !inWord ? one.uppercased() : lowerRest ? one.lowercased() : one
            inWord = !breaks.contains(c)
        }
        return text
    }

    /// How many characters the article takes that the text starts with.
    private static func prefixLength(_ a: [String]) -> Int64? {
        let s = Array(a[0].unicodeScalars)
        for p in a.count > 1 ? Array(a.dropFirst()) : ["A", "The"] {
            let n = length(p)
            if s.count > n + 1 && s[n] == " " && cut(a[0], 0, Int64(n)).lowercased() == p.lowercased() { return Int64(n) }
        }
        return nil
    }

    private static func datePart(_ s: String, _ from: Int64, _ count: Int64) -> String {
        let part = cut(s, from, count)
        return Int64(length(part)) == count && allDigits(part) ? part : ""
    }

    private static func roman(_ n: Int64) -> String {
        if n < 1 || n > 3999 { return String(n) }
        let marks: [(Int64, String)] = [
            (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")
        ]
        var left = n
        var text = ""
        for (value, mark) in marks { while left >= value { text += mark; left -= value } }
        return text
    }
}

/// The names a song's facts go by in patterns and searches.
public enum TitleFields {
    public struct Info: Identifiable, Sendable {
        public let name: String
        public let zh: String
        public let en: String
        public var id: String { name }
        public var title: String { Tr(zh, en) }
        init(_ name: String, _ zh: String, _ en: String) { self.name = name; self.zh = zh; self.en = en }
    }

    /// Offered in menus, in this order.
    public static let known: [Info] = [
        Info("title", "标题", "Title"), Info("artist", "艺术家", "Artist"), Info("album", "专辑", "Album"), Info("album artist", "专辑艺术家", "Album artist"),
        Info("genre", "流派", "Genre"), Info("composer", "作曲", "Composer"), Info("date", "日期", "Date"), Info("tracknumber", "音轨号", "Track number"),
        Info("discnumber", "碟号", "Disc number"), Info("length", "时长", "Length"), Info("length_seconds", "时长（秒）", "Length in seconds"),
        Info("codec", "格式", "Format"), Info("samplerate", "采样率", "Sample rate"), Info("bitspersample", "位深", "Bit depth"), Info("channels", "声道", "Channels"),
        Info("bitrate", "码率", "Bit rate"), Info("rating", "星级", "Rating"), Info("play_count", "播放次数", "Plays"), Info("skip_count", "跳过次数", "Skips"),
        Info("added", "添加时间", "Date added"), Info("first_played", "首次播放", "First played"), Info("last_played", "上次播放", "Last played"),
        Info("last_modified", "修改时间", "Date modified"), Info("filename", "文件名", "File name"), Info("filename_ext", "带扩展名的文件名", "File name with extension"),
        Info("directoryname", "文件夹名", "Folder name"), Info("path", "路径", "Path"), Info("filesize", "文件大小（字节）", "File size in bytes"), Info("filesize_natural", "文件大小", "File size"),
        Info("replaygain_track_gain", "单曲增益", "Track gain"), Info("replaygain_album_gain", "专辑增益", "Album gain")
    ]
    private static let all: Set<String> = Set(known.map { $0.name }).union([
        "albumartist", "track artist", "year", "track number", "disc number", "length_ms", "bitdepth", "replaygain_track_peak", "replaygain_album_peak"
    ])
    public static func isKnown(_ name: String) -> Bool { all.contains(name) }

    /// Nil when the song has no such thing. `name` is in lower case.
    public static func find(_ t: Track, _ name: String, _ scene: FormatScene = .plain) -> String? {
        let n = name.hasPrefix("__") ? String(name.dropFirst(2)) : name
        if let extra = scene.extra[n] { return extra }
        switch n {
        // What a listener would call them, even when the tag itself is empty.
        case "title": return some(t.title) ?? some(bare(nameOf(plainPath(t.uri))))
        case "artist": return some(t.artist) ?? some(t.albumArtist)
        case "album artist", "albumartist": return some(t.albumArtist) ?? some(t.artist)
        case "track artist": return !t.artist.isEmpty && !t.albumArtist.isEmpty && t.artist != t.albumArtist ? t.artist : nil
        default: return raw(t, n, zone: scene.zone)
        }
    }

    /// Exactly what is stored, for searches that ask whether a tag is there.
    public static func raw(_ t: Track, _ name: String, zone: TimeZone? = nil) -> String? {
        switch name {
        case "title": return some(t.title)
        case "artist": return some(t.artist)
        case "album": return some(t.album)
        case "album artist", "albumartist": return some(t.albumArtist)
        case "genre": return some(t.genre)
        case "composer": return some(t.composer)
        case "date": return t.tags["DATE"] ?? count(t.year)
        case "year": return count(t.year)
        case "tracknumber": return t.trackNo > 0 ? String(format: "%02d", t.trackNo) : nil
        case "track number": return count(t.trackNo)
        case "discnumber", "disc number": return count(t.discNo)
        case "length": return t.durationMs > 0 ? t.durationText : nil
        case "length_seconds": return t.durationMs > 0 ? String(t.durationMs / 1000) : nil
        case "length_ms": return count(t.durationMs)
        case "codec": return some(t.codec)
        case "samplerate": return count(t.sampleRate)
        case "bitspersample", "bitdepth": return count(t.bitDepth)
        case "channels": return t.channels <= 0 ? nil : t.channels == 1 ? "mono" : t.channels == 2 ? "stereo" : "\(t.channels)ch"
        case "bitrate": return count(t.bitRate)
        case "rating": return count(t.rating)
        case "play_count": return count(t.playCount)
        case "skip_count": return count(t.skipCount)
        case "added", "first_played", "last_played", "last_modified": return timeOf(t, name).map { moment($0, zone) }
        case "filename": return some(bare(nameOf(plainPath(t.uri))))
        case "filename_ext": return some(nameOf(plainPath(t.uri)))
        case "directoryname":
            let parts = pathParts(plainPath(t.uri))
            return parts.count > 1 ? some(parts[parts.count - 2]) : nil
        case "path": return some(plainPath(t.uri))
        case "filesize": return count(t.size)
        case "filesize_natural": return t.size > 0 ? natural(t.size) : nil
        case "replaygain_track_gain": return gain(t.trackGain)
        case "replaygain_album_gain": return gain(t.albumGain)
        case "replaygain_track_peak": return peak(t.trackPeak)
        case "replaygain_album_peak": return peak(t.albumPeak)
        default: return t.tags[name]
        }
    }

    /// Unix milliseconds for the fields that are moments, nil for the rest and when it never happened.
    public static func timeOf(_ t: Track, _ name: String) -> Int64? {
        switch name {
        case "added": return t.addedAt > 0 ? t.addedAt : nil
        case "first_played": return t.firstPlayedAt
        case "last_played": return t.lastPlayedAt
        case "last_modified": return t.modifiedAt > 0 ? t.modifiedAt : nil
        default: return nil
        }
    }
    public static func isTime(_ name: String) -> Bool { ["added", "first_played", "last_played", "last_modified"].contains(name) }

    static func values(_ t: Track, _ name: String) -> [String] {
        (raw(t, name.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()) ?? "").components(separatedBy: " / ").filter { !$0.isEmpty }
    }

    /// File urls hold the path in a coded form.
    public static func plainPath(_ uri: String) -> String {
        guard uri.hasPrefix("file:"), let url = URL(string: uri) else { return uri }
        return url.path
    }
    static func pathParts(_ path: String) -> [String] {
        path.split(omittingEmptySubsequences: false, whereSeparator: { $0 == "/" || $0 == "\\" }).map(String.init)
    }
    static func nameOf(_ path: String) -> String { pathParts(path).last ?? path }
    static func bare(_ name: String) -> String {
        guard let dot = name.lastIndex(of: "."), dot > name.startIndex else { return name }
        return String(name[..<dot])
    }

    private static func some(_ s: String) -> String? { s.isEmpty ? nil : s }
    private static func count(_ n: Int) -> String? { n > 0 ? String(n) : nil }
    private static func count(_ n: Int64) -> String? { n > 0 ? String(n) : nil }
    private static func gain(_ v: Double?) -> String? {
        guard let v else { return nil }
        let s = String(format: "%+.2f", v)
        return (s == "-0.00" ? "+0.00" : s) + " dB"
    }
    private static func peak(_ v: Double?) -> String? { v.map { String(format: "%.6f", $0) } }
    private static func moment(_ ms: Int64, _ zone: TimeZone?) -> String {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = zone ?? .current
        let c = calendar.dateComponents([.year, .month, .day, .hour, .minute, .second], from: Date(timeIntervalSince1970: Double(ms) / 1000.0))
        return String(format: "%04d-%02d-%02d %02d:%02d:%02d", c.year ?? 0, c.month ?? 0, c.day ?? 0, c.hour ?? 0, c.minute ?? 0, c.second ?? 0)
    }
    private static func natural(_ bytes: Int64) -> String {
        if bytes < 1024 { return "\(bytes) B" }
        if bytes < 1 << 20 { return String(format: "%.1f KB", Double(bytes) / 1024.0) }
        if bytes < 1 << 30 { return String(format: "%.1f MB", Double(bytes) / 1048576.0) }
        return String(format: "%.1f GB", Double(bytes) / 1073741824.0)
    }
}
