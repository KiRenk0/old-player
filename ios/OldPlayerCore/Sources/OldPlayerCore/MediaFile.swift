import CMedia
import Foundation

private struct MediaFailure: LocalizedError {
    let message: String
    var errorDescription: String? { message }

    init(_ message: String) { self.message = message }
    init() {
        let lines = String(cString: opm_error()).split(separator: "\n", maxSplits: 1)
        message = String((AppLang.isEnglish ? lines.last : lines.first) ?? "FFmpeg")
    }
}

private func checkMedia(_ result: Int32) throws {
    if result < 0 { throw MediaFailure() }
}

/// A file opened for decoding or inspection. The handle belongs to a single caller and is never shared across threads.
public final class MediaFile {
    private let handle: OpaquePointer
    public let codec: String
    public let sampleRate, channels, bitDepth, bitRate: Int
    public let seconds: Double
    public let isDsd, isLossless: Bool
    public private(set) var outputRate, outputChannels: Int

    public init(_ url: URL, strict: Bool = false) throws {
        guard url.isFileURL else { throw CocoaError(.fileReadUnsupportedScheme) }
        guard let file = opm_open(url.path, strict ? 1 : 0) else { throw MediaFailure() }
        handle = file
        let info = opm_info(file)
        codec = String(cString: opm_codec(file))
        sampleRate = Int(info.rate)
        channels = Int(info.channels)
        bitDepth = Int(info.bits)
        bitRate = Int(info.bitRate)
        seconds = info.seconds
        isDsd = info.dsd != 0
        isLossless = info.lossless != 0
        outputRate = Int(info.outputRate)
        outputChannels = Int(info.channels)
    }
    deinit { opm_close(handle) }

    public var damage: Int { Int(opm_damage(handle)) }
    public var streamInfo: Data? { opm_streaminfo(handle).map { Data(bytes: $0, count: 34) } }
    public var cover: Data? {
        var size = 0
        guard let data = opm_picture(handle, &size), size > 0 else { return nil }
        return Data(bytes: data, count: size)
    }
    public lazy var tags: [String: String] = {
        var fields: [String: String] = [:], i = 0
        while let key = opm_tag_at(handle, i), let value = opm_tag_at(handle, i + 1) {
            let name = String(cString: key).uppercased()
            fields[name] = String(cString: value)
            i += 2
        }
        for (key, alias, total, alt) in [("TRACKNUMBER", "TRACK", "TOTALTRACKS", "TRACKTOTAL"), ("DISCNUMBER", "DISC", "TOTALDISCS", "DISCTOTAL")] {
            let parts = (fields[key] ?? fields[alias] ?? "").split(separator: "/", maxSplits: 1)
            fields.removeValue(forKey: alias)
            if let number = parts.first { fields[key] = String(number) }
            if parts.count > 1 { fields[total] = String(parts[1]) }
            if let value = fields.removeValue(forKey: alt) { fields[total] = value }
        }
        if let artist = fields.removeValue(forKey: "ALBUM_ARTIST") { fields["ALBUMARTIST"] = artist }
        return fields
    }()

    public func configure(rate: Int, channels: Int) {
        guard rate > 0, rate <= Int(Int32.max), (1...64).contains(channels) else { return }
        opm_configure(handle, Int32(rate), Int32(channels))
        outputRate = rate
        outputChannels = channels
    }
    public func seek(_ seconds: Double) throws { try checkMedia(opm_seek(handle, seconds)) }

    /// Interleaved floats in and out, always whole frames. Zero at end of file.
    public func read(_ samples: inout [Float], count: Int? = nil) throws -> Int {
        let wanted = min(count ?? samples.count, samples.count)
        guard wanted > 0 else { return 0 }
        return try samples.withUnsafeMutableBufferPointer { try read(into: $0.baseAddress!, count: wanted) }
    }
    public func read(into buffer: UnsafeMutablePointer<Float>, count: Int) throws -> Int {
        guard count >= 0, let n = Int32(exactly: count) else { throw CocoaError(.fileReadTooLarge) }
        let got = opm_read(handle, buffer, n)
        try checkMedia(got)
        return Int(got)
    }

    /// Consumes up to two minutes of the file, leaving the decoder in mono at 11025 Hz.
    public func fingerprint(start: Double = 0) throws -> String {
        defer { outputRate = 11025; outputChannels = 1 }
        guard let text = opm_fingerprint(handle, start) else { throw MediaFailure() }
        return String(cString: text)
    }

    /// A nil cover leaves the picture alone. Empty data removes it, just as an empty field removes a tag.
    public static func write(_ url: URL, fields: [String: String], cover: Data? = nil) throws {
        try editCopy(url, fields: fields, cover: cover) { try Task.checkCancellation() }
    }

    /// Never open the original for writing. Even a failed replacement leaves the old audio in place.
    static func editCopy(_ url: URL, fields: [String: String], cover: Data?, beforeReplace: () throws -> Void) throws {
        guard url.isFileURL else { throw CocoaError(.fileWriteUnsupportedScheme) }
        if fields.isEmpty && cover == nil { return }
        let fm = FileManager.default
        let old = try fm.attributesOfItem(atPath: url.path)
        guard old[.type] as? FileAttributeType == .typeRegular else { throw CocoaError(.fileWriteNoPermission) }
        let copy = url.deletingLastPathComponent().appendingPathComponent(".\(UUID().uuidString)").appendingPathExtension(url.pathExtension)
        try fm.copyItem(at: url, to: copy)
        defer { try? fm.removeItem(at: copy) }
        try writeNew(copy, fields: fields, cover: cover)
        try verifyAudio(original: url, copy: copy)
        // Some containers accept a property map but silently drop a field or a picture on save.
        let written = try MediaFile(copy)
        let unsupported = MediaFailure(Tr("此格式没有完整保存标签，已保留原文件", "This format did not save all selected tags. The original was kept."))
        for (raw, expected) in fields {
            let key = raw.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
            let actual = written.tags[key] ?? ""
            if ["TRACKNUMBER", "DISCNUMBER", "TOTALTRACKS", "TOTALDISCS"].contains(key),
               let number = Int(expected), Int(actual) == number { continue }
            if actual != expected { throw unsupported }
        }
        if let cover, (written.cover ?? Data()) != cover { throw unsupported }
        try beforeReplace()
        let now = try fm.attributesOfItem(atPath: url.path)
        for key: FileAttributeKey in [.systemFileNumber, .modificationDate, .size] {
            guard let prior = old[key] as? NSObject, prior.isEqual(now[key]) else {
                throw MediaFailure(Tr("原文件已经改变，未替换", "The original changed during editing and was left alone"))
            }
        }
        _ = try fm.replaceItemAt(url, withItemAt: copy)
    }

    private static func verifyAudio(original: URL, copy: URL) throws {
        let a = try MediaFile(original, strict: true), b = try MediaFile(copy, strict: true)
        let bad = MediaFailure(Tr("写入后音频校验未通过，已保留原文件", "The audio did not verify after writing tags. The original was kept."))
        guard a.codec == b.codec, a.sampleRate == b.sampleRate, a.channels == b.channels, a.bitDepth == b.bitDepth else { throw bad }
        var x = [Float](repeating: 0, count: 8192 * a.outputChannels), y = x
        var any = false
        while true {
            try Task.checkCancellation()
            let n = try a.read(&x), m = try b.read(&y)
            guard n == m, a.damage == 0, b.damage == 0 else { throw bad }
            if n == 0 { break }
            guard x.prefix(n).elementsEqual(y.prefix(n)) else { throw bad }
            any = true
        }
        guard any else { throw bad }
    }

    /// Only used for an unpublished temporary file, before its caller verifies the audio and publishes it.
    public static func writeNew(_ url: URL, fields: [String: String], cover: Data? = nil) throws {
        guard url.isFileURL else { throw CocoaError(.fileWriteUnsupportedScheme) }
        if fields.isEmpty && cover == nil { return }
        var changes: [String: String] = [:]
        for (key, value) in fields {
            let name = key.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
            guard !name.isEmpty, !name.contains("="), !name.contains("\0"), !value.contains("\0") else { throw CocoaError(.fileWriteInvalidFileName) }
            changes[name] = value
        }
        let source = try MediaFile(url)
        let xiph = ["flac", "ogg", "oga", "opus", "spx"].contains(url.pathExtension.lowercased())
        for (key, total, alt) in [("TRACKNUMBER", "TOTALTRACKS", "TRACKTOTAL"), ("DISCNUMBER", "TOTALDISCS", "DISCTOTAL")] {
            guard changes[key] != nil || changes[total] != nil else { continue }
            if xiph {
                if let value = changes[total] { changes[total] = ""; changes[alt] = value }
            } else {
                let n = changes[key] ?? source.tags[key] ?? ""
                let of = changes.removeValue(forKey: total) ?? source.tags[total] ?? ""
                changes[key] = of.isEmpty || of == "0" ? n : "\(n.isEmpty ? "0" : n)/\(of)"
            }
        }
        guard let file = opm_edit(url.path) else { throw MediaFailure() }
        defer { opm_release(file) }
        for (name, value) in changes { try checkMedia(opm_set(file, name, value)) }
        if let cover {
            let result = cover.withUnsafeBytes { opm_cover(file, $0.bindMemory(to: UInt8.self).baseAddress, $0.count) }
            try checkMedia(result)
        }
        try checkMedia(opm_save(file))
    }
}

/// The destination must be a new temporary file. Only finish() writes the trailer and closes the output.
public final class MediaEncoder {
    private let handle: OpaquePointer
    private let channels: Int
    private var finished = false

    public init(_ url: URL, format: String, rate: Int, channels: Int, bits: Int, quality: String) throws {
        guard url.isFileURL, !FileManager.default.fileExists(atPath: url.path) else { throw CocoaError(.fileWriteFileExists) }
        guard (1...8).contains(channels), (1...768000).contains(rate), [0, 16, 24, 32].contains(bits) else { throw CocoaError(.fileWriteUnknown) }
        guard let writer = opm_create(url.path, format, Int32(rate), Int32(channels), Int32(bits), quality) else { throw MediaFailure() }
        self.channels = channels
        handle = writer
    }
    deinit { opm_free(handle) }
    public func write(_ samples: [Float], count: Int) throws {
        guard !finished, count >= 0, count <= samples.count, count % channels == 0, let n = Int32(exactly: count) else { throw CocoaError(.fileWriteUnknown) }
        if count > 0 { try checkMedia(opm_write(handle, samples, n)) }
    }
    public func finish() throws {
        if finished { return }
        try checkMedia(opm_finish(handle))
        finished = true
    }
}
