namespace OldPlayer.Core.Library;

public enum StatsRange { Days7, Days30, Days90, ThisYear, All }

public sealed record LocalStatsSnapshot(
    StatsRange Range,
    int PeriodPlays,
    long PeriodMs,
    int UniqueTracks,
    int UniqueArtists,
    int ActiveDays,
    int AllTimePlays,
    long AllTimeMs,
    IReadOnlyList<PlayStat> TopArtists,
    IReadOnlyList<PlayStat> TopSongs,
    IReadOnlyList<PlayStat> TopAlbums,
    IReadOnlyList<PlayStat> TopGenres);

public static class LocalStats
{
    public static DateTimeOffset Since(StatsRange range, DateTimeOffset now) => range switch
    {
        StatsRange.Days7 => now.AddDays(-7),
        StatsRange.Days30 => now.AddDays(-30),
        StatsRange.Days90 => now.AddDays(-90),
        StatsRange.ThisYear => new DateTimeOffset(new DateTime(now.ToLocalTime().Year, 1, 1, 0, 0, 0, DateTimeKind.Local)),
        _ => DateTimeOffset.UnixEpoch,
    };

    public static LocalStatsSnapshot Summarize(
        IReadOnlyList<Track> tracks,
        IReadOnlyList<HistoryRow> allHistory,
        StatsRange range,
        DateTimeOffset? now = null,
        int limit = 10)
    {
        var anchor = now ?? DateTimeOffset.Now;
        var sinceMs = range == StatsRange.All ? long.MinValue : Since(range, anchor).ToUnixTimeMilliseconds();
        var byId = tracks.ToDictionary(t => t.Id);

        long allTimeMs = 0;
        long periodMs = 0;
        var periodPlays = 0;
        var uniqueTracks = new HashSet<long>();
        var uniqueArtists = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var activeDays = new HashSet<int>();
        var artists = new Dictionary<string, (int Plays, long Ms)>(StringComparer.CurrentCultureIgnoreCase);
        var songs = new Dictionary<string, (int Plays, long Ms)>(StringComparer.CurrentCultureIgnoreCase);
        var albums = new Dictionary<string, (int Plays, long Ms)>(StringComparer.CurrentCultureIgnoreCase);
        var genres = new Dictionary<string, (int Plays, long Ms)>(StringComparer.CurrentCultureIgnoreCase);

        static void Add(Dictionary<string, (int Plays, long Ms)> map, string key, long ms)
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            var cur = map.GetValueOrDefault(key);
            map[key] = (cur.Plays + 1, cur.Ms + ms);
        }

        foreach (var h in allHistory)
        {
            allTimeMs += h.ListenedMs;
            if (h.PlayedAt < sinceMs) continue;
            periodPlays++;
            periodMs += h.ListenedMs;
            uniqueTracks.Add(h.TrackId);
            var local = DateTimeOffset.FromUnixTimeMilliseconds(h.PlayedAt).ToLocalTime();
            activeDays.Add(local.Year * 10000 + local.Month * 100 + local.Day);
            if (!byId.TryGetValue(h.TrackId, out var t)) continue;
            if (!string.IsNullOrWhiteSpace(t.Artist)) uniqueArtists.Add(t.Artist);
            Add(artists, t.Artist, h.ListenedMs);
            Add(songs, t.Title.Length > 0 ? t.Title : t.DisplayTitle, h.ListenedMs);
            Add(albums, t.Album, h.ListenedMs);
            Add(genres, t.Genre, h.ListenedMs);
        }

        List<PlayStat> Top(Dictionary<string, (int Plays, long Ms)> map) =>
            [.. map.OrderByDescending(kv => kv.Value.Plays).ThenByDescending(kv => kv.Value.Ms).ThenBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase)
                .Take(Math.Max(1, limit))
                .Select(kv => new PlayStat(kv.Key, kv.Value.Plays, kv.Value.Ms))];

        return new LocalStatsSnapshot(
            range,
            periodPlays,
            periodMs,
            uniqueTracks.Count,
            uniqueArtists.Count,
            activeDays.Count,
            allHistory.Count,
            allTimeMs,
            Top(artists),
            Top(songs),
            Top(albums),
            Top(genres));
    }

    public static LocalStatsSnapshot Build(LibraryDb db, StatsRange range, DateTimeOffset? now = null, int limit = 10) =>
        Summarize(db.AllTracks(), db.AllHistory(), range, now, limit);
}
