import Foundation

/// Identifier scheme for tracks imported from the iOS System Media Library (`MPMediaLibrary`).
/// Format: `media://item/<UInt64 persistentID>`.
public enum MediaLibraryUri {
    public static let prefix = "media://item/"

    public static func make(persistentId: UInt64) -> String {
        "\(prefix)\(persistentId)"
    }

    public static func parse(_ uri: String) -> UInt64? {
        guard uri.hasPrefix(prefix) else { return nil }
        let rest = uri.dropFirst(prefix.count)
        guard !rest.isEmpty, rest.allSatisfy({ $0.isASCII && $0.isNumber }) else {
            return nil
        }
        return UInt64(rest)
    }

    public static func isMediaLibrary(_ uri: String) -> Bool {
        uri.hasPrefix(prefix)
    }
}
