import Foundation
import CryptoKit

/// Only paths below a chosen folder are allowed. Neither a tag nor a symlink can grant access.
public struct FileBatch {
    public enum Operation: Hashable, Sendable { case copy, move, remove, convert }
    fileprivate struct Stamp: Equatable, Sendable {
        let device: UInt64, file: UInt64, bytes: UInt64, modified: Date
        init(_ url: URL) throws {
            let a = try FileManager.default.attributesOfItem(atPath: url.path)
            guard a[.type] as? FileAttributeType == .typeRegular,
                  let device = a[.systemNumber] as? NSNumber, let file = a[.systemFileNumber] as? NSNumber,
                  let bytes = a[.size] as? NSNumber, let date = a[.modificationDate] as? Date else { throw CocoaError(.fileReadNoPermission) }
            self.device = device.uint64Value; self.file = file.uint64Value
            self.bytes = bytes.uint64Value; self.modified = date
        }
    }
    public struct Step: Sendable {
        fileprivate let stamp: Stamp
        public let songs: [Track]
        public let from: URL
        public let to: URL
        public let operation: Operation
        public let root: URL
        public let problem: String?
    }
    public struct Undo: Sendable {
        public let step: Step
        fileprivate let digest: Data
    }
    private static let fm = FileManager.default
    private static var conflict: String { Tr("目标已存在", "Destination already exists") }
    private static var changed: AudioJobError { AudioJobError(Tr("文件已变动，操作已停止", "File changed, operation stopped")) }
    public static func contains(_ file: URL, in root: URL) -> Bool {
        guard file.isFileURL, root.isFileURL else { return false }
        let base = root.standardizedFileURL.resolvingSymlinksInPath().pathComponents
        let path = file.standardizedFileURL.resolvingSymlinksInPath().pathComponents
        return path.count > base.count && path.starts(with: base)
    }

    public static func plan(_ songs: [Track], operation: Operation, root: URL, pattern: String, preset: ConvertPreset) throws -> [Step] {
        let converting = operation == .convert, merge = converting && preset.merge
        let format = try TitleFormat.parse(operation == .remove ? "%title%" : pattern)
        var used = Set<String>(), seen = Set<String>()
        var result = [Step]()
        for (i, song) in songs.enumerated() {
            if merge && i > 0 { break }
            guard let from = URL(string: song.uri), from.isFileURL else { throw CocoaError(.fileReadNoPermission) }
            if !converting && !seen.insert(from.path).inserted { continue }
            let index = String(format: songs.count > 99 ? "%03d" : "%02d", i + 1)
            let base = FileNames.build(song, format, extra: ["list_index": index])
            let suffix = converting ? preset.format.ending : "." + from.pathExtension
            func taken(_ name: String) -> Bool {
                let url = root.appendingPathComponent(name)
                if used.contains(url.path.lowercased()) || fm.fileExists(atPath: url.path) { return true }
                return merge && fm.fileExists(atPath: url.deletingPathExtension().appendingPathExtension("cue").path)
            }
            let name = converting && preset.exists == .number ? FileNames.free(base + suffix, taken: taken) : base + suffix
            let to = operation == .remove ? from : root.appendingPathComponent(name)
            var problem: String?
            if song.isCue && !converting { problem = Tr("分轨共用同一个文件", "CUE tracks share one file") }
            else if operation != .remove {
                if base.isEmpty || !contains(to, in: root) { problem = Tr("路径无效", "Invalid path") }
                else if taken(name) { problem = conflict }
                else { used.insert(to.path.lowercased()) }
            }
            result.append(Step(stamp: try Stamp(from), songs: merge ? songs : [song], from: from, to: to, operation: operation, root: root, problem: problem))
        }
        return result
    }

    private static func digest(_ url: URL) throws -> Data {
        let f = try FileHandle(forReadingFrom: url)
        defer { try? f.close() }
        var hash = SHA256()
        while let data = try f.read(upToCount: 1 << 20), !data.isEmpty {
            try Task.checkCancellation()
            hash.update(data: data)
        }
        return Data(hash.finalize())
    }

    private static func transfer(_ from: URL, _ to: URL, move: Bool, db: LibraryDb?) throws -> Data {
        let tmp = to.deletingLastPathComponent().appendingPathComponent(".\(UUID()).part")
        let expected = try digest(from)
        try fm.copyItem(at: from, to: tmp)
        defer { try? fm.removeItem(at: tmp) }
        guard try digest(tmp) == expected else { throw changed }
        try fm.moveItem(at: tmp, to: to)
        if move {
            guard try digest(from) == expected, try digest(to) == expected else { throw changed }
            try db?.relocate(from: from.absoluteString, to: to.absoluteString)
            do { try fm.removeItem(at: from) }
            catch {
                try? db?.relocate(from: to.absoluteString, to: from.absoluteString)
                throw error // leave both copies if the provider refuses deletion
            }
        }
        return expected
    }

    public static func apply(_ step: Step, db: LibraryDb?, preset: ConvertPreset, sound: SoundPreset?,
                             impulse: @escaping (String, Int) -> [[Float]]? = { _, _ in nil }) throws -> Undo? {
        try Task.checkCancellation()
        guard step.problem == nil, try Stamp(step.from) == step.stamp else { throw changed }
        if step.operation == .remove {
            try fm.removeItem(at: step.from)
            try db?.remove(uris: [step.from.absoluteString])
            return nil
        }
        let to = step.to, parent = to.deletingLastPathComponent()
        guard contains(to, in: step.root), !fm.fileExists(atPath: to.path) else { throw changed }
        try fm.createDirectory(at: parent, withIntermediateDirectories: true)
        guard contains(to, in: step.root) else { throw changed }
        if step.operation != .convert {
            return Undo(step: step, digest: try transfer(step.from, to, move: step.operation == .move, db: db))
        }
        let tmp = parent.appendingPathComponent(".\(UUID())" + preset.format.ending)
        defer { try? fm.removeItem(at: tmp) }
        let first = step.songs[0]
        let own = try db?.ownLyrics(trackId: first.id)
        let starts = try AudioJobs.encode(step.songs, to: tmp, preset: preset, sound: sound, lyrics: own, impulse: impulse)
        try Task.checkCancellation()
        if preset.merge {
            let cue = to.deletingPathExtension().appendingPathExtension("cue")
            let text = CueSheet.write(file: to.lastPathComponent, album: first.album, albumArtist: first.displayAlbumArtist, genre: first.genre, year: first.year,
                                      tracks: zip(step.songs, starts).map { ($0.0.displayTitle, $0.0.artist, $0.1) })
            let side = parent.appendingPathComponent(".\(UUID()).part")
            defer { try? fm.removeItem(at: side) }
            let data = Data(("\u{feff}" + text).utf8)
            try data.write(to: side, options: .withoutOverwriting)
            guard try Data(contentsOf: side) == data, !fm.fileExists(atPath: cue.path) else { throw changed }
            try fm.moveItem(at: side, to: cue)
            do { try fm.moveItem(at: tmp, to: to) }
            catch { if (try? Data(contentsOf: cue)) == data { try? fm.removeItem(at: cue) }; throw error }
        } else { try fm.moveItem(at: tmp, to: to) }
        return nil
    }

    public static func undo(_ token: Undo, db: LibraryDb?) throws {
        let s = token.step
        guard contains(s.to, in: s.root), try digest(s.to) == token.digest else { throw changed }
        if s.operation == .copy { try fm.removeItem(at: s.to) }
        else { _ = try transfer(s.to, s.from, move: true, db: db) }
    }
}
