import Foundation

public struct M3uEntry: Equatable, Sendable {
    public let pathOrUri: String
    public let titleHint: String?
    public let artistHint: String?
    public let durationSeconds: Int?

    public init(pathOrUri: String, titleHint: String?, artistHint: String?, durationSeconds: Int?) {
        self.pathOrUri = pathOrUri
        self.titleHint = titleHint
        self.artistHint = artistHint
        self.durationSeconds = durationSeconds
    }
}

/// Exact port of `M3u.kt` / `M3u.cs`.
public enum M3u {
    public static func export(_ tracks: [Track]) -> String {
        var lines = ["#EXTM3U"]
        for t in tracks {
            let secs = t.durationMs > 0 ? Int((Double(t.durationMs) / 1000.0).rounded()) : -1
            let label = t.artist.isEmpty ? t.displayTitle : "\(t.artist) - \(t.displayTitle)"
            lines.append("#EXTINF:\(secs),\(label)")
            lines.append(t.uri)
        }
        return lines.joined(separator: "\n") + "\n"
    }

    public static func parse(_ data: Data) -> [M3uEntry] {
        parse(TextFile.decode(data))
    }

    public static func parse(_ text: String) -> [M3uEntry] {
        var entries: [M3uEntry] = []
        var title: String?
        var artist: String?
        var duration: Int?

        let normalized = text.replacingOccurrences(of: "\r\n", with: "\n").replacingOccurrences(of: "\r", with: "\n")
        for raw in normalized.split(separator: "\n", omittingEmptySubsequences: false) {
            let line = raw.trimmingCharacters(in: .whitespaces)
            if line.isEmpty { continue }
            if line.lowercased().hasPrefix("#extinf:") {
                let body = String(line.dropFirst("#EXTINF:".count))
                if let comma = body.firstIndex(of: ",") {
                    let durStr = body[..<comma].trimmingCharacters(in: .whitespaces)
                    if let d = Int(durStr), d >= 0 { duration = d }
                    let info = body[body.index(after: comma)...].trimmingCharacters(in: .whitespaces)
                    if let dashRange = info.range(of: " - ") {
                        artist = info[..<dashRange.lowerBound].trimmingCharacters(in: .whitespaces)
                        title = info[dashRange.upperBound...].trimmingCharacters(in: .whitespaces)
                    } else {
                        artist = nil
                        title = info
                    }
                }
                continue
            }
            if line.hasPrefix("#") { continue }
            entries.append(M3uEntry(pathOrUri: line, titleHint: title, artistHint: artist, durationSeconds: duration))
            title = nil
            artist = nil
            duration = nil
        }
        return entries
    }

    public static func match(entries: [M3uEntry], library: [Track]) -> (matched: [Track], total: Int) {
        var byUri: [String: Track] = [:]
        var byFile: [String: [Track]] = [:]
        var byArtistTitle: [String: [Track]] = [:]
        var byTitle: [String: [Track]] = [:]

        for t in library {
            let uriKey = t.uri.replacingOccurrences(of: "\\", with: "/").lowercased()
            if byUri[uriKey] == nil { byUri[uriKey] = t }
            let name = fileNameOf(t.uri).lowercased()
            if !name.isEmpty { byFile[name, default: []].append(t) }
            if !t.title.isEmpty {
                let tt = t.title.trimmingCharacters(in: .whitespaces).lowercased()
                byTitle[tt, default: []].append(t)
                if !t.artist.isEmpty {
                    let key = "\(t.artist.trimmingCharacters(in: .whitespaces).lowercased())\u{001F}\(tt)"
                    byArtistTitle[key, default: []].append(t)
                }
            }
        }

        var matched: [Track] = []
        for e in entries {
            let raw = unwrapFileUri(e.pathOrUri)
            let norm = raw.replacingOccurrences(of: "\\", with: "/").lowercased()
            var hit = byUri[norm] ?? byUri[e.pathOrUri.replacingOccurrences(of: "\\", with: "/").lowercased()]
            if hit == nil {
                let name = fileNameOf(raw).lowercased()
                if !name.isEmpty, let candidates = byFile[name], !candidates.isEmpty {
                    hit = pickByDuration(candidates, seconds: e.durationSeconds)
                }
            }
            if hit == nil, let titleHint = e.titleHint, !titleHint.trimmingCharacters(in: .whitespaces).isEmpty {
                let tt = titleHint.trimmingCharacters(in: .whitespaces).lowercased()
                if let aa = e.artistHint?.trimmingCharacters(in: .whitespaces).lowercased(), !aa.isEmpty,
                   let list = byArtistTitle["\(aa)\u{001F}\(tt)"], !list.isEmpty {
                    hit = pickByDuration(list, seconds: e.durationSeconds)
                } else if let list = byTitle[tt], !list.isEmpty {
                    hit = pickByDuration(list, seconds: e.durationSeconds)
                }
            }
            if let hit { matched.append(hit) }
        }
        return (matched, entries.count)
    }

    private static func pickByDuration(_ list: [Track], seconds: Int?) -> Track {
        guard list.count > 1, let seconds, seconds > 0 else { return list[0] }
        return list.min { abs(Double($0.durationMs) / 1000.0 - Double(seconds)) < abs(Double($1.durationMs) / 1000.0 - Double(seconds)) } ?? list[0]
    }

    private static func unwrapFileUri(_ value: String) -> String {
        guard value.lowercased().hasPrefix("file://"), let url = URL(string: value) else { return value }
        return url.path
    }

    private static func fileNameOf(_ path: String) -> String {
        let s = path.replacingOccurrences(of: "\\", with: "/")
        return String(s.split(separator: "/").last ?? "")
    }
}
