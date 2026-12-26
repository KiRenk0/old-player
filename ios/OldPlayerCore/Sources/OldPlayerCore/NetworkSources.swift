import CryptoKit
import Foundation

public enum SourceKind: String, CaseIterable, Identifiable, Codable, Sendable {
    case webDav
    case subsonic

    public var id: String { rawValue }
    public var title: String {
        switch self {
        case .webDav: return "WebDAV"
        case .subsonic: return "Subsonic / Navidrome"
        }
    }
}

/// Non-secret connection config; password is stored in iOS Keychain by `id`.
public struct SourceConfig: Identifiable, Hashable, Codable, Sendable {
    public var id: String
    public var kind: SourceKind
    public var name: String
    public var address: String
    public var user: String

    public init(id: String = UUID().uuidString, kind: SourceKind, name: String, address: String, user: String) {
        self.id = id
        self.kind = kind
        self.name = name
        self.address = address
        self.user = user
    }
}

public enum SourceUri {
    public static func make(id: String, path: String) -> String {
        let trimmed = path.hasPrefix("/") ? String(path.dropFirst()) : path
        return "src://\(id)/\(trimmed)"
    }

    public static func parse(_ uri: String) -> (sourceId: String, path: String)? {
        guard uri.hasPrefix("src://") else { return nil }
        let rest = String(uri.dropFirst("src://".count))
        guard let slash = rest.firstIndex(of: "/") else { return nil }
        return (String(rest[..<slash]), String(rest[rest.index(after: slash)...]))
    }

    public static func isRemote(_ uri: String) -> Bool {
        uri.hasPrefix("src://")
    }
}

public struct RemoteEntry: Sendable {
    public let path: String
    public let isFolder: Bool
    public let size: Int64
    public let modifiedAt: Int64
    public var name: String { String(path.split(separator: "/").last ?? "") }
}

public enum NetworkSourceError: Error, LocalizedError {
    case badAddress
    case authFailed(Int)
    case unexpectedResponse(String)

    public var errorDescription: String? {
        switch self {
        case .badAddress: return Tr("地址需要以 http:// 或 https:// 开头", "Address must start with http:// or https://")
        case .authFailed(let code): return Tr("服务器返回错误 (\(code))", "Server returned error (\(code))")
        case .unexpectedResponse(let msg): return msg
        }
    }
}

public enum AudioFileNames {
    public static let extensions: Set<String> = [
        "mp3", "m4a", "aac", "alac", "flac", "wav", "aiff", "aif", "caf", "ogg", "opus"
    ]

    public static func isAudio(_ name: String) -> Bool {
        let ext = (name as NSString).pathExtension.lowercased()
        return extensions.contains(ext)
    }
}

// MARK: - WebDAV Client

public final class WebDavClient {
    public let config: SourceConfig
    private let password: String
    private let rootUrl: URL
    private let rootPathParts: [String]
    private let authHeader: String?

    public init(config: SourceConfig, password: String) throws {
        self.config = config
        self.password = password
        let trimmed = config.address.trimmingCharacters(in: .whitespacesAndNewlines).trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        guard let url = URL(string: trimmed + "/"),
              let scheme = url.scheme?.lowercased(), scheme == "http" || scheme == "https" else {
            throw NetworkSourceError.badAddress
        }
        self.rootUrl = url
        self.rootPathParts = url.pathComponents.filter { $0 != "/" && !$0.isEmpty }
        if config.user.isEmpty {
            self.authHeader = nil
        } else {
            self.authHeader = "Basic " + Data("\(config.user):\(password)".utf8).base64EncodedString()
        }
    }

    public func makeRequest(path: String, folder: Bool = false) -> URLRequest {
        var url = rootUrl
        for seg in path.split(separator: "/") where !seg.isEmpty {
            url.appendPathComponent(String(seg), isDirectory: false)
        }
        if folder && !path.isEmpty {
            url.appendPathComponent("", isDirectory: true)
        }
        var req = URLRequest(url: url)
        req.timeoutInterval = 25
        if let authHeader { req.setValue(authHeader, forHTTPHeaderField: "Authorization") }
        return req
    }

    public func test() async throws {
        _ = try await list(path: "")
    }

    public func list(path: String) async throws -> [RemoteEntry] {
        var req = makeRequest(path: path, folder: true)
        req.httpMethod = "PROPFIND"
        req.setValue("1", forHTTPHeaderField: "Depth")
        req.setValue("application/xml; charset=utf-8", forHTTPHeaderField: "Content-Type")
        req.httpBody = #"<?xml version="1.0"?><propfind xmlns="DAV:"><prop><resourcetype/><getcontentlength/><getlastmodified/></prop></propfind>"#.data(using: .utf8)

        let (data, resp) = try await URLSession.shared.data(for: req)
        let code = (resp as? HTTPURLResponse)?.statusCode ?? 0
        guard code == 207 else {
            if code == 401 || code == 403 { throw NetworkSourceError.authFailed(code) }
            throw NetworkSourceError.unexpectedResponse(Tr("这个地址不提供 WebDAV 服务 (HTTP \(code))", "Address does not serve WebDAV (HTTP \(code))"))
        }

        let delegate = PropfindParserDelegate(rootUrl: rootUrl, rootParts: rootPathParts, currentPath: path.trimmingCharacters(in: CharacterSet(charactersIn: "/")))
        let parser = XMLParser(data: data)
        parser.shouldProcessNamespaces = true
        parser.shouldResolveExternalEntities = false
        parser.delegate = delegate
        guard parser.parse() else {
            throw NetworkSourceError.unexpectedResponse(Tr("WebDAV 响应解析失败", "Failed to parse WebDAV XML response"))
        }
        return delegate.entries
    }

    public func walk() async throws -> [Track] {
        var queue: [String] = [""]
        var seen = Set<String>()
        var tracks: [Track] = []
        while !queue.isEmpty {
            let folder = queue.removeFirst()
            if !seen.insert(folder).inserted || folder.filter({ $0 == "/" }).count > 30 { continue }
            let entries: [RemoteEntry]
            do {
                entries = try await list(path: folder)
            } catch {
                if folder.isEmpty { throw error }
                continue
            }
            for e in entries {
                if e.isFolder {
                    if !e.name.hasPrefix(".") { queue.append(e.path) }
                    continue
                }
                guard AudioFileNames.isAudio(e.name) else { continue }
                let parts = e.path.split(separator: "/")
                let albumHint = parts.count >= 2 ? String(parts[parts.count - 2]) : ""
                let ext = (e.name as NSString).pathExtension.uppercased()
                let titleHint = (e.name as NSString).deletingPathExtension
                tracks.append(Track(
                    uri: SourceUri.make(id: config.id, path: e.path),
                    title: titleHint,
                    album: albumHint,
                    codec: ext,
                    size: e.size,
                    modifiedAt: e.modifiedAt
                ))
            }
        }
        return tracks
    }

    public func fetchData(path: String) async -> Data? {
        let req = makeRequest(path: path)
        guard let (data, resp) = try? await URLSession.shared.data(for: req),
              let http = resp as? HTTPURLResponse, (200...299).contains(http.statusCode) else {
            return nil
        }
        return data
    }

    private final class PropfindParserDelegate: NSObject, XMLParserDelegate {
        let rootUrl: URL
        let rootParts: [String]
        let currentPath: String
        var entries: [RemoteEntry] = []

        private var inResponse = false
        private var currentElement = ""
        private var href = ""
        private var contentLength: Int64 = 0
        private var modifiedMs: Int64 = 0
        private var isCollection = false
        private var textBuffer = ""

        private static let rfc1123: DateFormatter = {
            let f = DateFormatter()
            f.locale = Locale(identifier: "en_US_POSIX")
            f.timeZone = TimeZone(secondsFromGMT: 0)
            f.dateFormat = "EEE, dd MMM yyyy HH:mm:ss zzz"
            return f
        }()

        init(rootUrl: URL, rootParts: [String], currentPath: String) {
            self.rootUrl = rootUrl
            self.rootParts = rootParts
            self.currentPath = currentPath
        }

        private func localName(_ name: String) -> String {
            if let colon = name.lastIndex(of: ":") { return String(name[name.index(after: colon)...]).lowercased() }
            return name.lowercased()
        }

        func parser(_ parser: XMLParser, didStartElement elementName: String, namespaceURI: String?, qualifiedName qName: String?, attributes attributeDict: [String: String] = [:]) {
            let n = localName(elementName)
            if n == "response" {
                inResponse = true
                href = ""
                contentLength = 0
                modifiedMs = 0
                isCollection = false
            } else if inResponse {
                if n == "collection" { isCollection = true }
                currentElement = n
                textBuffer = ""
            }
        }

        func parser(_ parser: XMLParser, foundCharacters string: String) {
            if inResponse { textBuffer.append(string) }
        }

        func parser(_ parser: XMLParser, didEndElement elementName: String, namespaceURI: String?, qualifiedName qName: String?) {
            let n = localName(elementName)
            if n == "response" {
                inResponse = false
                guard let resolved = URL(string: href, relativeTo: rootUrl)?.absoluteURL else { return }
                let parts = resolved.pathComponents.filter { $0 != "/" && !$0.isEmpty }
                guard parts.count > rootParts.count else { return }
                guard Array(parts.prefix(rootParts.count)) == rootParts else { return }
                let relative = parts.dropFirst(rootParts.count).joined(separator: "/")
                if relative == currentPath || relative.isEmpty { return }
                entries.append(RemoteEntry(path: relative, isFolder: isCollection, size: contentLength, modifiedAt: modifiedMs))
            } else if inResponse {
                let val = textBuffer.trimmingCharacters(in: .whitespacesAndNewlines)
                if n == "href" { href = val }
                else if n == "getcontentlength" { contentLength = Int64(val) ?? 0 }
                else if n == "getlastmodified", let d = Self.rfc1123.date(from: val) {
                    modifiedMs = Int64(d.timeIntervalSince1970 * 1000.0)
                }
                textBuffer = ""
            }
        }
    }
}

// MARK: - Subsonic / Navidrome Client

public final class SubsonicClient {
    public let config: SourceConfig
    private let password: String
    private let rootUrl: URL

    public init(config: SourceConfig, password: String) throws {
        self.config = config
        self.password = password
        let trimmed = config.address.trimmingCharacters(in: .whitespacesAndNewlines).trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        guard let url = URL(string: trimmed + "/rest/"),
              let scheme = url.scheme?.lowercased(), scheme == "http" || scheme == "https" else {
            throw NetworkSourceError.badAddress
        }
        self.rootUrl = url
    }

    private func md5Hex(_ s: String) -> String {
        Insecure.MD5.hash(data: Data(s.utf8)).map { String(format: "%02x", $0) }.joined()
    }

    private func randomSalt() -> String {
        (0..<8).map { _ in String(format: "%02x", UInt8.random(in: 0...255)) }.joined()
    }

    public func makeRequest(method: String, params: [String: String] = [:]) -> URLRequest {
        let salt = randomSalt()
        let token = md5Hex(password + salt)
        var url = rootUrl.appendingPathComponent("\(method).view")
        var comps = URLComponents(url: url, resolvingAgainstBaseURL: false)!
        var items = [
            URLQueryItem(name: "u", value: config.user),
            URLQueryItem(name: "t", value: token),
            URLQueryItem(name: "s", value: salt),
            URLQueryItem(name: "v", value: "1.16.1"),
            URLQueryItem(name: "c", value: "oldplayer"),
            URLQueryItem(name: "f", value: "json")
        ]
        for (k, v) in params { items.append(URLQueryItem(name: k, value: v)) }
        comps.queryItems = items
        if let built = comps.url { url = built }
        var req = URLRequest(url: url)
        req.timeoutInterval = 25
        return req
    }

    private func callJson(_ method: String, params: [String: String] = [:]) async throws -> [String: Any] {
        let (data, resp) = try await URLSession.shared.data(for: makeRequest(method: method, params: params))
        let code = (resp as? HTTPURLResponse)?.statusCode ?? 0
        guard (200...299).contains(code) else { throw NetworkSourceError.authFailed(code) }
        guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let answer = root["subsonic-response"] as? [String: Any] else {
            throw NetworkSourceError.unexpectedResponse(Tr("返回的不是 Subsonic 服务内容", "Response is not from a Subsonic server"))
        }
        if (answer["status"] as? String) != "ok" {
            let msg = (answer["error"] as? [String: Any])?["message"] as? String ?? "unknown"
            throw NetworkSourceError.unexpectedResponse(Tr("服务器返回错误：\(msg)", "Server error: \(msg)"))
        }
        return answer
    }

    public func test() async throws {
        _ = try await callJson("ping")
    }

    public func walk() async throws -> [Track] {
        var all: [Track] = []
        var offset = 0
        let pageSize = 500
        while true {
            let res = try await callJson("getAlbumList2", params: ["type": "alphabeticalByName", "size": String(pageSize), "offset": String(offset)])
            let list = ((res["albumList2"] as? [String: Any])?["album"] as? [[String: Any]]) ?? []
            if list.isEmpty { break }
            for alb in list {
                guard let albId = alb["id"] as? String else { continue }
                let detail = try await callJson("getAlbum", params: ["id": albId])
                let songs = ((detail["album"] as? [String: Any])?["song"] as? [[String: Any]]) ?? []
                for s in songs {
                    guard let songId = s["id"] as? String else { continue }
                    let durSec = (s["duration"] as? NSNumber)?.int64Value ?? 0
                    all.append(Track(
                        uri: SourceUri.make(id: config.id, path: "song/\(songId)"),
                        title: (s["title"] as? String) ?? "",
                        artist: (s["artist"] as? String) ?? "",
                        album: (s["album"] as? String) ?? "",
                        genre: (s["genre"] as? String) ?? "",
                        year: (s["year"] as? NSNumber)?.intValue ?? 0,
                        trackNo: (s["track"] as? NSNumber)?.intValue ?? 0,
                        discNo: (s["discNumber"] as? NSNumber)?.intValue ?? 0,
                        durationMs: durSec * 1000,
                        codec: ((s["suffix"] as? String) ?? "").uppercased(),
                        bitRate: (s["bitRate"] as? NSNumber)?.intValue ?? 0,
                        size: (s["size"] as? NSNumber)?.int64Value ?? 0
                    ))
                }
            }
            if list.count < pageSize { break }
            offset += list.count
        }
        return all
    }

    public func streamRequest(songId: String) -> URLRequest {
        makeRequest(method: "stream", params: ["id": songId])
    }

    public func coverArtRequest(songId: String) -> URLRequest {
        makeRequest(method: "getCoverArt", params: ["id": songId, "size": "600"])
    }

    public func fetchLyrics(artist: String, title: String) async -> String? {
        guard let res = try? await callJson("getLyrics", params: ["artist": artist, "title": title]),
              let lyrics = res["lyrics"] as? [String: Any],
              let value = lyrics["value"] as? String,
              !value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            return nil
        }
        return value
    }
}
