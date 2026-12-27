using System.Text.Json;

namespace OldPlayer.Core.Library;

public sealed record BackupSettings(
    string? Skin = null, string? Viz = null, string? Language = null,
    bool? EqEnabled = null, double? EqPreamp = null, double[]? EqGains = null,
    string? ReplayGain = null, double? ReplayGainPreampDb = null, double? CrossfadeSeconds = null,
    double? PlaybackSpeed = null, bool? OnlineLyrics = null, bool? OnlineCovers = null,
    int? LyricOffsetMs = null, bool? Shuffle = null, string? Repeat = null, bool? WheelClicks = null,
    bool? VizLowRes = null, bool? ShowReading = null, bool? ShowTranslation = null, bool? SmartMix = null,
    double? PitchSemitones = null, int? FadeMs = null, bool? SmartCrossfade = null, bool? SkipSilence = null, double? VolumeLimit = null,
    string? RememberPlaces = null, bool? FollowCursor = null, string? Effects = null, string? SoundPresets = null,
    double? LyricScale = null, bool? LyricCentered = null, double? LyricSpacing = null, bool? LyricBlur = null, bool? LyricGlow = null,
    string? MeterMode = null, bool? WaveformSeek = null, string? WmpLayout = null,
    bool? CoverColor = null, string? CustomFont = null, bool? DarkMode = null, bool? LowSpecMode = null,
    string? SongMenu = null, string? HeadsetButtons = null)
{
    // Read the earlier names only when no current value was supplied to the constructor.
    public bool? LyricRoman { init => ShowReading ??= value; }
    public bool? LyricTranslation { init => ShowTranslation ??= value; }
}

public sealed record BackupTrackRef(string Uri, long CueStartMs, string FileName, string Title, string Artist, string Album, long DurationMs)
{
    public static BackupTrackRef From(Track t)
    {
        var norm = t.Uri.Replace('\\', '/');
        var file = norm[(norm.LastIndexOf('/') + 1)..];
        return new BackupTrackRef(t.Uri, t.CueStartMs, file, t.Title, t.Artist, t.Album, t.DurationMs);
    }
}

public sealed record BackupTrackMeta(BackupTrackRef Ref, int Rating, int PlayCount, long? LastPlayedAt, int LyricOffsetMs,
    long? FirstPlayedAt = null, int SkipCount = 0, long ResumeMs = 0, List<BackupBookmark>? Bookmarks = null,
    string? OwnLyrics = null, long? OwnLyricsAt = null)
{
    /// <summary>Null for a song there is nothing to remember about.</summary>
    public static BackupTrackMeta? From(Track t, IEnumerable<Bookmark> marks, (string Text, long SavedAt)? lyrics)
    {
        var kept = marks.Select(b => new BackupBookmark(b.PositionMs, b.Name, b.CreatedAt)).ToList();
        if (t.Rating == 0 && t.PlayCount == 0 && t.LastPlayedAt is null && t.LyricOffsetMs == 0 && t.SkipCount == 0 && t.ResumeMs == 0 && kept.Count == 0 && lyrics is null) return null;
        return new BackupTrackMeta(BackupTrackRef.From(t), t.Rating, t.PlayCount, t.LastPlayedAt, t.LyricOffsetMs, t.FirstPlayedAt, t.SkipCount, t.ResumeMs, kept.Count > 0 ? kept : null, lyrics?.Text, lyrics?.SavedAt);
    }

    public static List<BackupTrackMeta> AllOf(LibraryDb db, IEnumerable<Track> tracks)
    {
        var marks = db.Bookmarks().ToLookup(b => b.TrackId);
        var lyrics = db.AllOwnLyrics();
        return [.. tracks.Select(t => From(t, marks[t.Id], lyrics.TryGetValue(t.Id, out var own) ? own : null)).OfType<BackupTrackMeta>()];
    }
}
public sealed record BackupBookmark(long PositionMs, string Name, long CreatedAt);
public sealed record BackupPlaylist(string Name, long CreatedAt, List<BackupTrackRef> Items, string? Folder = null);
public sealed record BackupSmartPlaylist(string Name, string RulesJson, long CreatedAt, string? Folder = null);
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
        var tracks = BackupTrackMeta.AllOf(db, all);
        var (playlists, smart) = Lists(db);
        var history = db.AllHistory()
            .Where(h => byId.ContainsKey(h.TrackId))
            .Select(h => new BackupHistory(BackupTrackRef.From(byId[h.TrackId]), h.PlayedAt, h.ListenedMs))
            .ToList();
        return JsonSerializer.Serialize(new BackupData(FormatName, CurrentVersion, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), settings, tracks, playlists, smart, history), Json);
    }

    internal static (List<BackupPlaylist>, List<BackupSmartPlaylist>) Lists(LibraryDb db)
    {
        var folders = db.PlaylistFolders().ToDictionary(f => f.Id, f => f.Name);
        string? In(long? id) => id is { } f ? folders.GetValueOrDefault(f) : null;
        return (db.Playlists().Select(p => new BackupPlaylist(p.Name, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), db.PlaylistTracks(p.Id).Select(BackupTrackRef.From).ToList(), In(p.FolderId))).ToList(),
            db.SmartPlaylists().Select(s => new BackupSmartPlaylist(s.Name, s.RulesJson, s.CreatedAt, In(s.FolderId))).ToList());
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
            db.RestoreTrackMeta(t.Id, m.Rating, m.PlayCount, m.LastPlayedAt, m.LyricOffsetMs, m.FirstPlayedAt, m.SkipCount, m.ResumeMs);
            foreach (var b in m.Bookmarks ?? []) db.AddBookmark(t.Id, b.PositionMs, b.Name, b.CreatedAt);
            if (m.OwnLyrics is { Length: > 0 } lyrics) db.SetOwnLyrics(t.Id, lyrics, m.OwnLyricsAt ?? 0);
            tracksMatched++;
        }

        var folders = db.PlaylistFolders().ToDictionary(f => f.Name, f => f.Id, StringComparer.OrdinalIgnoreCase);
        void PutInFolder(long id, bool isSmart, string? folder)
        {
            if (string.IsNullOrEmpty(folder)) return;
            if (!folders.TryGetValue(folder, out var to)) folders[folder] = to = db.CreatePlaylistFolder(folder);
            db.MovePlaylist(id, isSmart, to);
        }

        var existingPlaylists = db.Playlists().ToDictionary(p => p.Name, p => db.PlaylistTracks(p.Id).Select(t => t.Id).ToList(), StringComparer.OrdinalIgnoreCase);
        var playlistsRestored = 0;
        foreach (var p in data.Playlists)
        {
            var ids = p.Items.Select(Resolve).Where(t => t != null).Select(t => t!.Id).ToList();
            if (existingPlaylists.TryGetValue(p.Name, out var cur) && cur.SequenceEqual(ids)) continue;
            var id = db.CreatePlaylist(p.Name);
            if (ids.Count > 0) db.SetPlaylist(id, ids);
            PutInFolder(id, false, p.Folder);
            existingPlaylists[p.Name] = ids;
            playlistsRestored++;
        }

        var existingSmart = db.SmartPlaylists().Select(s => (s.Name.ToLowerInvariant(), s.RulesJson)).ToHashSet();
        var smartRestored = 0;
        foreach (var s in data.SmartPlaylists)
        {
            if (!existingSmart.Add((s.Name.ToLowerInvariant(), s.RulesJson))) continue;
            PutInFolder(db.CreateSmartPlaylist(s.Name, s.RulesJson, s.CreatedAt), true, s.Folder);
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
