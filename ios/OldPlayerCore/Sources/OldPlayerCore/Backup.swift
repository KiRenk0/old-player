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
    public var pitchSemitones: Double?
    public var fadeMs: Int?
    public var smartCrossfade: Bool?
    public var skipSilence: Bool?
    public var volumeLimit: Double?
    public var rememberPlaces: String?
    public var followCursor: Bool?
    public var effects: String?
    public var soundPresets: String?
    public var lyricScale: Double?
    public var lyricCentered: Bool?
    public var lyricSpacing: Double?
    public var lyricBlur: Bool?
    public var lyricGlow: Bool?
    public var meterMode: String?
    public var waveformSeek: Bool?
    public var wmpLayout: String?
    public var coverColor: Bool?
    public var customFont: String?
    public var darkMode: Bool?
    public var lowSpecMode: Bool?
    public var songMenu: String?
    public var headsetButtons: String?
    // Import only. Clear these after decoding so a new backup uses just the current keys.
    fileprivate var lyricRoman: Bool?
    fileprivate var lyricTranslation: Bool?

    enum CodingKeys: String, CodingKey {
        case skin, viz, language, eqEnabled, eqPreamp, eqGains, replayGain, replayGainPreampDb
        case crossfadeSeconds, playbackSpeed, onlineLyrics, onlineCovers, lyricOffsetMs, shuffle
        case repeatMode = "repeat"
        case wheelClicks, vizLowRes, wheelHapticIntensity, showReading, showTranslation, smartMix
        case pitchSemitones, fadeMs, smartCrossfade, skipSilence, volumeLimit, rememberPlaces, followCursor, effects, soundPresets
        case lyricScale, lyricCentered, lyricSpacing, lyricBlur, lyricGlow, lyricRoman, lyricTranslation
        case meterMode, waveformSeek, wmpLayout, coverColor, customFont, darkMode, lowSpecMode, songMenu, headsetButtons
    }

    public init(
        skin: String? = nil, viz: String? = nil, language: String? = nil,
        eqEnabled: Bool? = nil, eqPreamp: Double? = nil, eqGains: [Double]? = nil,
        replayGain: String? = nil, replayGainPreampDb: Double? = nil, crossfadeSeconds: Double? = nil,
        playbackSpeed: Double? = nil, onlineLyrics: Bool? = nil, onlineCovers: Bool? = nil,
        lyricOffsetMs: Int? = nil, shuffle: Bool? = nil, repeatMode: String? = nil,
        wheelClicks: Bool? = nil, vizLowRes: Bool? = nil, wheelHapticIntensity: Double? = nil,
        showReading: Bool? = nil, showTranslation: Bool? = nil, smartMix: Bool? = nil,
        pitchSemitones: Double? = nil, fadeMs: Int? = nil, smartCrossfade: Bool? = nil, skipSilence: Bool? = nil, volumeLimit: Double? = nil,
        rememberPlaces: String? = nil, followCursor: Bool? = nil, effects: String? = nil, soundPresets: String? = nil,
        lyricScale: Double? = nil, lyricCentered: Bool? = nil, lyricSpacing: Double? = nil, lyricBlur: Bool? = nil, lyricGlow: Bool? = nil,
        meterMode: String? = nil, waveformSeek: Bool? = nil, wmpLayout: String? = nil,
        coverColor: Bool? = nil, customFont: String? = nil, darkMode: Bool? = nil, lowSpecMode: Bool? = nil,
        songMenu: String? = nil, headsetButtons: String? = nil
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
        self.pitchSemitones = pitchSemitones
        self.fadeMs = fadeMs
        self.smartCrossfade = smartCrossfade
        self.skipSilence = skipSilence
        self.volumeLimit = volumeLimit
        self.rememberPlaces = rememberPlaces
        self.followCursor = followCursor
        self.effects = effects
        self.soundPresets = soundPresets
        self.lyricScale = lyricScale
        self.lyricCentered = lyricCentered
        self.lyricSpacing = lyricSpacing
        self.lyricBlur = lyricBlur
        self.lyricGlow = lyricGlow
        self.meterMode = meterMode; self.waveformSeek = waveformSeek; self.wmpLayout = wmpLayout
        self.coverColor = coverColor; self.customFont = customFont; self.darkMode = darkMode; self.lowSpecMode = lowSpecMode
        self.songMenu = songMenu; self.headsetButtons = headsetButtons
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
    // Optional because backups made before 1.11 do not have them.
    public var firstPlayedAt: Int64?
    public var skipCount: Int?
    public var resumeMs: Int64?
    public var bookmarks: [BackupBookmark]?
    public var ownLyrics: String?
    public var ownLyricsAt: Int64?

    public init(ref: BackupTrackRef, rating: Int, playCount: Int, lastPlayedAt: Int64?, lyricOffsetMs: Int,
                firstPlayedAt: Int64? = nil, skipCount: Int? = nil, resumeMs: Int64? = nil, bookmarks: [BackupBookmark]? = nil,
                ownLyrics: String? = nil, ownLyricsAt: Int64? = nil) {
        self.ref = ref; self.rating = rating; self.playCount = playCount
        self.lastPlayedAt = lastPlayedAt; self.lyricOffsetMs = lyricOffsetMs
        self.firstPlayedAt = firstPlayedAt; self.skipCount = skipCount
        self.resumeMs = resumeMs; self.bookmarks = bookmarks
        self.ownLyrics = ownLyrics; self.ownLyricsAt = ownLyricsAt
    }

    /// Leaves out songs there is nothing to remember about.
    static func allOf(db: LibraryDb, tracks: [Track]) throws -> [BackupTrackMeta] {
        let marks = Dictionary(grouping: try db.bookmarks(), by: { $0.trackId })
        let lyrics = try db.allOwnLyrics()
        return tracks.compactMap { t -> BackupTrackMeta? in
            let own = (marks[t.id] ?? []).map { BackupBookmark(positionMs: $0.positionMs, name: $0.name, createdAt: $0.createdAt) }
            if t.rating == 0 && t.playCount == 0 && t.lastPlayedAt == nil && t.lyricOffsetMs == 0 && t.skipCount == 0 && t.resumeMs == 0 && own.isEmpty && lyrics[t.id] == nil { return nil }
            return BackupTrackMeta(ref: .from(t), rating: t.rating, playCount: t.playCount, lastPlayedAt: t.lastPlayedAt, lyricOffsetMs: t.lyricOffsetMs,
                                   firstPlayedAt: t.firstPlayedAt, skipCount: t.skipCount, resumeMs: t.resumeMs, bookmarks: own.isEmpty ? nil : own,
                                   ownLyrics: lyrics[t.id]?.text, ownLyricsAt: lyrics[t.id]?.savedAt)
        }
    }
}

public struct BackupBookmark: Codable, Equatable, Sendable {
    public var positionMs: Int64
    public var name: String
    public var createdAt: Int64

    public init(positionMs: Int64, name: String, createdAt: Int64) {
        self.positionMs = positionMs; self.name = name; self.createdAt = createdAt
    }
}

public struct BackupPlaylist: Codable, Equatable, Sendable {
    public var name: String
    public var createdAt: Int64
    public var items: [BackupTrackRef]
    public var folder: String?

    public init(name: String, createdAt: Int64, items: [BackupTrackRef], folder: String? = nil) {
        self.name = name; self.createdAt = createdAt; self.items = items; self.folder = folder
    }
}

public struct BackupSmartPlaylist: Codable, Equatable, Sendable {
    public var name: String
    public var rulesJson: String
    public var createdAt: Int64
    public var folder: String?

    public init(name: String, rulesJson: String, createdAt: Int64, folder: String? = nil) {
        self.name = name; self.rulesJson = rulesJson; self.createdAt = createdAt; self.folder = folder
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

        let tracks = try BackupTrackMeta.allOf(db: db, tracks: all)
        let (playlists, smart) = try lists(db: db)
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

    static func lists(db: LibraryDb) throws -> ([BackupPlaylist], [BackupSmartPlaylist]) {
        var folders: [Int64: String] = [:]
        for f in try db.playlistFolders() { folders[f.id] = f.name }
        let playlists = try db.allPlaylists().map { p -> BackupPlaylist in
            let items = try db.playlistTracks(playlistId: p.id).map(BackupTrackRef.from)
            return BackupPlaylist(name: p.name, createdAt: p.createdAt, items: items, folder: p.folderId.flatMap { folders[$0] })
        }
        let smart = try db.allSmartPlaylists().map { s -> BackupSmartPlaylist in
            BackupSmartPlaylist(name: s.name, rulesJson: s.rulesJson, createdAt: s.createdAt, folder: s.folderId.flatMap { folders[$0] })
        }
        return (playlists, smart)
    }

    public static func parse(_ json: String) throws -> BackupData {
        guard let data = json.data(using: .utf8) else { throw BackupError.invalidFormat }
        var decoded: BackupData
        do {
            decoded = try JSONDecoder().decode(BackupData.self, from: data)
        } catch {
            throw BackupError.invalidFormat
        }
        guard decoded.format == formatName else { throw BackupError.wrongApp }
        guard decoded.version <= currentVersion else { throw BackupError.versionTooNew }
        decoded.settings.showReading = decoded.settings.showReading ?? decoded.settings.lyricRoman
        decoded.settings.showTranslation = decoded.settings.showTranslation ?? decoded.settings.lyricTranslation
        decoded.settings.lyricRoman = nil
        decoded.settings.lyricTranslation = nil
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
            try db.restoreTrackMeta(id: t.id, rating: m.rating, playCount: m.playCount, lastPlayedAt: m.lastPlayedAt, lyricOffsetMs: m.lyricOffsetMs,
                                    firstPlayedAt: m.firstPlayedAt, skipCount: m.skipCount, resumeMs: m.resumeMs)
            for b in m.bookmarks ?? [] { try db.addBookmark(trackId: t.id, positionMs: b.positionMs, name: b.name, createdAt: b.createdAt) }
            if let text = m.ownLyrics, !text.isEmpty { try db.setOwnLyrics(trackId: t.id, text: text, savedAt: m.ownLyricsAt ?? 0) }
            matched += 1
        }

        var folders: [String: Int64] = [:]
        for f in try db.playlistFolders() { folders[f.name.lowercased()] = f.id }
        func putInFolder(_ id: Int64, smart: Bool, _ folder: String?) throws {
            guard let folder, !folder.isEmpty else { return }
            let to: Int64
            if let known = folders[folder.lowercased()] { to = known } else { to = try db.createPlaylistFolder(name: folder) }
            folders[folder.lowercased()] = to
            try db.movePlaylist(id: id, smart: smart, folder: to)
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
            try putInFolder(pid, smart: false, p.folder)
            existingPl[p.name.lowercased()] = ids
            plRestored += 1
        }

        var existingSmart = Set((try db.allSmartPlaylists()).map { "\($0.name.lowercased())\u{001F}\($0.rulesJson)" })
        var smartRestored = 0
        for s in data.smartPlaylists {
            let key = "\(s.name.lowercased())\u{001F}\(s.rulesJson)"
            if !existingSmart.insert(key).inserted { continue }
            let sid = try db.createSmartPlaylist(name: s.name, rulesJson: s.rulesJson, createdAt: s.createdAt)
            try putInFolder(sid, smart: true, s.folder)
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
