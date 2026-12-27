import Foundation

public struct PendingListen: Codable, Equatable, Sendable {
    public var artist: String
    public var title: String
    public var album: String
    public var durationMs: Int64
    public var listenedAtSec: Int64

    public init(artist: String, title: String, album: String, durationMs: Int64, listenedAtSec: Int64) {
        self.artist = artist
        self.title = title
        self.album = album
        self.durationMs = durationMs
        self.listenedAtSec = listenedAtSec
    }
}

public struct ListenBrainzClient: Sendable {
    public init() {}

    public func submit(token: String, payloadJson: String) async throws {
        guard let url = URL(string: "https://api.listenbrainz.org/1/submit-listens") else {
            throw NSError(domain: "ListenBrainz", code: -1, userInfo: [NSLocalizedDescriptionKey: "Invalid URL"])
        }
        var req = URLRequest(url: url)
        req.httpMethod = "POST"
        req.setValue("Token \(token)", forHTTPHeaderField: "Authorization")
        req.setValue("application/json; charset=utf-8", forHTTPHeaderField: "Content-Type")
        req.httpBody = Data(payloadJson.utf8)
        let (_, response) = try await URLSession.shared.data(for: req)
        if let http = response as? HTTPURLResponse, !(200...299).contains(http.statusCode) {
            throw NSError(domain: "ListenBrainz", code: http.statusCode, userInfo: [NSLocalizedDescriptionKey: "HTTP \(http.statusCode)"])
        }
    }

    public static func buildPayloadJson(listenType: String, artist: String, title: String, album: String, durationMs: Int64, listenedAtSec: Int64 = 0) -> String {
        let meta: [String: Any] = [
            "artist_name": artist,
            "track_name": title,
            "release_name": album,
            "additional_info": ["duration_ms": durationMs],
        ]
        if listenType == "single" {
            let item: [String: Any] = ["listened_at": listenedAtSec, "track_metadata": meta]
            let root: [String: Any] = ["listen_type": listenType, "payload": [item]]
            return String(data: (try? JSONSerialization.data(withJSONObject: root)) ?? Data("{}".utf8), encoding: .utf8) ?? "{}"
        } else {
            let item: [String: Any] = ["track_metadata": meta]
            let root: [String: Any] = ["listen_type": listenType, "payload": [item]]
            return String(data: (try? JSONSerialization.data(withJSONObject: root)) ?? Data("{}".utf8), encoding: .utf8) ?? "{}"
        }
    }
}
