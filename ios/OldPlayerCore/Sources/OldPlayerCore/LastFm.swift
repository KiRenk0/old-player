import CryptoKit
import Foundation

public struct LastFmConfig: Sendable {
    public let enabled: Bool
    public let nowPlaying: Bool
    public let apiKey: String
    public let apiSecret: String
    public let username: String
    public let sessionKey: String

    public init(enabled: Bool, nowPlaying: Bool, apiKey: String, apiSecret: String, username: String, sessionKey: String) {
        self.enabled = enabled
        self.nowPlaying = nowPlaying
        self.apiKey = apiKey
        self.apiSecret = apiSecret
        self.username = username
        self.sessionKey = sessionKey
    }

    public var hasReadCredentials: Bool { !apiKey.isEmpty && !username.isEmpty }
    public var hasWriteCredentials: Bool { enabled && !apiKey.isEmpty && !apiSecret.isEmpty && !sessionKey.isEmpty }
}

public struct LastFmScrobble: Codable, Equatable, Sendable {
    public let artist: String
    public let track: String
    public let album: String
    public let timestampSec: Int64
    public let durationSec: Int
    public let trackNo: Int

    public init(artist: String, track: String, album: String, timestampSec: Int64, durationSec: Int, trackNo: Int) {
        self.artist = artist; self.track = track; self.album = album
        self.timestampSec = timestampSec; self.durationSec = durationSec; self.trackNo = trackNo
    }
}

public struct LastFmRecentTrack: Identifiable, Sendable {
    public var id: String { "\(playedAtSec)-\(artist)-\(track)" }
    public let artist: String
    public let track: String
    public let album: String
    public let playedAtSec: Int64
    public let nowPlaying: Bool
}

public struct LastFmStats: Sendable {
    public let user: String
    public let totalScrobbles: Int64
    public let period: String
    public let topArtists: [PlayStat]
    public let topTracks: [PlayStat]
    public let topAlbums: [PlayStat]
    public let recentTracks: [LastFmRecentTrack]
}

public struct LastFmFlushResult: Sendable {
    public let submitted: Int
    public let remaining: Int
    public let error: String?
}

public struct LastFmException: Error, LocalizedError {
    public let code: Int
    public let message: String
    public var isAuthError: Bool { code == 4 || code == 9 || code == 10 || code == 26 }
    public var errorDescription: String? { message }
}

/// Last.fm API 2.0 client. Disabled by default until configured and enabled by the user.
/// Exact port of `LastFm.kt`.
public final class LastFmClient: @unchecked Sendable {
    public static let defaultBaseUrl = "https://ws.audioscrobbler.com/2.0/"
    private let baseUrl: String

    public init(baseUrl: String = LastFmClient.defaultBaseUrl) {
        self.baseUrl = baseUrl
    }

    public static func sign(params: [String: String], apiSecret: String) -> String {
        let sortedKeys = params.keys.filter { $0 != "format" && $0 != "callback" }.sorted()
        var raw = ""
        for k in sortedKeys {
            raw.append(k)
            raw.append(params[k] ?? "")
        }
        raw.append(apiSecret)
        return Insecure.MD5.hash(data: Data(raw.utf8)).map { String(format: "%02x", $0) }.joined()
    }

    public func authenticate(apiKey: String, apiSecret: String, username: String, password: String) async throws -> (sessionKey: String, user: String) {
        let params: [String: String] = [
            "method": "auth.getMobileSession",
            "api_key": apiKey,
            "username": username,
            "password": password
        ]
        let obj = try await postSigned(params, apiSecret: apiSecret)
        guard let session = obj["session"] as? [String: Any],
              let key = session["key"] as? String else {
            throw LastFmException(code: -1, message: "Missing session key")
        }
        let name = (session["name"] as? String) ?? username
        return (key, name)
    }

    public func updateNowPlaying(config: LastFmConfig, track: Track) async throws {
        guard config.hasWriteCredentials && config.nowPlaying else { return }
        guard !track.artist.isEmpty && !track.title.isEmpty else { return }
        var params: [String: String] = [
            "method": "track.updateNowPlaying",
            "api_key": config.apiKey,
            "sk": config.sessionKey,
            "artist": track.artist,
            "track": track.title
        ]
        if !track.album.isEmpty { params["album"] = track.album }
        if track.durationMs > 0 { params["duration"] = String(track.durationMs / 1000) }
        if track.trackNo > 0 { params["trackNumber"] = String(track.trackNo) }
        _ = try await postSigned(params, apiSecret: config.apiSecret)
    }

    public func scrobbleBatch(config: LastFmConfig, batch: [LastFmScrobble]) async throws -> Int {
        guard !batch.isEmpty else { return 0 }
        let count = min(50, batch.count)
        var params: [String: String] = [
            "method": "track.scrobble",
            "api_key": config.apiKey,
            "sk": config.sessionKey
        ]
        for i in 0..<count {
            let s = batch[i]
            params["artist[\(i)]"] = s.artist
            params["track[\(i)]"] = s.track
            params["timestamp[\(i)]"] = String(s.timestampSec)
            if !s.album.isEmpty { params["album[\(i)]"] = s.album }
            if s.durationSec > 0 { params["duration[\(i)]"] = String(s.durationSec) }
            if s.trackNo > 0 { params["trackNumber[\(i)]"] = String(s.trackNo) }
        }
        _ = try await postSigned(params, apiSecret: config.apiSecret)
        return count
    }

    public func fetchStats(apiKey: String, username: String, period: String = "1month", limit: Int = 10) async throws -> LastFmStats {
        async let userObj = get(["method": "user.getInfo", "user": username, "api_key": apiKey])
        async let artistsObj = get(["method": "user.getTopArtists", "user": username, "period": period, "limit": String(limit), "api_key": apiKey])
        async let tracksObj = get(["method": "user.getTopTracks", "user": username, "period": period, "limit": String(limit), "api_key": apiKey])
        async let albumsObj = get(["method": "user.getTopAlbums", "user": username, "period": period, "limit": String(limit), "api_key": apiKey])
        async let recentObj = get(["method": "user.getRecentTracks", "user": username, "limit": String(limit), "api_key": apiKey])

        let uDict = (try await userObj)["user"] as? [String: Any]
        let name = (uDict?["name"] as? String).flatMap { $0.isEmpty ? nil : $0 } ?? username
        let total = readInt64(uDict?["playcount"])

        return LastFmStats(
            user: name,
            totalScrobbles: total,
            period: period,
            topArtists: parseRanked(try await artistsObj, container: "topartists", itemKey: "artist", includeArtist: false),
            topTracks: parseRanked(try await tracksObj, container: "toptracks", itemKey: "track", includeArtist: true),
            topAlbums: parseRanked(try await albumsObj, container: "topalbums", itemKey: "album", includeArtist: true),
            recentTracks: parseRecent(try await recentObj)
        )
    }

    private func postSigned(_ params: [String: String], apiSecret: String) async throws -> [String: Any] {
        var signed = params
        signed["api_sig"] = Self.sign(params: params, apiSecret: apiSecret)
        signed["format"] = "json"
        guard let url = URL(string: baseUrl) else { throw LastFmException(code: -1, message: "Invalid Last.fm URL") }
        var req = URLRequest(url: url)
        req.httpMethod = "POST"
        req.timeoutInterval = 15
        req.setValue("application/x-www-form-urlencoded; charset=utf-8", forHTTPHeaderField: "Content-Type")
        var allowed = CharacterSet.urlQueryAllowed
        allowed.remove(charactersIn: "&+=?")
        let body = signed.map { k, v in
            "\(k.addingPercentEncoding(withAllowedCharacters: allowed) ?? k)=\(v.addingPercentEncoding(withAllowedCharacters: allowed) ?? v)"
        }.joined(separator: "&")
        req.httpBody = body.data(using: .utf8)
        let (data, resp) = try await URLSession.shared.data(for: req)
        return try parseAndCheck(data: data, status: (resp as? HTTPURLResponse)?.statusCode ?? 0)
    }

    private func get(_ params: [String: String]) async throws -> [String: Any] {
        guard var comps = URLComponents(string: baseUrl) else { throw LastFmException(code: -1, message: "Invalid Last.fm URL") }
        var items = params.map { URLQueryItem(name: $0.key, value: $0.value) }
        items.append(URLQueryItem(name: "format", value: "json"))
        comps.queryItems = items
        guard let url = comps.url else { throw LastFmException(code: -1, message: "Invalid Last.fm URL") }
        var req = URLRequest(url: url)
        req.timeoutInterval = 15
        let (data, resp) = try await URLSession.shared.data(for: req)
        return try parseAndCheck(data: data, status: (resp as? HTTPURLResponse)?.statusCode ?? 0)
    }

    private func parseAndCheck(data: Data, status: Int) throws -> [String: Any] {
        guard let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            throw LastFmException(code: status, message: "Last.fm HTTP \(status): invalid JSON")
        }
        if let codeNum = obj["error"] as? NSNumber {
            let msg = (obj["message"] as? String) ?? "Last.fm error \(codeNum.intValue)"
            throw LastFmException(code: codeNum.intValue, message: msg)
        }
        guard (200...299).contains(status) else {
            throw LastFmException(code: status, message: "Last.fm HTTP \(status)")
        }
        return obj
    }

    private func parseRanked(_ root: [String: Any], container: String, itemKey: String, includeArtist: Bool) -> [PlayStat] {
        guard let box = root[container] as? [String: Any] else { return [] }
        return oneOrMany(box[itemKey]).compactMap { item in
            guard let title = item["name"] as? String, !title.isEmpty else { return nil }
            let artist = includeArtist ? readArtist(item["artist"]) : ""
            let label = artist.isEmpty ? title : "\(artist) - \(title)"
            let plays = Int(min(Int64(Int.max), max(0, readInt64(item["playcount"]))))
            let durMs = readInt64(item["duration"]) * 1000
            return PlayStat(name: label, plays: plays, listenedMs: durMs * Int64(plays))
        }
    }

    private func parseRecent(_ root: [String: Any]) -> [LastFmRecentTrack] {
        guard let box = root["recenttracks"] as? [String: Any] else { return [] }
        return oneOrMany(box["track"]).compactMap { item in
            guard let title = item["name"] as? String, !title.isEmpty else { return nil }
            let artist = readArtist(item["artist"])
            let album = readTextObject(item["album"])
            let attr = item["@attr"] as? [String: Any]
            let np = (attr?["nowplaying"] as? String) == "true" || (attr?["nowplaying"] as? Bool) == true
            let dateObj = item["date"] as? [String: Any]
            let uts = readInt64(dateObj?["uts"])
            return LastFmRecentTrack(artist: artist, track: title, album: album, playedAtSec: uts, nowPlaying: np)
        }
    }

    private func oneOrMany(_ node: Any?) -> [[String: Any]] {
        if let arr = node as? [[String: Any]] { return arr }
        if let obj = node as? [String: Any] { return [obj] }
        return []
    }

    private func readTextObject(_ node: Any?) -> String {
        if let s = node as? String { return s }
        if let o = node as? [String: Any], let t = o["#text"] as? String { return t }
        return ""
    }

    private func readArtist(_ node: Any?) -> String {
        if let s = node as? String { return s }
        if let o = node as? [String: Any] {
            if let n = o["name"] as? String, !n.isEmpty { return n }
            if let t = o["#text"] as? String { return t }
        }
        return ""
    }

    private func readInt64(_ node: Any?) -> Int64 {
        if let n = node as? NSNumber { return n.int64Value }
        if let s = node as? String, let v = Int64(s) { return v }
        return 0
    }
}

/// Persistent offline queue (max 1000 items) for Last.fm scrobbling.
public final class LastFmScrobbler: @unchecked Sendable {
    private static let maxPending = 1000
    private let queueUrl: URL
    private let client: LastFmClient
    private let lock = NSLock()

    public init(queueUrl: URL, client: LastFmClient = LastFmClient()) {
        self.queueUrl = queueUrl
        self.client = client
    }

    public var pendingCount: Int {
        lock.lock()
        defer { lock.unlock() }
        return loadLocked().count
    }

    public func enqueue(track: Track, startedAtSec: Int64) {
        guard !track.artist.trimmingCharacters(in: .whitespaces).isEmpty,
              !track.title.trimmingCharacters(in: .whitespaces).isEmpty else { return }
        lock.lock()
        defer { lock.unlock() }
        var items = loadLocked()
        items.append(LastFmScrobble(
            artist: track.artist,
            track: track.title,
            album: track.album,
            timestampSec: startedAtSec,
            durationSec: Int(max(0, track.durationMs / 1000)),
            trackNo: max(0, track.trackNo)
        ))
        if items.count > Self.maxPending {
            items = Array(items.suffix(Self.maxPending))
        }
        saveLocked(items)
    }

    public func flush(config: LastFmConfig, sender: ((LastFmConfig, [LastFmScrobble]) async throws -> Int)? = nil) async -> LastFmFlushResult {
        guard config.hasWriteCredentials else {
            return LastFmFlushResult(submitted: 0, remaining: pendingCount, error: nil)
        }
        var submitted = 0
        while true {
            let batch: [LastFmScrobble] = {
                lock.lock()
                defer { lock.unlock() }
                return Array(loadLocked().prefix(50))
            }()
            if batch.isEmpty { break }
            do {
                let sent: Int
                if let sender {
                    sent = try await sender(config, batch)
                } else {
                    sent = try await client.scrobbleBatch(config: config, batch: batch)
                }
                guard sent > 0 else { break }
                submitted += sent
                dropFirst(sent)
            } catch {
                ErrorLog.shared.record("LastFm", "Flush failed: \(error.localizedDescription)")
                return LastFmFlushResult(submitted: submitted, remaining: pendingCount, error: error.localizedDescription)
            }
        }
        return LastFmFlushResult(submitted: submitted, remaining: pendingCount, error: nil)
    }

    private func dropFirst(_ count: Int) {
        lock.lock()
        defer { lock.unlock() }
        var items = loadLocked()
        let dropCount = min(count, items.count)
        items.removeFirst(dropCount)
        saveLocked(items)
    }

    private func loadLocked() -> [LastFmScrobble] {
        guard let data = try? Data(contentsOf: queueUrl),
              let items = try? JSONDecoder().decode([LastFmScrobble].self, from: data) else {
            return []
        }
        return items
    }

    private func saveLocked(_ items: [LastFmScrobble]) {
        try? FileManager.default.createDirectory(at: queueUrl.deletingLastPathComponent(), withIntermediateDirectories: true)
        if let data = try? JSONEncoder().encode(items) {
            try? data.write(to: queueUrl, options: .atomic)
        }
    }
}
