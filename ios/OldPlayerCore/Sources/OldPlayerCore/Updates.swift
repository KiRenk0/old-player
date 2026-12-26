import Foundation

public struct ReleaseInfo: Equatable, Sendable {
    public let version: String
    public let page: String
    public let url: String
    public let size: Int64
    public let sha256: String

    public init(version: String, page: String, url: String, size: Int64, sha256: String) {
        self.version = version
        self.page = page
        self.url = url
        self.size = size
        self.sha256 = sha256
    }
}

/// Checks GitHub releases on demand for a newer Old Player version. Exact port of `Updates.kt` / `Updates.cs`.
public enum Updates {
    private static let repository = "KiRenk0/old-player"
    public static let pluginGuideUrl = "https://github.com/\(repository)/blob/main/docs/plugins.md"
    public static let latestApiUrl = "https://api.github.com/repos/\(repository)/releases/latest"
    private static let downloadPrefix = "https://github.com/\(repository)/releases/download/"

    public enum UpdateError: Error, LocalizedError {
        case notFound
        case rateLimited
        case httpError(Int)
        case invalidPayload
        case noMatchingAsset

        public var errorDescription: String? {
            switch self {
            case .notFound: return Tr("还没有发布过版本", "No version has been published yet")
            case .rateLimited: return Tr("GitHub 暂时限制了查询次数，请稍后再试", "GitHub rate limited requests. Try again later")
            case .httpError(let code): return Tr("GitHub 返回错误 \(code)", "GitHub returned error \(code)")
            case .invalidPayload: return Tr("看不懂 GitHub 返回的内容", "Could not parse GitHub release response")
            case .noMatchingAsset: return Tr("新版本里没有适合 iOS 的安装包", "No iOS package found in the latest release")
            }
        }
    }

    public static func parse(_ tag: String) -> [Int]? {
        var cleaned = tag.trimmingCharacters(in: .whitespacesAndNewlines)
        if cleaned.hasPrefix("v") || cleaned.hasPrefix("V") {
            cleaned.removeFirst()
        }
        let parts = cleaned.split(separator: ".")
        guard (2...3).contains(parts.count) else { return nil }
        var nums: [Int] = []
        for p in parts {
            guard let n = Int(p) else { return nil }
            nums.append(n)
        }
        while nums.count < 3 { nums.append(0) }
        return nums
    }

    public static func isNewer(_ tag: String, than current: String) -> Bool {
        guard let a = parse(tag), let b = parse(current) else { return false }
        for i in 0..<3 {
            if a[i] != b[i] { return a[i] > b[i] }
        }
        return false
    }

    public static func read(json: String, ending: String) throws -> ReleaseInfo {
        guard let data = json.data(using: .utf8),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let tag = root["tag_name"] as? String,
              parse(tag) != nil,
              let page = root["html_url"] as? String,
              let assets = root["assets"] as? [[String: Any]] else {
            throw UpdateError.invalidPayload
        }

        var cleanedVer = tag
        if cleanedVer.hasPrefix("v") || cleanedVer.hasPrefix("V") { cleanedVer.removeFirst() }

        for a in assets {
            guard let name = a["name"] as? String,
                  let dlUrl = a["browser_download_url"] as? String,
                  name.lowercased().hasSuffix(ending.lowercased()),
                  dlUrl.lowercased().hasPrefix(downloadPrefix.lowercased()) else {
                continue
            }
            guard let digest = a["digest"] as? String,
                  digest.hasPrefix("sha256:"),
                  digest.count == 71 else {
                throw UpdateError.invalidPayload
            }
            let size = (a["size"] as? NSNumber)?.int64Value ?? 0
            return ReleaseInfo(
                version: cleanedVer,
                page: page,
                url: dlUrl,
                size: size,
                sha256: String(digest.dropFirst(7))
            )
        }
        throw UpdateError.noMatchingAsset
    }

    public static func find(ending: String = "-ios-arm64-unsigned.ipa", address: String = latestApiUrl) async throws -> ReleaseInfo {
        guard let url = URL(string: address) else { throw UpdateError.invalidPayload }
        var req = URLRequest(url: url)
        req.timeoutInterval = 15
        req.setValue("OldPlayer", forHTTPHeaderField: "User-Agent")
        let (data, resp) = try await URLSession.shared.data(for: req)
        let code = (resp as? HTTPURLResponse)?.statusCode ?? 0
        if code == 404 { throw UpdateError.notFound }
        if code == 403 || code == 429 { throw UpdateError.rateLimited }
        guard (200...299).contains(code) else { throw UpdateError.httpError(code) }
        return try read(json: String(decoding: data, as: UTF8.self), ending: ending)
    }
}
