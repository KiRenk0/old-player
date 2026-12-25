namespace OldPlayer.Core.Library;

public sealed record YearReportData(
    int Year, int TotalPlays, long TotalMs, int UniqueTracks, int UniqueArtists,
    int[] MonthlyPlays, IReadOnlyList<PlayStat> TopArtists, IReadOnlyList<PlayStat> TopSongs,
    IReadOnlyList<PlayStat> TopAlbums, string TopGenre, IReadOnlyList<int> AvailableYears);

public static class YearReport
{
    public static YearReportData Build(LibraryDb db, int year)
    {
        var start = new DateTimeOffset(new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Local)).ToUnixTimeMilliseconds();
        var end = new DateTimeOffset(new DateTime(year + 1, 1, 1, 0, 0, 0, DateTimeKind.Local)).ToUnixTimeMilliseconds();
        var history = db.HistoryBetween(start, end);
        var tracks = db.AllTracks().ToDictionary(t => t.Id);
        var years = db.AvailableYears();
        if (!years.Contains(year)) years.Insert(0, year);

        var monthly = new int[12];
        var artistStats = new Dictionary<string, (int Plays, long Ms)>(StringComparer.CurrentCultureIgnoreCase);
        var songStats = new Dictionary<string, (int Plays, long Ms)>(StringComparer.CurrentCultureIgnoreCase);
        var albumStats = new Dictionary<string, (int Plays, long Ms)>(StringComparer.CurrentCultureIgnoreCase);
        var genreCounts = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        var uniqueTracks = new HashSet<long>();
        long totalMs = 0;

        static void AddStat(Dictionary<string, (int Plays, long Ms)> map, string key, long ms)
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            var cur = map.GetValueOrDefault(key);
            map[key] = (cur.Plays + 1, cur.Ms + ms);
        }

        foreach (var h in history)
        {
            var m = DateTimeOffset.FromUnixTimeMilliseconds(h.PlayedAt).ToLocalTime().Month;
            if (m is >= 1 and <= 12) monthly[m - 1]++;
            totalMs += h.ListenedMs;
            uniqueTracks.Add(h.TrackId);
            if (!tracks.TryGetValue(h.TrackId, out var t)) continue;
            AddStat(artistStats, t.DisplayArtist, h.ListenedMs);
            AddStat(songStats, t.DisplayTitle, h.ListenedMs);
            AddStat(albumStats, t.Album, h.ListenedMs);
            if (!string.IsNullOrWhiteSpace(t.Genre)) genreCounts[t.Genre] = genreCounts.GetValueOrDefault(t.Genre) + 1;
        }

        static List<PlayStat> Top(Dictionary<string, (int Plays, long Ms)> map) =>
            [.. map.OrderByDescending(kv => kv.Value.Plays).ThenByDescending(kv => kv.Value.Ms).Take(5)
                .Select(kv => new PlayStat(kv.Key, kv.Value.Plays, kv.Value.Ms))];

        var topGenre = genreCounts.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault() ?? "";
        return new YearReportData(year, history.Count, totalMs, uniqueTracks.Count, artistStats.Count,
            monthly, Top(artistStats), Top(songStats), Top(albumStats), topGenre, years);
    }
}
