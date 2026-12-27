import Foundation

public enum ExtraSourceParsers {
    public static func parseJellyfinItems(json: String, sourceId: String) -> [Track] {
        guard let data = json.data(using: .utf8),
              let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let items = obj["Items"] as? [[String: Any]] else { return [] }
        return items.compactMap { el -> Track? in
            guard let id = el["Id"] as? String, !id.isEmpty else { return nil }
            let artists = (el["Artists"] as? [String])?.joined(separator: ", ") ?? ""
            let ticks = (el["RunTimeTicks"] as? NSNumber)?.int64Value ?? 0
            return Track(
                uri: SourceUri.make(id: sourceId, path: "item/\(id)"),
                title: el["Name"] as? String ?? "",
                artist: artists,
                album: el["Album"] as? String ?? "",
                albumArtist: el["AlbumArtist"] as? String ?? artists,
                year: (el["ProductionYear"] as? NSNumber)?.intValue ?? 0,
                trackNo: (el["IndexNumber"] as? NSNumber)?.intValue ?? 0,
                discNo: (el["ParentIndexNumber"] as? NSNumber)?.intValue ?? 0,
                durationMs: ticks / 10_000,
                codec: ((el["Container"] as? String) ?? "").uppercased()
            )
        }
    }

    public static func parseFtpMlsd(_ text: String) -> [RemoteEntry] {
        var out: [RemoteEntry] = []
        for raw in text.split(separator: "\n") {
            let line = raw.trimmingCharacters(in: CharacterSet(charactersIn: "\r\n"))
            guard let sp = line.firstIndex(of: " ") else { continue }
            let facts = line[..<sp]
            let name = String(line[line.index(after: sp)...]).trimmingCharacters(in: .whitespaces)
            if name.isEmpty || name == "." || name == ".." { continue }
            var isDir = false; var size: Int64 = 0
            for part in facts.split(separator: ";") {
                guard let eq = part.firstIndex(of: "=") else { continue }
                let k = part[..<eq].lowercased()
                let v = part[part.index(after: eq)...]
                if k == "type" { isDir = v.lowercased() == "dir" }
                else if k == "size" { size = Int64(v) ?? 0 }
            }
            if isDir { size = 0 }
            out.append(RemoteEntry(path: name, isFolder: isDir, size: size, modifiedAt: 0))
        }
        return out
    }
}
