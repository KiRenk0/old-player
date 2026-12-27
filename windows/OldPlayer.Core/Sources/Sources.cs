using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;

namespace OldPlayer.Core.Sources;

public enum SourceKind { WebDav, Subsonic, Smb, Jellyfin, Emby, Ftp, Sftp }

/// <summary>Saved connection. The password is encrypted for the current Windows user and never stored in clear.</summary>
public sealed record SourceConfig(string Id, SourceKind Kind, string Name, string Address, string User, string ProtectedPassword)
{
    public override string ToString() => Name; // never the password, not even encrypted

    public static string Protect(string password) => Convert.ToBase64String(
        ProtectedData.Protect(Encoding.UTF8.GetBytes(password), "OldPlayer"u8.ToArray(), DataProtectionScope.CurrentUser));

    /// <summary>Empty when another Windows user or computer has encrypted it.</summary>
    public static string Unprotect(string text)
    {
        if (text.Length == 0) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(text), "OldPlayer"u8.ToArray(), DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException) { return ""; }
    }

    public string Password() => ProtectedPassword.Length == 0 ? "" : Encoding.UTF8.GetString(
        ProtectedData.Unprotect(Convert.FromBase64String(ProtectedPassword), "OldPlayer"u8.ToArray(), DataProtectionScope.CurrentUser));
}

public sealed record RemoteEntry(string Path, string Name, bool IsFolder, long Size, long ModifiedAt);

public interface IMediaSource : IDisposable
{
    string Id { get; }
    /// <summary>Throws with a readable message when the address or login is wrong.</summary>
    Task TestAsync(CancellationToken cancel);
    /// <summary>Everything playable. Files that match <paramref name="known"/> (size and time by uri) come without a track.</summary>
    IAsyncEnumerable<(string Uri, Track? Fresh)> EnumerateAsync(IReadOnlyDictionary<string, (long Size, long Modified)> known, CancellationToken cancel);
    /// <summary>A seekable stream for playing; the decoder reads it exactly like a local file.</summary>
    Stream Open(string path, CancellationToken cancel = default);
    Task<byte[]?> CoverAsync(string path, CancellationToken cancel);
    Task<string?> LyricsAsync(string path, CancellationToken cancel);
}

public static class SourceUri
{
    public static string Make(string sourceId, string path) => $"src://{sourceId}/{path.TrimStart('/')}";

    public static (string SourceId, string Path) Parse(string uri)
    {
        var rest = uri["src://".Length..];
        var slash = rest.IndexOf('/');
        return (rest[..slash], rest[(slash + 1)..]);
    }
}

public static class SourceFactory
{
    public static IMediaSource Create(SourceConfig config, string cacheFolder) => config.Kind switch
    {
        SourceKind.WebDav => new WebDavSource(config, cacheFolder),
        SourceKind.Subsonic => new SubsonicSource(config, cacheFolder),
        SourceKind.Jellyfin or SourceKind.Emby => new JellyfinSource(config, cacheFolder),
        SourceKind.Ftp => new FtpSource(config),
        SourceKind.Sftp => new SftpSource(config),
        _ => throw new ArgumentException(Tr("SMB 共享在 Windows 上按 \\\\服务器\\共享 作为普通文件夹添加", "On Windows, add SMB shares as normal folders: \\\\server\\share")),
    };
}

public sealed class WebDavSource : IMediaSource
{
    private static readonly XNamespace Dav = "DAV:";
    private readonly HttpClient _http;
    private readonly Uri _root;
    private readonly string _cache;
    public string Id { get; }

    public WebDavSource(SourceConfig config, string cacheFolder)
    {
        Id = config.Id;
        _cache = cacheFolder;
        _root = new Uri(config.Address.TrimEnd('/') + "/");
        _http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(30) };
        if (config.User.Length > 0)
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{config.User}:{config.Password()}")));
    }

    private Uri Url(string path) => new(_root, string.Join('/', path.Split('/').Select(Uri.EscapeDataString)));

    public async Task<List<RemoteEntry>> ListAsync(string path, CancellationToken cancel)
    {
        var url = path.Length == 0 ? _root : Url(path.TrimEnd('/') + "/");
        using var request = new HttpRequestMessage(new HttpMethod("PROPFIND"), url)
        {
            Content = new StringContent(
                "<?xml version=\"1.0\"?><propfind xmlns=\"DAV:\"><prop><resourcetype/><getcontentlength/><getlastmodified/></prop></propfind>",
                Encoding.UTF8, "application/xml"),
        };
        request.Headers.Add("Depth", "1");
        using var response = await _http.SendAsync(request, cancel);
        Http.Check(response);
        if (response.StatusCode != HttpStatusCode.MultiStatus) throw new NotSupportedException(Tr("这个地址不提供 WebDAV 服务", "This address does not offer WebDAV"));
        var xml = XDocument.Parse(await response.Content.ReadAsStringAsync(cancel));

        var result = new List<RemoteEntry>();
        var rootPath = Uri.UnescapeDataString(_root.AbsolutePath);
        foreach (var item in xml.Descendants(Dav + "response"))
        {
            var href = new Uri(_root, item.Element(Dav + "href")!.Value);
            var full = Uri.UnescapeDataString(href.AbsolutePath);
            if (!full.StartsWith(rootPath, StringComparison.Ordinal)) continue;
            var relative = full[rootPath.Length..].Trim('/');
            if (relative == path.Trim('/')) continue; // the folder itself
            var folder = item.Descendants(Dav + "collection").Any();
            _ = long.TryParse(item.Descendants(Dav + "getcontentlength").FirstOrDefault()?.Value, out var size);
            _ = DateTimeOffset.TryParse(item.Descendants(Dav + "getlastmodified").FirstOrDefault()?.Value,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var modified);
            result.Add(new RemoteEntry(relative, relative[(relative.LastIndexOf('/') + 1)..], folder, size, modified.ToUnixTimeMilliseconds()));
        }
        return result;
    }

    public Task TestAsync(CancellationToken cancel) => ListAsync("", cancel);

    public async IAsyncEnumerable<(string Uri, Track? Fresh)> EnumerateAsync(IReadOnlyDictionary<string, (long Size, long Modified)> known,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
    {
        var folders = new Queue<string>([""]);
        var seen = new HashSet<string>();
        while (folders.TryDequeue(out var folder))
        {
            if (!seen.Add(folder) || folder.Count(c => c == '/') > 30) continue; // links may form a circle
            List<RemoteEntry> entries;
            try { entries = await ListAsync(folder, cancel); }
            catch (UnauthorizedAccessException) when (folder.Length > 0) { continue; } // a private folder inside an open one
            var fresh = new List<RemoteEntry>();
            foreach (var e in entries)
            {
                if (e.IsFolder) { folders.Enqueue(e.Path); continue; }
                if (!AudioFiles.IsAudio(e.Name)) continue;
                var uri = SourceUri.Make(Id, e.Path);
                if (known.TryGetValue(uri, out var k) && k == (e.Size, e.ModifiedAt)) yield return (uri, null);
                else fresh.Add(e);
            }
            foreach (var few in fresh.Chunk(4))
                foreach (var t in await Task.WhenAll(few.Select(e => Task.Run(() => ReadTags(e, cancel), cancel))))
                    yield return (t.Uri, t);
        }
    }

    /// <summary>Reads tags through range requests, so only part of each song is fetched.</summary>
    private Track ReadTags(RemoteEntry e, CancellationToken cancel)
    {
        var folder = e.Path.Contains('/') ? e.Path[..e.Path.LastIndexOf('/')] : "";
        var track = new Track
        {
            Uri = SourceUri.Make(Id, e.Path), Title = Path.GetFileNameWithoutExtension(e.Name), Size = e.Size, ModifiedAt = e.ModifiedAt,
            Album = folder[(folder.LastIndexOf('/') + 1)..], Codec = Path.GetExtension(e.Name).TrimStart('.').ToUpperInvariant(),
        };
        try
        {
            var input = Peek(e.Path, cancel);
            using var file = new StreamFile(e.Name, input);
            return TagService.Fill(track, file, () => new FFmpegDecoder(file.ReadStream, e.Name));
        }
        catch (DecoderException) { return track; }
        // Playable by name for now. No size and time means the next scan tries again.
        catch (Exception x) when (x is IOException or HttpRequestException or UnauthorizedAccessException) { return track with { Size = 0, ModifiedAt = 0 }; }
    }

    private HttpRequestMessage Get(string path) => new(HttpMethod.Get, Url(path));
    private HttpRangeStream Peek(string path, CancellationToken cancel) => new(_http, () => Get(path), "", null, 0, cancel);

    public Stream Open(string path, CancellationToken cancel = default) => new HttpRangeStream(_http, () => Get(path), $"{_root}{path}", _cache, 4, cancel);

    private HttpRangeStream OpenForTags(string path, CancellationToken cancel) => new(_http, () => Get(path), $"{_root}{path}", _cache, 0, cancel);

    public async Task<byte[]?> CoverAsync(string path, CancellationToken cancel)
    {
        var inside = await Task.Run(() =>
        {
            using var file = new StreamFile(Path.GetFileName(path), OpenForTags(path, cancel));
            return TagService.CoverIn(file);
        }, cancel);
        if (inside != null) return inside;
        foreach (var name in new[] { "cover.jpg", "folder.jpg", "cover.png" })
            if (await FetchAsync(path[..(path.LastIndexOf('/') + 1)] + name, cancel) is { } beside) return beside;
        return null;
    }

    public async Task<string?> LyricsAsync(string path, CancellationToken cancel)
    {
        foreach (var ext in new[] { ".lrc", ".ttml" })
            if (await FetchAsync(Path.ChangeExtension(path, ext), cancel) is { } beside) return TextFile.Decode(beside);
        return await Task.Run(() =>
        {
            using var file = new StreamFile(Path.GetFileName(path), OpenForTags(path, cancel));
            return TagService.LyricsIn(file);
        }, cancel);
    }

    private async Task<byte[]?> FetchAsync(string path, CancellationToken cancel)
    {
        using var response = await _http.SendAsync(Get(path), cancel);
        return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(cancel) : null;
    }

    public void Dispose() => _http.Dispose();

    /// <summary>TagLib closes and reopens its file many times; the stream stays open until the end.</summary>
    private sealed class StreamFile(string name, Stream stream) : TagLib.File.IFileAbstraction, IDisposable
    {
        public string Name => name;
        public Stream ReadStream { get { stream.Position = 0; return stream; } }
        public Stream WriteStream => throw new NotSupportedException();
        public void CloseStream(Stream s) { }
        public void Dispose() => stream.Dispose();
    }
}

/// <summary>Subsonic API, which Navidrome, Airsonic, Gonic and others also speak.</summary>
public sealed class SubsonicSource : IMediaSource
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly SourceConfig _config;
    private readonly string _root, _cache;
    public string Id => _config.Id;

    public SubsonicSource(SourceConfig config, string cacheFolder) =>
        (_config, _root, _cache) = (config, config.Address.TrimEnd('/') + "/rest/", cacheFolder);

    /// <summary>Token login: the password itself never goes over the wire.</summary>
    private string Url(string method, params (string, string)[] args)
    {
        var salt = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var token = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(_config.Password() + salt)));
        var url = new StringBuilder($"{_root}{method}.view?u={Uri.EscapeDataString(_config.User)}&t={token}&s={salt}&v=1.16.1&c=player&f=json");
        foreach (var (k, v) in args) url.Append('&').Append(k).Append('=').Append(Uri.EscapeDataString(v));
        return url.ToString();
    }

    private async Task<JsonElement> CallAsync(string method, CancellationToken cancel, params (string, string)[] args)
    {
        using var response = await _http.GetAsync(Url(method, args), cancel);
        Http.Check(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        var r = json.RootElement.GetProperty("subsonic-response").Clone();
        if (r.GetProperty("status").GetString() == "ok") return r;
        var message = r.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m) ? m.GetString() : null;
        message ??= Tr("未知", "unknown");
        throw new InvalidOperationException(Tr($"服务器返回错误：{message}", $"The server returned an error: {message}"));
    }

    public Task TestAsync(CancellationToken cancel) => CallAsync("ping", cancel);

    public async IAsyncEnumerable<(string Uri, Track? Fresh)> EnumerateAsync(IReadOnlyDictionary<string, (long Size, long Modified)> known,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
    {
        const int page = 500;
        for (var offset = 0; ; offset += page)
        {
            var r = await CallAsync("getAlbumList2", cancel, ("type", "alphabeticalByName"), ("size", $"{page}"), ("offset", $"{offset}"));
            if (!r.GetProperty("albumList2").TryGetProperty("album", out var albums)) yield break;
            foreach (var album in albums.EnumerateArray())
            {
                var detail = await CallAsync("getAlbum", cancel, ("id", album.GetProperty("id").GetString()!));
                if (!detail.GetProperty("album").TryGetProperty("song", out var songs)) continue;
                foreach (var s in songs.EnumerateArray())
                {
                    var t = ToTrack(s, Text(detail.GetProperty("album"), "artist"));
                    yield return (t.Uri, t);
                }
            }
            if (albums.GetArrayLength() < page) yield break;
        }
    }

    private Track ToTrack(JsonElement s, string albumArtist) => new()
    {
        // The suffix travels in the path so format detection keeps working.
        Uri = SourceUri.Make(Id, $"{Text(s, "id")}.{Text(s, "suffix")}"),
        Title = Text(s, "title"), Artist = Text(s, "artist"), Album = Text(s, "album"), AlbumArtist = albumArtist,
        Genre = Text(s, "genre"), Year = Number(s, "year"), TrackNo = Number(s, "track"), DiscNo = Number(s, "discNumber"),
        DurationMs = Number(s, "duration") * 1000L, Codec = Text(s, "suffix").ToUpperInvariant(), BitRate = Number(s, "bitRate"),
        SampleRate = Number(s, "samplingRate"), BitDepth = Number(s, "bitDepth"), Channels = Number(s, "channelCount"),
        Size = s.TryGetProperty("size", out var size) ? size.GetInt64() : 0,
    };

    private static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.ToString() : "";
    private static int Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;
    private static string SongId(string path) => path[..path.LastIndexOf('.')];

    /// <summary>"download" returns the original file; "stream" might transcode it.</summary>
    public Stream Open(string path, CancellationToken cancel = default) => new HttpRangeStream(_http,
        () => new HttpRequestMessage(HttpMethod.Get, Url("download", ("id", SongId(path)))), $"{_root}{path}", _cache, 4, cancel);

    public async Task<byte[]?> CoverAsync(string path, CancellationToken cancel)
    {
        using var r = await _http.GetAsync(Url("getCoverArt", ("id", SongId(path)), ("size", "1000")), cancel);
        return r.IsSuccessStatusCode && r.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.Ordinal) == true
            ? await r.Content.ReadAsByteArrayAsync(cancel) : null;
    }

    /// <summary>OpenSubsonic servers return timed lines; older ones have no such call and give nothing.</summary>
    public async Task<string?> LyricsAsync(string path, CancellationToken cancel)
    {
        try
        {
            var r = await CallAsync("getLyricsBySongId", cancel, ("id", SongId(path)));
            var best = r.GetProperty("lyricsList").GetProperty("structuredLyrics").EnumerateArray()
                .OrderByDescending(l => l.TryGetProperty("synced", out var s) && s.GetBoolean()).First();
            var synced = best.TryGetProperty("synced", out var flag) && flag.GetBoolean();
            return string.Join('\n', best.GetProperty("line").EnumerateArray().Select(l =>
                synced ? $"[{Stamp(l.GetProperty("start").GetInt64())}]{Text(l, "value")}" : Text(l, "value")));
        }
        catch (Exception e) when (e is InvalidOperationException or KeyNotFoundException or NotSupportedException or IOException or HttpRequestException or JsonException) { return null; }

        static string Stamp(long ms) => $"{ms / 60000:00}:{ms / 1000 % 60:00}.{ms % 1000:000}";
    }

    public void Dispose() => _http.Dispose();
}
