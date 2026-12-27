import Foundation

public struct BackupSettings: Codable, Equatable, Sendable {
    public var skin: String?
    public var viz: String?
    public var language: String?
    public var eqEnabled: Bool?
    public var eqPreamp: Double?
    public var eqGains: [Double]?
    public var replayGain: String?
    public var replayGainPreampDb: Double?
    public var crossfadeSeconds: Double?
    public var playbackSpeed: Double?
    public var onlineLyrics: Bool?
    public var onlineCovers: Bool?
    public var lyricOffsetMs: Int?
    public var shuffle: Bool?
    public var repeatMode: String?
    public var wheelClicks: Bool?
    public var vizLowRes: Bool?
    public var wheelHapticIntensity: Double?
    public var showReading: Bool?
    public var showTranslation: Bool?
    public var smartMix: Bool?

    enum CodingKeys: String, CodingKey {
        case skin, viz, language, eqEnabled, eqPreamp, eqGains, replayGain, replayGainPreampDb
        case crossfadeSeconds, playbackSpeed, onlineLyrics, onlineCovers, lyricOffsetMs, shuffle
        case repeatMode = "repeat"
        case wheelClicks, vizLowRes, wheelHapticIntensity, showReading, showTranslation, smartMix
    }

    public init(
        skin: String? = nil, viz: String? = nil, language: String? = nil,
        eqEnabled: Bool? = nil, eqPreamp: Double? = nil, eqGains: [Double]? = nil,
        replayGain: String? = nil, replayGainPreampDb: Double? = nil, crossfadeSeconds: Double? = nil,
        playbackSpeed: Double? = nil, onlineLyrics: Bool? = nil, onlineCovers: Bool? = nil,
        lyricOffsetMs: Int? = nil, shuffle: Bool? = nil, repeatMode: String? = nil,
        wheelClicks: Bool? = nil, vizLowRes: Bool? = nil, wheelHapticIntensity: Double? = nil,
        showReading: Bool? = nil, showTranslation: Bool? = nil, smartMix: Bool? = nil
    ) {
        self.skin = skin; self.viz = viz; self.language = language
        self.eqEnabled = eqEnabled; self.eqPreamp = eqPreamp; self.eqGains = eqGains
        self.replayGain = replayGain; self.replayGainPreampDb = replayGainPreampDb
        self.crossfadeSeconds = crossfadeSeconds; self.playbackSpeed = playbackSpeed
        self.onlineLyrics = onlineLyrics; self.onlineCovers = onlineCovers
        self.lyricOffsetMs = lyricOffsetMs; self.shuffle = shuffle; self.repeatMode = repeatMode
        self.wheelClicks = wheelClicks; self.vizLowRes = vizLowRes
        self.wheelHapticIntensity = wheelHapticIntensity
        self.showReading = showReading; self.showTranslation = showTranslation; self.smartMix = smartMix
    }
}

public struct BackupTrackRef: Codable, Equatable, Sendable {
    public var uri: String
    public var cueStartMs: Int64
    public var fileName: String
    public var title: String
    public var artist: String
    public var album: String
    public var durationMs: Int64

    public init(uri: String, cueStartMs: Int64, fileName: String, title: String, artist: String, album: String, durationMs: Int64) {
        self.uri = uri; self.cueStartMs = cueStartMs; self.fileName = fileName
        self.title = title; self.artist = artist; self.album = album; self.durationMs = durationMs
    }

    public static func from(_ t: Track) -> BackupTrackRef {
        BackupTrackRef(uri: t.uri, cueStartMs: t.cueStartMs, fileName: t.fileName, title: t.title, artist: t.artist, album: t.album, durationMs: t.durationMs)
    }
}

public struct BackupTrackMeta: Codable, Equatable, Sendable {
    public var ref: BackupTrackRef
    public var rating: Int
    public var playCount: Int
    public var lastPlayedAt: Int64?
    public var lyricOffsetMs: Int

    public init(ref: BackupTrackRef, rating: Int, playCount: Int, lastPlayedAt: Int64?, lyricOffsetMs: Int) {
        self.ref = ref; self.rating = rating; self.playCount = playCount
        self.lastPlayedAt = lastPlayedAt; self.lyricOffsetMs = lyricOffsetMs
    }
}

public struct BackupPlaylist: Codable, Equatable, Sendable {
    public var name: String
    public var createdAt: Int64
    public var items: [BackupTrackRef]

    public init(name: String, createdAt: Int64, items: [BackupTrackRef]) {
        self.name = name; self.createdAt = createdAt; self.items = items
    }
}

public struct BackupSmartPlaylist: Codable, Equatable, Sendable {
    public var name: String
    public var rulesJson: String
    public var createdAt: Int64

    public init(name: String, rulesJson: String, createdAt: Int64) {
        self.name = name; self.rulesJson = rulesJson; self.createdAt = createdAt
    }
}

public struct BackupHistory: Codable, Equatable, Sendable {
    public var ref: BackupTrackRef
    public var playedAt: Int64
    public var listenedMs: Int64

    public init(ref: BackupTrackRef, playedAt: Int64, listenedMs: Int64) {
        self.ref = ref; self.playedAt = playedAt; self.listenedMs = listenedMs
    }
}

public struct BackupData: Codable, Equatable, Sendable {
    public var format: String
    public var version: Int
    public var exportedAt: Int64
    public var settings: BackupSettings
    public var tracks: [BackupTrackMeta]
    public var playlists: [BackupPlaylist]
    public var smartPlaylists: [BackupSmartPlaylist]
    public var history: [BackupHistory]

    public init(
        format: String, version: Int, exportedAt: Int64, settings: BackupSettings,
        tracks: [BackupTrackMeta], playlists: [BackupPlaylist],
        smartPlaylists: [BackupSmartPlaylist], history: [BackupHistory]
    ) {
        self.format = format; self.version = version; self.exportedAt = exportedAt
        self.settings = settings; self.tracks = tracks; self.playlists = playlists
        self.smartPlaylists = smartPlaylists; self.history = history
    }
}

public struct BackupRestoreResult: Equatable, Sendable {
    public let tracksMatched: Int
    public let playlistsRestored: Int
    public let smartPlaylistsRestored: Int
    public let historyAdded: Int

    public init(tracksMatched: Int, playlistsRestored: Int, smartPlaylistsRestored: Int, historyAdded: Int) {
        self.tracksMatched = tracksMatched
        self.playlistsRestored = playlistsRestored
        self.smartPlaylistsRestored = smartPlaylistsRestored
        self.historyAdded = historyAdded
    }
}

/// Exact port of `Backup.kt` / `Backup.cs` (`oldplayer-backup` v1 JSON).
public enum Backup {
    public static let formatName = "oldplayer-backup"
    public static let currentVersion = 1

    public enum BackupError: Error, LocalizedError {
        case invalidFormat
        case wrongApp
        case versionTooNew

        public var errorDescription: String? {
            switch self {
            case .invalidFormat: return Tr("备份文件格式无效", "Invalid backup file format")
            case .wrongApp: return Tr("这不是 Old Player 的备份文件", "This is not an Old Player backup file")
            case .versionTooNew: return Tr("备份文件版本过新，请先更新 Old Player", "This backup file is from a newer version of Old Player")
            }
        }
    }

    public static func exportJson(db: LibraryDb, settings: BackupSettings) throws -> String {
        let all = try db.allTracks()
        let byId = Dictionary(uniqueKeysWithValues: all.map { ($0.id, $0) })
        let nowMs = Int64(Date().timeIntervalSince1970 * 1000.0)

        let tracks = all.filter { $0.rating > 0 || $0.playCount > 0 || $0.lastPlayedAt != nil || $0.lyricOffsetMs != 0 }
            .map { BackupTrackMeta(ref: .from($0), rating: $0.rating, playCount: $0.playCount, lastPlayedAt: $0.lastPlayedAt, lyricOffsetMs: $0.lyricOffsetMs) }

        let playlists = try db.allPlaylists().map { p in
            let items = try db.playlistTracks(playlistId: p.id).map(BackupTrackRef.from)
            return BackupPlaylist(name: p.name, createdAt: p.createdAt, items: items)
        }
        let smart = try db.allSmartPlaylists().map { BackupSmartPlaylist(name: $0.name, rulesJson: $0.rulesJson, createdAt: $0.createdAt) }
        let history = try db.allHistory().compactMap { h -> BackupHistory? in
            guard let t = byId[h.trackId] else { return nil }
            return BackupHistory(ref: .from(t), playedAt: h.playedAt, listenedMs: h.listenedMs)
        }

        let payload = BackupData(
            format: formatName,
            version: currentVersion,
            exportedAt: nowMs,
            settings: settings,
            tracks: tracks,
            playlists: playlists,
            smartPlaylists: smart,
            history: history
        )
        let enc = JSONEncoder()
        enc.outputFormatting = [.prettyPrinted, .sortedKeys]
        let data = try enc.encode(payload)
        return String(decoding: data, as: UTF8.self)
    }

    public static func parse(_ json: String) throws -> BackupData {
        guard let data = json.data(using: .utf8) else { throw BackupError.invalidFormat }
        let decoded: BackupData
        do {
            decoded = try JSONDecoder().decode(BackupData.self, from: data)
        } catch {
            throw BackupError.invalidFormat
        }
        guard decoded.format == formatName else { throw BackupError.wrongApp }
        guard decoded.version <= currentVersion else { throw BackupError.versionTooNew }
        return decoded
    }

    public static func restore(db: LibraryDb, data: BackupData) throws -> BackupRestoreResult {
        let all = try db.allTracks()
        var byUriCue: [String: Track] = [:]
        var byMeta: [String: [Track]] = [:]
        var byFile: [String: [Track]] = [:]

        for t in all {
            let uc = "\(t.uri.replacingOccurrences(of: "\\", with: "/").lowercased())#\u{001F}\(t.cueStartMs)"
            if byUriCue[uc] == nil { byUriCue[uc] = t }
            if !t.title.isEmpty {
                let mk = "\(t.title.trimmingCharacters(in: .whitespaces).lowercased())\u{001F}\(t.artist.trimmingCharacters(in: .whitespaces).lowercased())\u{001F}\(t.album.trimmingCharacters(in: .whitespaces).lowercased())"
                byMeta[mk, default: []].append(t)
            }
            let fn = t.fileName.lowercased()
            if !fn.isEmpty { byFile[fn, default: []].append(t) }
        }

        func resolve(_ r: BackupTrackRef) -> Track? {
            let uc = "\(r.uri.replacingOccurrences(of: "\\", with: "/").lowercased())#\u{001F}\(r.cueStartMs)"
            if let hit = byUriCue[uc] { return hit }
            if !r.title.isEmpty {
                let mk = "\(r.title.trimmingCharacters(in: .whitespaces).lowercased())\u{001F}\(r.artist.trimmingCharacters(in: .whitespaces).lowercased())\u{001F}\(r.album.trimmingCharacters(in: .whitespaces).lowercased())"
                if let hit = byMeta[mk]?.first(where: { r.durationMs <= 0 || abs($0.durationMs - r.durationMs) <= 3000 }) {
                    return hit
                }
            }
            let fn = r.fileName.lowercased()
            if !fn.isEmpty, let hit = byFile[fn]?.first(where: { r.durationMs <= 0 || abs($0.durationMs - r.durationMs) <= 3000 }) {
                return hit
            }
            return nil
        }

        var matched = 0
        for m in data.tracks {
            guard let t = resolve(m.ref) else { continue }
            try db.restoreTrackMeta(id: t.id, rating: m.rating, playCount: m.playCount, lastPlayedAt: m.lastPlayedAt, lyricOffsetMs: m.lyricOffsetMs)
            matched += 1
        }

        var existingPl: [String: [Int64]] = [:]
        for p in try db.allPlaylists() {
            existingPl[p.name.lowercased()] = try db.playlistTracks(playlistId: p.id).map(\.id)
        }
        var plRestored = 0
        for p in data.playlists {
            let ids = p.items.compactMap { resolve($0)?.id }
            if existingPl[p.name.lowercased()] == ids { continue }
            let pid = try db.createPlaylist(name: p.name)
            if !ids.isEmpty { try db.setPlaylistTracks(playlistId: pid, trackIds: ids) }
            existingPl[p.name.lowercased()] = ids
            plRestored += 1
        }

        var existingSmart = Set((try db.allSmartPlaylists()).map { "\($0.name.lowercased())\u{001F}\($0.rulesJson)" })
        var smartRestored = 0
        for s in data.smartPlaylists {
            let key = "\(s.name.lowercased())\u{001F}\(s.rulesJson)"
            if !existingSmart.insert(key).inserted { continue }
            try db.createSmartPlaylist(name: s.name, rulesJson: s.rulesJson, createdAt: s.createdAt)
            smartRestored += 1
        }

        let histRows = data.history.compactMap { h -> HistoryRow? in
            guard let t = resolve(h.ref) else { return nil }
            return HistoryRow(trackId: t.id, playedAt: h.playedAt, listenedMs: h.listenedMs)
        }
        let histAdded = try db.importHistory(histRows)
        return BackupRestoreResult(tracksMatched: matched, playlistsRestored: plRestored, smartPlaylistsRestored: smartRestored, historyAdded: histAdded)
    }
}
