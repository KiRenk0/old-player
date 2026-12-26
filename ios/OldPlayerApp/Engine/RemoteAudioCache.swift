import CryptoKit
import Foundation
import OldPlayerCore
import UIKit

/// Downloads and LRU-caches remote `src://{sourceId}/{path}` audio tracks under `Caches/remote-cache/`.
actor RemoteAudioCache {
    static let maxBytes: Int64 = 1024 * 1024 * 1024 // 1024 MB cap matching Android parity

    private let cacheDir: URL

    init() {
        let caches = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
        self.cacheDir = caches.appendingPathComponent("remote-cache", isDirectory: true)
        try? FileManager.default.createDirectory(at: cacheDir, withIntermediateDirectories: true)
    }

    func cacheSizeBytes() -> Int64 {
        let fm = FileManager.default
        guard let items = try? fm.contentsOfDirectory(at: cacheDir, includingPropertiesForKeys: [.fileSizeKey]) else { return 0 }
        return items.reduce(0) { acc, url in
            let s = (try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0
            return acc + Int64(s)
        }
    }

    func clearCache() {
        let fm = FileManager.default
        try? fm.removeItem(at: cacheDir)
        try? fm.createDirectory(at: cacheDir, withIntermediateDirectories: true)
    }

    func resolveLocalFile(for track: Track, sources: [SourceConfig]) async throws -> URL {
        guard let parsed = SourceUri.parse(track.uri),
              let src = sources.first(where: { $0.id == parsed.sourceId }) else {
            throw URLError(.fileDoesNotExist)
        }
        let ext = track.codec.isEmpty ? ((parsed.path as NSString).pathExtension.isEmpty ? "mp3" : (parsed.path as NSString).pathExtension) : track.codec.lowercased()
        let keyHash = SHA256.hash(data: Data(track.uri.utf8)).prefix(16).map { String(format: "%02x", $0) }.joined()
        let target = cacheDir.appendingPathComponent("\(keyHash).\(ext)")

        if FileManager.default.fileExists(atPath: target.path) {
            try? FileManager.default.setAttributes([.modificationDate: Date()], ofItemAtPath: target.path)
            return target
        }

        let password = KeychainStore.load(key: "source.\(src.id)") ?? ""
        let req: URLRequest
        switch src.kind {
        case .webDav:
            let client = try WebDavClient(config: src, password: password)
            req = client.makeRequest(path: parsed.path)
        case .subsonic:
            let client = try SubsonicClient(config: src, password: password)
            let songId = parsed.path.hasPrefix("song/") ? String(parsed.path.dropFirst("song/".count)) : parsed.path
            req = client.streamRequest(songId: songId)
        }

        let (tempUrl, resp) = try await URLSession.shared.download(for: req)
        let code = (resp as? HTTPURLResponse)?.statusCode ?? 0
        guard (200...299).contains(code) else {
            try? FileManager.default.removeItem(at: tempUrl)
            throw URLError(.badServerResponse)
        }
        try? FileManager.default.removeItem(at: target)
        try FileManager.default.moveItem(at: tempUrl, to: target)
        trimIfNeeded()
        return target
    }

    func fetchCover(for track: Track, sources: [SourceConfig]) async -> UIImage? {
        guard let parsed = SourceUri.parse(track.uri),
              let src = sources.first(where: { $0.id == parsed.sourceId }) else { return nil }
        let password = KeychainStore.load(key: "source.\(src.id)") ?? ""
        switch src.kind {
        case .webDav:
            guard let client = try? WebDavClient(config: src, password: password) else { return nil }
            let dir = (parsed.path as NSString).deletingLastPathComponent
            for name in ["cover.jpg", "folder.jpg", "cover.png"] {
                let p = dir.isEmpty ? name : "\(dir)/\(name)"
                if let data = await client.fetchData(path: p), let img = UIImage(data: data) { return img }
            }
            return nil
        case .subsonic:
            guard let client = try? SubsonicClient(config: src, password: password) else { return nil }
            let songId = parsed.path.hasPrefix("song/") ? String(parsed.path.dropFirst("song/".count)) : parsed.path
            guard let (data, resp) = try? await URLSession.shared.data(for: client.coverArtRequest(songId: songId)),
                  let http = resp as? HTTPURLResponse, (200...299).contains(http.statusCode) else { return nil }
            return UIImage(data: data)
        }
    }

    func fetchLyrics(for track: Track, sources: [SourceConfig]) async -> String? {
        guard let parsed = SourceUri.parse(track.uri),
              let src = sources.first(where: { $0.id == parsed.sourceId }) else { return nil }
        let password = KeychainStore.load(key: "source.\(src.id)") ?? ""
        switch src.kind {
        case .webDav:
            guard let client = try? WebDavClient(config: src, password: password) else { return nil }
            let base = (parsed.path as NSString).deletingPathExtension
            for ext in ["ttml", "spl", "lrc", "srt"] {
                if let data = await client.fetchData(path: "\(base).\(ext)") {
                    return TextFile.decode(data)
                }
            }
            return nil
        case .subsonic:
            guard let client = try? SubsonicClient(config: src, password: password) else { return nil }
            return await client.fetchLyrics(artist: track.artist, title: track.displayTitle)
        }
    }

    private func trimIfNeeded() {
        let fm = FileManager.default
        guard var urls = try? fm.contentsOfDirectory(at: cacheDir, includingPropertiesForKeys: [.fileSizeKey, .contentModificationDateKey]) else { return }
        var total: Int64 = urls.reduce(0) { $0 + Int64((try? $1.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0) }
        guard total > Self.maxBytes else { return }
        urls.sort {
            let d1 = (try? $0.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) ?? .distantPast
            let d2 = (try? $1.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) ?? .distantPast
            return d1 < d2
        }
        for url in urls where total > Self.maxBytes {
            let size = Int64((try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0)
            try? fm.removeItem(at: url)
            total -= size
        }
    }
}
