import Compression
import Foundation

/// Minimal pure-Swift ZIP extractor supporting STORED (0) and DEFLATE (8) using Apple `Compression`.
/// Rejects path-traversal entries (`..` or leading `/`) for safe plugin installation.
public enum ZipReader {
    public enum ZipError: Error, LocalizedError {
        case invalidArchive
        case unsupportedMethod(UInt16)
        case decompressFailed
        case unsafePath(String)

        public var errorDescription: String? {
            switch self {
            case .invalidArchive: return "Invalid ZIP archive"
            case .unsupportedMethod(let m): return "Unsupported ZIP compression method: \(m)"
            case .decompressFailed: return "Failed to decompress ZIP entry"
            case .unsafePath(let p): return "Unsafe path in ZIP archive: \(p)"
            }
        }
    }

    public struct Entry {
        public let name: String
        public let data: Data
    }

    public static func readEntries(from data: Data) throws -> [Entry] {
        let bytes = [UInt8](data)
        guard bytes.count >= 22 else { throw ZipError.invalidArchive }

        // Locate End of Central Directory (0x06054b50) scanning backwards.
        let minOffset = max(0, bytes.count - 65557)
        var eocdOffset: Int?
        var pos = bytes.count - 22
        while pos >= minOffset {
            if u32(bytes, pos) == 0x06054b50 {
                eocdOffset = pos
                break
            }
            pos -= 1
        }
        guard let eocd = eocdOffset else { throw ZipError.invalidArchive }
        let totalEntries = Int(u16(bytes, eocd + 10))
        let cdOffset = Int(u32(bytes, eocd + 16))
        guard cdOffset >= 0 && cdOffset <= bytes.count else { throw ZipError.invalidArchive }

        var cursor = cdOffset
        var entries: [Entry] = []

        for _ in 0..<totalEntries {
            guard cursor + 46 <= bytes.count, u32(bytes, cursor) == 0x02014b50 else {
                throw ZipError.invalidArchive
            }
            let method = u16(bytes, cursor + 10)
            let compSize = Int(u32(bytes, cursor + 20))
            let uncompSize = Int(u32(bytes, cursor + 24))
            let nameLen = Int(u16(bytes, cursor + 28))
            let extraLen = Int(u16(bytes, cursor + 30))
            let commentLen = Int(u16(bytes, cursor + 32))
            let localOffset = Int(u32(bytes, cursor + 42))

            guard cursor + 46 + nameLen <= bytes.count else { throw ZipError.invalidArchive }
            let nameData = Data(bytes[(cursor + 46)..<(cursor + 46 + nameLen)])
            let name = String(decoding: nameData, as: UTF8.self).replacingOccurrences(of: "\\", with: "/")
            cursor += 46 + nameLen + extraLen + commentLen

            // Reject zip-slip paths.
            if name.hasPrefix("/") || name.contains(":") || name.split(separator: "/").contains("..") {
                throw ZipError.unsafePath(name)
            }
            if name.hasSuffix("/") { continue } // Directory entry

            guard localOffset + 30 <= bytes.count, u32(bytes, localOffset) == 0x04034b50 else {
                throw ZipError.invalidArchive
            }
            let localNameLen = Int(u16(bytes, localOffset + 26))
            let localExtraLen = Int(u16(bytes, localOffset + 28))
            let payloadStart = localOffset + 30 + localNameLen + localExtraLen
            guard payloadStart + compSize <= bytes.count else { throw ZipError.invalidArchive }

            let compressed = Data(bytes[payloadStart..<(payloadStart + compSize)])
            let extracted: Data
            if method == 0 {
                extracted = compressed
            } else if method == 8 {
                extracted = try inflateRaw(compressed, expectedSize: uncompSize)
            } else {
                throw ZipError.unsupportedMethod(method)
            }
            entries.append(Entry(name: name, data: extracted))
        }

        return entries
    }

    public static func extract(zipData: Data, to directory: URL) throws {
        let entries = try readEntries(from: zipData)
        let fm = FileManager.default
        let baseStd = directory.standardizedFileURL.path
        try fm.createDirectory(at: directory, withIntermediateDirectories: true)

        for entry in entries {
            let dest = directory.appendingPathComponent(entry.name).standardizedFileURL
            guard dest.path.hasPrefix(baseStd + "/") || dest.path == baseStd else {
                throw ZipError.unsafePath(entry.name)
            }
            try fm.createDirectory(at: dest.deletingLastPathComponent(), withIntermediateDirectories: true)
            try entry.data.write(to: dest, options: .atomic)
        }
    }

    private static func inflateRaw(_ data: Data, expectedSize: Int) throws -> Data {
        if data.isEmpty { return Data() }
        // `compression_decode_buffer` with `COMPRESSION_ZLIB` implements raw RFC 1951 DEFLATE (no zlib header).
        let cap = max(expectedSize + 64, max(data.count * 4, 4096))
        var out = Data(count: cap)
        var currentCap = cap

        while currentCap <= 64 * 1024 * 1024 {
            let decodedCount = out.withUnsafeMutableBytes { dstRaw -> Int in
                guard let dstPtr = dstRaw.bindMemory(to: UInt8.self).baseAddress else { return 0 }
                return data.withUnsafeBytes { srcRaw -> Int in
                    guard let srcPtr = srcRaw.bindMemory(to: UInt8.self).baseAddress else { return 0 }
                    return compression_decode_buffer(dstPtr, currentCap, srcPtr, data.count, nil, COMPRESSION_ZLIB)
                }
            }
            if decodedCount > 0 && (expectedSize == 0 || decodedCount == expectedSize || decodedCount < currentCap) {
                return out.prefix(decodedCount)
            }
            if decodedCount == 0 {
                throw ZipError.decompressFailed
            }
            currentCap *= 2
            out = Data(count: currentCap)
        }
        throw ZipError.decompressFailed
    }

    private static func u16(_ b: [UInt8], _ o: Int) -> UInt16 {
        UInt16(b[o]) | (UInt16(b[o + 1]) << 8)
    }

    private static func u32(_ b: [UInt8], _ o: Int) -> UInt32 {
        UInt32(b[o]) | (UInt32(b[o + 1]) << 8) | (UInt32(b[o + 2]) << 16) | (UInt32(b[o + 3]) << 24)
    }
}
