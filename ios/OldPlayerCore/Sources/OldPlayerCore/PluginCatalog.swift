import Foundation

public enum CatalogStatus: String, Sendable {
    case notInstalled
    case installed
    case updateAvailable
}

public struct PluginCatalogEntry: Identifiable, Hashable, Sendable {
    public let id: String
    public let name: String
    public let nameEn: String
    public let version: String
    public let author: String
    public let about: String
    public let aboutEn: String
    public let hosts: [String]
    public let permissions: [String]
    public let downloadUrl: String

    public var displayName: String { Tr(name, nameEn.isEmpty ? name : nameEn) }
    public var displayAbout: String { Tr(about, aboutEn.isEmpty ? about : aboutEn) }

    public init(
        id: String, name: String, nameEn: String, version: String, author: String,
        about: String, aboutEn: String, hosts: [String], permissions: [String], downloadUrl: String
    ) {
        self.id = id
        self.name = name
        self.nameEn = nameEn
        self.version = version
        self.author = author
        self.about = about
        self.aboutEn = aboutEn
        self.hosts = hosts
        self.permissions = permissions
        self.downloadUrl = downloadUrl
    }
}

/// On-demand browser for the repository's `plugins/catalog.json`. Never runs automatically.
/// Exact port of `PluginCatalog.kt`.
public enum PluginCatalog {
    public static let defaultUrl = "https://raw.githubusercontent.com/KiRenk0/old-player/main/plugins/catalog.json"
    private static let maxZipBytes = 20_000_000

    public enum CatalogError: Error, LocalizedError {
        case invalidFormat
        case networkFailed(String)
        case insecureUrl
        case tooLarge

        public var errorDescription: String? {
            switch self {
            case .invalidFormat: return Tr("插件列表格式无效", "Invalid plugin catalog format")
            case .networkFailed(let msg): return msg
            case .insecureUrl: return Tr("插件下载链接必须使用 https://", "Plugin download URL must use https://")
            case .tooLarge: return Tr("插件文件太大", "Plugin file is too large")
            }
        }
    }

    public static func fetch(urlString: String = defaultUrl) async throws -> [PluginCatalogEntry] {
        guard let url = URL(string: urlString), url.scheme?.lowercased() == "https" else {
            throw CatalogError.insecureUrl
        }
        var req = URLRequest(url: url)
        req.timeoutInterval = 20
        req.setValue("OldPlayer-iOS/1.9", forHTTPHeaderField: "User-Agent")
        let (data, resp) = try await URLSession.shared.data(for: req)
        let code = (resp as? HTTPURLResponse)?.statusCode ?? 0
        guard (200...299).contains(code) else {
            throw CatalogError.networkFailed(Tr("无法获取插件列表 (\(code))", "Could not fetch plugin catalog (\(code))"))
        }
        return try parse(json: String(decoding: data, as: UTF8.self))
    }

    public static func parse(json: String) throws -> [PluginCatalogEntry] {
        guard let data = json.data(using: .utf8),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let arr = root["plugins"] as? [[String: Any]] else {
            throw CatalogError.invalidFormat
        }
        var out: [PluginCatalogEntry] = []
        for o in arr {
            guard let id = o["id"] as? String, !id.isEmpty,
                  let dl = o["downloadUrl"] as? String, dl.lowercased().hasPrefix("https://") else {
                continue
            }
            let name = (o["name"] as? String) ?? id
            let about = (o["about"] as? String) ?? ""
            out.append(PluginCatalogEntry(
                id: id,
                name: name,
                nameEn: (o["nameEn"] as? String) ?? name,
                version: (o["version"] as? String) ?? "1.0",
                author: (o["author"] as? String) ?? "",
                about: about,
                aboutEn: (o["aboutEn"] as? String) ?? about,
                hosts: (o["hosts"] as? [String]) ?? [],
                permissions: (o["permissions"] as? [String]) ?? [],
                downloadUrl: dl
            ))
        }
        return out
    }

    public static func statusOf(entry: PluginCatalogEntry, installed: [PluginManifest]) -> CatalogStatus {
        guard let hit = installed.first(where: { $0.id == entry.id }) else {
            return .notInstalled
        }
        return compareVersions(entry.version, hit.version) > 0 ? .updateAvailable : .installed
    }

    public static func compareVersions(_ a: String, _ b: String) -> Int {
        let pa = a.split(separator: ".").map { Int($0) ?? 0 }
        let pb = b.split(separator: ".").map { Int($0) ?? 0 }
        let len = max(pa.count, pb.count)
        for i in 0..<len {
            let va = i < pa.count ? pa[i] : 0
            let vb = i < pb.count ? pb[i] : 0
            if va != vb { return va < vb ? -1 : 1 }
        }
        return 0
    }

    public static func downloadZip(urlString: String) async throws -> Data {
        guard let url = URL(string: urlString), url.scheme?.lowercased() == "https" else {
            throw CatalogError.insecureUrl
        }
        var req = URLRequest(url: url)
        req.timeoutInterval = 30
        req.setValue("OldPlayer-iOS/1.9", forHTTPHeaderField: "User-Agent")
        let (data, resp) = try await URLSession.shared.data(for: req)
        let code = (resp as? HTTPURLResponse)?.statusCode ?? 0
        guard (200...299).contains(code) else {
            throw CatalogError.networkFailed(Tr("下载插件失败 (\(code))", "Plugin download failed (\(code))"))
        }
        guard data.count <= maxZipBytes else {
            throw CatalogError.tooLarge
        }
        return data
    }
}
