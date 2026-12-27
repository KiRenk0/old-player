using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using OldPlayer.Core.Library;

namespace OldPlayer.Core.Sources;

public sealed record SyncSnapshot(
    string Format, int Version, long UpdatedAt,
    List<BackupTrackMeta> Tracks, List<BackupPlaylist> Playlists,
    List<BackupSmartPlaylist> SmartPlaylists, List<BackupHistory> History);

public sealed record SyncSummary(int TracksMerged, int PlaylistsMerged, int SmartPlaylistsMerged, int HistoryAdded);

/// <summary>Syncs playlists, favorites/ratings, play counts, lyric offsets and history through the user's own WebDAV server.</summary>
public static class WebDavSync
{
    public const string FormatName = "oldplayer-sync";
    public const int CurrentVersion = 1;
    public const string DefaultFileName = "oldplayer-sync.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    public static SyncSnapshot ExportLocal(LibraryDb db)
    {
        var all = db.AllTracks();
        var byId = all.ToDictionary(t => t.Id);
        var tracks = BackupTrackMeta.AllOf(db, all);
        var (playlists, smart) = Backup.Lists(db);
        var history = db.AllHistory().Where(h => byId.ContainsKey(h.TrackId))
            .Select(h => new BackupHistory(BackupTrackRef.From(byId[h.TrackId]), h.PlayedAt, h.ListenedMs)).ToList();
        return new SyncSnapshot(FormatName, CurrentVersion, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), tracks, playlists, smart, history);
    }

    private static string TrackKey(BackupTrackRef r) =>
        r.Title.Length > 0 ? $"m:{r.Title.Trim().ToLowerInvariant()}\u001f{r.Artist.Trim().ToLowerInvariant()}\u001f{r.DurationMs / 3000}" : $"f:{r.FileName.ToLowerInvariant()}\u001f{r.DurationMs / 3000}";

    public static SyncSnapshot Merge(SyncSnapshot local, SyncSnapshot? remote)
    {
        if (remote is null) return local;
        var trackMap = new Dictionary<string, BackupTrackMeta>();
        foreach (var t in local.Tracks) trackMap[TrackKey(t.Ref)] = t;
        foreach (var r in remote.Tracks)
        {
            var key = TrackKey(r.Ref);
            if (!trackMap.TryGetValue(key, out var l)) { trackMap[key] = r; continue; }
            var rating = r.Rating > 0 && l.Rating == 0 ? r.Rating
                : l.Rating > 0 && r.Rating == 0 ? l.Rating
                : (r.LastPlayedAt ?? 0) > (l.LastPlayedAt ?? 0) ? r.Rating : l.Rating;
            var offset = r.LyricOffsetMs != 0 && l.LyricOffsetMs == 0 ? r.LyricOffsetMs : l.LyricOffsetMs;
            var last = (l.LastPlayedAt, r.LastPlayedAt) switch
            {
                (null, var b) => b,
                (var a, null) => a,
                (var a, var b) => Math.Max(a.Value, b.Value),
            };
            var newer = (r.OwnLyricsAt ?? 0) > (l.OwnLyricsAt ?? 0) ? r : l;
            trackMap[key] = l with { Rating = rating, PlayCount = Math.Max(l.PlayCount, r.PlayCount), LastPlayedAt = last, LyricOffsetMs = offset,
                FirstPlayedAt = l.FirstPlayedAt is { } a1 && r.FirstPlayedAt is { } b1 ? Math.Min(a1, b1) : l.FirstPlayedAt ?? r.FirstPlayedAt, SkipCount = Math.Max(l.SkipCount, r.SkipCount),
                ResumeMs = l.ResumeMs > 0 ? l.ResumeMs : r.ResumeMs,
                Bookmarks = (l.Bookmarks ?? []).Concat(r.Bookmarks ?? []).DistinctBy(b => b.PositionMs).OrderBy(b => b.PositionMs).ToList() is { Count: > 0 } marks ? marks : null,
                OwnLyrics = newer.OwnLyrics, OwnLyricsAt = newer.OwnLyricsAt };
        }

        var plMap = new Dictionary<string, BackupPlaylist>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in local.Playlists) plMap[p.Name] = p;
        foreach (var r in remote.Playlists)
        {
            if (!plMap.TryGetValue(r.Name, out var l)) { plMap[r.Name] = r; continue; }
            var seen = l.Items.Select(TrackKey).ToHashSet();
            var merged = l.Items.ToList();
            foreach (var item in r.Items) if (seen.Add(TrackKey(item))) merged.Add(item);
            plMap[r.Name] = l with { Items = merged, Folder = l.Folder ?? r.Folder };
        }

        var smartMap = new Dictionary<string, BackupSmartPlaylist>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in local.SmartPlaylists) smartMap[s.Name] = s;
        foreach (var r in remote.SmartPlaylists)
            if (!smartMap.TryGetValue(r.Name, out var l) || r.CreatedAt > l.CreatedAt) smartMap[r.Name] = r;

        var historyMap = new Dictionary<(string, long), BackupHistory>();
        foreach (var h in local.History.Concat(remote.History))
            historyMap.TryAdd((TrackKey(h.Ref), h.PlayedAt), h);

        return new SyncSnapshot(FormatName, CurrentVersion, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            [.. trackMap.Values], [.. plMap.Values], [.. smartMap.Values], [.. historyMap.Values.OrderBy(h => h.PlayedAt)]);
    }

    public static string Serialize(SyncSnapshot s) => JsonSerializer.Serialize(s, Json);

    public static SyncSnapshot? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        var s = JsonSerializer.Deserialize<SyncSnapshot>(json, Json);
        if (s is null || s.Format != FormatName) throw new InvalidDataException(Tr("远端同步文件格式无效", "Invalid remote sync file format"));
        return s;
    }

    public static async Task<SyncSummary> SyncAsync(
        LibraryDb db, string folderUrl, string user, string password, CancellationToken cancel,
        Func<string, CancellationToken, Task<string?>>? get = null,
        Func<string, string, CancellationToken, Task>? put = null)
    {
        var url = folderUrl.Trim().TrimEnd('/') + "/" + DefaultFileName;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        if (!string.IsNullOrWhiteSpace(user))
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}")));

        var remoteJson = get != null ? await get(url, cancel) : await DefaultGetAsync(http, url, cancel);
        var remote = Parse(remoteJson);
        var local = ExportLocal(db);
        var merged = Merge(local, remote);

        var applied = Backup.Restore(db, new BackupData(Backup.FormatName, Backup.CurrentVersion, merged.UpdatedAt, new BackupSettings(),
            merged.Tracks, merged.Playlists, merged.SmartPlaylists, merged.History));

        var payload = Serialize(merged);
        if (put != null) await put(url, payload, cancel);
        else await DefaultPutAsync(http, url, payload, cancel);

        return new SyncSummary(applied.TracksMatched, applied.PlaylistsRestored, applied.SmartPlaylistsRestored, applied.HistoryAdded);
    }

    private static async Task<string?> DefaultGetAsync(HttpClient http, string url, CancellationToken cancel)
    {
        using var resp = await http.GetAsync(url, cancel);
        if (resp.StatusCode == HttpStatusCode.NotFound) return null;
        Http.Check(resp);
        return await resp.Content.ReadAsStringAsync(cancel);
    }

    private static async Task DefaultPutAsync(HttpClient http, string url, string body, CancellationToken cancel)
    {
        using var resp = await http.PutAsync(url, new StringContent(body, Encoding.UTF8, "application/json"), cancel);
        Http.Check(resp);
    }
}
