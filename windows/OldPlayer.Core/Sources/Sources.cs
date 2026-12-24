using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using OldPlayer.Core.Library;

namespace OldPlayer.Core.Sources;

public enum SourceKind { WebDav, Subsonic, Smb }

/// <summary>Saved connection. The password is encrypted for the current Windows user and never stored in clear.</summary>
public sealed record SourceConfig(string Id, SourceKind Kind, string Name, string Address, string User, string ProtectedPassword)
{
    public static string Protect(string password) => Convert.ToBase64String(
        ProtectedData.Protect(Encoding.UTF8.GetBytes(password), "OldPlayer"u8.ToArray(), DataProtectionScope.CurrentUser));

    public string Password() => ProtectedPassword.Length == 0 ? "" : Encoding.UTF8.GetString(
        ProtectedData.Unprotect(Convert.FromBase64String(ProtectedPassword), "OldPlayer"u8.ToArray(), DataProtectionScope.CurrentUser));
}

public sealed record RemoteEntry(string Path, string Name, bool IsFolder, long Size, long ModifiedAt);

public interface IMediaSource : IDisposable
{
    string Id { get; }
    /// <summary>Throws with a readable message when the address or login is wrong.</summary>
    Task TestAsync(CancellationToken cancel);
    /// <summary>Everything playable, as library rows.</summary>
    IAsyncEnumerable<Track> EnumerateAsync(CancellationToken cancel);
    /// <summary>A seekable stream; the decoder reads it exactly like a local file.</summary>
    Stream Open(string path);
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
        _ => throw new ArgumentException("SMB 共享在 Windows 上按 \\\\服务器\\共享 作为普通文件夹添加"),
    };
}

/// <summary>
/// Seekable view of an HTTP resource. Reads 512 KB blocks by range request and keeps them on disk, so seeking back
/// or replaying costs nothing.
/// </summary>
public sealed class HttpRangeStream : Stream
{
    private const int Block = 512 * 1024;
    private readonly HttpClient _http;
    private readonly Func<HttpRequestMessage> _request;
    private readonly string _file;
    private readonly FileStream _cache;
    private readonly HashSet<long> _have;
    private long _position;

    public HttpRangeStream(HttpClient http, Func<HttpRequestMessage> request, string cacheKey, string cacheFolder)
    {
        (_http, _request) = (http, request);
        Directory.CreateDirectory(cacheFolder);
        _file = Path.Combine(cacheFolder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cacheKey)))[..32]);
        _cache = new FileStream(_file + ".dat", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        _have = File.Exists(_file + ".map") ? [.. File.ReadAllLines(_file + ".map").Select(long.Parse)] : [];

        using var probe = _request();
        probe.Headers.Range = new RangeHeaderValue(0, 0);
        using var response = _http.Send(probe, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.Length is { } total)
            Length = total;
        else
        {
            // The server ignores ranges, so take the whole file once and serve seeks from disk.
            using var body = response.Content.ReadAsStream();
            _cache.SetLength(0);
            body.CopyTo(_cache);
            Length = _cache.Length;
            for (long b = 0; b * Block < Length; b++) _have.Add(b);
            SaveMap();
        }
        if (_cache.Length > 0 && _cache.Length != Length && _have.Count > 0 && _cache.Length > Length) _have.Clear(); // changed on the server
        File.SetLastAccessTimeUtc(_file + ".dat", DateTime.UtcNow);
    }

    public override long Length { get; }
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Position { get => _position; set => _position = value; }

    public override int Read(Span<byte> buffer)
    {
        if (_position >= Length || buffer.Length == 0) return 0;
        var block = _position / Block;
        if (!_have.Contains(block)) Fetch(block);
        var n = (int)Math.Min(buffer.Length, Math.Min((block + 1) * Block, Length) - _position);
        _cache.Position = _position;
        n = _cache.Read(buffer[..n]);
        _position += n;
        return n;
    }

    private void Fetch(long block)
    {
        var from = block * Block;
        var to = Math.Min(Length, from + Block) - 1;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var request = _request();
                request.Headers.Range = new RangeHeaderValue(from, to);
                using var response = _http.Send(request, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();
                using var body = response.Content.ReadAsStream();
                var data = new byte[to - from + 1];
                body.ReadExactly(data);
                _cache.Position = from;
                _cache.Write(data);
                _cache.Flush();
                _have.Add(block);
                return;
            }
            catch (Exception e) when (attempt < 4 && e is HttpRequestException or IOException) { Thread.Sleep(300 * attempt); }
        }
    }

    private void SaveMap() => File.WriteAllLines(_file + ".map", _have.Select(b => b.ToString(CultureInfo.InvariantCulture)));

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override long Seek(long offset, SeekOrigin origin) => _position = origin switch
    {
        SeekOrigin.Begin => offset, SeekOrigin.Current => _position + offset, _ => Length + offset,
    };
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cache.Dispose();
            try { SaveMap(); } catch (IOException) { }
        }
        base.Dispose(disposing);
    }

    /// <summary>Deletes the least recently used files until the folder fits.</summary>
    public static void Trim(string folder, long maxBytes)
    {
        if (!Directory.Exists(folder)) return;
        var files = new DirectoryInfo(folder).GetFiles("*.dat").OrderByDescending(f => f.LastAccessTimeUtc).ToList();
        long total = 0;
        foreach (var f in files)
        {
            total += f.Length;
            if (total <= maxBytes) continue;
            try
            {
                f.Delete();
                File.Delete(Path.ChangeExtension(f.FullName, ".map"));
            }
            catch (IOException) { /* playing right now */ }
        }
    }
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
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new UnauthorizedAccessException("用户名或密码不正确，或没有访问权限");
        response.EnsureSuccessStatusCode();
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

    public async IAsyncEnumerable<Track> EnumerateAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
    {
        var folders = new Queue<string>([""]);
        var seen = new HashSet<string>();
        while (folders.TryDequeue(out var folder))
        {
            if (!seen.Add(folder)) continue;
            foreach (var e in await ListAsync(folder, cancel))
            {
                if (e.IsFolder) { folders.Enqueue(e.Path); continue; }
                if (!AudioFiles.IsAudio(e.Name)) continue;
                yield return ReadTags(e);
            }
        }
    }

    /// <summary>Reads tags through range requests, so only a few hundred KB per song is fetched.</summary>
    private Track ReadTags(RemoteEntry e)
    {
        var track = new Track
        {
            Uri = SourceUri.Make(Id, e.Path), Title = Path.GetFileNameWithoutExtension(e.Name),
            Album = Path.GetFileName(Path.GetDirectoryName(e.Path)) ?? "", Size = e.Size, ModifiedAt = e.ModifiedAt,
            Codec = Path.GetExtension(e.Name).TrimStart('.').ToUpperInvariant(),
        };
        try
        {
            using var file = TagLib.File.Create(new StreamFile(e.Name, Open(e.Path)));
            var t = file.Tag;
            return track with
            {
                Title = string.IsNullOrWhiteSpace(t.Title) ? track.Title : t.Title.Trim(),
                Artist = string.Join(" / ", t.Performers), Album = string.IsNullOrWhiteSpace(t.Album) ? track.Album : t.Album.Trim(),
                AlbumArtist = string.Join(" / ", t.AlbumArtists), Genre = string.Join(" / ", t.Genres),
                Year = (int)t.Year, TrackNo = (int)t.Track, DiscNo = (int)t.Disc,
                DurationMs = (long)file.Properties.Duration.TotalMilliseconds, SampleRate = file.Properties.AudioSampleRate,
                BitDepth = file.Properties.BitsPerSample, Channels = file.Properties.AudioChannels, BitRate = file.Properties.AudioBitrate,
            };
        }
        catch (Exception) { return track; } // still playable by name
    }

    public Stream Open(string path) => new HttpRangeStream(_http, () => new HttpRequestMessage(HttpMethod.Get, Url(path)), $"{_root}{path}", _cache);

    public Task<byte[]?> CoverAsync(string path, CancellationToken cancel) => Task.Run(() =>
    {
        try
        {
            using var file = TagLib.File.Create(new StreamFile(Path.GetFileName(path), Open(path)), TagLib.ReadStyle.None);
            return file.Tag.Pictures.FirstOrDefault()?.Data.Data;
        }
        catch (Exception) { return null; }
    }, cancel);

    public async Task<string?> LyricsAsync(string path, CancellationToken cancel)
    {
        using var response = await _http.GetAsync(Url(Path.ChangeExtension(path, ".lrc").Replace('\\', '/')), cancel);
        return response.IsSuccessStatusCode ? TextFile.Decode(await response.Content.ReadAsByteArrayAsync(cancel)) : null;
    }

    public void Dispose() => _http.Dispose();

    private sealed class StreamFile(string name, Stream stream) : TagLib.File.IFileAbstraction
    {
        public string Name => name;
        public Stream ReadStream => stream;
        public Stream WriteStream => throw new NotSupportedException();
        public void CloseStream(Stream s) => s.Dispose();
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
        using var json = JsonDocument.Parse(await _http.GetStringAsync(Url(method, args), cancel));
        var r = json.RootElement.GetProperty("subsonic-response").Clone();
        if (r.GetProperty("status").GetString() == "ok") return r;
        var message = r.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m) ? m.GetString() : null;
        throw new InvalidOperationException($"服务器返回错误：{message ?? "未知"}");
    }

    public Task TestAsync(CancellationToken cancel) => CallAsync("ping", cancel);

    public async IAsyncEnumerable<Track> EnumerateAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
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
                foreach (var s in songs.EnumerateArray()) yield return ToTrack(s, Text(detail.GetProperty("album"), "artist"));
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
    public Stream Open(string path) => new HttpRangeStream(_http,
        () => new HttpRequestMessage(HttpMethod.Get, Url("download", ("id", SongId(path)))), $"{_root}{path}", _cache);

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
        catch (Exception e) when (e is InvalidOperationException or KeyNotFoundException or HttpRequestException or JsonException) { return null; }

        static string Stamp(long ms) => $"{ms / 60000:00}:{ms / 1000 % 60:00}.{ms % 1000:000}";
    }

    public void Dispose() => _http.Dispose();
}
