import Foundation

/// Thread-safe rotating local error log. Never sends anything over the network.
public final class ErrorLog: @unchecked Sendable {
    public static let shared = ErrorLog()
    private static let maxBytes = 256 * 1024

    private let lock = NSLock()
    private var fileUrl: URL?
    private let formatter: ISO8601DateFormatter = {
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return f
    }()

    public init(fileUrl: URL? = nil) {
        self.fileUrl = fileUrl
    }

    public func configure(fileUrl: URL) {
        lock.lock()
        self.fileUrl = fileUrl
        lock.unlock()
    }

    public func record(_ area: String, _ message: String) {
        lock.lock()
        defer { lock.unlock() }
        guard let url = fileUrl else { return }
        let ts = formatter.string(from: Date())
        let line = "[\(ts)] [\(area)] \(message)\n"
        guard let data = line.data(using: .utf8) else { return }

        let fm = FileManager.default
        if !fm.fileExists(atPath: url.path) {
            try? fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            try? data.write(to: url, options: .atomic)
            return
        }

        if let handle = try? FileHandle(forWritingTo: url) {
            _ = try? handle.seekToEnd()
            try? handle.write(contentsOf: data)
            try? handle.close()
        }

        // Rotate/trim when file exceeds 256 KB.
        if let attrs = try? fm.attributesOfItem(atPath: url.path),
           let size = attrs[.size] as? Int, size > Self.maxBytes,
           let content = try? Data(contentsOf: url) {
            let keep = content.suffix(Self.maxBytes / 2)
            try? Data(keep).write(to: url, options: .atomic)
        }
    }

    public func readAll() -> String {
        lock.lock()
        defer { lock.unlock() }
        guard let url = fileUrl, let text = try? String(contentsOf: url, encoding: .utf8) else { return "" }
        return text
    }

    public func clear() {
        lock.lock()
        defer { lock.unlock() }
        guard let url = fileUrl else { return }
        try? FileManager.default.removeItem(at: url)
    }
}
