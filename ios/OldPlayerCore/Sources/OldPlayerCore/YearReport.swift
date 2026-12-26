import Foundation

public struct YearReportData: Sendable {
    public let year: Int
    public let totalPlays: Int
    public let totalMs: Int64
    public let uniqueTracks: Int
    public let uniqueArtists: Int
    public let monthlyPlays: [Int]
    public let topArtists: [PlayStat]
    public let topSongs: [PlayStat]
    public let topAlbums: [PlayStat]
    public let topGenre: String
    public let availableYears: [Int]

    public init(
        year: Int,
        totalPlays: Int,
        totalMs: Int64,
        uniqueTracks: Int,
        uniqueArtists: Int,
        monthlyPlays: [Int],
        topArtists: [PlayStat],
        topSongs: [PlayStat],
        topAlbums: [PlayStat],
        topGenre: String,
        availableYears: [Int]
    ) {
        self.year = year
        self.totalPlays = totalPlays
        self.totalMs = totalMs
        self.uniqueTracks = uniqueTracks
        self.uniqueArtists = uniqueArtists
        self.monthlyPlays = monthlyPlays
        self.topArtists = topArtists
        self.topSongs = topSongs
        self.topAlbums = topAlbums
        self.topGenre = topGenre
        self.availableYears = availableYears
    }
}

/// Exact port of `YearReport.kt` / `YearReport.cs`.
public enum YearReport {
    public static func build(db: LibraryDb, year: Int) throws -> YearReportData {
        let cal = Calendar.current
        guard let startDate = cal.date(from: DateComponents(year: year, month: 1, day: 1, hour: 0, minute: 0, second: 0)),
              let endDate = cal.date(from: DateComponents(year: year + 1, month: 1, day: 1, hour: 0, minute: 0, second: 0)) else {
            return YearReportData(year: year, totalPlays: 0, totalMs: 0, uniqueTracks: 0, uniqueArtists: 0, monthlyPlays: [Int](repeating: 0, count: 12), topArtists: [], topSongs: [], topAlbums: [], topGenre: "", availableYears: [year])
        }
        let startMs = Int64(startDate.timeIntervalSince1970 * 1000.0)
        let endMs = Int64(endDate.timeIntervalSince1970 * 1000.0)

        let history = try db.historyBetween(fromMs: startMs, toMs: endMs)
        let tracks = Dictionary(uniqueKeysWithValues: (try db.allTracks()).map { ($0.id, $0) })
        var years = try db.availableYears()
        if !years.contains(year) { years.insert(year, at: 0) }

        var monthly = [Int](repeating: 0, count: 12)
        var artists: [String: (plays: Int, ms: Int64)] = [:]
        var songs: [String: (plays: Int, ms: Int64)] = [:]
        var albums: [String: (plays: Int, ms: Int64)] = [:]
        var genres: [String: Int] = [:]
        var uniqueTracks = Set<Int64>()
        var totalMs: Int64 = 0

        func add(_ dict: inout [String: (plays: Int, ms: Int64)], key: String, ms: Int64) {
            guard !key.trimmingCharacters(in: .whitespaces).isEmpty else { return }
            let cur = dict[key] ?? (0, 0)
            dict[key] = (cur.plays + 1, cur.ms + ms)
        }

        for h in history {
            let date = Date(timeIntervalSince1970: Double(h.playedAt) / 1000.0)
            let monthIdx = cal.component(.month, from: date) - 1
            if monthIdx >= 0 && monthIdx < 12 { monthly[monthIdx] += 1 }
            totalMs += h.listenedMs
            uniqueTracks.insert(h.trackId)
            guard let t = tracks[h.trackId] else { continue }
            add(&artists, key: t.displayArtist, ms: h.listenedMs)
            add(&songs, key: t.displayTitle, ms: h.listenedMs)
            add(&albums, key: t.album, ms: h.listenedMs)
            if !t.genre.trimmingCharacters(in: .whitespaces).isEmpty {
                genres[t.genre, default: 0] += 1
            }
        }

        func top(_ dict: [String: (plays: Int, ms: Int64)]) -> [PlayStat] {
            dict.sorted { a, b in
                if a.value.plays != b.value.plays { return a.value.plays > b.value.plays }
                return a.value.ms > b.value.ms
            }.prefix(5).map { PlayStat(name: $0.key, plays: $0.value.plays, listenedMs: $0.value.ms) }
        }

        let topGenre = genres.max(by: { $0.value < $1.value })?.key ?? ""
        return YearReportData(
            year: year,
            totalPlays: history.count,
            totalMs: totalMs,
            uniqueTracks: uniqueTracks.count,
            uniqueArtists: artists.count,
            monthlyPlays: monthly,
            topArtists: top(artists),
            topSongs: top(songs),
            topAlbums: top(albums),
            topGenre: topGenre,
            availableYears: years
        )
    }
}
