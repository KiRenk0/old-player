import AVFoundation
import Foundation
import MediaPlayer
import OldPlayerCore
import UIKit

enum MediaPlaybackTarget {
    /// Non-DRM local item readable via `AVURLAsset` / `AVAssetReader` for full `AVAudioEngine` DSP & Metal visuals.
    case localAsset(URL, MPMediaItem)
    /// FairPlay DRM / Apple Music / iCloud item played through `MPMusicPlayerController.applicationMusicPlayer`.
    case systemMusicPlayer(MPMediaItem)
    case missing
}

struct MediaLibrarySyncReport: Sendable {
    let totalImported: Int
    let dspPlayable: Int
    let systemPlayerOnly: Int
    let removed: Int
    let playlistsImported: Int
}

/// Syncs songs and playlists from the iOS System Media Library (`MPMediaLibrary`) into `LibraryDb`
/// using `media://item/<persistentID>` URIs.
enum MediaLibrarySync {
    static func authorizationStatus() -> MPMediaLibraryAuthorizationStatus {
        MPMediaLibrary.authorizationStatus()
    }

    static func requestAuthorization() async -> MPMediaLibraryAuthorizationStatus {
        let current = MPMediaLibrary.authorizationStatus()
        if current != .notDetermined { return current }
        return await withCheckedContinuation { cont in
            MPMediaLibrary.requestAuthorization { status in
                cont.resume(returning: status)
            }
        }
    }

    static func item(forPersistentId id: UInt64) -> MPMediaItem? {
        let query = MPMediaQuery.songs()
        query.addFilterPredicate(
            MPMediaPropertyPredicate(
                value: NSNumber(value: id),
                forProperty: MPMediaItemPropertyPersistentID
            )
        )
        return query.items?.first
    }

    static func resolvePlaybackTarget(persistentId: UInt64) -> MediaPlaybackTarget {
        guard let mediaItem = item(forPersistentId: persistentId) else {
            return .missing
        }
        if !mediaItem.hasProtectedAsset, let assetUrl = mediaItem.assetURL {
            return .localAsset(assetUrl, mediaItem)
        }
        return .systemMusicPlayer(mediaItem)
    }

    static func artwork(forPersistentId id: UInt64, size: CGSize = CGSize(width: 600, height: 600)) -> UIImage? {
        item(forPersistentId: id)?.artwork?.image(at: size)
    }

    static func lyrics(forPersistentId id: UInt64) -> String? {
        guard let raw = item(forPersistentId: id)?.lyrics else { return nil }
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? nil : trimmed
    }

    static func sync(
        db: LibraryDb,
        includeCloudItems: Bool,
        syncPlaylists: Bool
    ) async -> MediaLibrarySyncReport {
        struct PlaylistDraft: Sendable {
            let name: String
            let uris: [String]
        }

        let snapshot: (tracks: [Track], dspCount: Int, sysCount: Int, playlists: [PlaylistDraft]) =
            await Task.detached(priority: .userInitiated) {
                let songQuery = MPMediaQuery.songs()
                songQuery.addFilterPredicate(
                    MPMediaPropertyPredicate(
                        value: MPMediaType.music.rawValue,
                        forProperty: MPMediaItemPropertyMediaType
                    )
                )
                if !includeCloudItems {
                    songQuery.addFilterPredicate(
                        MPMediaPropertyPredicate(
                            value: false,
                            forProperty: MPMediaItemPropertyIsCloudItem
                        )
                    )
                }

                let cal = Calendar.current
                let items = songQuery.items ?? []
                var tracks: [Track] = []
                tracks.reserveCapacity(items.count)
                var dspCount = 0
                var sysCount = 0

                for mediaItem in items {
                    let hasLocalAsset = !mediaItem.hasProtectedAsset && mediaItem.assetURL != nil
                    if hasLocalAsset {
                        dspCount += 1
                    } else {
                        sysCount += 1
                    }

                    let codec: String
                    if hasLocalAsset, let ext = mediaItem.assetURL?.pathExtension, !ext.isEmpty {
                        codec = ext.uppercased()
                    } else if mediaItem.hasProtectedAsset {
                        codec = "APPLE DRM"
                    } else {
                        codec = "APPLE MUSIC"
                    }

                    let year = mediaItem.releaseDate.map { cal.component(.year, from: $0) } ?? 0
                    let durMs = max(0, Int64((mediaItem.playbackDuration * 1000.0).rounded()))
                    let modMs = Int64((mediaItem.dateAdded.timeIntervalSince1970 * 1000.0).rounded())

                    tracks.append(Track(
                        uri: MediaLibraryUri.make(persistentId: mediaItem.persistentID),
                        title: mediaItem.title ?? "",
                        artist: mediaItem.artist ?? "",
                        album: mediaItem.albumTitle ?? "",
                        albumArtist: mediaItem.albumArtist ?? "",
                        genre: mediaItem.genre ?? "",
                        composer: mediaItem.composer ?? "",
                        year: year,
                        trackNo: mediaItem.albumTrackNumber,
                        discNo: mediaItem.discNumber,
                        durationMs: durMs,
                        codec: codec,
                        modifiedAt: modMs,
                        rating: min(5, max(0, mediaItem.rating))
                    ))
                }

                var drafts: [PlaylistDraft] = []
                if syncPlaylists {
                    let plQuery = MPMediaQuery.playlists()
                    let collections = plQuery.collections ?? []
                    for col in collections {
                        guard let pl = col as? MPMediaPlaylist,
                              let rawName = pl.name?.trimmingCharacters(in: .whitespacesAndNewlines),
                              !rawName.isEmpty else {
                            continue
                        }
                        let uris = pl.items.map { MediaLibraryUri.make(persistentId: $0.persistentID) }
                        if !uris.isEmpty {
                            drafts.append(PlaylistDraft(name: rawName, uris: uris))
                        }
                    }
                }

                return (tracks, dspCount, sysCount, drafts)
            }.value

        if !snapshot.tracks.isEmpty {
            try? db.upsert(snapshot.tracks)
        }

        let seenUris = Set(snapshot.tracks.map(\.uri))
        let existing = (try? db.fingerprints()) ?? [:]
        let stale = existing.keys.filter { MediaLibraryUri.isMediaLibrary($0) && !seenUris.contains($0) }
        if !stale.isEmpty {
            try? db.remove(uris: stale)
        }

        var playlistsImported = 0
        if syncPlaylists && !snapshot.playlists.isEmpty {
            let allTracks = (try? db.allTracks()) ?? []
            var idByUri: [String: Int64] = [:]
            for t in allTracks where MediaLibraryUri.isMediaLibrary(t.uri) {
                idByUri[t.uri] = t.id
            }
            let existingNames = Set(((try? db.allPlaylists()) ?? []).map { $0.name.lowercased() })
            for draft in snapshot.playlists {
                if existingNames.contains(draft.name.lowercased()) { continue }
                let ids = draft.uris.compactMap { idByUri[$0] }
                guard !ids.isEmpty, let pid = try? db.createPlaylist(name: draft.name) else { continue }
                try? db.setPlaylistTracks(playlistId: pid, trackIds: ids)
                playlistsImported += 1
            }
        }

        return MediaLibrarySyncReport(
            totalImported: snapshot.tracks.count,
            dspPlayable: snapshot.dspCount,
            systemPlayerOnly: snapshot.sysCount,
            removed: stale.count,
            playlistsImported: playlistsImported
        )
    }
}

/// Decodes non-DRM `ipod-library://` media items to local PCM `.caf` files so `AVAudioEngine`
/// can apply EQ, AutoEq, ReplayGain, crossfade, speed control, and Metal audio visualization.
actor MediaLibraryAudioCache {
    static let shared = MediaLibraryAudioCache()
    private static let maxBytes: Int64 = 512 * 1024 * 1024 // 512 MB LRU cap

    private let cacheDir: URL

    enum CacheError: Error, LocalizedError {
        case noAudioTrack
        case readerFailed(String)
        case writerFailed(String)

        var errorDescription: String? {
            switch self {
            case .noAudioTrack: return Tr("未找到音轨", "No audio track found")
            case .readerFailed(let msg): return Tr("读取音频失败：\(msg)", "Audio read failed: \(msg)")
            case .writerFailed(let msg): return Tr("写入缓存失败：\(msg)", "Audio cache write failed: \(msg)")
            }
        }
    }

    init() {
        let caches = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
        self.cacheDir = caches.appendingPathComponent("media-library-audio", isDirectory: true)
        try? FileManager.default.createDirectory(at: cacheDir, withIntermediateDirectories: true)
    }

    func resolveLocalFile(persistentId: UInt64, assetUrl: URL) async throws -> URL {
        try? FileManager.default.createDirectory(at: cacheDir, withIntermediateDirectories: true)
        let targetUrl = cacheDir.appendingPathComponent("\(persistentId).caf")
        let fm = FileManager.default

        if let attrs = try? fm.attributesOfItem(atPath: targetUrl.path),
           let size = attrs[.size] as? Int64, size > 0 {
            try? fm.setAttributes([.modificationDate: Date()], ofItemAtPath: targetUrl.path)
            return targetUrl
        }

        let tmpUrl = cacheDir.appendingPathComponent("\(persistentId)-\(UUID().uuidString).tmp.caf")
        defer { try? fm.removeItem(at: tmpUrl) }

        let asset = AVURLAsset(url: assetUrl)
        guard let audioTrack = try await asset.loadTracks(withMediaType: .audio).first else {
            throw CacheError.noAudioTrack
        }

        let reader = try AVAssetReader(asset: asset)
        let outputSettings: [String: Any] = [
            AVFormatIDKey: kAudioFormatLinearPCM,
            AVLinearPCMBitDepthKey: 16,
            AVLinearPCMIsFloatKey: false,
            AVLinearPCMIsBigEndianKey: false,
            AVLinearPCMIsNonInterleaved: false
        ]
        let trackOutput = AVAssetReaderTrackOutput(track: audioTrack, outputSettings: outputSettings)
        trackOutput.alwaysCopiesSampleData = false
        guard reader.canAdd(trackOutput) else {
            throw CacheError.readerFailed("canAdd output")
        }
        reader.add(trackOutput)

        let writer = try AVAssetWriter(outputURL: tmpUrl, fileType: .caf)
        let writerInput = AVAssetWriterInput(mediaType: .audio, outputSettings: nil)
        writerInput.expectsMediaDataInRealTime = false
        guard writer.canAdd(writerInput) else {
            throw CacheError.writerFailed("canAdd input")
        }
        writer.add(writerInput)

        guard reader.startReading() else {
            throw CacheError.readerFailed(reader.error?.localizedDescription ?? "startReading")
        }
        guard writer.startWriting() else {
            reader.cancelReading()
            throw CacheError.writerFailed(writer.error?.localizedDescription ?? "startWriting")
        }
        writer.startSession(atSourceTime: .zero)

        while reader.status == .reading {
            if !writerInput.isReadyForMoreMediaData {
                try await Task.sleep(nanoseconds: 5_000_000)
                continue
            }
            let sampleOpt: CMSampleBuffer? = autoreleasepool {
                trackOutput.copyNextSampleBuffer()
            }
            guard let sample = sampleOpt else {
                break
            }
            if !writerInput.append(sample) {
                reader.cancelReading()
                writer.cancelWriting()
                throw CacheError.writerFailed(writer.error?.localizedDescription ?? "append")
            }
        }

        writerInput.markAsFinished()
        await writer.finishWriting()

        guard reader.status == .completed else {
            throw CacheError.readerFailed(reader.error?.localizedDescription ?? "status \(reader.status.rawValue)")
        }
        guard writer.status == .completed else {
            throw CacheError.writerFailed(writer.error?.localizedDescription ?? "status \(writer.status.rawValue)")
        }

        if fm.fileExists(atPath: targetUrl.path) {
            try? fm.removeItem(at: targetUrl)
        }
        try fm.moveItem(at: tmpUrl, to: targetUrl)
        enforceLimit()
        return targetUrl
    }

    func cacheSizeBytes() -> Int64 {
        let fm = FileManager.default
        guard let items = try? fm.contentsOfDirectory(at: cacheDir, includingPropertiesForKeys: [.fileSizeKey], options: [.skipsHiddenFiles]) else {
            return 0
        }
        var total: Int64 = 0
        for url in items {
            if let v = try? url.resourceValues(forKeys: [.fileSizeKey]), let sz = v.fileSize {
                total += Int64(sz)
            }
        }
        return total
    }

    func clearCache() {
        let fm = FileManager.default
        if let items = try? fm.contentsOfDirectory(at: cacheDir, includingPropertiesForKeys: nil) {
            for url in items {
                try? fm.removeItem(at: url)
            }
        }
    }

    private func enforceLimit() {
        let fm = FileManager.default
        let keys: [URLResourceKey] = [.fileSizeKey, .contentModificationDateKey]
        guard let items = try? fm.contentsOfDirectory(at: cacheDir, includingPropertiesForKeys: keys, options: [.skipsHiddenFiles]) else {
            return
        }
        var entries: [(url: URL, size: Int64, date: Date)] = []
        var total: Int64 = 0
        for url in items where url.pathExtension.lowercased() == "caf" {
            guard let vals = try? url.resourceValues(forKeys: Set(keys)) else { continue }
            let sz = Int64(vals.fileSize ?? 0)
            let dt = vals.contentModificationDate ?? .distantPast
            entries.append((url, sz, dt))
            total += sz
        }
        guard total > Self.maxBytes else { return }
        for e in entries.sorted(by: { $0.date < $1.date }) {
            if total <= Self.maxBytes { break }
            try? fm.removeItem(at: e.url)
            total -= e.size
        }
    }
}
