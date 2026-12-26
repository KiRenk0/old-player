import CryptoKit
import Foundation

/// Optional album cover lookup via MusicBrainz + Cover Art Archive.
/// Sends album and artist names only when enabled by the user. Exact port of `OnlineCovers.kt`.
public final class OnlineCovers: @unchecked Sendable {
    public static let shared = OnlineCovers()
    private static let maxBytes = 5 * 1024 * 1024
    private static let missTtlSec: TimeInterval = 7 * 86_400

    private let rateLock = NSLock()
    private var lastQueryDate: Date = .distantPast

    public init() {}

    public static func cacheKey(for track: Track) -> String {
        let artist = (track.albumArtist.isEmpty ? track.artist : track.albumArtist)
            .trimmingCharacters(in: .whitespacesAndNewlines)
            .lowercased()
        let album = track.album.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let digest = Insecure.SHA1.hash(data: Data("\(artist)\n\(album)".utf8))
        return digest.map { String(format: "%02x", $0) }.joined()
    }

    public static func parseMbid(json: String) -> String? {
        guard let data = json.data(using: .utf8),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let list = root["release-groups"] as? [[String: Any]] else {
            return nil
        }
        for item in list {
            if let id = item["id"] as? String, !id.isEmpty {
                return id
            }
        }
        return nil
    }

    public func find(
        track: Track,
        cacheFolder: URL?,
        fetch: ((_ artist: String, _ album: String) async -> Data?)? = nil
    ) async -> Data? {
        let album = track.album.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !album.isEmpty else { return nil }
        let artist = (track.albumArtist.isEmpty ? track.artist : track.albumArtist)
            .trimmingCharacters(in: .whitespacesAndNewlines)
        let key = Self.cacheKey(for: track)
        let imgUrl = cacheFolder?.appendingPathComponent("\(key).jpg")
        let missUrl = cacheFolder?.appendingPathComponent("\(key).miss")
        let fm = FileManager.default

        if let imgUrl, fm.fileExists(atPath: imgUrl.path),
           let existing = try? Data(contentsOf: imgUrl), !existing.isEmpty {
            return existing
        }
        if let missUrl, fm.fileExists(atPath: missUrl.path),
           let attrs = try? fm.attributesOfItem(atPath: missUrl.path),
           let mod = attrs[.modificationDate] as? Date,
           Date().timeIntervalSince(mod) < Self.missTtlSec {
            return nil
        }

        let result: Data?
        if let fetch {
            result = await fetch(artist, album)
        } else {
            result = await fetchFromNetwork(artist: artist, album: album)
        }

        if let cacheFolder {
            try? fm.createDirectory(at: cacheFolder, withIntermediateDirectories: true)
            if let result, !result.isEmpty, result.count <= Self.maxBytes, let imgUrl {
                try? result.write(to: imgUrl, options: .atomic)
                if let missUrl { try? fm.removeItem(at: missUrl) }
            } else if let missUrl {
                try? Data().write(to: missUrl, options: .atomic)
            }
        }
        if let result, !result.isEmpty, result.count <= Self.maxBytes {
            return result
        }
        return nil
    }

    private func waitForRateLimit() async {
        let delay: TimeInterval = {
            rateLock.lock()
            defer { rateLock.unlock() }
            let elapsed = Date().timeIntervalSince(lastQueryDate)
            let wait = max(0, 1.1 - elapsed)
            lastQueryDate = Date().addingTimeInterval(wait)
            return wait
        }()
        if delay > 0 {
            try? await Task.sleep(nanoseconds: UInt64(delay * 1_000_000_000))
        }
    }

    private func fetchFromNetwork(artist: String, album: String) async -> Data? {
        await waitForRateLimit()
        let escAlbum = Self.escapeQuery(album)
        let query: String
        if !artist.isEmpty {
            query = "releasegroup:\"\(escAlbum)\" AND artist:\"\(Self.escapeQuery(artist))\""
        } else {
            query = "releasegroup:\"\(escAlbum)\""
        }

        var comps = URLComponents(string: "https://musicbrainz.org/ws/2/release-group/")
        comps?.queryItems = [
            URLQueryItem(name: "query", value: query),
            URLQueryItem(name: "fmt", value: "json"),
            URLQueryItem(name: "limit", value: "3")
        ]
        guard let mbUrl = comps?.url else { return nil }
        var mbReq = URLRequest(url: mbUrl)
        mbReq.timeoutInterval = 15
        mbReq.setValue("OldPlayer/1.9 (https://github.com/KiRenk0/old-player)", forHTTPHeaderField: "User-Agent")

        guard let (mbData, mbResp) = try? await URLSession.shared.data(for: mbReq),
              let mbHttp = mbResp as? HTTPURLResponse, (200...299).contains(mbHttp.statusCode),
              let mbid = Self.parseMbid(json: String(decoding: mbData, as: UTF8.self)),
              let artUrl = URL(string: "https://coverartarchive.org/release-group/\(mbid)/front-500") else {
            return nil
        }

        var artReq = URLRequest(url: artUrl)
        artReq.timeoutInterval = 15
        artReq.setValue("OldPlayer/1.9 (https://github.com/KiRenk0/old-player)", forHTTPHeaderField: "User-Agent")

        guard let (artData, artResp) = try? await URLSession.shared.data(for: artReq),
              let artHttp = artResp as? HTTPURLResponse, (200...299).contains(artHttp.statusCode),
              !artData.isEmpty, artData.count <= Self.maxBytes else {
            return nil
        }
        return artData
    }

    private static func escapeQuery(_ s: String) -> String {
        s.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"")
    }
}
