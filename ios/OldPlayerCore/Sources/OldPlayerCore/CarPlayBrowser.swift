import Foundation

public enum CarPlayNodeKind: String, Hashable, Codable, Sendable {
    case action
    case folder
    case album
    case artist
    case genre
    case playlist
    case smartPlaylist
    case song
}

public struct CarPlayNode: Identifiable, Hashable, Sendable {
    public let id: String
    public let title: String
    public let subtitle: String
    public let kind: CarPlayNodeKind
    public let isBrowsable: Bool
    public let isPlayable: Bool
    public let track: Track?
    public let coverTrack: Track?

    public init(
        id: String,
        title: String,
        subtitle: String = "",
        kind: CarPlayNodeKind,
        isBrowsable: Bool,
        isPlayable: Bool,
        track: Track? = nil,
        coverTrack: Track? = nil
    ) {
        self.id = id
        self.title = title
        self.subtitle = subtitle
        self.kind = kind
        self.isBrowsable = isBrowsable
        self.isPlayable = isPlayable
        self.track = track
        self.coverTrack = coverTrack ?? track
    }
}

/// Pure testable library tree and queue resolver for Apple CarPlay and in-app Car Mode.
/// Mirrors Android's `AutoBrowser`.
public enum CarPlayBrowser {
    public static let rootId = "root"
    public static let recentId = "recent"
    public static let favoritesId = "favorites"
    public static let songsId = "songs"
    public static let albumsId = "albums"
    public static let artistsId = "artists"
    public static let genresId = "genres"
    public static let playlistsId = "playlists"
    public static let shuffleAllId = "shuffle_all"

    private static let keyAllowed: CharacterSet = {
        var set = CharacterSet.urlQueryAllowed
        set.remove(charactersIn: "/&=?+:#%")
        return set
    }()

    private static func enc(_ s: String) -> String {
        s.addingPercentEncoding(withAllowedCharacters: keyAllowed) ?? s
    }

    private static func dec(_ s: String) -> String {
        s.removingPercentEncoding ?? s
    }

    private static func songCount(_ n: Int) -> String {
        Tr("\(n) 首", n == 1 ? "1 song" : "\(n) songs")
    }

    private static func songNode(context: String, track: Track) -> CarPlayNode {
        CarPlayNode(
            id: "ctx:\(context)/\(track.id)",
            title: track.displayTitle,
            subtitle: track.displayArtist,
            kind: .song,
            isBrowsable: false,
            isPlayable: true,
            track: track,
            coverTrack: track
        )
    }

    private static func sortAlbumTracks(_ tracks: [Track]) -> [Track] {
        tracks.sorted { a, b in
            if a.discNo != b.discNo { return a.discNo < b.discNo }
            if a.trackNo != b.trackNo { return a.trackNo < b.trackNo }
            if a.cueStartMs != b.cueStartMs { return a.cueStartMs < b.cueStartMs }
            return a.displayTitle.localizedStandardCompare(b.displayTitle) == .orderedAscending
        }
    }

    public static func rootNode() -> CarPlayNode {
        CarPlayNode(id: rootId, title: "Old Player", kind: .folder, isBrowsable: true, isPlayable: false)
    }

    public static func children(db: LibraryDb, parentId: String, limit: Int = 200) -> [CarPlayNode] {
        let all: [CarPlayNode]
        switch parentId {
        case rootId:
            all = [
                CarPlayNode(id: recentId, title: Tr("最近播放", "Recently Played"), kind: .folder, isBrowsable: true, isPlayable: false),
                CarPlayNode(id: favoritesId, title: Tr("我喜欢的", "Favorites"), kind: .folder, isBrowsable: true, isPlayable: false),
                CarPlayNode(id: albumsId, title: Tr("专辑", "Albums"), kind: .folder, isBrowsable: true, isPlayable: false),
                CarPlayNode(id: artistsId, title: Tr("艺术家", "Artists"), kind: .folder, isBrowsable: true, isPlayable: false),
                CarPlayNode(id: songsId, title: Tr("歌曲", "Songs"), kind: .folder, isBrowsable: true, isPlayable: false),
                CarPlayNode(id: genresId, title: Tr("流派", "Genres"), kind: .folder, isBrowsable: true, isPlayable: false),
                CarPlayNode(id: playlistsId, title: Tr("播放列表", "Playlists"), kind: .folder, isBrowsable: true, isPlayable: false)
            ]

        case recentId:
            let cap = limit > 0 ? limit : 100
            let list = (try? db.recent(limit: cap)) ?? []
            all = list.map { songNode(context: recentId, track: $0) }

        case favoritesId:
            let tracks = (try? db.allTracks()) ?? []
            let favs = tracks
                .filter { $0.rating >= 4 }
                .sorted { a, b in
                    if a.rating != b.rating { return a.rating > b.rating }
                    return a.displayTitle.localizedStandardCompare(b.displayTitle) == .orderedAscending
                }
            all = favs.map { songNode(context: favoritesId, track: $0) }

        case songsId:
            let tracks = ((try? db.allTracks()) ?? [])
                .sorted { $0.displayTitle.localizedStandardCompare($1.displayTitle) == .orderedAscending }
            all = tracks.map { songNode(context: songsId, track: $0) }

        case albumsId:
            let tracks = (try? db.allTracks()) ?? []
            let grouped = Dictionary(grouping: tracks) { $0.displayAlbum.lowercased() }
            all = grouped.values.compactMap { group -> CarPlayNode? in
                guard let sample = sortAlbumTracks(group).first else { return nil }
                let key = sample.displayAlbum.lowercased()
                return CarPlayNode(
                    id: "album:\(enc(key))",
                    title: sample.displayAlbum,
                    subtitle: sample.displayAlbumArtist,
                    kind: .album,
                    isBrowsable: true,
                    isPlayable: false,
                    track: nil,
                    coverTrack: sample
                )
            }.sorted { $0.title.localizedStandardCompare($1.title) == .orderedAscending }

        case artistsId:
            let tracks = (try? db.allTracks()) ?? []
            let grouped = Dictionary(grouping: tracks) { $0.displayArtist.lowercased() }
            all = grouped.values.compactMap { group -> CarPlayNode? in
                guard let sample = group.first else { return nil }
                let key = sample.displayArtist.lowercased()
                return CarPlayNode(
                    id: "artist:\(enc(key))",
                    title: sample.displayArtist,
                    subtitle: songCount(group.count),
                    kind: .artist,
                    isBrowsable: true,
                    isPlayable: false,
                    track: nil,
                    coverTrack: sample
                )
            }.sorted { $0.title.localizedStandardCompare($1.title) == .orderedAscending }

        case genresId:
            let tracks = (try? db.allTracks()) ?? []
            let grouped = Dictionary(grouping: tracks) { t -> String in
                let trimmed = t.genre.trimmingCharacters(in: .whitespacesAndNewlines)
                return (trimmed.isEmpty ? Tr("未知流派", "Unknown Genre") : trimmed).lowercased()
            }
            all = grouped.values.compactMap { group -> CarPlayNode? in
                guard let sample = group.first else { return nil }
                let raw = sample.genre.trimmingCharacters(in: .whitespacesAndNewlines)
                let label = raw.isEmpty ? Tr("未知流派", "Unknown Genre") : raw
                return CarPlayNode(
                    id: "genre:\(enc(label.lowercased()))",
                    title: label,
                    subtitle: songCount(group.count),
                    kind: .genre,
                    isBrowsable: true,
                    isPlayable: false,
                    track: nil,
                    coverTrack: sample
                )
            }.sorted { $0.title.localizedStandardCompare($1.title) == .orderedAscending }

        case playlistsId:
            let allTracks = (try? db.allTracks()) ?? []
            let regular = ((try? db.allPlaylists()) ?? []).map { p -> CarPlayNode in
                let pTracks = (try? db.playlistTracks(playlistId: p.id)) ?? []
                return CarPlayNode(
                    id: "playlist:\(p.id)",
                    title: p.name,
                    subtitle: songCount(pTracks.count),
                    kind: .playlist,
                    isBrowsable: true,
                    isPlayable: false,
                    track: nil,
                    coverTrack: pTracks.first
                )
            }
            let smart = ((try? db.allSmartPlaylists()) ?? []).map { sp -> CarPlayNode in
                let sTracks = SmartPlaylistEngine.evaluate(tracks: allTracks, spec: SmartSpec.parse(sp.rulesJson))
                return CarPlayNode(
                    id: "smart:\(sp.id)",
                    title: sp.name,
                    subtitle: Tr("智能 · \(sTracks.count) 首", "Smart · \(sTracks.count) songs"),
                    kind: .smartPlaylist,
                    isBrowsable: true,
                    isPlayable: false,
                    track: nil,
                    coverTrack: sTracks.first
                )
            }
            all = regular + smart

        default:
            if parentId.hasPrefix("album:") {
                let key = dec(String(parentId.dropFirst("album:".count)))
                let matches = ((try? db.allTracks()) ?? []).filter { $0.displayAlbum.lowercased() == key }
                all = sortAlbumTracks(matches).map { songNode(context: parentId, track: $0) }
            } else if parentId.hasPrefix("artist:") {
                let key = dec(String(parentId.dropFirst("artist:".count)))
                let matches = ((try? db.allTracks()) ?? []).filter { $0.displayArtist.lowercased() == key }
                let sorted = matches.sorted { a, b in
                    let alb = a.displayAlbum.localizedStandardCompare(b.displayAlbum)
                    if alb != .orderedSame { return alb == .orderedAscending }
                    if a.discNo != b.discNo { return a.discNo < b.discNo }
                    if a.trackNo != b.trackNo { return a.trackNo < b.trackNo }
                    return a.cueStartMs < b.cueStartMs
                }
                all = sorted.map { songNode(context: parentId, track: $0) }
            } else if parentId.hasPrefix("genre:") {
                let key = dec(String(parentId.dropFirst("genre:".count)))
                let matches = ((try? db.allTracks()) ?? []).filter { t in
                    let trimmed = t.genre.trimmingCharacters(in: .whitespacesAndNewlines)
                    let label = trimmed.isEmpty ? Tr("未知流派", "Unknown Genre") : trimmed
                    return label.lowercased() == key
                }
                all = sortAlbumTracks(matches).map { songNode(context: parentId, track: $0) }
            } else if parentId.hasPrefix("playlist:") {
                guard let id = Int64(parentId.dropFirst("playlist:".count)) else { return [] }
                let list = (try? db.playlistTracks(playlistId: id)) ?? []
                all = list.map { songNode(context: parentId, track: $0) }
            } else if parentId.hasPrefix("smart:") {
                guard let id = Int64(parentId.dropFirst("smart:".count)) else { return [] }
                guard let sp = ((try? db.allSmartPlaylists()) ?? []).first(where: { $0.id == id }) else { return [] }
                let tracks = (try? db.allTracks()) ?? []
                let list = SmartPlaylistEngine.evaluate(tracks: tracks, spec: SmartSpec.parse(sp.rulesJson))
                all = list.map { songNode(context: parentId, track: $0) }
            } else {
                all = []
            }
        }

        if limit > 0 && all.count > limit {
            return Array(all.prefix(limit))
        }
        return all
    }

    public static func search(db: LibraryDb, query: String, limit: Int = 50) -> [CarPlayNode] {
        let q = query.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        guard !q.isEmpty else { return [] }
        let context = "search:\(enc(q))"
        let matches = ((try? db.allTracks()) ?? [])
            .filter {
                $0.displayTitle.lowercased().contains(q)
                    || $0.artist.lowercased().contains(q)
                    || $0.album.lowercased().contains(q)
            }
            .sorted { $0.displayTitle.localizedStandardCompare($1.displayTitle) == .orderedAscending }
            .map { songNode(context: context, track: $0) }
        if limit > 0 && matches.count > limit {
            return Array(matches.prefix(limit))
        }
        return matches
    }

    /// Resolves a playable media ID (e.g. `ctx:album:xyz/42`, `ctx:search:abc/42`, or plain `42`) to `(tracks, startIndex)`.
    public static func resolveQueue(db: LibraryDb, mediaId: String) -> (tracks: [Track], startIndex: Int)? {
        if mediaId.hasPrefix("ctx:") {
            let body = String(mediaId.dropFirst("ctx:".count))
            guard let slash = body.lastIndex(of: "/") else { return nil }
            let context = String(body[..<slash])
            guard let trackId = Int64(body[body.index(after: slash)...]) else { return nil }

            let nodes: [CarPlayNode]
            if context.hasPrefix("search:") {
                let q = dec(String(context.dropFirst("search:".count)))
                nodes = search(db: db, query: q, limit: 500)
            } else {
                nodes = children(db: db, parentId: context, limit: 0)
            }
            let list = nodes.compactMap(\.track)
            if let idx = list.firstIndex(where: { $0.id == trackId }), !list.isEmpty {
                return (list, idx)
            }
        }
        if let id = Int64(mediaId), let track = ((try? db.allTracks()) ?? []).first(where: { $0.id == id }) {
            return ([track], 0)
        }
        return nil
    }
}
