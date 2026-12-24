using System.Net.Http;
using System.Text.Json;
using OldPlayer.Core.Library;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.App.Services;

/// <summary>Optional lookup at lrclib.net. Sends title, artist, album and length, so it stays off until the user turns it on.</summary>
public static class LrcLib
{
    private static readonly HttpClient Http = Create();

    private static HttpClient Create()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("music-player/1.0");
        return http;
    }

    public static async Task<LyricDocument> FindAsync(Track t, CancellationToken cancel)
    {
        if (t.Title.Length == 0 || t.Artist.Length == 0) return LyricDocument.Empty;
        try
        {
            var url = $"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(t.Title)}&artist_name={Uri.EscapeDataString(t.Artist)}";
            using var json = JsonDocument.Parse(await Http.GetStringAsync(url, cancel));
            // Same song in another version has other timings, so only accept a close length.
            var best = json.RootElement.EnumerateArray()
                .Where(e => Math.Abs(e.GetProperty("duration").GetDouble() - t.DurationMs / 1000.0) < 4)
                .Select(e => (Synced: e.GetProperty("syncedLyrics").GetString(), Plain: e.GetProperty("plainLyrics").GetString()))
                .OrderByDescending(e => e.Synced != null).FirstOrDefault();
            return (best.Synced ?? best.Plain) is { } text ? LyricParser.Parse(text) : LyricDocument.Empty;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            return LyricDocument.Empty;
        }
    }
}
