import Foundation

public struct CueTrack: Equatable, Sendable {
    public let file: String
    public let number: Int
    public let title: String
    public let artist: String
    public let start: Double
    public let end: Double?

    public init(file: String, number: Int, title: String, artist: String, start: Double, end: Double?) {
        self.file = file
        self.number = number
        self.title = title
        self.artist = artist
        self.start = start
        self.end = end
    }
}

/// Exact port of `CueSheet.kt`.
public struct CueSheet: Equatable, Sendable {
    public let album: String
    public let albumArtist: String
    public let genre: String
    public let year: Int
    public let tracks: [CueTrack]

    private struct Draft {
        var file: String
        let number: Int
        var title: String = ""
        var artist: String = ""
        var start: Double? = nil
    }

    private static let valueRegex = try! NSRegularExpression(pattern: #"^"(.*?)"|^(\S+)"#)
    private static let fileRegex = try! NSRegularExpression(pattern: #"^"(.*)"|^(.+?)\s+\S+$"#)

    public static func parse(_ text: String) -> CueSheet {
        var album = ""
        var albumArtist = ""
        var genre = ""
        var file = ""
        var year = 0
        var drafts: [Draft] = []

        let normalized = text.replacingOccurrences(of: "\r\n", with: "\n").replacingOccurrences(of: "\r", with: "\n")
        for raw in normalized.split(separator: "\n", omittingEmptySubsequences: false) {
            let line = raw.trimmingCharacters(in: .whitespacesAndNewlines)
            if line.isEmpty { continue }
            let wordEnd = line.firstIndex(where: { $0.isWhitespace }) ?? line.endIndex
            let word = line[..<wordEnd].uppercased()
            let rest = line[wordEnd...].trimmingCharacters(in: .whitespaces)

            switch word {
            case "REM":
                if rest.count >= 6 && rest.prefix(6).lowercased() == "genre " {
                    genre = value(String(rest.dropFirst(6)))
                } else if rest.count >= 5 && rest.prefix(5).lowercased() == "date " {
                    let dateVal = value(String(rest.dropFirst(5)))
                    year = Int(dateVal.prefix(4)) ?? 0
                }
            case "FILE":
                file = matchFile(rest)
            case "TRACK":
                let numStr = rest.prefix(while: { !$0.isWhitespace })
                if let num = Int(numStr) {
                    drafts.append(Draft(file: file, number: num))
                }
            case "TITLE":
                if !drafts.isEmpty {
                    drafts[drafts.count - 1].title = value(rest)
                } else {
                    album = value(rest)
                }
            case "PERFORMER":
                if !drafts.isEmpty {
                    drafts[drafts.count - 1].artist = value(rest)
                } else {
                    albumArtist = value(rest)
                }
            case "INDEX":
                let parts = rest.split(whereSeparator: { $0.isWhitespace })
                // FILE may appear between INDEX 00 and 01; the file named last owns the track.
                if parts.count >= 2, Int(parts[0]) == 1, !drafts.isEmpty {
                    drafts[drafts.count - 1].start = parseTime(String(parts[1]))
                    drafts[drafts.count - 1].file = file
                }
            default:
                break
            }
        }

        let usable = drafts.filter { $0.start != nil }
        let tracks = usable.enumerated().map { idx, t in
            let following = idx + 1 < usable.count ? usable[idx + 1] : nil
            let end = (following?.file == t.file) ? following?.start : nil
            return CueTrack(
                file: t.file,
                number: t.number,
                title: t.title,
                artist: t.artist.isEmpty ? albumArtist : t.artist,
                start: t.start!,
                end: end
            )
        }
        return CueSheet(album: album, albumArtist: albumArtist, genre: genre, year: year, tracks: tracks)
    }

    private static func value(_ s: String) -> String {
        let trimmed = s.trimmingCharacters(in: .whitespaces)
        let ns = trimmed as NSString
        let range = NSRange(location: 0, length: ns.length)
        if let m = valueRegex.firstMatch(in: trimmed, range: range), m.range(at: 1).location != NSNotFound {
            return ns.substring(with: m.range(at: 1))
        }
        return trimmed
    }

    private static func matchFile(_ s: String) -> String {
        let ns = s as NSString
        let range = NSRange(location: 0, length: ns.length)
        guard let m = fileRegex.firstMatch(in: s, range: range) else { return "" }
        if m.range(at: 1).location != NSNotFound {
            return ns.substring(with: m.range(at: 1))
        }
        if m.range(at: 2).location != NSNotFound {
            return ns.substring(with: m.range(at: 2))
        }
        return ""
    }

    /// mm:ss:ff with 75 frames per second.
    private static func parseTime(_ s: String) -> Double? {
        let parts = s.split(separator: ":").compactMap { Int($0) }
        guard parts.count == 3 else { return nil }
        return Double(parts[0] * 60 + parts[1]) + Double(parts[2]) / 75.0
    }
}

extension CueSheet {
    /// Locations refer to actual encoded frames, not the input's estimated duration.
    public static func write(file: String, album: String, albumArtist: String, genre: String, year: Int,
                             tracks: [(title: String, artist: String, start: Double)]) -> String {
        func quoted(_ s: String) -> String {
            let safe = s.replacingOccurrences(of: "\"", with: "'").replacingOccurrences(of: "\n", with: " ").replacingOccurrences(of: "\r", with: " ")
            return "\"\(safe)\""
        }
        var lines: [String] = []
        if !genre.isEmpty { lines.append("REM GENRE \(quoted(genre))") }
        if year > 0 { lines.append("REM DATE \(year)") }
        if !albumArtist.isEmpty { lines.append("PERFORMER \(quoted(albumArtist))") }
        if !album.isEmpty { lines.append("TITLE \(quoted(album))") }
        lines.append("FILE \(quoted(file)) WAVE")
        for (i, track) in tracks.enumerated() {
            lines.append(String(format: "  TRACK %02d AUDIO", i + 1))
            if !track.title.isEmpty { lines.append("    TITLE \(quoted(track.title))") }
            if !track.artist.isEmpty { lines.append("    PERFORMER \(quoted(track.artist))") }
            let frames = Int((track.start * 75).rounded(.toNearestOrEven))
            lines.append(String(format: "    INDEX 01 %02d:%02d:%02d", frames / 4500, frames / 75 % 60, frames % 75))
        }
        return lines.joined(separator: "\r\n") + "\r\n"
    }
}
