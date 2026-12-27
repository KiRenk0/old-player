import Foundation

/// Safe URI scheme for audio tracks stored inside archives: `arc://<base64url-archive-path>!<entry-path>`.
public enum ArchiveUri {
    public static let prefix = "arc://"

    public static func isArchive(_ uri: String) -> Bool {
        uri.lowercased().hasPrefix(prefix)
    }

    public static func isSafeEntry(_ entry: String) -> Bool {
        let trimmed = entry.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return false }
        let norm = trimmed.replacingOccurrences(of: "\\", with: "/")
        if norm.hasPrefix("/") || norm.contains(":") || norm.contains("\0") { return false }
        let parts = norm.split(separator: "/").map(String.init)
        guard !parts.isEmpty else { return false }
        return !parts.contains { $0 == ".." || $0.caseInsensitiveCompare("__MACOSX") == .orderedSame }
    }

    public static func make(archivePath: String, entryPath: String) throws -> String {
        guard isSafeEntry(entryPath) else {
            throw NSError(domain: "OldPlayer.Archive", code: -1, userInfo: [NSLocalizedDescriptionKey: "Unsafe archive entry: \(entryPath)"])
        }
        let norm = entryPath.replacingOccurrences(of: "\\", with: "/").trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        let b64 = Data(archivePath.utf8).base64EncodedString()
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: "=", with: "")
        return "\(prefix)\(b64)!\(norm)"
    }

    public static func parse(_ uri: String) throws -> (archivePath: String, entryPath: String) {
        guard isArchive(uri) else {
            throw NSError(domain: "OldPlayer.Archive", code: -2, userInfo: [NSLocalizedDescriptionKey: "Not an archive URI"])
        }
        let body = String(uri.dropFirst(prefix.count))
        guard let bang = body.firstIndex(of: "!") else {
            throw NSError(domain: "OldPlayer.Archive", code: -3, userInfo: [NSLocalizedDescriptionKey: "Malformed archive URI"])
        }
        var enc = String(body[..<bang]).replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
        let rem = enc.count % 4
        if rem != 0 { enc.append(String(repeating: "=", count: 4 - rem)) }
        guard let pathData = Data(base64Encoded: enc), let archivePath = String(data: pathData, encoding: .utf8) else {
            throw NSError(domain: "OldPlayer.Archive", code: -4, userInfo: [NSLocalizedDescriptionKey: "Invalid archive path encoding"])
        }
        let entry = String(body[body.index(after: bang)...]).replacingOccurrences(of: "\\", with: "/")
        guard isSafeEntry(entry) else {
            throw NSError(domain: "OldPlayer.Archive", code: -5, userInfo: [NSLocalizedDescriptionKey: "Unsafe archive entry"])
        }
        return (archivePath, entry)
    }
}

public struct ArchiveEntry: Equatable, Sendable {
    public let path: String
    public let size: Int64
    public init(path: String, size: Int64) { self.path = path; self.size = size }
}

/// Read-only archive reader supporting `.zip` (via `ZipReader`) and `.tar`.
public enum ArchiveReader {
    public static func isArchiveFile(_ path: String) -> Bool {
        let l = path.lowercased()
        return l.hasSuffix(".zip") || l.hasSuffix(".tar")
    }

    public static func listAudio(archivePath: String) -> [ArchiveEntry] {
        guard let data = try? Data(contentsOf: URL(fileURLWithPath: archivePath)) else { return [] }
        let entries: [ArchiveEntry]
        if archivePath.lowercased().hasSuffix(".tar") {
            entries = listTarEntries(data: data)
        } else if let zipEntries = try? ZipReader.readEntries(from: data) {
            entries = zipEntries.compactMap { e in
                let norm = e.name.replacingOccurrences(of: "\\", with: "/")
                return ArchiveUri.isSafeEntry(norm) ? ArchiveEntry(path: norm, size: Int64(e.data.count)) : nil
            }
        } else {
            return []
        }
        return entries
            .filter { AudioFileNames.isAudio($0.path) && !URL(fileURLWithPath: $0.path).lastPathComponent.hasPrefix(".") }
            .sorted { $0.path.lowercased() < $1.path.lowercased() }
    }

    public static func extractEntry(archivePath: String, entryPath: String, to cacheDir: URL) throws -> URL {
        guard ArchiveUri.isSafeEntry(entryPath) else {
            throw ZipReader.ZipError.unsafePath(entryPath)
        }
        let want = entryPath.replacingOccurrences(of: "\\", with: "/").trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        let data = try Data(contentsOf: URL(fileURLWithPath: archivePath))
        let payload: Data
        if archivePath.lowercased().hasSuffix(".tar") {
            payload = try readTarEntry(data: data, wanted: want)
        } else {
            let entries = try ZipReader.readEntries(from: data)
            guard let hit = entries.first(where: { $0.name.replacingOccurrences(of: "\\", with: "/").lowercased() == want.lowercased() }) else {
                throw CocoaError(.fileNoSuchFile)
            }
            payload = hit.data
        }
        let fm = FileManager.default
        try fm.createDirectory(at: cacheDir, withIntermediateDirectories: true)
        let ext = URL(fileURLWithPath: want).pathExtension
        let name = "\(abs(("\(archivePath)!\(want)").hashValue)).\(ext.isEmpty ? "bin" : ext)"
        let out = cacheDir.appendingPathComponent(name)
        try payload.write(to: out, options: .atomic)
        return out
    }

    public static func listTarEntries(data: Data) -> [ArchiveEntry] {
        let bytes = [UInt8](data)
        var off = 0
        var out: [ArchiveEntry] = []
        while off + 512 <= bytes.count {
            if bytes[off..<(off + 512)].allSatisfy({ $0 == 0 }) { break }
            let (name, size, typeFlag) = parseTarHeader(bytes, offset: off)
            off += 512
            if (typeFlag == 48 || typeFlag == 0), ArchiveUri.isSafeEntry(name), !name.hasSuffix("/") {
                out.append(ArchiveEntry(path: name, size: Int64(size)))
            }
            off += (size + 511) & ~511
        }
        return out
    }

    private static func readTarEntry(data: Data, wanted: String) throws -> Data {
        let bytes = [UInt8](data)
        var off = 0
        while off + 512 <= bytes.count {
            if bytes[off..<(off + 512)].allSatisfy({ $0 == 0 }) { break }
            let (name, size, typeFlag) = parseTarHeader(bytes, offset: off)
            off += 512
            if (typeFlag == 48 || typeFlag == 0), name.lowercased() == wanted.lowercased(), off + size <= bytes.count {
                return Data(bytes[off..<(off + size)])
            }
            off += (size + 511) & ~511
        }
        throw CocoaError(.fileNoSuchFile)
    }

    private static func parseTarHeader(_ bytes: [UInt8], offset: Int) -> (String, Int, UInt8) {
        func str(_ start: Int, _ len: Int) -> String {
            var end = start
            let limit = start + len
            while end < limit && bytes[end] != 0 { end += 1 }
            return String(decoding: bytes[start..<end], as: UTF8.self)
        }
        let rawName = str(offset, 100)
        let prefix = str(offset + 345, 155)
        let name = (prefix.isEmpty ? rawName : "\(prefix)/\(rawName)")
            .replacingOccurrences(of: "\\", with: "/")
            .trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        let sizeText = str(offset + 124, 12).trimmingCharacters(in: .whitespaces)
        let size = Int(sizeText, radix: 8) ?? 0
        return (name, max(0, size), bytes[offset + 156])
    }
}
