import Foundation

/// How lyrics are shown. As it stands here they look as they always did.
public struct LyricLook: Equatable, Sendable {
    /// Times the size a skin gives them.
    public var scale = 1.0
    /// A family the system knows; empty for the usual one.
    public var font = ""
    public var centered = false
    /// Times the usual distance between lines.
    public var spacing = 1.0
    public var blur = true
    public var glow = true
    public var translation = true
    public var roman = true

    public init() {}
}

/// Writes lyrics as LRC, so that `LyricParser` and other players read the same again. `shared/testdata/lyric-edit.json` checks all ports.
public enum LyricWriter {
    private static let lastLineMs = 8000

    /// `words`: with the times of the words (enhanced LRC) where there are any.
    /// `head`: tags for the top, such as "ti" with the title. Empty ones are left out.
    public static func lrc(_ d: LyricDocument, words: Bool, head: [(name: String, value: String)] = []) -> String {
        guard d.synced else { return d.lines.map(\.text).joined(separator: "\n") + "\n" }
        var s = ""
        for (name, value) in head {
            let clean = value.replacingOccurrences(of: "\n", with: " ").replacingOccurrences(of: "]", with: ")").trimmingCharacters(in: .whitespacesAndNewlines)
            if !clean.isEmpty { s += "[\(name):\(clean)]\n" }
        }
        // Without a translation in another script beside it, nobody could tell a transliteration from one.
        let unclear = d.lines.contains { l in
            guard l.roman != nil else { return false }
            guard let translation = l.translation else { return true }
            return translation.components(separatedBy: "\n").contains { !LyricParser.foreign($0) }
        }
        if unclear { s += "[roman:yes]\n" }
        let duet = d.lines.contains { $0.right }
        // Two lines with one time would read as a line and its translation.
        var starts: [Int] = []
        for l in d.lines { starts.append(max(round(l.startMs), (starts.last ?? -1) + 1)) }
        for (i, l) in d.lines.enumerated() {
            let start = stamp(starts[i] * 10, "[", "]")
            s += start
            if duet { s += l.right ? "v2:" : "v1:" }
            let timed = words && !l.words.isEmpty
            s += (timed ? self.words(l) : l.text) + "\n"
            if let b = l.background {
                s += "[bg:" + (words && !b.words.isEmpty ? self.words(b) : stamp(b.startMs, "<", ">") + b.text + stamp(b.endMs, "<", ">")) + "]\n"
            }
            for extra in [l.translation, l.roman].compactMap({ $0 }) {
                for line in extra.components(separatedBy: "\n") { s += start + line + "\n" }
            }
            // A stamp without words says where the singing ends.
            let rests = i + 1 < starts.count ? round(l.endMs) < starts[i + 1] : l.endMs != l.startMs + lastLineMs
            if !timed, round(l.endMs) > starts[i], rests { s += stamp(l.endMs, "[", "]") + "\n" }
        }
        return s
    }

    private static func words(_ l: LyricLine) -> String {
        var s = ""
        var at: Int?
        for w in l.words {
            if let at, round(at) != round(w.startMs) { s += stamp(at, "<", ">") }
            s += stamp(w.startMs, "<", ">") + w.text
            at = w.endMs
        }
        guard let end = at else { return s }
        s += stamp(end, "<", ">")
        if round(l.endMs) > round(end) { s += stamp(l.endMs, "<", ">") }
        return s
    }

    private static func round(_ ms: Int) -> Int { (max(0, ms) + 5) / 10 }

    private static func stamp(_ ms: Int, _ open: String, _ close: String) -> String {
        let t = round(ms)
        return open + String(format: "%02d:%02d.%02d", t / 6000, t / 100 % 60, t % 100) + close
    }
}
