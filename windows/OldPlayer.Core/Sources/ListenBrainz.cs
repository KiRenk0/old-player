using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OldPlayer.Core.Library;

namespace OldPlayer.Core.Sources;

public sealed record ListenBrainzConfig(bool Enabled = false, string Username = "", string ProtectedToken = "")
{
    public static string Protect(string token) => string.IsNullOrEmpty(token) ? "" :
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), "OldPlayerLB"u8.ToArray(), DataProtectionScope.CurrentUser));

    public string Token()
    {
        if (string.IsNullOrEmpty(ProtectedToken)) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(ProtectedToken), "OldPlayerLB"u8.ToArray(), DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException) { return ""; }
    }
}

public sealed record PendingListen(string Artist, string Title, string Album, long DurationMs, long ListenedAtSec);

/// <summary>Built-in ListenBrainz client (strictly off by default) with offline retry queue.</summary>
public sealed class ListenBrainzClient(string apiBase = "https://api.listenbrainz.org") : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly string _base = apiBase.TrimEnd('/');

    public static string BuildPayloadJson(string listenType, Track track, long listenedAtSec = 0) =>
        BuildPayloadJson(listenType, track.DisplayArtist, track.DisplayTitle, track.DisplayAlbum, track.DurationMs, listenedAtSec);

    public static string BuildPayloadJson(string listenType, string artist, string title, string album, long durationMs, long listenedAtSec = 0)
    {
        var meta = new Dictionary<string, object>
        {
            ["artist_name"] = artist,
            ["track_name"] = title,
            ["release_name"] = album,
            ["additional_info"] = new Dictionary<string, object> { ["duration_ms"] = durationMs },
        };
        var item = listenType == "single"
            ? new Dictionary<string, object> { ["listened_at"] = listenedAtSec, ["track_metadata"] = meta }
            : new Dictionary<string, object> { ["track_metadata"] = meta };
        return JsonSerializer.Serialize(new { listen_type = listenType, payload = new[] { item } });
    }

    public async Task SubmitAsync(string token, string payloadJson, CancellationToken cancel)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{_base}/1/submit-listens")
        {
            Content = new StringContent(payloadJson, Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Token", token);
        using var resp = await _http.SendAsync(req, cancel);
        Http.Check(resp);
    }

    public async Task<(int Submitted, List<PendingListen> Remaining)> FlushQueueAsync(string token, List<PendingListen> queue, CancellationToken cancel)
    {
        var submitted = 0;
        var remaining = new List<PendingListen>();
        foreach (var item in queue)
        {
            if (cancel.IsCancellationRequested) { remaining.Add(item); continue; }
            try
            {
                await SubmitAsync(token, BuildPayloadJson("single", item.Artist, item.Title, item.Album, item.DurationMs, item.ListenedAtSec), cancel);
                submitted++;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { remaining.Add(item); }
        }
        return (submitted, remaining);
    }

    public void Dispose() => _http.Dispose();
}
