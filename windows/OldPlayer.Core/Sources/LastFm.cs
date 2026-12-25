using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OldPlayer.Core.Library;

namespace OldPlayer.Core.Sources;

public sealed record LastFmConfig(
    bool Enabled,
    bool NowPlaying,
    string ApiKey,
    string ApiSecret,
    string Username,
    string SessionKey)
{
    public bool HasReadCredentials => ApiKey.Length > 0 && Username.Length > 0;
    public bool HasWriteCredentials => Enabled && ApiKey.Length > 0 && ApiSecret.Length > 0 && SessionKey.Length > 0;
    public override string ToString() => $"LastFmConfig(Enabled={Enabled}, Username={Username})";
}

public sealed record LastFmScrobble(string Artist, string Track, string Album, long TimestampSec, int DurationSec, int TrackNo);

public sealed record LastFmRecentTrack(string Artist, string Track, string Album, long PlayedAtSec, bool NowPlaying);

public sealed record LastFmStats(
    string User,
    long TotalScrobbles,
    string Period,
    IReadOnlyList<PlayStat> TopArtists,
    IReadOnlyList<PlayStat> TopTracks,
    IReadOnlyList<PlayStat> TopAlbums,
    IReadOnlyList<LastFmRecentTrack> RecentTracks,
    long FetchedAtMs);

public sealed record LastFmFlushResult(int Submitted, int Remaining, string? Error);

public sealed class LastFmException(int code, string message) : IOException(message)
{
    public int Code { get; } = code;
    public bool IsAuthError => Code is 4 or 9 or 10 or 26;
}

/// <summary>Last.fm API 2.0 client. Disabled by default until configured and turned on by the user.</summary>
public sealed class LastFmClient
{
    public const string DefaultBaseUrl = "https://ws.audioscrobbler.com/2.0/";
    private readonly HttpClient _http;
    private readonly string _baseUrl;

    public LastFmClient(HttpClient? http = null, string baseUrl = DefaultBaseUrl)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _baseUrl = baseUrl;
    }

    public static string Sign(IDictionary<string, string> parameters, string apiSecret)
    {
        var sb = new StringBuilder();
        foreach (var kv in parameters
                     .Where(kv => kv.Key is not ("format" or "callback"))
                     .OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            sb.Append(kv.Key).Append(kv.Value);
        }
        sb.Append(apiSecret);
        return Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    public async Task<(string SessionKey, string Username)> AuthenticateAsync(
        string apiKey, string apiSecret, string username, string password, CancellationToken cancel = default)
    {
        var p = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["method"] = "auth.getMobileSession",
            ["api_key"] = apiKey,
            ["username"] = username,
            ["password"] = password,
        };
        using var doc = await PostSignedAsync(p, apiSecret, cancel);
        var session = doc.RootElement.GetProperty("session");
        return (session.GetProperty("key").GetString() ?? "", session.GetProperty("name").GetString() ?? username);
    }

    public async Task UpdateNowPlayingAsync(LastFmConfig config, Track track, CancellationToken cancel = default)
    {
        if (!config.HasWriteCredentials || !config.NowPlaying) return;
        if (string.IsNullOrWhiteSpace(track.Artist) || string.IsNullOrWhiteSpace(track.Title)) return;
        var p = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["method"] = "track.updateNowPlaying",
            ["api_key"] = config.ApiKey,
            ["sk"] = config.SessionKey,
            ["artist"] = track.Artist,
            ["track"] = track.Title,
        };
        if (track.Album.Length > 0) p["album"] = track.Album;
        if (track.DurationMs > 0) p["duration"] = (track.DurationMs / 1000).ToString();
        if (track.TrackNo > 0) p["trackNumber"] = track.TrackNo.ToString();
        using var _ = await PostSignedAsync(p, config.ApiSecret, cancel);
    }

    public async Task<int> ScrobbleBatchAsync(LastFmConfig config, IReadOnlyList<LastFmScrobble> batch, CancellationToken cancel = default)
    {
        if (batch.Count == 0) return 0;
        var count = Math.Min(50, batch.Count);
        var p = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["method"] = "track.scrobble",
            ["api_key"] = config.ApiKey,
            ["sk"] = config.SessionKey,
        };
        for (var i = 0; i < count; i++)
        {
            var s = batch[i];
            p[$"artist[{i}]"] = s.Artist;
            p[$"track[{i}]"] = s.Track;
            p[$"timestamp[{i}]"] = s.TimestampSec.ToString();
            if (s.Album.Length > 0) p[$"album[{i}]"] = s.Album;
            if (s.DurationSec > 0) p[$"duration[{i}]"] = s.DurationSec.ToString();
            if (s.TrackNo > 0) p[$"trackNumber[{i}]"] = s.TrackNo.ToString();
        }
        using var _ = await PostSignedAsync(p, config.ApiSecret, cancel);
        return count;
    }

    public async Task<LastFmStats> FetchStatsAsync(string apiKey, string username, string period = "1month", int limit = 10, CancellationToken cancel = default)
    {
        var userDoc = await GetAsync(new() { ["method"] = "user.getInfo", ["user"] = username, ["api_key"] = apiKey }, cancel);
        var artistsDoc = await GetAsync(new() { ["method"] = "user.getTopArtists", ["user"] = username, ["period"] = period, ["limit"] = limit.ToString(), ["api_key"] = apiKey }, cancel);
        var tracksDoc = await GetAsync(new() { ["method"] = "user.getTopTracks", ["user"] = username, ["period"] = period, ["limit"] = limit.ToString(), ["api_key"] = apiKey }, cancel);
        var albumsDoc = await GetAsync(new() { ["method"] = "user.getTopAlbums", ["user"] = username, ["period"] = period, ["limit"] = limit.ToString(), ["api_key"] = apiKey }, cancel);
        var recentDoc = await GetAsync(new() { ["method"] = "user.getRecentTracks", ["user"] = username, ["limit"] = limit.ToString(), ["api_key"] = apiKey }, cancel);

        using (userDoc) using (artistsDoc) using (tracksDoc) using (albumsDoc) using (recentDoc)
        {
            var userObj = userDoc.RootElement.TryGetProperty("user", out var u) ? u : default;
            var name = userObj.ValueKind == JsonValueKind.Object ? ReadString(userObj, "name") : username;
            var total = userObj.ValueKind == JsonValueKind.Object ? ReadLong(userObj, "playcount") : 0;

            var topArtists = ParseRanked(artistsDoc.RootElement, "topartists", "artist", includeArtist: false);
            var topTracks = ParseRanked(tracksDoc.RootElement, "toptracks", "track", includeArtist: true);
            var topAlbums = ParseRanked(albumsDoc.RootElement, "topalbums", "album", includeArtist: true);
            var recent = ParseRecent(recentDoc.RootElement);

            return new LastFmStats(name.Length > 0 ? name : username, total, period, topArtists, topTracks, topAlbums, recent, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }
    }

    private async Task<JsonDocument> PostSignedAsync(Dictionary<string, string> p, string apiSecret, CancellationToken cancel)
    {
        p["api_sig"] = Sign(p, apiSecret);
        p["format"] = "json";
        using var req = new HttpRequestMessage(HttpMethod.Post, _baseUrl) { Content = new FormUrlEncodedContent(p) };
        using var resp = await _http.SendAsync(req, cancel);
        var body = await resp.Content.ReadAsStringAsync(cancel);
        var doc = ParseAndCheck(body, (int)resp.StatusCode);
        return doc;
    }

    private async Task<JsonDocument> GetAsync(Dictionary<string, string> p, CancellationToken cancel)
    {
        p["format"] = "json";
        var query = string.Join('&', p.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
        var sep = _baseUrl.Contains('?') ? "&" : "?";
        using var resp = await _http.GetAsync(_baseUrl + sep + query, cancel);
        var body = await resp.Content.ReadAsStringAsync(cancel);
        return ParseAndCheck(body, (int)resp.StatusCode);
    }

    private static JsonDocument ParseAndCheck(string body, int status)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(body); }
        catch (JsonException e) { throw new IOException($"Last.fm HTTP {status}: invalid JSON", e); }

        if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var err))
        {
            var code = err.ValueKind == JsonValueKind.Number ? err.GetInt32() : int.TryParse(err.GetString(), out var c) ? c : status;
            var msg = doc.RootElement.TryGetProperty("message", out var m) ? m.GetString() ?? $"Last.fm error {code}" : $"Last.fm error {code}";
            doc.Dispose();
            throw new LastFmException(code, msg);
        }
        if (status is < 200 or >= 300)
        {
            doc.Dispose();
            throw new IOException($"Last.fm HTTP {status}");
        }
        return doc;
    }

    private static IReadOnlyList<PlayStat> ParseRanked(JsonElement root, string container, string itemKey, bool includeArtist)
    {
        if (!root.TryGetProperty(container, out var box) || !box.TryGetProperty(itemKey, out var node)) return [];
        var list = new List<PlayStat>();
        foreach (var item in EnumerateOneOrMany(node))
        {
            var title = ReadString(item, "name");
            if (title.Length == 0) continue;
            var label = title;
            if (includeArtist)
            {
                var artist = ReadArtist(item);
                if (artist.Length > 0) label = $"{artist} - {title}";
            }
            var plays = (int)Math.Clamp(ReadLong(item, "playcount"), 0, int.MaxValue);
            var durationMs = ReadLong(item, "duration") * 1000L;
            list.Add(new PlayStat(label, plays, durationMs * plays));
        }
        return list;
    }

    private static IReadOnlyList<LastFmRecentTrack> ParseRecent(JsonElement root)
    {
        if (!root.TryGetProperty("recenttracks", out var box) || !box.TryGetProperty("track", out var node)) return [];
        var list = new List<LastFmRecentTrack>();
        foreach (var item in EnumerateOneOrMany(node))
        {
            var title = ReadString(item, "name");
            if (title.Length == 0) continue;
            var artist = ReadArtist(item);
            var album = ReadTextObject(item, "album");
            var nowPlaying = item.TryGetProperty("@attr", out var attr) && attr.ValueKind == JsonValueKind.Object
                             && attr.TryGetProperty("nowplaying", out var np) && (np.ValueKind == JsonValueKind.True || np.GetString() == "true");
            long playedAt = 0;
            if (item.TryGetProperty("date", out var d) && d.ValueKind == JsonValueKind.Object)
                playedAt = ReadLong(d, "uts");
            list.Add(new LastFmRecentTrack(artist, title, album, playedAt, nowPlaying));
        }
        return list;
    }

    private static IEnumerable<JsonElement> EnumerateOneOrMany(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in node.EnumerateArray())
                if (e.ValueKind == JsonValueKind.Object) yield return e;
        }
        else if (node.ValueKind == JsonValueKind.Object)
        {
            yield return node;
        }
    }

    private static string ReadString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString() : "";

    private static string ReadTextObject(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var v)) return "";
        if (v.ValueKind == JsonValueKind.String) return v.GetString() ?? "";
        if (v.ValueKind == JsonValueKind.Object) return ReadString(v, "#text");
        return "";
    }

    private static string ReadArtist(JsonElement obj)
    {
        if (!obj.TryGetProperty("artist", out var v)) return "";
        if (v.ValueKind == JsonValueKind.String) return v.GetString() ?? "";
        if (v.ValueKind == JsonValueKind.Object)
        {
            var name = ReadString(v, "name");
            return name.Length > 0 ? name : ReadString(v, "#text");
        }
        return "";
    }

    private static long ReadLong(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n)) return n;
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out var s)) return s;
        return 0;
    }
}

/// <summary>Persistent offline queue + batching scrobbler for Last.fm (max 1000 pending items).</summary>
public sealed class LastFmScrobbler
{
    public const int MaxQueue = 1000;
    private const int BatchSize = 50;
    private readonly string _queueFile;
    private readonly LastFmClient _client;
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _flushLock = new(1, 1);

    public LastFmScrobbler(string queueFile, LastFmClient? client = null)
    {
        _queueFile = queueFile;
        _client = client ?? new LastFmClient();
    }

    public int PendingCount => LoadQueue().Count;

    public List<LastFmScrobble> LoadQueue()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_queueFile)) return [];
                return JsonSerializer.Deserialize<List<LastFmScrobble>>(File.ReadAllText(_queueFile)) ?? [];
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                return [];
            }
        }
    }

    private void SaveQueue(List<LastFmScrobble> queue)
    {
        lock (_gate)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(_queueFile));
            if (dir != null) Directory.CreateDirectory(dir);
            var trimmed = queue.Count > MaxQueue ? queue.Skip(queue.Count - MaxQueue).ToList() : queue;
            var tmp = _queueFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(trimmed));
            File.Move(tmp, _queueFile, true);
        }
    }

    public async Task OnTrackStartedAsync(LastFmConfig config, Track track, CancellationToken cancel = default)
    {
        if (!config.HasWriteCredentials || !config.NowPlaying) return;
        try { await _client.UpdateNowPlayingAsync(config, track, cancel); }
        catch (Exception e) { ErrorLog.Write("lastfm", e.Message, e); }
    }

    public async Task<LastFmFlushResult> EnqueueAndFlushAsync(LastFmConfig config, Track track, long startedAtMs, CancellationToken cancel = default)
    {
        if (!config.Enabled) return new LastFmFlushResult(0, PendingCount, null);
        if (string.IsNullOrWhiteSpace(track.Artist) || string.IsNullOrWhiteSpace(track.Title))
            return new LastFmFlushResult(0, PendingCount, null);
        if (track.DurationMs is > 0 and < 30_000)
            return new LastFmFlushResult(0, PendingCount, null);

        var entry = new LastFmScrobble(
            track.Artist,
            track.Title,
            track.Album,
            startedAtMs / 1000,
            track.DurationMs > 0 ? (int)(track.DurationMs / 1000) : 0,
            track.TrackNo);

        lock (_gate)
        {
            var list = LoadQueue();
            list.Add(entry);
            SaveQueue(list);
        }
        return await FlushAsync(config, cancel);
    }

    public async Task<LastFmFlushResult> FlushAsync(LastFmConfig config, CancellationToken cancel = default)
    {
        if (!config.HasWriteCredentials) return new LastFmFlushResult(0, PendingCount, null);
        await _flushLock.WaitAsync(cancel);
        try
        {
            var submitted = 0;
            while (true)
            {
                var queue = LoadQueue();
                if (queue.Count == 0) return new LastFmFlushResult(submitted, 0, null);
                var batch = queue.Take(BatchSize).ToList();
                try
                {
                    var sent = await _client.ScrobbleBatchAsync(config, batch, cancel);
                    queue = LoadQueue();
                    queue.RemoveRange(0, Math.Min(sent, queue.Count));
                    SaveQueue(queue);
                    submitted += sent;
                }
                catch (LastFmException e) when (e.IsAuthError)
                {
                    ErrorLog.Write("lastfm", $"Auth error {e.Code}: {e.Message}", e);
                    return new LastFmFlushResult(submitted, LoadQueue().Count, e.Message);
                }
                catch (Exception e)
                {
                    ErrorLog.Write("lastfm", e.Message, e);
                    return new LastFmFlushResult(submitted, LoadQueue().Count, e.Message);
                }
            }
        }
        finally
        {
            _flushLock.Release();
        }
    }
}
