import AVFoundation
import Foundation
import OldPlayerCore
import UIKit

/// Scans the app's Documents directory plus user-imported security-scoped folders/files.
/// Uses modern async `AVURLAsset.load(...)` APIs (zero deprecated synchronous metadata reads).
actor LibraryScanner {
    static let audioExtensions: Set<String> = [
        "mp3", "mp2", "mp1", "aac", "m4a", "m4b", "alac", "flac", "wav", "w64", "rf64", "aif", "aiff", "aifc", "au", "snd", "caf",
        "ogg", "oga", "opus", "spx", "wma", "asf", "ape", "wv", "tta", "tak", "mpc", "mp+", "mpp", "dsf", "dff", "dts", "dtshd",
        "ac3", "eac3", "ec3", "thd", "mlp", "amr", "awb", "ra", "rm", "mka", "shn", "voc", "gsm", "at3", "oma", "aa3",
        "mod", "xm", "it", "s3m", "mptm", "stm", "mtm", "med", "okt", "mo3", "umx", "ult", "far", "mdl", "dbm", "amf", "ptm", "psm", "669"
    ]

    struct ScanReport: Sendable {
        let addedOrUpdated: Int
        let removed: Int
        let skippedFolders: Int
        /// Protected downloads that were seen and left out, counted by the id of their streaming client.
        let locked: [String: Int]
    }

    static func documentsDirectory() -> URL {
        FileManager.default.urls(for: .documentDirectory, in: .userDomainMask)[0]
    }

    /// New files in the excluded folders of `rules` are not read. Known ones stay, with their ratings.
    func scan(db: LibraryDb, extraRoots: [URL], forceRescan: Bool, rules: LibraryRules) async -> ScanReport {
        let docs = Self.documentsDirectory()
        var roots: [URL] = [docs]
        for url in extraRoots where !roots.contains(url) {
            roots.append(url)
        }

        let existing = (try? db.fingerprints()) ?? [:]
        var accessibleRoots = 0
        var seenUris: Set<String> = []
        var foundFiles: [(url: URL, size: Int64, modifiedAt: Int64)] = []
        var foundCues: [URL] = []
        var locked: [String: String] = [:] // by path, because imported folders may lie inside each other

        // CUE parsing and tag reads below still need the grants used during enumeration.
        let scoped = roots.filter { $0.startAccessingSecurityScopedResource() }
        defer { scoped.forEach { $0.stopAccessingSecurityScopedResource() } }
        for root in roots {

            var isDir: ObjCBool = false
            guard FileManager.default.fileExists(atPath: root.path, isDirectory: &isDir) else { continue }
            accessibleRoots += 1

            if !isDir.boolValue {
                let ext = root.pathExtension.lowercased()
                if Self.audioExtensions.contains(ext) {
                    if let meta = fileStamp(root) {
                        foundFiles.append((root, meta.size, meta.modifiedAt))
                    }
                } else if ext == "cue" {
                    foundCues.append(root)
                } else if let app = StreamingDownloads.lockedBy(root.lastPathComponent) {
                    locked[root.standardizedFileURL.path] = app.id
                }
                continue
            }

            let keys: [URLResourceKey] = [.isRegularFileKey, .fileSizeKey, .contentModificationDateKey]
            guard let enumerator = FileManager.default.enumerator(
                at: root,
                includingPropertiesForKeys: keys,
                options: [.skipsHiddenFiles]
            ) else { continue }

            while let next = enumerator.nextObject() as? URL {
                let ext = next.pathExtension.lowercased()
                if ext == "cue" {
                    foundCues.append(next)
                } else if Self.audioExtensions.contains(ext) {
                    if let values = try? next.resourceValues(forKeys: Set(keys)), values.isRegularFile == true {
                        let size = Int64(values.fileSize ?? 0)
                        let mod = Int64((values.contentModificationDate?.timeIntervalSince1970 ?? 0) * 1000.0)
                        foundFiles.append((next, size, mod))
                    }
                } else if let app = StreamingDownloads.lockedBy(next.lastPathComponent) {
                    locked[next.standardizedFileURL.path] = app.id
                }
            }
        }

        // Parse CUE sheets and mark their referenced audio files so we don't duplicate them as whole-file tracks.
        var cueClaimedPaths: Set<String> = []
        var toUpsert: [Track] = []

        for cueUrl in foundCues {
            guard let data = try? Data(contentsOf: cueUrl) else { continue }
            let sheet = CueSheet.parse(TextFile.decode(data))
            let cueDir = cueUrl.deletingLastPathComponent()
            let cueStamp = fileStamp(cueUrl) ?? (0, 0)

            let byFile = Dictionary(grouping: sheet.tracks, by: \.file)
            for (fileName, cueTracks) in byFile {
                let audioUrl = cueDir.appendingPathComponent(fileName)
                guard FileManager.default.fileExists(atPath: audioUrl.path) else { continue }
                cueClaimedPaths.insert(audioUrl.standardizedFileURL.path)

                let uri = audioUrl.absoluteString
                seenUris.insert(uri)
                if existing[uri] == nil && rules.excludes(uri) { continue }
                let audioStamp = fileStamp(audioUrl) ?? (0, 0)
                let combinedSize = audioStamp.size + cueStamp.size
                let combinedMod = max(audioStamp.modifiedAt, cueStamp.modifiedAt)

                if !forceRescan, let prev = existing[uri], prev.size == combinedSize, prev.modifiedAt == combinedMod {
                    continue
                }

                let tech = await readTechnicalInfo(url: audioUrl)
                for ct in cueTracks {
                    let startMs = Int64((ct.start * 1000.0).rounded())
                    let endMs = ct.end.map { Int64(($0 * 1000.0).rounded()) }
                    let durMs = max(0, (endMs ?? tech.durationMs) - startMs)
                    toUpsert.append(Track(
                        uri: uri,
                        title: ct.title.isEmpty ? audioUrl.deletingPathExtension().lastPathComponent : ct.title,
                        artist: ct.artist,
                        album: sheet.album,
                        albumArtist: sheet.albumArtist,
                        genre: sheet.genre,
                        year: sheet.year,
                        trackNo: ct.number,
                        durationMs: durMs,
                        codec: tech.codec,
                        sampleRate: tech.sampleRate,
                        bitDepth: tech.bitDepth,
                        channels: tech.channels,
                        bitRate: tech.bitRate,
                        cueStartMs: startMs,
                        cueEndMs: endMs,
                        size: combinedSize,
                        modifiedAt: combinedMod
                    ))
                }
            }
        }

        // Regular standalone audio files.
        for item in foundFiles {
            if cueClaimedPaths.contains(item.url.standardizedFileURL.path) { continue }
            let uri = item.url.absoluteString
            seenUris.insert(uri)
            if existing[uri] == nil && rules.excludes(uri) { continue }
            if !forceRescan, let prev = existing[uri], prev.size == item.size, prev.modifiedAt == item.modifiedAt {
                continue
            }
            let track = await readTrack(url: item.url, size: item.size, modifiedAt: item.modifiedAt)
            toUpsert.append(track)
        }

        if !toUpsert.isEmpty {
            try? db.upsert(toUpsert)
        }

        // Only remove stale local file:// tracks when every configured root was accessible
        // (prevents wiping library if a folder is unmounted, and preserves media://item/ and src:// tracks).
        var removedCount = 0
        if accessibleRoots == roots.count {
            let stale = existing.keys.filter { $0.hasPrefix("file://") && !seenUris.contains($0) }
            if !stale.isEmpty {
                try? db.remove(uris: stale)
                removedCount = stale.count
            }
        }

        return ScanReport(addedOrUpdated: toUpsert.count, removed: removedCount, skippedFolders: roots.count - accessibleRoots, locked: Dictionary(grouping: locked.values, by: { $0 }).mapValues(\.count))
    }

    private func fileStamp(_ url: URL) -> (size: Int64, modifiedAt: Int64)? {
        guard let values = try? url.resourceValues(forKeys: [.fileSizeKey, .contentModificationDateKey]) else { return nil }
        return (Int64(values.fileSize ?? 0), Int64((values.contentModificationDate?.timeIntervalSince1970 ?? 0) * 1000.0))
    }

    private struct TechInfo {
        var durationMs: Int64 = 0
        var codec: String = ""
        var sampleRate: Int = 0
        var bitDepth: Int = 0
        var channels: Int = 2
        var bitRate: Int = 0
    }

    private func technicalInfo(_ file: MediaFile, url: URL) -> TechInfo {
        let ext = url.pathExtension.uppercased()
        let name = ["M4A", "M4B", "MKA", ""].contains(ext) ? file.codec.uppercased() : ext
        return TechInfo(durationMs: Int64((file.seconds * 1000).rounded()), codec: name, sampleRate: file.sampleRate,
                        bitDepth: file.bitDepth, channels: file.channels, bitRate: file.bitRate / 1000)
    }

    private func readTechnicalInfo(url: URL, useMedia: Bool = true) async -> TechInfo {
        if useMedia, let file = try? MediaFile(url) { return technicalInfo(file, url: url) }
        var info = TechInfo()
        info.codec = url.pathExtension.uppercased()
        let asset = AVURLAsset(url: url)
        if let dur = try? await asset.load(.duration), dur.isNumeric && dur.seconds.isFinite && dur.seconds > 0 {
            info.durationMs = Int64((dur.seconds * 1000.0).rounded())
        }
        if let audioTrack = try? await asset.loadTracks(withMediaType: .audio).first {
            if let rate = try? await audioTrack.load(.estimatedDataRate), rate > 0 {
                info.bitRate = Int((rate / 1000.0).rounded())
            }
            if let descs = try? await audioTrack.load(.formatDescriptions), let first = descs.first {
                let asbdPtr = CMAudioFormatDescriptionGetStreamBasicDescription(first)
                if let asbd = asbdPtr?.pointee {
                    info.sampleRate = Int(asbd.mSampleRate.rounded())
                    info.channels = Int(asbd.mChannelsPerFrame)
                    info.bitDepth = Int(asbd.mBitsPerChannel)
                }
            }
        }
        return info
    }

    private func readTrack(url: URL, size: Int64, modifiedAt: Int64) async -> Track {
        let asset = AVURLAsset(url: url)
        // Read the same property map the editor writes, including arbitrary fields and ReplayGain.
        if let file = try? MediaFile(url) {
            let tech = technicalInfo(file, url: url)
            let tags = file.tags
            func gain(_ key: String) -> Double? {
                guard let text = tags[key]?.split(separator: " ").first, let value = Double(text), value.isFinite else { return nil }
                return value
            }
            var track = TagFields.put(Track(uri: url.absoluteString, durationMs: tech.durationMs, codec: tech.codec,
                sampleRate: tech.sampleRate, bitDepth: tech.bitDepth, channels: tech.channels, bitRate: tech.bitRate,
                trackGain: gain("REPLAYGAIN_TRACK_GAIN"), trackPeak: gain("REPLAYGAIN_TRACK_PEAK"),
                albumGain: gain("REPLAYGAIN_ALBUM_GAIN"), albumPeak: gain("REPLAYGAIN_ALBUM_PEAK"),
                size: size, modifiedAt: modifiedAt), tags)
            if track.title.isEmpty { track.title = track.fileName }
            return track
        }
        let tech = await readTechnicalInfo(url: url, useMedia: false)

        var title = ""
        var artist = ""
        var album = ""
        var albumArtist = ""
        var genre = ""
        var year = 0
        var trackNo = 0
        var discNo = 0
        var composer = ""

        if let common = try? await asset.load(.commonMetadata) {
            for item in common {
                guard let key = item.commonKey else { continue }
                switch key {
                case .commonKeyTitle:
                    if let v = try? await item.load(.stringValue) { title = v }
                case .commonKeyArtist:
                    if let v = try? await item.load(.stringValue) { artist = v }
                case .commonKeyAlbumName:
                    if let v = try? await item.load(.stringValue) { album = v }
                case .commonKeyType:
                    if genre.isEmpty, let v = try? await item.load(.stringValue) { genre = v }
                case .commonKeyCreator:
                    if composer.isEmpty, let v = try? await item.load(.stringValue) { composer = v }
                case .commonKeyCreationDate:
                    if let v = try? await item.load(.stringValue), let y = Int(v.prefix(4)) { year = y }
                default:
                    break
                }
            }
        }

        var extras: [(String, String)] = []

        // Format-specific metadata (ID3 / iTunes / Vorbis comments) for album artist, track number, genre.
        if let formats = try? await asset.load(.availableMetadataFormats) {
            for format in formats {
                guard let items = try? await asset.loadMetadata(for: format) else { continue }
                for item in items {
                    let id = item.identifier?.rawValue.lowercased() ?? ""
                    if let own = await Self.extraTag(item) { extras.append(own) }
                    if albumArtist.isEmpty && (id.contains("tpe2") || id.contains("aart") || id.contains("albumartist")) {
                        if let v = try? await item.load(.stringValue) { albumArtist = v }
                    } else if trackNo == 0 && (id.contains("trck") || id.contains("trkn") || id.contains("tracknumber")) {
                        if let s = try? await item.load(.stringValue) {
                            let head = s.split(separator: "/").first.map(String.init) ?? s
                            trackNo = Int(head.trimmingCharacters(in: .whitespaces)) ?? 0
                        } else if let n = try? await item.load(.numberValue) {
                            trackNo = n.intValue
                        }
                    } else if discNo == 0 && (id.contains("tpos") || id.contains("disk") || id.contains("discnumber")) {
                        if let s = try? await item.load(.stringValue) {
                            let head = s.split(separator: "/").first.map(String.init) ?? s
                            discNo = Int(head.trimmingCharacters(in: .whitespaces)) ?? 0
                        } else if let n = try? await item.load(.numberValue) {
                            discNo = n.intValue
                        }
                    } else if genre.isEmpty && (id.contains("tcon") || id.contains("gnre") || id.contains("genre")) {
                        if let s = try? await item.load(.stringValue) { genre = s }
                    } else if year == 0 && (id.contains("tdrc") || id.contains("tyer") || id.contains("day") || id.contains("date")) {
                        if let s = try? await item.load(.stringValue), let y = Int(s.prefix(4)) { year = y }
                    }
                }
            }
        }

        if title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            title = url.deletingPathExtension().lastPathComponent
        }

        return Track(
            uri: url.absoluteString,
            title: title,
            artist: artist,
            album: album,
            albumArtist: albumArtist,
            genre: genre,
            composer: composer,
            year: year,
            trackNo: trackNo,
            discNo: discNo,
            durationMs: tech.durationMs,
            codec: tech.codec,
            sampleRate: tech.sampleRate,
            bitDepth: tech.bitDepth,
            channels: tech.channels,
            bitRate: tech.bitRate,
            size: size,
            modifiedAt: modifiedAt,
            tags: TagSet.from(extras)
        )
    }

    private static func extraTag(_ item: AVMetadataItem) async -> (String, String)? {
        guard let raw = item.identifier?.rawValue, let slash = raw.firstIndex(of: "/") else { return nil }
        let attributes = try? await item.load(.extraAttributes)
        guard let name = ExtraTags.name(space: String(raw[..<slash]), key: String(raw[raw.index(after: slash)...]), info: attributes?[.info] as? String) else { return nil }
        if let text = try? await item.load(.stringValue) { return (name, text) }
        if let number = try? await item.load(.numberValue) { return (name, number.stringValue) }
        return nil
    }
}

/// Caches decoded album artwork from embedded tags or folder images (`cover.jpg`, `folder.jpg`, etc.).
@MainActor
final class ArtworkCache {
    static let shared = ArtworkCache()
    private let cache = NSCache<NSString, UIImage>()
    private var missing: Set<String> = []

    init() {
        cache.countLimit = 120
    }

    func cached(for uri: String) -> UIImage? {
        cache.object(forKey: uri as NSString)
    }

    func store(_ image: UIImage, for uri: String) {
        missing.remove(uri)
        cache.setObject(image, forKey: uri as NSString)
    }

    func load(for track: Track) async -> UIImage? {
        let key = track.uri
        if let img = cache.object(forKey: key as NSString) { return img }
        if missing.contains(key) { return nil }
        guard let url = URL(string: key), url.isFileURL else {
            missing.insert(key)
            return nil
        }

        let image: UIImage? = await Task.detached(priority: .utility) {
            let scoped = url.startAccessingSecurityScopedResource()
            defer { if scoped { url.stopAccessingSecurityScopedResource() } }

            // 1. Embedded artwork
            let asset = AVURLAsset(url: url)
            if let common = try? await asset.load(.commonMetadata) {
                for item in common where item.commonKey == .commonKeyArtwork {
                    if let data = try? await item.load(.dataValue), let img = UIImage(data: data) {
                        return img
                    }
                }
            }
            if let data = (try? MediaFile(url))?.cover, let img = UIImage(data: data) { return img }
            // 2. Folder cover image
            let dir = url.deletingLastPathComponent()
            for candidate in ["cover.jpg", "cover.jpeg", "cover.png", "folder.jpg", "folder.png", "front.jpg", "front.png"] {
                let f = dir.appendingPathComponent(candidate)
                if let data = try? Data(contentsOf: f), let img = UIImage(data: data) {
                    return img
                }
            }
            return nil
        }.value

        if let image {
            cache.setObject(image, forKey: key as NSString)
        } else {
            missing.insert(key)
        }
        return image
    }

    func clear() {
        cache.removeAllObjects()
        missing.removeAll()
    }
}

/// Loads lyrics in priority order: sidecar file -> embedded -> optional LRCLIB (only if user opted in).
enum LyricsLoader {
    static func load(for track: Track, allowOnline: Bool) async -> LyricDocument {
        guard let url = URL(string: track.uri), url.isFileURL else { return .empty }

        // 1. Sidecar files
        let base = url.deletingPathExtension()
        let sidecarExts = ["lrc", "ttml", "srt", "spl"]
        let sidecarDoc: LyricDocument = await Task.detached(priority: .utility) {
            let scoped = url.startAccessingSecurityScopedResource()
            defer { if scoped { url.stopAccessingSecurityScopedResource() } }

            for ext in sidecarExts {
                let candidate = base.appendingPathExtension(ext)
                if let data = try? Data(contentsOf: candidate) {
                    let text = TextFile.decode(data)
                    let doc = LyricParser.parse(text)
                    if !doc.lines.isEmpty { return doc }
                }
            }
            // 2. Embedded lyrics metadata
            let asset = AVURLAsset(url: url)
            if let lyrics = try? await asset.load(.lyrics), !lyrics.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                let doc = LyricParser.parse(lyrics)
                if !doc.lines.isEmpty { return doc }
            }
            if let tags = (try? MediaFile(url))?.tags, let words = tags["LYRICS"] ?? tags["UNSYNCEDLYRICS"] ?? tags["UNSYNCED LYRICS"] {
                return LyricParser.parse(words)
            }
            return .empty
        }.value

        if !sidecarDoc.lines.isEmpty { return sidecarDoc }
        if !allowOnline { return .empty }

        // 3. Optional LRCLIB lookup (strictly opt-in; sends track title, artist, album, duration).
        return await fetchLrcLib(track: track, saveNextTo: base.appendingPathExtension("lrc"))
    }

    static func fetchOnline(for track: Track, saveNextTo lrcUrl: URL? = nil) async -> LyricDocument {
        await fetchLrcLib(track: track, saveNextTo: lrcUrl)
    }

    private static func fetchLrcLib(track: Track, saveNextTo lrcUrl: URL?) async -> LyricDocument {
        var comps = URLComponents(string: "https://lrclib.net/api/get")
        comps?.queryItems = [
            URLQueryItem(name: "track_name", value: track.displayTitle),
            URLQueryItem(name: "artist_name", value: track.artist),
            URLQueryItem(name: "album_name", value: track.album),
            URLQueryItem(name: "duration", value: String(Int(track.durationMs / 1000)))
        ]
        guard let reqUrl = comps?.url else { return .empty }
        var req = URLRequest(url: reqUrl)
        req.timeoutInterval = 8
        req.setValue("OldPlayer-iOS/1.9", forHTTPHeaderField: "User-Agent")

        guard let (data, resp) = try? await URLSession.shared.data(for: req),
              let http = resp as? HTTPURLResponse, http.statusCode == 200,
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            return .empty
        }
        let synced = (json["syncedLyrics"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let plain = (json["plainLyrics"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let picked = !synced.isEmpty ? synced : plain
        guard !picked.isEmpty else { return .empty }
        // Cache beside the file if writable (e.g. Documents/).
        if let lrcUrl {
            try? picked.write(to: lrcUrl, atomically: true, encoding: .utf8)
        }
        return LyricParser.parse(picked)
    }
}
