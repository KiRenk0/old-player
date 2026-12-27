import Foundation

public enum ListenBrainzClient {
    public static func buildPayloadJson(listenType: String, artist: String, title: String, album: String, durationMs: Int64, listenedAtSec: Int64 = 0) -> String {
        var meta: [String: Any] = [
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
