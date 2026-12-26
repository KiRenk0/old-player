import Foundation

public enum LyricStyle: String, CaseIterable, Identifiable, Codable, Sendable {
    case appleMusic = "apple"
    case retroKaraoke = "retro"
    case standard = "standard"

    public var id: String { rawValue }

    public var title: String {
        switch self {
        case .appleMusic: return "Apple Music"
        case .retroKaraoke: return Tr("老式 KTV", "Retro KTV")
        case .standard: return Tr("标准", "Standard")
        }
    }

    public var next: LyricStyle {
        switch self {
        case .appleMusic: return .retroKaraoke
        case .retroKaraoke: return .standard
        case .standard: return .appleMusic
        }
    }

    public static func from(_ raw: String?) -> LyricStyle {
        switch raw?.lowercased() {
        case "retro": return .retroKaraoke
        case "standard": return .standard
        default: return .appleMusic
        }
    }
}

public enum SelfieFilter: String, CaseIterable, Identifiable, Codable, Sendable {
    case natural = "natural"
    case stageNeon = "stage"
    case retroKtv = "retro"
    case noir = "noir"
    case warmConcert = "warm"

    public var id: String { rawValue }

    public var title: String {
        switch self {
        case .natural: return Tr("自然", "Natural")
        case .stageNeon: return Tr("霓虹舞台", "Neon Stage")
        case .retroKtv: return Tr("复古 KTV", "Retro KTV")
        case .noir: return Tr("黑白", "Noir")
        case .warmConcert: return Tr("暖光", "Warm")
        }
    }

    public static func from(_ raw: String?) -> SelfieFilter {
        Self.allCases.first { $0.rawValue == raw?.lowercased() } ?? .natural
    }
}

public struct LyricWord: Equatable, Sendable {
    public let startMs: Int
    public let endMs: Int
    public let text: String

    public init(startMs: Int, endMs: Int, text: String) {
        self.startMs = startMs
        self.endMs = endMs
        self.text = text
    }
}

public struct KaraokeToken: Equatable, Sendable {
    public let startMs: Int
    public let endMs: Int
    public let text: String
    public let charStart: Int
    public let charLength: Int

    public init(startMs: Int, endMs: Int, text: String, charStart: Int, charLength: Int) {
        self.startMs = startMs
        self.endMs = endMs
        self.text = text
        self.charStart = charStart
        self.charLength = charLength
    }
}

public struct ActiveWordState: Equatable, Sendable {
    public let tokenIndex: Int
    public let progress: Double
    public let charStart: Int
    public let charLength: Int

    public init(tokenIndex: Int, progress: Double, charStart: Int, charLength: Int) {
        self.tokenIndex = tokenIndex
        self.progress = progress
        self.charStart = charStart
        self.charLength = charLength
    }
}

public struct CountdownState: Equatable, Sendable {
    public let active: Bool
    public let nextLineIndex: Int
    public let remainingMs: Int
    public let progress: Double

    public init(active: Bool, nextLineIndex: Int, remainingMs: Int, progress: Double) {
        self.active = active
        self.nextLineIndex = nextLineIndex
        self.remainingMs = remainingMs
        self.progress = progress
    }
}

public struct LyricLine: Equatable, Sendable {
    public let startMs: Int
    public let endMs: Int
    public let text: String
    public let words: [LyricWord]
    public let translation: String?

    public init(startMs: Int, endMs: Int, text: String, words: [LyricWord], translation: String?) {
        self.startMs = startMs
        self.endMs = endMs
        self.text = text
        self.words = words
        self.translation = translation
    }

    public var hasWords: Bool { words.count > 1 }

    /// How much of the line has been sung, 0..1, measured in characters.
    public func progress(ms: Int) -> Double {
        if ms <= startMs { return 0.0 }
        if ms >= endMs || !hasWords { return 1.0 }
        var done = 0.0
        for w in words {
            if ms >= w.endMs {
                done += Double(w.text.count)
                continue
            }
            if ms > w.startMs {
                done += Double(w.text.count) * Double(ms - w.startMs) / Double(max(1, w.endMs - w.startMs))
            }
            break
        }
        let total = max(1, words.reduce(0) { $0 + $1.text.count })
        return done / Double(total)
    }

    public var effectiveEndMs: Int {
        if hasWords, let last = words.last { return max(startMs, last.endMs) }
        let rawDur = endMs - startMs
        if rawDur <= 0 { return startMs }
        return startMs + min(rawDur, max(1200, min(9500, rawDur)))
    }

    /// Word-by-word tokens for karaoke rendering (true word timings when available, else deterministic CJK/word split).
    public func karaokeWords() -> [KaraokeToken] {
        let chars = Array(text)
        if chars.isEmpty { return [] }
        if hasWords {
            var mapped: [KaraokeToken] = []
            mapped.reserveCapacity(words.count)
            var cursor = 0
            for w in words where !w.text.isEmpty {
                let wChars = Array(w.text)
                var foundAt: Int?
                if cursor + wChars.count <= chars.count {
                    var i = cursor
                    while i + wChars.count <= chars.count {
                        var match = true
                        for j in 0..<wChars.count where chars[i + j] != wChars[j] {
                            match = false
                            break
                        }
                        if match {
                            foundAt = i
                            break
                        }
                        i += 1
                    }
                }
                let start: Int
                let len: Int
                if let idx = foundAt {
                    start = idx
                    len = wChars.count
                    cursor = idx + len
                } else {
                    start = min(cursor, chars.count)
                    len = min(wChars.count, max(0, chars.count - start))
                    cursor = start + len
                }
                mapped.append(KaraokeToken(startMs: w.startMs, endMs: max(w.startMs, w.endMs), text: w.text, charStart: start, charLength: len))
            }
            if !mapped.isEmpty { return mapped }
        }

        let rawDur = endMs - startMs
        let span = rawDur > 0 ? min(rawDur, max(1200, min(9500, rawDur))) : 3000
        let effEnd = startMs + span
        let pieces = Self.tokenizeKaraoke(chars)
        if pieces.isEmpty {
            return [KaraokeToken(startMs: startMs, endMs: effEnd, text: text, charStart: 0, charLength: chars.count)]
        }

        let weights = pieces.map { Self.tokenWeight($0.2) }
        let totalWeight = max(1e-9, weights.reduce(0, +))
        var tokens: [KaraokeToken] = []
        tokens.reserveCapacity(pieces.count)
        var acc = 0.0
        for i in 0..<pieces.count {
            let p = pieces[i]
            let t0 = startMs + Int((Double(span) * acc / totalWeight).rounded())
            acc += weights[i]
            let t1 = i == pieces.count - 1 ? effEnd : startMs + Int((Double(span) * acc / totalWeight).rounded())
            tokens.append(KaraokeToken(startMs: t0, endMs: max(t0 + 1, t1), text: p.2, charStart: p.0, charLength: p.1))
        }
        return tokens
    }

    public func karaokeProgress(ms: Int) -> Double {
        if text.isEmpty || ms <= startMs { return 0.0 }
        let tokens = karaokeWords()
        guard let last = tokens.last else { return ms >= endMs ? 1.0 : 0.0 }
        if ms >= last.endMs { return 1.0 }
        var done = 0.0
        let total = Double(max(1, tokens.reduce(0) { $0 + $1.charLength }))
        for t in tokens {
            if ms >= t.endMs {
                done += Double(t.charLength)
                continue
            }
            if ms > t.startMs {
                done += Double(t.charLength) * Double(ms - t.startMs) / Double(max(1, t.endMs - t.startMs))
            }
            break
        }
        return min(1.0, max(0.0, done / total))
    }

    public func activeWordState(ms: Int) -> ActiveWordState? {
        let tokens = karaokeWords()
        guard let first = tokens.first, let last = tokens.last, ms >= first.startMs, ms <= last.endMs else { return nil }
        for i in 0..<tokens.count {
            let t = tokens[i]
            if ms < t.startMs { return nil }
            if ms <= t.endMs || i == tokens.count - 1 {
                let p = min(1.0, max(0.0, Double(ms - t.startMs) / Double(max(1, t.endMs - t.startMs))))
                return ActiveWordState(tokenIndex: i, progress: p, charStart: t.charStart, charLength: t.charLength)
            }
        }
        return nil
    }

    private static func isCjk(_ c: Character) -> Bool {
        guard let v = c.unicodeScalars.first?.value else { return false }
        return (0x4E00...0x9FFF).contains(v) ||
            (0x3400...0x4DBF).contains(v) ||
            (0x3040...0x30FF).contains(v) ||
            (0xAC00...0xD7AF).contains(v) ||
            (0x3005...0x3007).contains(v)
    }

    private static func isWordChar(_ c: Character) -> Bool {
        c.isLetter || c.isNumber || c == "'" || c == "’" || c == "-"
    }

    private static func tokenizeKaraoke(_ chars: [Character]) -> [(Int, Int, String)] {
        var list: [(Int, Int, String)] = []
        var i = 0
        let n = chars.count
        while i < n {
            let start = i
            let c = chars[i]
            if isCjk(c) {
                i += 1
            } else if isWordChar(c) {
                i += 1
                while i < n && !isCjk(chars[i]) && isWordChar(chars[i]) { i += 1 }
            } else {
                i += 1
                while i < n && !isCjk(chars[i]) && !isWordChar(chars[i]) { i += 1 }
                if !list.isEmpty {
                    let prev = list[list.count - 1]
                    list[list.count - 1] = (prev.0, i - prev.0, String(chars[prev.0..<i]))
                    continue
                }
            }
            while i < n && !isCjk(chars[i]) && !isWordChar(chars[i]) { i += 1 }
            list.append((start, i - start, String(chars[start..<i])))
        }
        return list
    }

    private static func tokenWeight(_ s: String) -> Double {
        var cjk = 0
        var letters = 0
        for c in s {
            if isCjk(c) { cjk += 1 }
            else if c.isLetter || c.isNumber { letters += 1 }
        }
        if cjk > 0 { return Double(cjk) }
        if letters > 0 { return min(2.4, max(0.7, Double(letters) * 0.35)) }
        return 0.25
    }
}

public struct LyricDocument: Equatable, Sendable {
    public let lines: [LyricLine]
    public let synced: Bool

    public static let empty = LyricDocument(lines: [], synced: false)

    public init(lines: [LyricLine], synced: Bool) {
        self.lines = lines
        self.synced = synced
    }

    /// Index of the line being sung, or -1 before the first.
    public func indexAt(ms: Int) -> Int {
        var lo = 0
        var hi = lines.count - 1
        var found = -1
        while lo <= hi {
            let mid = (lo + hi) / 2
            if lines[mid].startMs <= ms {
                found = mid
                lo = mid + 1
            } else {
                hi = mid - 1
            }
        }
        return found
    }

    /// Interlude / intro countdown indicator state (Apple Music `• • •` and KTV `3 · 2 · 1`).
    public func countdownState(ms: Int) -> CountdownState {
        guard synced, !lines.isEmpty else { return CountdownState(active: false, nextLineIndex: -1, remainingMs: 0, progress: 0) }
        if ms < lines[0].startMs && lines[0].startMs >= 2400 {
            let gap = Double(max(1, lines[0].startMs))
            return CountdownState(active: true, nextLineIndex: 0, remainingMs: lines[0].startMs - ms, progress: min(1.0, max(0.0, Double(ms) / gap)))
        }
        let cur = indexAt(ms: ms)
        if cur >= 0 && cur + 1 < lines.count {
            let next = lines[cur + 1]
            let curEnd = lines[cur].effectiveEndMs
            if ms > curEnd && ms < next.startMs && next.startMs - curEnd >= 2400 {
                let gap = Double(max(1, next.startMs - curEnd))
                return CountdownState(active: true, nextLineIndex: cur + 1, remainingMs: next.startMs - ms, progress: min(1.0, max(0.0, Double(ms - curEnd) / gap)))
            }
        }
        return CountdownState(active: false, nextLineIndex: -1, remainingMs: 0, progress: 0)
    }
}

/// LRC, enhanced LRC, SPL, TTML and SRT. Exact port of `Lyrics.kt` matching `shared/testdata/core.json`.
public enum LyricParser {
    private static let lastLineMs = 8000
    private static let stampRegex = try! NSRegularExpression(pattern: #"[\[<](\d{1,3}):(\d{1,2})(?:[.:](\d{1,6}))?[\]>]"#)
    private static let offsetRegex = try! NSRegularExpression(pattern: #"^\s*\[offset:\s*([+-]?\d+)\s*\]"#, options: [.caseInsensitive, .anchorsMatchLines])
    private static let metaRegex = try! NSRegularExpression(pattern: #"^\s*\[[a-zA-Z#]+:.*\]\s*$"#)
    private static let srtRegex = try! NSRegularExpression(pattern: #"(\d+):(\d{2}):(\d{2})[,.](\d{1,3})\s*-->\s*(\d+):(\d{2}):(\d{2})[,.](\d{1,3})"#)
    private static let markupRegex = try! NSRegularExpression(pattern: #"<[^>]+>"#)

    private final class Draft {
        var start: Int
        var end: Int?
        var text: String
        var words: [LyricWord]
        var translation: String?

        init(start: Int, end: Int? = nil, text: String = "", words: [LyricWord] = [], translation: String? = nil) {
            self.start = start
            self.end = end
            self.text = text
            self.words = words
            self.translation = translation
        }
    }

    public static func parse(_ source: String) -> LyricDocument {
        var text = source.replacingOccurrences(of: "\r\n", with: "\n").replacingOccurrences(of: "\r", with: "\n")
        let trimChars = CharacterSet(charactersIn: "\u{FEFF}\n ")
        text = text.trimmingCharacters(in: trimChars)
        if text.isEmpty { return .empty }
        if text.hasPrefix("<") && text.contains("<tt") {
            return parseTtml(text)
        }
        if srtRegex.firstMatch(in: text, range: fullRange(text)) != nil {
            return parseSrt(text)
        }
        if stampRegex.firstMatch(in: text, range: fullRange(text)) != nil {
            return parseLrc(text)
        }
        let lines = text.split(separator: "\n", omittingEmptySubsequences: false).map {
            LyricLine(startMs: 0, endMs: 0, text: $0.trimmingCharacters(in: .whitespaces), words: [], translation: nil)
        }
        return LyricDocument(lines: lines, synced: false)
    }

    private static func fullRange(_ s: String) -> NSRange {
        NSRange(location: 0, length: (s as NSString).length)
    }

    private static func time(ns: NSString, match: NSTextCheckingResult) -> Int {
        let min = Int(ns.substring(with: match.range(at: 1))) ?? 0
        let sec = Int(ns.substring(with: match.range(at: 2))) ?? 0
        let fracStr = match.range(at: 3).location != NSNotFound ? ns.substring(with: match.range(at: 3)) : "0"
        let frac = Double("0.\(fracStr)") ?? 0.0
        return (min * 60 + sec) * 1000 + Int((frac * 1000.0).rounded(.toNearestOrEven))
    }

    private static func parseLrc(_ text: String) -> LyricDocument {
        var offset = 0
        let nsFull = text as NSString
        if let m = offsetRegex.firstMatch(in: text, range: fullRange(text)), m.range(at: 1).location != NSNotFound {
            offset = Int(nsFull.substring(with: m.range(at: 1))) ?? 0
        }

        var drafts: [Draft] = []
        var previous: [Draft] = []

        for raw in text.split(separator: "\n", omittingEmptySubsequences: false) {
            let line = raw.trimmingCharacters(in: .whitespaces)
            if line.isEmpty {
                previous = []
                continue
            }
            let nsLine = line as NSString
            let range = NSRange(location: 0, length: nsLine.length)
            let stamps = stampRegex.matches(in: line, range: range)
            if stamps.isEmpty {
                if metaRegex.firstMatch(in: line, range: range) == nil {
                    for d in previous {
                        d.translation = d.translation.map { "\($0)\n\(line)" } ?? line
                    }
                }
                continue
            }
            if stamps[0].range.location != 0 { continue }

            // Stamps packed at the front are repeats of the whole line; later ones time the words.
            var lead: [Int] = []
            var cursor = 0
            var next = 0
            while next < stamps.count && stamps[next].range.location == cursor && (next == 0 || nsLine.character(at: cursor) == 91 /* '[' */) {
                lead.append(time(ns: nsLine, match: stamps[next]))
                cursor = stamps[next].range.location + stamps[next].range.length
                next += 1
            }

            let lastLead = lead.last ?? 0
            var newPrev: [Draft] = []
            for start in lead {
                let d = Draft(start: start)
                let shift = start - lastLead
                var at = cursor
                var currentTime = start
                for i in next..<stamps.count {
                    let stamp = time(ns: nsLine, match: stamps[i]) + shift
                    let pieceRange = NSRange(location: at, length: stamps[i].range.location - at)
                    let piece = nsLine.substring(with: pieceRange)
                    if !piece.isEmpty {
                        d.words.append(LyricWord(startMs: currentTime, endMs: max(currentTime, stamp), text: piece))
                    }
                    currentTime = stamp
                    at = stamps[i].range.location + stamps[i].range.length
                }
                let tail = nsLine.substring(from: at)
                if !tail.isEmpty {
                    d.words.append(LyricWord(startMs: currentTime, endMs: -1, text: tail))
                } else if next < stamps.count {
                    d.end = currentTime
                }
                d.text = d.words.map(\.text).joined().trimmingCharacters(in: .whitespaces)
                newPrev.append(d)
            }
            previous = newPrev
            drafts.append(contentsOf: newPrev)
        }

        return finish(drafts, shift: -offset)
    }

    private static func finish(_ drafts: [Draft], shift: Int) -> LyricDocument {
        // Stable sort so file order survives for identical timestamps (second line becomes translation).
        let indexed = drafts.enumerated().sorted { a, b in
            if a.element.start != b.element.start {
                return a.element.start < b.element.start
            }
            return a.offset < b.offset
        }.map(\.element)

        var merged: [Draft] = []
        for d in indexed {
            if let last = merged.last, last.start == d.start, !last.text.isEmpty {
                if !d.text.isEmpty {
                    last.translation = last.translation.map { "\($0)\n\(d.text)" } ?? d.text
                }
                continue
            }
            merged.append(d)
        }

        var lines: [LyricLine] = []
        for (i, d) in merged.enumerated() {
            let end = d.end ?? (i + 1 < merged.count ? merged[i + 1].start : d.start + lastLineMs)
            if d.text.isEmpty { continue }
            let words: [LyricWord]
            if d.words.count > 1 || d.end != nil {
                words = d.words.map { w in
                    LyricWord(
                        startMs: max(0, w.startMs + shift),
                        endMs: max(0, (w.endMs < 0 ? end : w.endMs) + shift),
                        text: w.text
                    )
                }
            } else {
                words = []
            }
            lines.append(LyricLine(
                startMs: max(0, d.start + shift),
                endMs: max(0, end + shift),
                text: d.text,
                words: words,
                translation: d.translation
            ))
        }
        return LyricDocument(lines: lines, synced: !lines.isEmpty)
    }

    private static func parseSrt(_ text: String) -> LyricDocument {
        var drafts: [Draft] = []
        for block in text.components(separatedBy: "\n\n") {
            let lines = block.trimmingCharacters(in: .whitespacesAndNewlines).split(separator: "\n", omittingEmptySubsequences: false).map(String.init)
            guard let at = lines.firstIndex(where: { srtRegex.firstMatch(in: $0, range: fullRange($0)) != nil }) else { continue }
            let line = lines[at]
            guard let m = srtRegex.firstMatch(in: line, range: fullRange(line)) else { continue }
            let ns = line as NSString
            func ms(_ i: Int) -> Int {
                let h = Int(ns.substring(with: m.range(at: i))) ?? 0
                let mn = Int(ns.substring(with: m.range(at: i + 1))) ?? 0
                let s = Int(ns.substring(with: m.range(at: i + 2))) ?? 0
                var frac = ns.substring(with: m.range(at: i + 3))
                while frac.count < 3 { frac.append("0") }
                let f = Int(frac.prefix(3)) ?? 0
                return ((h * 60 + mn) * 60 + s) * 1000 + f
            }
            let body = lines.dropFirst(at + 1).map { row -> String in
                markupRegex.stringByReplacingMatches(in: row, range: fullRange(row), withTemplate: "")
                    .trimmingCharacters(in: .whitespaces)
            }.filter { !$0.isEmpty }
            guard let first = body.first else { continue }
            let start = ms(1)
            let end = ms(5)
            let trans = body.count > 1 ? body.dropFirst().joined(separator: "\n") : nil
            drafts.append(Draft(
                start: start,
                end: end,
                text: first,
                words: [LyricWord(startMs: start, endMs: end, text: first)],
                translation: trans
            ))
        }
        return finish(drafts, shift: 0)
    }

    private final class TtmlDelegate: NSObject, XMLParserDelegate {
        var drafts: [Draft] = []
        private var currentDraft: Draft?
        private var currentPBegin: Int?
        private var currentPEnd: Int?
        private var spanDepth = 0
        private var activeSpanRole: String?
        private var activeSpanBegin: Int?
        private var activeSpanEnd: Int?
        private var activeSpanText = ""

        private func localName(_ name: String) -> String {
            if let colon = name.lastIndex(of: ":") {
                return String(name[name.index(after: colon)...])
            }
            return name
        }

        private func attr(_ dict: [String: String], _ local: String) -> String? {
            for (k, v) in dict {
                if localName(k) == local { return v }
            }
            return nil
        }

        func parser(_ parser: XMLParser, didStartElement elementName: String, namespaceURI: String?, qualifiedName qName: String?, attributes attributeDict: [String: String] = [:]) {
            let name = localName(elementName)
            if name == "p" {
                currentDraft = Draft(start: 0)
                currentPBegin = clock(attr(attributeDict, "begin"))
                currentPEnd = clock(attr(attributeDict, "end"))
                spanDepth = 0
            } else if currentDraft != nil {
                spanDepth += 1
                if spanDepth == 1 {
                    activeSpanRole = attr(attributeDict, "role")
                    activeSpanBegin = clock(attr(attributeDict, "begin"))
                    activeSpanEnd = clock(attr(attributeDict, "end"))
                    activeSpanText = ""
                }
            }
        }

        func parser(_ parser: XMLParser, foundCharacters string: String) {
            guard let d = currentDraft else { return }
            if spanDepth > 0 {
                activeSpanText.append(string)
            } else {
                // Spaces between spans separate words; indentation does not.
                if !d.words.isEmpty && !string.isEmpty && !string.contains("\n") {
                    let idx = d.words.count - 1
                    let w = d.words[idx]
                    d.words[idx] = LyricWord(startMs: w.startMs, endMs: w.endMs, text: w.text + string)
                } else if !string.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                    d.text += string.trimmingCharacters(in: .whitespacesAndNewlines)
                }
            }
        }

        func parser(_ parser: XMLParser, didEndElement elementName: String, namespaceURI: String?, qualifiedName qName: String?) {
            let name = localName(elementName)
            if name == "p", let d = currentDraft {
                if let start = currentPBegin ?? d.words.first?.startMs {
                    d.start = start
                    d.end = currentPEnd ?? d.words.last?.endMs
                    if !d.words.isEmpty {
                        d.text = d.words.map(\.text).joined().trimmingCharacters(in: .whitespacesAndNewlines)
                    }
                    drafts.append(d)
                }
                currentDraft = nil
                currentPBegin = nil
                currentPEnd = nil
                spanDepth = 0
            } else if currentDraft != nil && spanDepth > 0 {
                if spanDepth == 1 {
                    if activeSpanRole == "x-translation" {
                        currentDraft?.translation = activeSpanText.trimmingCharacters(in: .whitespacesAndNewlines)
                    } else if activeSpanRole != "x-roman" && activeSpanRole != "x-bg",
                              let b = activeSpanBegin, let e = activeSpanEnd {
                        currentDraft?.words.append(LyricWord(startMs: b, endMs: e, text: activeSpanText))
                    }
                    activeSpanRole = nil
                    activeSpanBegin = nil
                    activeSpanEnd = nil
                    activeSpanText = ""
                }
                spanDepth -= 1
            }
        }
    }

    private static func parseTtml(_ text: String) -> LyricDocument {
        guard let data = text.data(using: .utf8) else { return .empty }
        let parser = XMLParser(data: data)
        parser.shouldProcessNamespaces = true
        parser.shouldResolveExternalEntities = false
        let delegate = TtmlDelegate()
        parser.delegate = delegate
        guard parser.parse() else { return .empty }
        return finish(delegate.drafts, shift: 0)
    }

    /// TTML clock: "12.5", "12.5s", "1:02.5" or "1:02:03.5".
    private static func clock(_ s: String?) -> Int? {
        guard var raw = s?.trimmingCharacters(in: .whitespaces), !raw.isEmpty else { return nil }
        while raw.hasSuffix("s") { raw.removeLast() }
        var total = 0.0
        for part in raw.split(separator: ":") {
            guard let v = Double(part) else { return nil }
            total = total * 60.0 + v
        }
        return Int((total * 1000.0).rounded(.toNearestOrEven))
    }
}
