import Foundation

/// What headsets, car radios and the lock screen are told about the song. They only know a title and an artist, so the line being
/// sung has to take the place of one of them.
public enum SessionWords: String, CaseIterable, Identifiable, Sendable {
    case off = "Off", title = "Title", artist = "Artist"

    public var id: String { rawValue }

    public func about(_ t: Track, line: String) -> (title: String, artist: String) {
        if self == .off || line.trimmingCharacters(in: .whitespaces).isEmpty { return (t.displayTitle, t.displayArtist) }
        return self == .title ? (line, "\(t.displayTitle) - \(t.displayArtist)") : (t.displayTitle, line)
    }
}

extension LyricLook {
    /// What stands under a line where there is room for one more: its translation, how it is spoken, or nothing.
    public func under(_ line: LyricLine) -> String? {
        if translation, let t = line.translation?.components(separatedBy: "\n").first, !t.isEmpty { return t }
        return roman ? line.reading?.text ?? line.roman : nil
    }
}
