import Foundation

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
    /// Sung by the second voice of a duet, which stands on the right.
    public let right: Bool
    // None or one each; a struct cannot hold itself.
    private let backing: [LyricLine]
    private let read: [LyricLine]
    /// What is shown of how the line is spoken; `Readings` makes it, from `roman` where there is one.
    public var reading: LyricLine? { read.first }
    /// What the backing singers sing meanwhile.
    public var background: LyricLine? { backing.first }
    /// How the line is spoken, in Latin letters, where the lyrics themselves tell.
    public let roman: String?
    private let karaokeCache = KaraokeCacheBox()

    private final class KaraokeCacheBox: @unchecked Sendable {
        struct Entry {
            let tokens: [KaraokeToken]
            let charPrefix: [Int]
            let totalChars: Int
        }
        private let lock = NSLock()
        private var cached: Entry?

        func get(_ build: () -> [KaraokeToken]) -> Entry {
            lock.lock()
            if let entry = cached {
                lock.unlock()
                return entry
            }
            lock.unlock()
            let tokens = build()
            var prefix = [Int](repeating: 0, count: tokens.count + 1)
            for i in 0..<tokens.count {
                prefix[i + 1] = prefix[i] + tokens[i].charLength
            }
            let entry = Entry(tokens: tokens, charPrefix: prefix, totalChars: max(1, prefix[tokens.count]))
            lock.lock()
            cached = entry
            lock.unlock()
            return entry
        }
    }

    public static func == (lhs: LyricLine, rhs: LyricLine) -> Bool {
        lhs.startMs == rhs.startMs &&
        lhs.endMs == rhs.endMs &&
        lhs.text == rhs.text &&
        lhs.words == rhs.words &&
        lhs.translation == rhs.translation &&
        lhs.right == rhs.right &&
        lhs.backing == rhs.backing &&
        lhs.read == rhs.read &&
        lhs.roman == rhs.roman
    }

    public init(startMs: Int, endMs: Int, text: String, words: [LyricWord], translation: String?, right: Bool = false, background: LyricLine? = nil, roman: String? = nil, reading: LyricLine? = nil) {
        self.roman = roman
        self.startMs = startMs
        self.endMs = endMs
        self.text = text
        self.words = words
        self.translation = translation
        self.right = right
        self.backing = background.map { [$0] } ?? []
        self.read = reading.map { [$0] } ?? []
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
        karaokeCache.get { buildKaraokeWords() }.tokens
    }

    private func buildKaraokeWords() -> [KaraokeToken] {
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
            let t0 = startMs + Int((Double(span) * acc / totalWeight).rounded(.toNearestOrEven))
            acc += weights[i]
            let t1 = i == pieces.count - 1 ? effEnd : startMs + Int((Double(span) * acc / totalWeight).rounded(.toNearestOrEven))
            tokens.append(KaraokeToken(startMs: t0, endMs: max(t0 + 1, t1), text: p.2, charStart: p.0, charLength: p.1))
        }
        return tokens
    }

    public func karaokeProgress(ms: Int) -> Double {
        if text.isEmpty || ms <= startMs { return 0.0 }
        let cache = karaokeCache.get { buildKaraokeWords() }
        let tokens = cache.tokens
        guard let last = tokens.last else { return ms >= endMs ? 1.0 : 0.0 }
        if ms >= last.endMs { return 1.0 }
        var lo = 0
        var hi = tokens.count - 1
        var idx = tokens.count
        while lo <= hi {
            let mid = (lo + hi) >> 1
            if ms < tokens[mid].endMs {
                idx = mid
                hi = mid - 1
            } else {
                lo = mid + 1
            }
        }
        if idx >= tokens.count { return 1.0 }
        var done = Double(cache.charPrefix[idx])
        let t = tokens[idx]
        if ms > t.startMs {
            done += Double(t.charLength) * Double(ms - t.startMs) / Double(max(1, t.endMs - t.startMs))
        }
        return min(1.0, max(0.0, done / Double(cache.totalChars)))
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
    private static let leastRestMs = 4000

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

    /// The rest before the first line or between two lines, shown as three dots.
    public func countdownState(ms: Int) -> CountdownState {
        guard synced, !lines.isEmpty else { return CountdownState(active: false, nextLineIndex: -1, remainingMs: 0, progress: 0) }
        if ms < lines[0].startMs && lines[0].startMs >= Self.leastRestMs {
            let gap = Double(max(1, lines[0].startMs))
            return CountdownState(active: true, nextLineIndex: 0, remainingMs: lines[0].startMs - ms, progress: min(1.0, max(0.0, Double(ms) / gap)))
        }
        let cur = indexAt(ms: ms)
        if cur >= 0 && cur + 1 < lines.count {
            let next = lines[cur + 1]
            let curEnd = lines[cur].effectiveEndMs
            if ms > curEnd && ms < next.startMs && next.startMs - curEnd >= Self.leastRestMs {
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
    private static let singerRegex = try! NSRegularExpression(pattern: #"^\s*v([12]):\s*"#, options: [.caseInsensitive])
    private static let backingRegex = try! NSRegularExpression(pattern: #"^\s*\[bg:\s*(.*)\]\s*$"#, options: [.caseInsensitive])
    private static let romanRegex = try! NSRegularExpression(pattern: #"^\s*\[roman:\s*yes\s*\]"#, options: [.caseInsensitive, .anchorsMatchLines])
    private static let markupRegex = try! NSRegularExpression(pattern: #"<[^>]+>"#)

    private final class Draft {
        var start: Int
        var end: Int?
        var text: String
        var words: [LyricWord]
        var translation: String?
        var right = false
        var background: Draft?
        var roman: String?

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
            if let m = backingRegex.firstMatch(in: line, range: range) {
                let inner = nsLine.substring(with: m.range(at: 1))
                for d in previous { d.background = backingLine(inner, shift: d.start - (previous.last?.start ?? 0)) }
                continue
            }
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

            // "v1:" and "v2:" name the singers of a duet.
            var right = false
            let rest = nsLine.substring(from: cursor)
            if let m = singerRegex.firstMatch(in: rest, range: fullRange(rest)) {
                right = (rest as NSString).substring(with: m.range(at: 1)) == "2"
                cursor += m.range.length
                if next < stamps.count && stamps[next].range.location < cursor { cursor = stamps[next].range.location }
            }

            let lastLead = lead.last ?? 0
            var newPrev: [Draft] = []
            for start in lead {
                let d = Draft(start: start)
                d.right = right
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

        return finish(drafts, shift: -offset, roman: romanRegex.firstMatch(in: text, range: fullRange(text)) != nil)
    }

    /// [bg:<00:12.00>ooh <00:12.50>yeah<00:13.00>]
    private static func backingLine(_ line: String, shift: Int) -> Draft? {
        let ns = line as NSString
        let stamps = stampRegex.matches(in: line, range: fullRange(line))
        guard let first = stamps.first, first.range.location == 0 else { return nil }
        let d = Draft(start: time(ns: ns, match: first) + shift)
        for (i, s) in stamps.enumerated() {
            let at = s.range.location + s.range.length
            let following = i + 1 < stamps.count ? stamps[i + 1] : nil
            let piece = ns.substring(with: NSRange(location: at, length: (following?.range.location ?? ns.length) - at))
            if !piece.isEmpty {
                d.words.append(LyricWord(startMs: time(ns: ns, match: s) + shift, endMs: following.map { time(ns: ns, match: $0) + shift } ?? -1, text: piece))
            } else if following == nil {
                d.end = time(ns: ns, match: s) + shift
            }
        }
        return unwrap(d) ? d : nil
    }

    /// Backing vocals are written in brackets, which the smaller letters replace. False when nothing is left.
    private static func unwrap(_ d: Draft) -> Bool {
        guard let first = d.words.first else { return false }
        d.words[0] = LyricWord(startMs: first.startMs, endMs: first.endMs, text: String(first.text.drop { $0 == "(" || $0 == "（" }))
        let last = d.words[d.words.count - 1]
        var end = last.text[...]
        while let c = end.last, c.isWhitespace { end.removeLast() }
        while let c = end.last, c == ")" || c == "）" { end.removeLast() }
        d.words[d.words.count - 1] = LyricWord(startMs: last.startMs, endMs: last.endMs, text: String(end))
        d.text = d.words.map(\.text).joined().trimmingCharacters(in: .whitespacesAndNewlines)
        return !d.text.isEmpty
    }

    /// Of several lines under one in another script, the only one in Latin letters is how it is spoken. A single one is taken for a
    /// translation. In a file marked by `LyricWriter` it is always the last one in Latin letters.
    private static func findRoman(_ d: Draft, marked: Bool) {
        guard d.roman == nil, let translation = d.translation, foreign(d.text) else { return }
        var lines = translation.components(separatedBy: "\n")
        guard let at = lines.lastIndex(where: { latin($0) && !foreign($0) }) else { return }
        if !marked, lines.count == 1 || lines.enumerated().contains(where: { $0.offset != at && !foreign($0.element) }) { return }
        d.roman = lines.remove(at: at)
        d.translation = lines.isEmpty ? nil : lines.joined(separator: "\n")
    }

    private static func latin(_ s: String) -> Bool {
        s.unicodeScalars.contains { (0x41...0x5A).contains($0.value) || (0x61...0x7A).contains($0.value) || (0xC0...0x24F).contains($0.value) || (0x1E00...0x1EFF).contains($0.value) }
    }

    static func foreign(_ s: String) -> Bool {
        s.unicodeScalars.contains { c in
            switch c.value {
            case 0x370...0x1DFF, 0x3005...0x3007, 0x3040...0x30FA, 0x30FC...0xD7FF, 0xF900...0xFAFF, 0xFF66...0xFF9D: return true
            default: return false
            }
        }
    }

    private static func finish(_ drafts: [Draft], shift: Int, roman: Bool = false) -> LyricDocument {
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
            findRoman(d, marked: roman)
            if d.text.isEmpty { continue }
            lines.append(line(d, end: end, shift: shift))
        }
        return LyricDocument(lines: lines, synced: !lines.isEmpty)
    }

    private static func line(_ d: Draft, end: Int, shift: Int) -> LyricLine {
        let words = d.words.count > 1 || d.end != nil
            ? d.words.map { LyricWord(startMs: max(0, $0.startMs + shift), endMs: max(0, ($0.endMs < 0 ? end : $0.endMs) + shift), text: $0.text) }
            : []
        return LyricLine(
            startMs: max(0, d.start + shift),
            endMs: max(0, end + shift),
            text: d.text,
            words: words,
            translation: d.translation,
            right: d.right,
            background: d.background.map { line($0, end: $0.end ?? max($0.start, end), shift: shift) },
            roman: d.roman
        )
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

    /// An element of a TTML file with what is in it, in order.
    private final class Node {
        enum Part { case text(String), element(Node) }
        let name: String
        let attributes: [String: String] // by local name
        var parts: [Part] = []

        init(name: String, attributes: [String: String]) {
            self.name = name
            self.attributes = attributes
        }

        var elements: [Node] { parts.compactMap { if case .element(let e) = $0 { return e } else { return nil } } }
        var text: String { parts.map { part in switch part { case .text(let s): return s; case .element(let e): return e.text } }.joined() }
        func all(_ wanted: String) -> [Node] { elements.flatMap { ($0.name == wanted ? [$0] : []) + $0.all(wanted) } }
    }

    private final class TreeBuilder: NSObject, XMLParserDelegate {
        let root = Node(name: "", attributes: [:])
        private lazy var open = [root]

        private func local(_ name: String) -> String { name.split(separator: ":").last.map(String.init) ?? name }

        func parser(_ parser: XMLParser, didStartElement elementName: String, namespaceURI: String?, qualifiedName qName: String?, attributes attributeDict: [String: String] = [:]) {
            let node = Node(name: local(elementName), attributes: Dictionary(attributeDict.map { (local($0.key), $0.value) }, uniquingKeysWith: { a, _ in a }))
            open[open.count - 1].parts.append(.element(node))
            open.append(node)
        }

        func parser(_ parser: XMLParser, didEndElement elementName: String, namespaceURI: String?, qualifiedName qName: String?) { open.removeLast() }

        // One text may come in several pieces.
        func parser(_ parser: XMLParser, foundCharacters string: String) {
            let node = open[open.count - 1]
            if case .text(let before)? = node.parts.last { node.parts[node.parts.count - 1] = .text(before + string) } else { node.parts.append(.text(string)) }
        }
    }

    private static func parseTtml(_ text: String) -> LyricDocument {
        guard let data = text.data(using: .utf8) else { return .empty }
        let parser = XMLParser(data: data)
        parser.shouldProcessNamespaces = true
        parser.shouldResolveExternalEntities = false
        let tree = TreeBuilder()
        parser.delegate = tree
        guard parser.parse() else { return .empty }

        // The first person to sing stands on the left, everyone else on the right; a group sings from the left.
        let agents = Dictionary(tree.root.all("agent").map { ($0.attributes["id"] ?? "", $0.attributes["type"] ?? "") }, uniquingKeysWith: { a, _ in a })
        var first: String?
        var drafts: [Draft] = []
        for p in tree.root.all("p") {
            let d = spans(p)
            for span in p.elements where span.attributes["role"] == "x-bg" {
                let b = spans(span)
                guard let begins = b.words.first?.startMs, let ends = b.words.last?.endMs else { continue }
                b.start = clock(span.attributes["begin"]) ?? begins
                b.end = clock(span.attributes["end"]) ?? ends
                if unwrap(b) { d.background = b }
            }
            guard let start = clock(p.attributes["begin"]) ?? d.words.first?.startMs else { continue }
            d.start = start
            d.end = clock(p.attributes["end"]) ?? d.words.last?.endMs
            if !d.words.isEmpty { d.text = d.words.map(\.text).joined().trimmingCharacters(in: .whitespacesAndNewlines) }
            if let agent = p.attributes["agent"], agents[agent] != "group", agents[agent] != "other" {
                if first == nil { first = agent }
                d.right = agent != first
            }
            drafts.append(d)
        }
        return finish(drafts, shift: 0)
    }

    /// The timed words right inside `p`, with its translation.
    private static func spans(_ p: Node) -> Draft {
        let d = Draft(start: 0)
        for part in p.parts {
            switch part {
            case .text(let gap):
                // Spaces between spans separate words; indentation does not.
                let bare = gap.trimmingCharacters(in: .whitespacesAndNewlines)
                if let w = d.words.last, !gap.isEmpty, !gap.contains("\n") {
                    d.words[d.words.count - 1] = LyricWord(startMs: w.startMs, endMs: w.endMs, text: w.text + gap)
                } else if !bare.isEmpty {
                    d.text += bare
                }
            case .element(let span):
                let role = span.attributes["role"]
                if role == "x-translation" {
                    d.translation = span.text.trimmingCharacters(in: .whitespacesAndNewlines)
                } else if role == "x-roman" || role == "x-romanization" {
                    let roman = span.text.trimmingCharacters(in: .whitespacesAndNewlines)
                    d.roman = roman.isEmpty ? nil : roman
                } else if role != "x-bg", let b = clock(span.attributes["begin"]), let e = clock(span.attributes["end"]) {
                    d.words.append(LyricWord(startMs: b, endMs: e, text: span.text))
                }
            }
        }
        return d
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
