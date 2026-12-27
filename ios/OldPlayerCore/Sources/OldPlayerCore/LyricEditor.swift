import Foundation

/// A line being edited. Times are nil, and those of words negative, until they are set.
public struct EditLine: Equatable, Sendable {
    public internal(set) var text: String
    public internal(set) var start: Int?
    public internal(set) var end: Int?
    public internal(set) var words: [LyricWord] = []
    public internal(set) var translation = ""
    public internal(set) var roman = ""
    public internal(set) var right = false
    public internal(set) var background: LyricLine?

    func moved(by: Int) -> EditLine {
        func at(_ ms: Int) -> Int { ms < 0 ? -1 : max(0, ms + by) }
        func all(_ words: [LyricWord]) -> [LyricWord] { words.map { LyricWord(startMs: at($0.startMs), endMs: at($0.endMs), text: $0.text) } }
        var copy = self
        copy.start = start.map { $0 + by }
        copy.end = end.map { $0 + by }
        copy.words = all(words)
        copy.background = background.map { b in
            LyricLine(startMs: at(b.startMs), endMs: at(b.endMs), text: b.text, words: all(b.words), translation: b.translation, right: b.right, background: b.background, roman: b.roman)
        }
        return copy
    }
}

/// Times lyrics by tapping along with the song, line by line or word by word, and changes their text. Every change can be undone.
/// The same is in the C# and Kotlin cores; `shared/testdata/lyric-edit.json` checks all three.
public struct LyricEditor {
    private static let lastLineMs = 8000

    public private(set) var lines: [EditLine]
    /// The line the next tap is for; as many as there are lines when all are done.
    public private(set) var line = 0
    /// The word the next tap is for; 0 at the beginning of a line.
    public private(set) var word = 0
    /// Whether each word is tapped, not only each line.
    public private(set) var byWord = false
    private var before: [(lines: [EditLine], line: Int, word: Int)] = []

    public var canUndo: Bool { !before.isEmpty }
    public var missing: Int { lines.filter { $0.start == nil }.count }
    /// Half-timed lyrics would lose the other half.
    public var canSave: Bool { !lines.isEmpty && (missing == 0 || missing == lines.count) && word == 0 }

    public init(_ d: LyricDocument) { lines = Self.read(d) }

    private static func read(_ d: LyricDocument) -> [EditLine] {
        d.lines.filter { !$0.text.isEmpty }.map { l in
            EditLine(text: l.text, start: d.synced ? l.startMs : nil, end: d.synced ? l.endMs : nil, words: l.words,
                     translation: l.translation ?? "", roman: l.roman ?? "", right: l.right, background: l.background)
        }
    }

    private mutating func remember() { before.append((lines, line, word)) }

    private static func flat(_ text: String) -> String {
        text.replacingOccurrences(of: "\r\n", with: " ").replacingOccurrences(of: "\n", with: " ").replacingOccurrences(of: "\r", with: " ").trimmingCharacters(in: .whitespacesAndNewlines)
    }

    @discardableResult
    public mutating func undo() -> Bool {
        guard let was = before.popLast() else { return false }
        (lines, line, word) = was
        return true
    }

    public mutating func setByWord(_ on: Bool) {
        guard on != byWord else { return }
        byWord = on
        if word > 0 { select(line) }
    }

    /// Goes on from this line.
    public mutating func select(_ to: Int) {
        if word > 0 { // the line that was begun
            remember()
            lines[line].words = []
        }
        line = min(max(0, to), lines.count)
        word = 0
    }

    /// The line or word begins now.
    public mutating func tap(_ at: Int) {
        guard line < lines.count else { return }
        let ms = max(0, at)
        remember()
        if !byWord {
            lines[line].start = ms
            lines[line].end = nil
            lines[line].words = []
            line += 1
            return
        }
        var words = lines[line].words
        if word == 0 {
            words = LyricLine(startMs: 0, endMs: 0, text: lines[line].text, words: [], translation: nil).karaokeWords().map { LyricWord(startMs: -1, endMs: -1, text: $0.text) }
            lines[line].start = ms
        }
        let from = word > 0 ? max(ms, words[word - 1].startMs) : ms
        if word > 0 { words[word - 1] = LyricWord(startMs: words[word - 1].startMs, endMs: from, text: words[word - 1].text) }
        words[word] = LyricWord(startMs: from, endMs: words[word].endMs, text: words[word].text)
        lines[line].end = nil
        lines[line].words = words
        word += 1
        if word == words.count { (line, word) = (line + 1, 0) }
    }

    /// The line before the cursor ends now, when a rest follows.
    public mutating func stop(_ ms: Int) {
        guard word == 0, line > 0, let start = lines[line - 1].start, ms > start else { return }
        remember()
        lines[line - 1].end = ms
        if let w = lines[line - 1].words.last {
            lines[line - 1].words[lines[line - 1].words.count - 1] = LyricWord(startMs: w.startMs, endMs: max(ms, w.startMs), text: w.text)
        }
    }

    /// Moves one line with everything in it.
    public mutating func move(_ i: Int, by: Int) {
        guard lines.indices.contains(i), let start = lines[i].start else { return }
        remember()
        lines[i] = lines[i].moved(by: max(by, -start))
    }

    public mutating func moveAll(by: Int) {
        guard by != 0, let first = lines.compactMap(\.start).min() else { return }
        remember()
        lines = lines.map { $0.moved(by: max(by, -first)) }
    }

    /// Another text keeps the times of the line, but not those of its words.
    public mutating func setText(_ i: Int, _ to: String) {
        let text = Self.flat(to)
        guard !text.isEmpty, text != lines[i].text else { return }
        remember()
        lines[i].text = text
        lines[i].words = []
        if i == line { word = 0 }
    }

    public mutating func setExtras(_ i: Int, translation: String, roman: String, right: Bool) {
        remember()
        lines[i].translation = translation.replacingOccurrences(of: "\r\n", with: "\n").trimmingCharacters(in: .whitespacesAndNewlines)
        lines[i].roman = roman.replacingOccurrences(of: "\r\n", with: "\n").trimmingCharacters(in: .whitespacesAndNewlines)
        lines[i].right = right
    }

    public mutating func insert(at: Int, _ what: String) {
        let text = Self.flat(what)
        guard !text.isEmpty else { return }
        remember()
        let to = min(max(0, at), lines.count)
        lines.insert(EditLine(text: text), at: to)
        if to < line { line += 1 }
    }

    public mutating func remove(_ i: Int) {
        remember()
        lines.remove(at: i)
        if i < line { line -= 1 } else if i == line { word = 0 }
    }

    /// Begins anew with other lyrics in any format.
    public mutating func replace(_ text: String) {
        remember()
        lines = Self.read(LyricParser.parse(text))
        (line, word) = (0, 0)
    }

    /// Takes all times away.
    public mutating func clear() {
        remember()
        for i in lines.indices {
            lines[i].start = nil
            lines[i].end = nil
            lines[i].words = []
            lines[i].background = nil
        }
        (line, word) = (0, 0)
    }

    /// The lines that have times, or the bare text when none has.
    public func document() -> LyricDocument {
        let timed = lines.enumerated().compactMap { i, l in l.start.map { (order: i, start: $0, line: l) } }.sorted { ($0.start, $0.order) < ($1.start, $1.order) }
        if timed.isEmpty { return LyricDocument(lines: lines.map { LyricLine(startMs: 0, endMs: 0, text: $0.text, words: [], translation: nil) }, synced: false) }
        return LyricDocument(lines: timed.enumerated().map { i, t in
            let l = t.line
            let end = l.end ?? (i + 1 < timed.count ? timed[i + 1].start : t.start + Self.lastLineMs)
            let whole = !l.words.isEmpty && l.words.allSatisfy { $0.startMs >= 0 } && (l.words.count > 1 || l.end != nil)
            let words = whole ? l.words.map { $0.endMs < 0 ? LyricWord(startMs: $0.startMs, endMs: max($0.startMs, end), text: $0.text) : $0 } : []
            return LyricLine(startMs: t.start, endMs: end, text: l.text, words: words, translation: l.translation.isEmpty ? nil : l.translation,
                             right: l.right, background: l.background, roman: l.roman.isEmpty ? nil : l.roman)
        }, synced: true)
    }
}
