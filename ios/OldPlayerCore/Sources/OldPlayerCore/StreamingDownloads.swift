import Foundation

public struct StreamingApp: Identifiable, Sendable {
    public let id: String
    let zh: String
    let en: String
    /// Extensions of downloads that only the client itself can play.
    public let locked: Set<String>
    /// Folder names that give the client away wherever they are in a path, in lower case.
    public let folders: Set<String>

    public var name: String { Tr(zh, en) }
}

/// Knows the downloads of streaming clients. Ordinary audio among them is played like any other file. Protected files
/// are only recognised, so the user learns why they are missing; nothing here decrypts them.
/// Kept in step with `StreamingDownloads.cs` and `.kt` through `shared/testdata/streaming.json`.
public enum StreamingDownloads {
    public static let apps: [StreamingApp] = [
        StreamingApp(id: "qq", zh: "QQ音乐", en: "QQ Music",
                     locked: ["qmc0", "qmc2", "qmc3", "qmcflac", "qmcogg", "mflac", "mflac0", "mgg", "mgg0", "mgg1", "mggl"], folders: ["qqmusic"]),
        StreamingApp(id: "netease", zh: "网易云音乐", en: "NetEase Cloud Music", locked: ["ncm"], folders: ["cloudmusic", "netease"]),
        StreamingApp(id: "kugou", zh: "酷狗音乐", en: "KuGou", locked: ["kgm", "kgma", "vpr", "kgg"], folders: ["kugou", "kugoumusic", "kgmusic"]),
        StreamingApp(id: "kuwo", zh: "酷我音乐", en: "Kuwo", locked: ["kwm"], folders: ["kuwo", "kuwomusic", "kwdownload"]),
        StreamingApp(id: "youtube", zh: "YouTube Music", en: "YouTube Music", locked: ["exo"],
                     folders: ["youtube music", "youtube and youtube music", "youtube 和 youtube music"]),
        StreamingApp(id: "apple", zh: "Apple Music / iTunes", en: "Apple Music / iTunes", locked: ["m4p"], folders: ["itunes", "apple music"])
    ]

    /// The client whose protected format this is, nil for anything else.
    public static func lockedBy(_ name: String) -> StreamingApp? {
        guard let dot = name.lastIndex(of: ".") else { return nil }
        let ext = name[name.index(after: dot)...].lowercased()
        return apps.first { $0.locked.contains(ext) }
    }

    /// The client whose folder this file is in, judged by the names of the folders.
    public static func placeOf(_ path: String) -> StreamingApp? {
        let parts = path.lowercased().split(omittingEmptySubsequences: false) { $0 == "/" || $0 == "\\" }.dropLast().map(String.init)
        return apps.first { app in parts.contains { app.folders.contains($0) } }
    }

    /// "3 from QQ Music, 1 from KuGou"
    public static func describe(_ locked: [String: Int]) -> String {
        apps.compactMap { app -> String? in
            guard let n = locked[app.id], n > 0 else { return nil }
            return Tr("\(app.zh) \(n) 个", "\(n) from \(app.en)")
        }.joined(separator: Tr("、", ", "))
    }
}
