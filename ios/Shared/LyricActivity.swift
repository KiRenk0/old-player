import ActivityKit
import Foundation

/// The song and the line being sung, for the lock screen and the Dynamic Island. Part of the app and of its extension.
struct LyricActivity: ActivityAttributes {
    struct ContentState: Codable, Hashable {
        var title: String
        var artist: String
        var line: String
        /// The translation of the line, or the line after it.
        var under: String
        var playing: Bool
    }
}
