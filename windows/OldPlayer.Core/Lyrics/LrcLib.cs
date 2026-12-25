using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OldPlayer.Core.Library;

namespace OldPlayer.Core.Lyrics;

/// <summary>Optional lookup at lrclib.net. Sends title and artist, so it stays off until the user turns it on. LrcLib.kt does the same.</summary>
public static class LrcLib
{
    private static readonly HttpClient Http = Create();

    private static HttpClient Create()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("music-player/1.0");
        return http;
    }

    public static string CachePath(string cacheFolder, Track t)
    {
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes($"{t.Artist}\n{t.Title}\n{t.DurationMs / 4000}"));
        return Path.Combine(cacheFolder, Convert.ToHexStringLower(hash));
    }

    public static Task<LyricDocument> FindAsync(Track t, CancellationToken cancel) => FindAsync(t, null, cancel);

    /// <summary>Looks in <paramref name="cacheFolder"/> first when given, and keeps whatever came from the net so a song is only ever asked about once.</summary>
    public static async Task<LyricDocument> FindAsync(Track t, string? cacheFolder, CancellationToken cancel,
        Func<Track, CancellationToken, Task<string?>>? fetch = null)
    {
        if (t.Title.Length == 0 || t.Artist.Length == 0) return LyricDocument.Empty;
        string? kept = cacheFolder != null ? CachePath(cacheFolder, t) : null;
        if (kept != null && File.Exists(kept))
        {
            try
            {
                var cached = await File.ReadAllTextAsync(kept, cancel);
                return cached.Length > 0 ? LyricParser.Parse(cached) : LyricDocument.Empty;
            }
            catch (IOException) { }
        }
        var text = await (fetch ?? FetchAsync)(t, cancel);
        if (string.IsNullOrWhiteSpace(text)) return LyricDocument.Empty;
        if (kept != null)
        {
            try
            {
                Directory.CreateDirectory(cacheFolder!);
                var tmp = kept + ".tmp";
                await File.WriteAllTextAsync(tmp, text, cancel);
                File.Move(tmp, kept, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return LyricParser.Parse(text);
    }

    private static async Task<string?> FetchAsync(Track t, CancellationToken cancel)
    {
        try
        {
            var url = $"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(t.Title)}&artist_name={Uri.EscapeDataString(t.Artist)}";
            using var json = JsonDocument.Parse(await Http.GetStringAsync(url, cancel));
            // Same song in another version has other timings, so only accept a close length.
            var best = json.RootElement.EnumerateArray()
                .Where(e => Math.Abs(e.GetProperty("duration").GetDouble() - t.DurationMs / 1000.0) < 4)
                .Select(e => (Synced: e.GetProperty("syncedLyrics").GetString(), Plain: e.GetProperty("plainLyrics").GetString()))
                .OrderByDescending(e => e.Synced != null).FirstOrDefault();
            return best.Synced ?? best.Plain;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            return null;
        }
    }
}
