import Foundation

/// Mirror of `library.db` v4 `tracks` row across Windows and Android.
public struct Track: Identifiable, Hashable, Codable, Sendable {
    public var id: Int64
    public var uri: String
    public var title: String
    public var artist: String
    public var album: String
    public var albumArtist: String
    public var genre: String
    public var composer: String
    public var year: Int
    public var trackNo: Int
    public var discNo: Int
    public var durationMs: Int64
    public var codec: String
    public var sampleRate: Int
    public var bitDepth: Int
    public var channels: Int
    public var bitRate: Int
    public var cueStartMs: Int64
    public var cueEndMs: Int64?
    public var trackGain: Double?
    public var trackPeak: Double?
    public var albumGain: Double?
    public var albumPeak: Double?
    public var size: Int64
    public var modifiedAt: Int64
    public var addedAt: Int64
    public var playCount: Int
    public var lastPlayedAt: Int64?
    public var rating: Int
    public var lyricOffsetMs: Int
    public var firstPlayedAt: Int64?
    /// Times it was passed over soon after it began.
    public var skipCount: Int
    /// Where to go on, for songs that remember their place.
    public var resumeMs: Int64
    public var tags: TagSet

    public init(
        id: Int64 = 0,
        uri: String,
        title: String = "",
        artist: String = "",
        album: String = "",
        albumArtist: String = "",
        genre: String = "",
        composer: String = "",
        year: Int = 0,
        trackNo: Int = 0,
        discNo: Int = 0,
        durationMs: Int64 = 0,
        codec: String = "",
        sampleRate: Int = 0,
        bitDepth: Int = 0,
        channels: Int = 0,
        bitRate: Int = 0,
        cueStartMs: Int64 = 0,
        cueEndMs: Int64? = nil,
        trackGain: Double? = nil,
        trackPeak: Double? = nil,
        albumGain: Double? = nil,
        albumPeak: Double? = nil,
        size: Int64 = 0,
        modifiedAt: Int64 = 0,
        addedAt: Int64 = 0,
        playCount: Int = 0,
        lastPlayedAt: Int64? = nil,
        rating: Int = 0,
        lyricOffsetMs: Int = 0,
        firstPlayedAt: Int64? = nil,
        skipCount: Int = 0,
        resumeMs: Int64 = 0,
        tags: TagSet = .empty
    ) {
        self.id = id
        self.uri = uri
        self.title = title
        self.artist = artist
        self.album = album
        self.albumArtist = albumArtist
        self.genre = genre
        self.composer = composer
        self.year = year
        self.trackNo = trackNo
        self.discNo = discNo
        self.durationMs = durationMs
        self.codec = codec
        self.sampleRate = sampleRate
        self.bitDepth = bitDepth
        self.channels = channels
        self.bitRate = bitRate
        self.cueStartMs = cueStartMs
        self.cueEndMs = cueEndMs
        self.trackGain = trackGain
        self.trackPeak = trackPeak
        self.albumGain = albumGain
        self.albumPeak = albumPeak
        self.size = size
        self.modifiedAt = modifiedAt
        self.addedAt = addedAt
        self.playCount = playCount
        self.lastPlayedAt = lastPlayedAt
        self.rating = rating
        self.lyricOffsetMs = lyricOffsetMs
        self.firstPlayedAt = firstPlayedAt
        self.skipCount = skipCount
        self.resumeMs = resumeMs
        self.tags = tags
    }

    /// Whether this one comes right after `other` on their album.
    public func continues(_ other: Track) -> Bool {
        guard !album.isEmpty, album == other.album, displayAlbumArtist == other.displayAlbumArtist, other.trackNo > 0 else { return false }
        return discNo == other.discNo ? trackNo == other.trackNo + 1 : discNo == other.discNo + 1 && trackNo == 1
    }

    public var isCue: Bool { cueStartMs > 0 || cueEndMs != nil }

    public var fileName: String {
        if let url = URL(string: uri), url.isFileURL {
            return url.deletingPathExtension().lastPathComponent
        }
        return URL(fileURLWithPath: uri).deletingPathExtension().lastPathComponent
    }

    public var displayTitle: String {
        let trimmed = title.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? fileName : trimmed
    }

    public var displayArtist: String {
        let trimmed = artist.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmed.isEmpty { return trimmed }
        let aa = albumArtist.trimmingCharacters(in: .whitespacesAndNewlines)
        return aa.isEmpty ? Tr("未知艺术家", "Unknown Artist") : aa
    }

    public var displayAlbum: String {
        let trimmed = album.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? Tr("未知专辑", "Unknown Album") : trimmed
    }

    public var displayAlbumArtist: String {
        let aa = albumArtist.trimmingCharacters(in: .whitespacesAndNewlines)
        return aa.isEmpty ? displayArtist : aa
    }

    public var durationText: String {
        Self.formatTime(ms: durationMs)
    }

    public static func formatTime(ms: Int64) -> String {
        let total = max(0, ms / 1000)
        let h = total / 3600
        let m = (total % 3600) / 60
        let s = total % 60
        if h > 0 {
            return String(format: "%d:%02d:%02d", h, m, s)
        }
        return String(format: "%d:%02d", m, s)
    }
}

public struct Playlist: Identifiable, Hashable, Codable, Sendable {
    public var id: Int64
    public var name: String
    public var createdAt: Int64
    public var folderId: Int64?

    public init(id: Int64, name: String, createdAt: Int64, folderId: Int64? = nil) {
        self.id = id
        self.name = name
        self.createdAt = createdAt
        self.folderId = folderId
    }
}

public struct PlaylistFolder: Identifiable, Hashable, Codable, Sendable {
    public var id: Int64
    public var name: String

    public init(id: Int64, name: String) {
        self.id = id
        self.name = name
    }
}

public struct Bookmark: Identifiable, Hashable, Codable, Sendable {
    public var id: Int64
    public var trackId: Int64
    public var positionMs: Int64
    public var name: String
    public var createdAt: Int64

    public init(id: Int64, trackId: Int64, positionMs: Int64, name: String, createdAt: Int64) {
        self.id = id
        self.trackId = trackId
        self.positionMs = positionMs
        self.name = name
        self.createdAt = createdAt
    }
}

/// A queue that was set aside, to be taken up again where it was left.
public struct SavedQueue: Identifiable, Hashable, Codable, Sendable {
    public var id: Int64
    public var name: String
    public var trackIds: [Int64]
    public var index: Int
    public var positionMs: Int64
    public var updatedAt: Int64

    public init(id: Int64, name: String, trackIds: [Int64], index: Int, positionMs: Int64, updatedAt: Int64) {
        self.id = id
        self.name = name
        self.trackIds = trackIds
        self.index = index
        self.positionMs = positionMs
        self.updatedAt = updatedAt
    }
}

public struct SmartPlaylist: Identifiable, Hashable, Codable, Sendable {
    public var id: Int64
    public var name: String
    public var rulesJson: String
    public var createdAt: Int64
    public var folderId: Int64?

    public init(id: Int64, name: String, rulesJson: String, createdAt: Int64, folderId: Int64? = nil) {
        self.id = id
        self.name = name
        self.rulesJson = rulesJson
        self.createdAt = createdAt
        self.folderId = folderId
    }
}

public struct HistoryRow: Hashable, Codable, Sendable {
    public var trackId: Int64
    public var playedAt: Int64
    public var listenedMs: Int64

    public init(trackId: Int64, playedAt: Int64, listenedMs: Int64) {
        self.trackId = trackId
        self.playedAt = playedAt
        self.listenedMs = listenedMs
    }
}

public struct PlayStat: Identifiable, Hashable, Sendable {
    public var name: String
    public var plays: Int
    public var listenedMs: Int64

    public var id: String { name }

    public init(name: String, plays: Int, listenedMs: Int64) {
        self.name = name
        self.plays = plays
        self.listenedMs = listenedMs
    }
}

public enum RepeatMode: String, CaseIterable, Codable, Sendable {
    case off
    case all
    case one

    public var next: RepeatMode {
        switch self {
        case .off: return .all
        case .all: return .one
        case .one: return .off
        }
    }

    public var title: String {
        switch self {
        case .off: return Tr("关闭", "Off")
        case .all: return Tr("全部循环", "Repeat All")
        case .one: return Tr("单曲循环", "Repeat One")
        }
    }
}

public enum PlaybackState: String, Sendable {
    case stopped
    case playing
    case paused
}

public enum SkinId: String, CaseIterable, Identifiable, Codable, Sendable {
    case iphone
    case ipod
    case wmp9
    case wmp10
    case wmp11
    case wmp12
    case winamp
    case zune

    public var id: String { rawValue }

    public var title: String {
        switch self {
        case .iphone: return Tr("iPhone 经典", "iPhone Classic")
        case .ipod: return Tr("iPod Classic", "iPod Classic")
        case .wmp9: return "Windows Media Player 9"
        case .wmp10: return "Windows Media Player 10"
        case .wmp11: return "Windows Media Player 11"
        case .wmp12: return "Windows Media Player 12"
        case .winamp: return "Winamp Classic"
        case .zune: return "Zune"
        }
    }
}

public enum SortOrder: String, CaseIterable, Identifiable, Codable, Sendable {
    case title
    case artist
    case album
    case year
    case addedAt
    case playCount

    public var id: String { rawValue }

    public var title: String {
        switch self {
        case .title: return Tr("标题", "Title")
        case .artist: return Tr("艺术家", "Artist")
        case .album: return Tr("专辑", "Album")
        case .year: return Tr("年份", "Year")
        case .addedAt: return Tr("添加时间", "Date Added")
        case .playCount: return Tr("播放次数", "Play Count")
        }
    }
}

public enum ReplayGainMode: String, CaseIterable, Identifiable, Codable, Sendable {
    case off
    case track
    case album
    /// The album's gain while an album is played in its order, and the song's otherwise.
    case auto

    public var id: String { rawValue }

    public var title: String {
        switch self {
        case .off: return Tr("关闭", "Off")
        case .track: return Tr("按曲目", "Track")
        case .album: return Tr("按专辑", "Album")
        case .auto: return Tr("自动", "Automatic")
        }
    }
}

public struct EqPreset: Identifiable, Hashable, Codable, Sendable {
    public let id: String
    public let zh: String
    public let en: String
    public let gains: [Double]

    public var title: String { Tr(zh, en) }

    public static func load(json: String) throws -> [EqPreset] {
        guard let data = json.data(using: .utf8) else { return [] }
        return try JSONDecoder().decode([EqPreset].self, from: data)
    }
}
