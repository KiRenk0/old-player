import Foundation

public struct SyncSnapshot: Codable, Equatable, Sendable {
    public var format: String
    public var version: Int
    public var updatedAt: Int64
    public var tracks: [BackupTrackMeta]
    public var playlists: [BackupPlaylist]
    public var smartPlaylists: [BackupSmartPlaylist]
    public var history: [BackupHistory]

    public init(
        format: String, version: Int, updatedAt: Int64,
        tracks: [BackupTrackMeta], playlists: [BackupPlaylist],
        smartPlaylists: [BackupSmartPlaylist], history: [BackupHistory]
    ) {
        self.format = format; self.version = version; self.updatedAt = updatedAt
        self.tracks = tracks; self.playlists = playlists
        self.smartPlaylists = smartPlaylists; self.history = history
    }
}

public struct SyncSummary: Equatable, Sendable {
    public let tracksMerged: Int
    public let playlistsMerged: Int
    public let smartPlaylistsMerged: Int
    public let historyAdded: Int

    public init(tracksMerged: Int, playlistsMerged: Int, smartPlaylistsMerged: Int, historyAdded: Int) {
        self.tracksMerged = tracksMerged
        self.playlistsMerged = playlistsMerged
        self.smartPlaylistsMerged = smartPlaylistsMerged
        self.historyAdded = historyAdded
    }
}

/// Syncs playlists, ratings, play counts, lyric offsets and history via the user's own WebDAV server.
/// Exact port of `WebDavSync.kt`.
public enum WebDavSync {
    public static let formatName = "oldplayer-sync"
    public static let currentVersion = 1
    public static let defaultFile = "oldplayer-sync.json"

    public enum SyncError: Error, LocalizedError {
        case invalidRemote
        case badUrl
        case httpStatus(String, Int)

        public var errorDescription: String? {
            switch self {
            case .invalidRemote: return Tr("远端同步文件格式无效", "Invalid remote sync file format")
            case .badUrl: return Tr("WebDAV 同步地址无效", "Invalid WebDAV sync URL")
            case .httpStatus(let op, let code): return Tr("同步 \(op) 失败 (\(code))", "Sync \(op) failed (\(code))")
            }
        }
    }

    private static func trackKey(_ r: BackupTrackRef) -> String {
        if !r.title.isEmpty {
            return "m:\(r.title.trimmingCharacters(in: .whitespaces).lowercased())\u{001F}\(r.artist.trimmingCharacters(in: .whitespaces).lowercased())\u{001F}\(r.durationMs / 3000)"
        }
        return "f:\(r.fileName.lowercased())\u{001F}\(r.durationMs / 3000)"
    }

    public static func exportLocal(db: LibraryDb) throws -> SyncSnapshot {
        let all = try db.allTracks()
        let byId = Dictionary(uniqueKeysWithValues: all.map { ($0.id, $0) })
        let tracks = try BackupTrackMeta.allOf(db: db, tracks: all)
        let nowMs = Int64(Date().timeIntervalSince1970 * 1000.0)
        let (playlists, smart) = try Backup.lists(db: db)
        let history = try db.allHistory().compactMap { h -> BackupHistory? in
            guard let t = byId[h.trackId] else { return nil }
            return BackupHistory(ref: .from(t), playedAt: h.playedAt, listenedMs: h.listenedMs)
        }
        return SyncSnapshot(format: formatName, version: currentVersion, updatedAt: nowMs, tracks: tracks, playlists: playlists, smartPlaylists: smart, history: history)
    }

    public static func merge(local: SyncSnapshot, remote: SyncSnapshot?) -> SyncSnapshot {
        guard let remote else { return local }

        var trackMap: [String: BackupTrackMeta] = [:]
        var trackOrder: [String] = []
        for t in local.tracks {
            let k = trackKey(t.ref)
            if trackMap[k] == nil { trackOrder.append(k) }
            trackMap[k] = t
        }
        for r in remote.tracks {
            let k = trackKey(r.ref)
            guard let l = trackMap[k] else {
                trackOrder.append(k)
                trackMap[k] = r
                continue
            }
            let rating: Int
            if r.rating > 0 && l.rating == 0 { rating = r.rating }
            else if l.rating > 0 && r.rating == 0 { rating = l.rating }
            else if (r.lastPlayedAt ?? 0) > (l.lastPlayedAt ?? 0) { rating = r.rating }
            else { rating = l.rating }
            let offset = (r.lyricOffsetMs != 0 && l.lyricOffsetMs == 0) ? r.lyricOffsetMs : l.lyricOffsetMs
            let last: Int64? = [l.lastPlayedAt, r.lastPlayedAt].compactMap { $0 }.max()
            let first: Int64? = [l.firstPlayedAt, r.firstPlayedAt].compactMap { $0 }.min()
            let resume: Int64 = (l.resumeMs ?? 0) > 0 ? (l.resumeMs ?? 0) : (r.resumeMs ?? 0)
            var places: Set<Int64> = []
            let marks = ((l.bookmarks ?? []) + (r.bookmarks ?? [])).filter { places.insert($0.positionMs).inserted }.sorted { $0.positionMs < $1.positionMs }
            let newer = (r.ownLyricsAt ?? 0) > (l.ownLyricsAt ?? 0) ? r : l
            trackMap[k] = BackupTrackMeta(ref: l.ref, rating: rating, playCount: max(l.playCount, r.playCount), lastPlayedAt: last, lyricOffsetMs: offset,
                                          firstPlayedAt: first, skipCount: max(l.skipCount ?? 0, r.skipCount ?? 0), resumeMs: resume, bookmarks: marks.isEmpty ? nil : marks,
                                          ownLyrics: newer.ownLyrics, ownLyricsAt: newer.ownLyricsAt)
        }

        var plMap: [String: BackupPlaylist] = [:]
        var plOrder: [String] = []
        for p in local.playlists {
            let k = p.name.lowercased()
            if plMap[k] == nil { plOrder.append(k) }
            plMap[k] = p
        }
        for r in remote.playlists {
            let k = r.name.lowercased()
            guard let l = plMap[k] else {
                plOrder.append(k)
                plMap[k] = r
                continue
            }
            var seen = Set(l.items.map(trackKey))
            var mergedItems = l.items
            for item in r.items where seen.insert(trackKey(item)).inserted {
                mergedItems.append(item)
            }
            plMap[k] = BackupPlaylist(name: l.name, createdAt: l.createdAt, items: mergedItems, folder: l.folder ?? r.folder)
        }

        var smartMap: [String: BackupSmartPlaylist] = [:]
        var smartOrder: [String] = []
        for s in local.smartPlaylists {
            let k = s.name.lowercased()
            if smartMap[k] == nil { smartOrder.append(k) }
            smartMap[k] = s
        }
        for r in remote.smartPlaylists {
            let k = r.name.lowercased()
            guard let l = smartMap[k] else {
                smartOrder.append(k)
                smartMap[k] = r
                continue
            }
            if r.createdAt > l.createdAt { smartMap[k] = r }
        }

        var histMap: [String: BackupHistory] = [:]
        for h in local.history + remote.history {
            let k = "\(trackKey(h.ref))\u{001E}\(h.playedAt)"
            if histMap[k] == nil { histMap[k] = h }
        }

        return SyncSnapshot(
            format: formatName,
            version: currentVersion,
            updatedAt: Int64(Date().timeIntervalSince1970 * 1000.0),
            tracks: trackOrder.compactMap { trackMap[$0] },
            playlists: plOrder.compactMap { plMap[$0] },
            smartPlaylists: smartOrder.compactMap { smartMap[$0] },
            history: histMap.values.sorted { $0.playedAt < $1.playedAt }
        )
    }

    public static func serialize(_ s: SyncSnapshot) throws -> String {
        let enc = JSONEncoder()
        enc.outputFormatting = [.prettyPrinted, .sortedKeys]
        return String(decoding: try enc.encode(s), as: UTF8.self)
    }

    public static func parse(_ json: String?) throws -> SyncSnapshot? {
        guard let json, !json.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return nil }
        guard let data = json.data(using: .utf8) else { throw SyncError.invalidRemote }
        guard let s = try? JSONDecoder().decode(SyncSnapshot.self, from: data), s.format == formatName else {
            throw SyncError.invalidRemote
        }
        return s
    }

    public static func sync(
        db: LibraryDb,
        folderUrl: String,
        user: String,
        password: String,
        get: ((String) async throws -> String?)? = nil,
        put: ((String, String) async throws -> Void)? = nil
    ) async throws -> SyncSummary {
        let trimmed = folderUrl.trimmingCharacters(in: .whitespacesAndNewlines).trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        guard !trimmed.isEmpty else { throw SyncError.badUrl }
        let fullUrl = "\(trimmed)/\(defaultFile)"

        let authHeader: String? = user.trimmingCharacters(in: .whitespaces).isEmpty ? nil : {
            let token = Data("\(user):\(password)".utf8).base64EncodedString()
            return "Basic \(token)"
        }()

        let remoteJson: String?
        if let get {
            remoteJson = try await get(fullUrl)
        } else {
            guard let url = URL(string: fullUrl) else { throw SyncError.badUrl }
            var req = URLRequest(url: url)
            req.timeoutInterval = 25
            if let authHeader { req.setValue(authHeader, forHTTPHeaderField: "Authorization") }
            let (data, resp) = try await URLSession.shared.data(for: req)
            let code = (resp as? HTTPURLResponse)?.statusCode ?? 0
            if code == 404 {
                remoteJson = nil
            } else if (200...299).contains(code) {
                remoteJson = String(decoding: data, as: UTF8.self)
            } else {
                throw SyncError.httpStatus("GET", code)
            }
        }

        let remote = try parse(remoteJson)
        let merged = merge(local: try exportLocal(db: db), remote: remote)
        let applied = try Backup.restore(db: db, data: BackupData(
            format: Backup.formatName,
            version: Backup.currentVersion,
            exportedAt: merged.updatedAt,
            settings: BackupSettings(),
            tracks: merged.tracks,
            playlists: merged.playlists,
            smartPlaylists: merged.smartPlaylists,
            history: merged.history
        ))
        let payload = try serialize(merged)

        if let put {
            try await put(fullUrl, payload)
        } else {
            guard let url = URL(string: fullUrl) else { throw SyncError.badUrl }
            var req = URLRequest(url: url)
            req.httpMethod = "PUT"
            req.timeoutInterval = 25
            req.setValue("application/json; charset=utf-8", forHTTPHeaderField: "Content-Type")
            if let authHeader { req.setValue(authHeader, forHTTPHeaderField: "Authorization") }
            req.httpBody = payload.data(using: .utf8)
            let (_, resp) = try await URLSession.shared.data(for: req)
            let code = (resp as? HTTPURLResponse)?.statusCode ?? 0
            guard (200...299).contains(code) else {
                throw SyncError.httpStatus("PUT", code)
            }
        }

        return SyncSummary(
            tracksMerged: applied.tracksMatched,
            playlistsMerged: applied.playlistsRestored,
            smartPlaylistsMerged: applied.smartPlaylistsRestored,
            historyAdded: applied.historyAdded
        )
    }
}
