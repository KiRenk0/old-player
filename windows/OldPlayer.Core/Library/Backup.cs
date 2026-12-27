using System.Text.Json;

namespace OldPlayer.Core.Library;

public sealed record BackupSettings(
    string? Skin = null, string? Viz = null, string? Language = null,
    bool? EqEnabled = null, double? EqPreamp = null, double[]? EqGains = null,
    string? ReplayGain = null, double? ReplayGainPreampDb = null, double? CrossfadeSeconds = null,
    double? PlaybackSpeed = null, bool? OnlineLyrics = null, bool? OnlineCovers = null,
    int? LyricOffsetMs = null, bool? Shuffle = null, string? Repeat = null, bool? WheelClicks = null,
    bool? VizLowRes = null, bool? ShowReading = null, bool? ShowTranslation = null, bool? SmartMix = null);

public sealed record BackupTrackRef(string Uri, long CueStartMs, string FileName, string Title, string Artist, string Album, long DurationMs)
{
    public static BackupTrackRef From(Track t)
    {
        var norm = t.Uri.Replace('\\', '/');
        var file = norm[(norm.LastIndexOf('/') + 1)..];
        return new BackupTrackRef(t.Uri, t.CueStartMs, file, t.Title, t.Artist, t.Album, t.DurationMs);
    }
}

public sealed record BackupTrackMeta(BackupTrackRef Ref, int Rating, int PlayCount, long? LastPlayedAt, int LyricOffsetMs);
public sealed record BackupPlaylist(string Name, long CreatedAt, List<BackupTrackRef> Items);
public sealed record BackupSmartPlaylist(string Name, string RulesJson, long CreatedAt);
public sealed record BackupHistory(BackupTrackRef Ref, long PlayedAt, long ListenedMs);

public sealed record BackupData(
    string Format, int Version, long ExportedAt, BackupSettings Settings,
    List<BackupTrackMeta> Tracks, List<BackupPlaylist> Playlists,
    List<BackupSmartPlaylist> SmartPlaylists, List<BackupHistory> History);

public sealed record BackupRestoreResult(int TracksMatched, int PlaylistsRestored, int SmartPlaylistsRestored, int HistoryAdded);

public static class Backup
{
    public const string FormatName = "oldplayer-backup";
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    public static string ExportJson(LibraryDb db, BackupSettings settings)
    {
        var all = db.AllTracks();
        var byId = all.ToDictionary(t => t.Id);
        var tracks = all
            .Where(t => t.Rating > 0 || t.PlayCount > 0 || t.LastPlayedAt != null || t.LyricOffsetMs != 0)
            .Select(t => new BackupTrackMeta(BackupTrackRef.From(t), t.Rating, t.PlayCount, t.LastPlayedAt, t.LyricOffsetMs))
            .ToList();
        var playlists = db.Playlists().Select(p => new BackupPlaylist(
            p.Name, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            db.PlaylistTracks(p.Id).Select(BackupTrackRef.From).ToList())).ToList();
        var smart = db.SmartPlaylists().Select(s => new BackupSmartPlaylist(s.Name, s.RulesJson, s.CreatedAt)).ToList();
        var history = db.AllHistory()
            .Where(h => byId.ContainsKey(h.TrackId))
            .Select(h => new BackupHistory(BackupTrackRef.From(byId[h.TrackId]), h.PlayedAt, h.ListenedMs))
            .ToList();
        return JsonSerializer.Serialize(new BackupData(FormatName, CurrentVersion, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), settings, tracks, playlists, smart, history), Json);
    }

    public static BackupData Parse(string json)
    {
        BackupData? data;
        try { data = JsonSerializer.Deserialize<BackupData>(json, Json); }
        catch (JsonException e) { throw new InvalidDataException(Tr("备份文件格式无效", "Invalid backup file format"), e); }
        if (data is null || data.Format != FormatName)
            throw new InvalidDataException(Tr("这不是 Old Player 的备份文件", "This is not an Old Player backup file"));
        if (data.Version > CurrentVersion)
            throw new InvalidDataException(Tr("备份文件版本过新，请先更新 Old Player", "This backup file is from a newer version of Old Player"));
        return data;
    }

    public static BackupRestoreResult Restore(LibraryDb db, BackupData data)
    {
        var all = db.AllTracks();
        var byUriCue = new Dictionary<(string, long), Track>();
        var byMeta = new Dictionary<string, List<Track>>(StringComparer.OrdinalIgnoreCase);
        var byFile = new Dictionary<string, List<Track>>(StringComparer.OrdinalIgnoreCase);

        foreach (var t in all)
        {
            byUriCue.TryAdd((t.Uri.Replace('\\', '/').ToLowerInvariant(), t.CueStartMs), t);
            var mk = $"{t.Title.Trim()}\u001f{t.Artist.Trim()}\u001f{t.Album.Trim()}";
            if (t.Title.Length > 0) Add(byMeta, mk, t);
            var f = t.Uri.Replace('\\', '/');
            f = f[(f.LastIndexOf('/') + 1)..];
            if (f.Length > 0) Add(byFile, f, t);
        }

        Track? Resolve(BackupTrackRef r)
        {
            if (byUriCue.TryGetValue((r.Uri.Replace('\\', '/').ToLowerInvariant(), r.CueStartMs), out var exact)) return exact;
            if (r.Title.Length > 0 && byMeta.TryGetValue($"{r.Title.Trim()}\u001f{r.Artist.Trim()}\u001f{r.Album.Trim()}", out var m))
            {
                var hit = m.FirstOrDefault(t => r.DurationMs <= 0 || Math.Abs(t.DurationMs - r.DurationMs) <= 3000);
                if (hit != null) return hit;
            }
            if (r.FileName.Length > 0 && byFile.TryGetValue(r.FileName, out var fs))
            {
                var hit = fs.FirstOrDefault(t => r.DurationMs <= 0 || Math.Abs(t.DurationMs - r.DurationMs) <= 3000);
                if (hit != null) return hit;
            }
            return null;
        }

        var tracksMatched = 0;
        foreach (var m in data.Tracks)
        {
            if (Resolve(m.Ref) is not { } t) continue;
            db.RestoreTrackMeta(t.Id, m.Rating, m.PlayCount, m.LastPlayedAt, m.LyricOffsetMs);
            tracksMatched++;
        }

        var existingPlaylists = db.Playlists().ToDictionary(p => p.Name, p => db.PlaylistTracks(p.Id).Select(t => t.Id).ToList(), StringComparer.OrdinalIgnoreCase);
        var playlistsRestored = 0;
        foreach (var p in data.Playlists)
        {
            var ids = p.Items.Select(Resolve).Where(t => t != null).Select(t => t!.Id).ToList();
            if (existingPlaylists.TryGetValue(p.Name, out var cur) && cur.SequenceEqual(ids)) continue;
            var id = db.CreatePlaylist(p.Name);
            if (ids.Count > 0) db.SetPlaylist(id, ids);
            existingPlaylists[p.Name] = ids;
            playlistsRestored++;
        }

        var existingSmart = db.SmartPlaylists().Select(s => (s.Name.ToLowerInvariant(), s.RulesJson)).ToHashSet();
        var smartRestored = 0;
        foreach (var s in data.SmartPlaylists)
        {
            if (!existingSmart.Add((s.Name.ToLowerInvariant(), s.RulesJson))) continue;
            db.CreateSmartPlaylist(s.Name, s.RulesJson, s.CreatedAt);
            smartRestored++;
        }

        var historyRows = data.History
            .Select(h => (Track: Resolve(h.Ref), h.PlayedAt, h.ListenedMs))
            .Where(x => x.Track != null)
            .Select(x => new HistoryRow(x.Track!.Id, x.PlayedAt, x.ListenedMs))
            .ToList();
        var historyAdded = db.ImportHistory(historyRows);

        return new BackupRestoreResult(tracksMatched, playlistsRestored, smartRestored, historyAdded);
    }

    private static void Add(Dictionary<string, List<Track>> map, string key, Track t)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = [];
        list.Add(t);
    }
}
