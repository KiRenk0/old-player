import Foundation

public enum LocalStatsRange: String, CaseIterable, Identifiable, Sendable {
    case days7
    case days30
    case days90
    case thisYear
    case all

    public var id: String { rawValue }

    public var title: String {
        switch self {
        case .days7: return Tr("7 天", "7 Days")
        case .days30: return Tr("30 天", "30 Days")
        case .days90: return Tr("90 天", "90 Days")
        case .thisYear: return Tr("今年", "This Year")
        case .all: return Tr("全部", "All Time")
        }
    }
}

public struct LocalStatsSnapshot: Sendable {
    public let range: LocalStatsRange
    public let periodPlays: Int
    public let periodMs: Int64
    public let uniqueTracks: Int
    public let uniqueArtists: Int
    public let activeDays: Int
    public let allTimePlays: Int
    public let allTimeMs: Int64
    public let topArtists: [PlayStat]
    public let topSongs: [PlayStat]
    public let topAlbums: [PlayStat]
    public let topGenres: [PlayStat]

    public init(
        range: LocalStatsRange,
        periodPlays: Int,
        periodMs: Int64,
        uniqueTracks: Int,
        uniqueArtists: Int,
        activeDays: Int,
        allTimePlays: Int,
        allTimeMs: Int64,
        topArtists: [PlayStat],
        topSongs: [PlayStat],
        topAlbums: [PlayStat],
        topGenres: [PlayStat]
    ) {
        self.range = range
        self.periodPlays = periodPlays
        self.periodMs = periodMs
        self.uniqueTracks = uniqueTracks
        self.uniqueArtists = uniqueArtists
        self.activeDays = activeDays
        self.allTimePlays = allTimePlays
        self.allTimeMs = allTimeMs
        self.topArtists = topArtists
        self.topSongs = topSongs
        self.topAlbums = topAlbums
        self.topGenres = topGenres
    }
}

/// Exact port of `LocalStats.kt` / `LocalStats.cs`.
public enum LocalStats {
    private static let dayMs: Int64 = 86_400_000

    public static func sinceMs(range: LocalStatsRange, nowMs: Int64 = Int64(Date().timeIntervalSince1970 * 1000.0)) -> Int64 {
        switch range {
        case .days7: return nowMs - 7 * dayMs
        case .days30: return nowMs - 30 * dayMs
        case .days90: return nowMs - 90 * dayMs
        case .thisYear:
            let nowDate = Date(timeIntervalSince1970: Double(nowMs) / 1000.0)
            let cal = Calendar.current
            let year = cal.component(.year, from: nowDate)
            let start = cal.date(from: DateComponents(year: year, month: 1, day: 1, hour: 0, minute: 0, second: 0)) ?? nowDate
            return Int64(start.timeIntervalSince1970 * 1000.0)
        case .all:
            return Int64.min
        }
    }

    public static func summarize(
        tracks: [Track],
        allHistory: [HistoryRow],
        range: LocalStatsRange,
        nowMs: Int64 = Int64(Date().timeIntervalSince1970 * 1000.0),
        limit: Int = 10
    ) -> LocalStatsSnapshot {
        let cutoff = sinceMs(range: range, nowMs: nowMs)
        let byId = Dictionary(uniqueKeysWithValues: tracks.map { ($0.id, $0) })
        let cal = Calendar.current

        var allTimeMs: Int64 = 0
        var periodMs: Int64 = 0
        var periodPlays = 0
        var uniqueTracks = Set<Int64>()
        var uniqueArtists = Set<String>()
        var activeDays = Set<Int>()
        var artists: [String: (plays: Int, ms: Int64)] = [:]
        var songs: [String: (plays: Int, ms: Int64)] = [:]
        var albums: [String: (plays: Int, ms: Int64)] = [:]
        var genres: [String: (plays: Int, ms: Int64)] = [:]

        func add(_ dict: inout [String: (plays: Int, ms: Int64)], key: String, ms: Int64) {
            guard !key.trimmingCharacters(in: .whitespaces).isEmpty else { return }
            let cur = dict[key] ?? (0, 0)
            dict[key] = (cur.plays + 1, cur.ms + ms)
        }

        for h in allHistory {
            allTimeMs += h.listenedMs
            if h.playedAt < cutoff { continue }
            periodPlays += 1
            periodMs += h.listenedMs
            uniqueTracks.insert(h.trackId)
            let d = Date(timeIntervalSince1970: Double(h.playedAt) / 1000.0)
            let comps = cal.dateComponents([.year, .month, .day], from: d)
            let dayCode = (comps.year ?? 0) * 10000 + (comps.month ?? 0) * 100 + (comps.day ?? 0)
            activeDays.insert(dayCode)

            guard let t = byId[h.trackId] else { continue }
            if !t.artist.trimmingCharacters(in: .whitespaces).isEmpty {
                uniqueArtists.insert(t.artist.lowercased())
            }
            add(&artists, key: t.artist, ms: h.listenedMs)
            add(&songs, key: t.title.isEmpty ? t.displayTitle : t.title, ms: h.listenedMs)
            add(&albums, key: t.album, ms: h.listenedMs)
            add(&genres, key: t.genre, ms: h.listenedMs)
        }

        let cap = max(1, limit)
        func top(_ dict: [String: (plays: Int, ms: Int64)]) -> [PlayStat] {
            dict.sorted { a, b in
                if a.value.plays != b.value.plays { return a.value.plays > b.value.plays }
                if a.value.ms != b.value.ms { return a.value.ms > b.value.ms }
                return a.key.lowercased() < b.key.lowercased()
            }.prefix(cap).map { PlayStat(name: $0.key, plays: $0.value.plays, listenedMs: $0.value.ms) }
        }

        return LocalStatsSnapshot(
            range: range,
            periodPlays: periodPlays,
            periodMs: periodMs,
            uniqueTracks: uniqueTracks.count,
            uniqueArtists: uniqueArtists.count,
            activeDays: activeDays.count,
            allTimePlays: allHistory.count,
            allTimeMs: allTimeMs,
            topArtists: top(artists),
            topSongs: top(songs),
            topAlbums: top(albums),
            topGenres: top(genres)
        )
    }

    public static func build(db: LibraryDb, range: LocalStatsRange, nowMs: Int64 = Int64(Date().timeIntervalSince1970 * 1000.0), limit: Int = 10) -> LocalStatsSnapshot {
        let tracks = (try? db.allTracks()) ?? []
        let history = (try? db.allHistory()) ?? []
        return summarize(tracks: tracks, allHistory: history, range: range, nowMs: nowMs, limit: limit)
    }
}
