using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OldPlayer.Core.Library;

/// <summary>
/// Optional album cover lookup via MusicBrainz + Cover Art Archive. Sends album and artist names, so it stays off until the user turns it on.
/// </summary>
public static class OnlineCovers
{
    private const int MaxBytes = 5 * 1024 * 1024;
    private static readonly TimeSpan MissTtl = TimeSpan.FromDays(7);
    private static readonly HttpClient Http = Create();
    private static readonly SemaphoreSlim RateGate = new(1, 1);
    private static DateTimeOffset _lastQuery = DateTimeOffset.MinValue;

    private static HttpClient Create()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("OldPlayer/1.3 (https://github.com/KiRenk0/old-player)");
        return http;
    }

    public static string CacheKey(Track t)
    {
        var artist = t.AlbumArtist.Length > 0 ? t.AlbumArtist : t.Artist;
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes($"{artist.Trim().ToLowerInvariant()}\n{t.Album.Trim().ToLowerInvariant()}"));
        return Convert.ToHexStringLower(hash);
    }

    public static async Task<byte[]?> FindAsync(Track t, string? cacheFolder, CancellationToken cancel,
        Func<string, string, CancellationToken, Task<byte[]?>>? fetch = null)
    {
        if (string.IsNullOrWhiteSpace(t.Album)) return null;
        var artist = (t.AlbumArtist.Length > 0 ? t.AlbumArtist : t.Artist).Trim();
        var album = t.Album.Trim();
        var key = CacheKey(t);
        string? imgPath = cacheFolder != null ? Path.Combine(cacheFolder, key + ".jpg") : null;
        string? missPath = cacheFolder != null ? Path.Combine(cacheFolder, key + ".miss") : null;

        if (imgPath != null && File.Exists(imgPath))
        {
            try { var b = await File.ReadAllBytesAsync(imgPath, cancel); if (b.Length > 0) return b; }
            catch (IOException) { }
        }
        if (missPath != null && File.Exists(missPath) && DateTime.UtcNow - File.GetLastWriteTimeUtc(missPath) < MissTtl)
            return null;

        var data = await (fetch ?? FetchFromNetworkAsync)(artist, album, cancel);
        if (cacheFolder != null)
        {
            try
            {
                Directory.CreateDirectory(cacheFolder);
                if (data is { Length: > 0 })
                {
                    var tmp = imgPath! + ".tmp";
                    await File.WriteAllBytesAsync(tmp, data, cancel);
                    File.Move(tmp, imgPath!, true);
                    if (File.Exists(missPath!)) File.Delete(missPath!);
                }
                else await File.WriteAllTextAsync(missPath!, "", cancel);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return data is { Length: > 0 } ? data : null;
    }

    internal static string? ParseMbid(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("release-groups", out var list) || list.ValueKind != JsonValueKind.Array) return null;
            foreach (var item in list.EnumerateArray())
                if (item.TryGetProperty("id", out var id) && id.GetString() is { Length: > 0 } mbid)
                    return mbid;
        }
        catch (JsonException) { }
        return null;
    }

    private static async Task<byte[]?> FetchFromNetworkAsync(string artist, string album, CancellationToken cancel)
    {
        try
        {
            var query = artist.Length > 0 ? $"releasegroup:\"{EscapeQuery(album)}\" AND artist:\"{EscapeQuery(artist)}\"" : $"releasegroup:\"{EscapeQuery(album)}\"";
            var mbJson = await AskMusicBrainz($"release-group/?query={Uri.EscapeDataString(query)}&fmt=json&limit=3", cancel);

            var mbid = ParseMbid(mbJson);
            if (mbid is null) return null;

            return await Front($"release-group/{mbid}/front-500", cancel);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>One question a second, whoever asks: that is what MusicBrainz wants.</summary>
    internal static async Task<string> AskMusicBrainz(string path, CancellationToken cancel)
    {
        await RateGate.WaitAsync(cancel);
        try
        {
            var wait = TimeSpan.FromMilliseconds(1100) - (DateTimeOffset.UtcNow - _lastQuery);
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancel);
            _lastQuery = DateTimeOffset.UtcNow;
            return await Http.GetStringAsync("https://musicbrainz.org/ws/2/" + path, cancel);
        }
        finally { RateGate.Release(); }
    }

    /// <summary>A picture from the Cover Art Archive; null when it has none.</summary>
    internal static async Task<byte[]?> Front(string path, CancellationToken cancel)
    {
        using var resp = await Http.GetAsync("https://coverartarchive.org/" + path, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentLength is > MaxBytes) return null;
        var bytes = await resp.Content.ReadAsByteArrayAsync(cancel);
        return bytes.Length is > 0 and <= MaxBytes ? bytes : null;
    }

    internal static string EscapeQuery(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
