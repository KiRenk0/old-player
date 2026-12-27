using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OldPlayer.Core.Library;

namespace OldPlayer.Core.Sources;

/// <summary>Shared parsers and media sources for Jellyfin, Emby, FTP, and SFTP.</summary>
public static class ExtraSourceParsers
{
    public static List<Track> ParseJellyfinItems(string json, string sourceId, string? serverBase = null)
    {
        var tracks = new List<Track>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("Items", out var items) || items.ValueKind != JsonValueKind.Array)
            return tracks;
        foreach (var el in items.EnumerateArray())
        {
            var id = el.TryGetProperty("Id", out var idEl) ? idEl.GetString() : null;
            if (string.IsNullOrEmpty(id)) continue;
            var title = el.TryGetProperty("Name", out var nEl) ? nEl.GetString() ?? "" : "";
            var artist = "";
            if (el.TryGetProperty("Artists", out var arts) && arts.ValueKind == JsonValueKind.Array)
                artist = string.Join(", ", arts.EnumerateArray().Select(a => a.GetString()).Where(s => !string.IsNullOrEmpty(s)));
            var albumArtist = el.TryGetProperty("AlbumArtist", out var aaEl) ? aaEl.GetString() ?? artist : artist;
            var album = el.TryGetProperty("Album", out var alEl) ? alEl.GetString() ?? "" : "";
            var trackNo = el.TryGetProperty("IndexNumber", out var idxEl) && idxEl.TryGetInt32(out var tn) ? tn : 0;
            var discNo = el.TryGetProperty("ParentIndexNumber", out var dEl) && dEl.TryGetInt32(out var dn) ? dn : 0;
            var year = el.TryGetProperty("ProductionYear", out var yEl) && yEl.TryGetInt32(out var yr) ? yr : 0;
            var ticks = el.TryGetProperty("RunTimeTicks", out var tEl) && tEl.TryGetInt64(out var tk) ? tk : 0;
            var codec = el.TryGetProperty("Container", out var cEl) ? (cEl.GetString() ?? "").ToUpperInvariant() : "";
            tracks.Add(new Track
            {
                Uri = SourceUri.Make(sourceId, $"item/{id}"),
                Title = title, Artist = artist, AlbumArtist = albumArtist, Album = album,
                TrackNo = trackNo, DiscNo = discNo, Year = year,
                DurationMs = ticks / 10_000,
                Codec = codec,
            });
        }
        return tracks;
    }

    public static List<RemoteEntry> ParseFtpUnixList(string text)
    {
        var result = new List<RemoteEntry>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length < 10) continue;
            var isDir = line[0] == 'd';
            if (line[0] is not ('d' or '-')) continue;
            var m = Regex.Match(line, @"^[d-]\S+\s+\d+\s+\S+\s+\S+\s+(\d+)\s+\w+\s+\d+\s+[\d:]+\s+(.+)$");
            if (!m.Success) continue;
            var name = m.Groups[2].Value.Trim();
            if (name is "." or "..") continue;
            var size = isDir ? 0 : long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            result.Add(new RemoteEntry(name, name, isDir, size, 0));
        }
        return result;
    }

    public static List<RemoteEntry> ParseFtpMlsd(string text)
    {
        var result = new List<RemoteEntry>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim('\r', '\n');
            var sp = line.IndexOf(' ');
            if (sp <= 0) continue;
            var facts = line[..sp];
            var name = line[(sp + 1)..].Trim();
            if (name is "." or ".." or "") continue;
            var isDir = false;
            long size = 0;
            foreach (var part in facts.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = part.IndexOf('=');
                if (eq <= 0) continue;
                var k = part[..eq].ToLowerInvariant();
                var v = part[(eq + 1)..];
                if (k == "type") isDir = v.Equals("dir", StringComparison.OrdinalIgnoreCase);
                else if (k == "size") _ = long.TryParse(v, out size);
            }
            if (isDir) size = 0;
            result.Add(new RemoteEntry(name, name, isDir, size, 0));
        }
        return result;
    }
}

/// <summary>Jellyfin and Emby music library source using API token auth and range streaming.</summary>
public sealed class JellyfinSource : IMediaSource
{
    private readonly SourceConfig _config;
    private readonly HttpClient _http;
    private readonly string _root;
    private readonly string _cache;
    public string Id => _config.Id;

    public JellyfinSource(SourceConfig config, string cacheFolder)
    {
        _config = config;
        _cache = cacheFolder;
        _root = config.Address.TrimEnd('/');
        _http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(30) };
        var token = config.Password();
        if (!string.IsNullOrEmpty(token))
        {
            _http.DefaultRequestHeaders.TryAddWithoutValidation("X-Emby-Token", token);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", $"MediaBrowser Client=\"OldPlayer\", Device=\"Windows\", DeviceId=\"{config.Id}\", Version=\"1.14\", Token=\"{token}\"");
        }
    }

    public async Task TestAsync(CancellationToken cancel)
    {
        using var resp = await _http.GetAsync($"{_root}/System/Info/Public", cancel);
        Http.Check(resp);
    }

    public async IAsyncEnumerable<(string Uri, Track? Fresh)> EnumerateAsync(IReadOnlyDictionary<string, (long Size, long Modified)> known,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
    {
        var url = $"{_root}/Items?IncludeItemTypes=Audio&Recursive=true&Fields=Artists,AlbumArtist,Album,ProductionYear,RunTimeTicks,Container&Limit=5000";
        using var resp = await _http.GetAsync(url, cancel);
        Http.Check(resp);
        var json = await resp.Content.ReadAsStringAsync(cancel);
        foreach (var t in ExtraSourceParsers.ParseJellyfinItems(json, Id, _root))
            yield return (t.Uri, t);
    }

    public Stream Open(string path, CancellationToken cancel = default)
    {
        var itemId = path.StartsWith("item/", StringComparison.Ordinal) ? path[5..] : path;
        var token = Uri.EscapeDataString(_config.Password());
        var url = $"{_root}/Audio/{Uri.EscapeDataString(itemId)}/stream?static=true&api_key={token}";
        return new HttpRangeStream(_http, () => new HttpRequestMessage(HttpMethod.Get, url), $"{Id}-{itemId}", _cache, 4, cancel);
    }

    public async Task<byte[]?> CoverAsync(string path, CancellationToken cancel)
    {
        var itemId = path.StartsWith("item/", StringComparison.Ordinal) ? path[5..] : path;
        try
        {
            using var resp = await _http.GetAsync($"{_root}/Items/{Uri.EscapeDataString(itemId)}/Images/Primary?maxWidth=600", cancel);
            return resp.IsSuccessStatusCode ? await resp.Content.ReadAsByteArrayAsync(cancel) : null;
        }
        catch (HttpRequestException) { return null; }
    }

    public Task<string?> LyricsAsync(string path, CancellationToken cancel) => Task.FromResult<string?>(null);
    public void Dispose() => _http.Dispose();
}

/// <summary>Minimal pure-BCL passive FTP media source (LIST/MLSD, SIZE, REST+RETR).</summary>
public sealed class FtpSource : IMediaSource
{
    private readonly SourceConfig _config;
    private readonly Uri _root;
    public string Id => _config.Id;

    public FtpSource(SourceConfig config)
    {
        _config = config;
        _root = new Uri(config.Address.TrimEnd('/') + "/");
    }

    public async Task TestAsync(CancellationToken cancel)
    {
        using var client = await ConnectAsync(cancel);
        _ = await ReadReplyAsync(client.Reader, cancel);
        await SendCmdAsync(client.Writer, "QUIT", cancel);
    }

    public async IAsyncEnumerable<(string Uri, Track? Fresh)> EnumerateAsync(IReadOnlyDictionary<string, (long Size, long Modified)> known,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
    {
        var queue = new Queue<string>([_root.AbsolutePath.TrimEnd('/')]);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (queue.TryDequeue(out var dir))
        {
            if (!seen.Add(dir)) continue;
            var entries = await ListDirAsync(dir, cancel);
            foreach (var e in entries)
            {
                var full = $"{dir.TrimEnd('/')}/{e.Name}";
                if (e.IsFolder) { if (!e.Name.StartsWith('.')) queue.Enqueue(full); continue; }
                if (!AudioFiles.IsAudio(e.Name)) continue;
                var uri = SourceUri.Make(Id, full);
                if (known.TryGetValue(uri, out var k) && k.Size == e.Size) { yield return (uri, null); continue; }
                yield return (uri, new Track { Uri = uri, Title = Path.GetFileNameWithoutExtension(e.Name), Codec = Path.GetExtension(e.Name).TrimStart('.').ToUpperInvariant(), Size = e.Size });
            }
        }
    }

    public Stream Open(string path, CancellationToken cancel = default)
    {
        var data = DownloadBytesAsync(path, cancel).GetAwaiter().GetResult();
        return new MemoryStream(data, writable: false);
    }

    public Task<byte[]?> CoverAsync(string path, CancellationToken cancel) => Task.FromResult<byte[]?>(null);
    public Task<string?> LyricsAsync(string path, CancellationToken cancel) => Task.FromResult<string?>(null);
    public void Dispose() { }

    private async Task<List<RemoteEntry>> ListDirAsync(string dir, CancellationToken cancel)
    {
        using var conn = await ConnectAsync(cancel);
        using var data = await OpenPasvAsync(conn.Writer, conn.Reader, cancel);
        await SendCmdAsync(conn.Writer, $"LIST {dir}", cancel);
        _ = await ReadReplyAsync(conn.Reader, cancel);
        using var dr = new StreamReader(data.GetStream(), Encoding.UTF8);
        var text = await dr.ReadToEndAsync(cancel);
        _ = await ReadReplyAsync(conn.Reader, cancel);
        return ExtraSourceParsers.ParseFtpUnixList(text);
    }

    private async Task<byte[]> DownloadBytesAsync(string path, CancellationToken cancel)
    {
        using var conn = await ConnectAsync(cancel);
        using var data = await OpenPasvAsync(conn.Writer, conn.Reader, cancel);
        await SendCmdAsync(conn.Writer, $"RETR {path}", cancel);
        _ = await ReadReplyAsync(conn.Reader, cancel);
        using var ms = new MemoryStream();
        await data.GetStream().CopyToAsync(ms, cancel);
        _ = await ReadReplyAsync(conn.Reader, cancel);
        return ms.ToArray();
    }

    private sealed record FtpConn(TcpClient Tcp, StreamReader Reader, StreamWriter Writer) : IDisposable
    {
        public void Dispose() { Writer.Dispose(); Reader.Dispose(); Tcp.Dispose(); }
    }

    private async Task<FtpConn> ConnectAsync(CancellationToken cancel)
    {
        var port = _root.Port > 0 ? _root.Port : 21;
        var tcp = new TcpClient();
        await tcp.ConnectAsync(_root.Host, port, cancel);
        var reader = new StreamReader(tcp.GetStream(), Encoding.UTF8, leaveOpen: true);
        var writer = new StreamWriter(tcp.GetStream(), new UTF8Encoding(false), leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
        _ = await ReadReplyAsync(reader, cancel);
        var user = string.IsNullOrEmpty(_config.User) ? "anonymous" : _config.User;
        await SendCmdAsync(writer, $"USER {user}", cancel);
        var r = await ReadReplyAsync(reader, cancel);
        if (r.StartsWith("331", StringComparison.Ordinal))
        {
            await SendCmdAsync(writer, $"PASS {_config.Password()}", cancel);
            r = await ReadReplyAsync(reader, cancel);
        }
        if (!r.StartsWith("230", StringComparison.Ordinal))
            throw new UnauthorizedAccessException(Tr("FTP 登录失败", "FTP login failed"));
        await SendCmdAsync(writer, "TYPE I", cancel);
        _ = await ReadReplyAsync(reader, cancel);
        return new FtpConn(tcp, reader, writer);
    }

    private static async Task<TcpClient> OpenPasvAsync(StreamWriter writer, StreamReader reader, CancellationToken cancel)
    {
        await SendCmdAsync(writer, "PASV", cancel);
        var reply = await ReadReplyAsync(reader, cancel);
        var m = Regex.Match(reply, @"\((\d+),(\d+),(\d+),(\d+),(\d+),(\d+)\)");
        if (!m.Success) throw new IOException(Tr("FTP 被动模式响应无效", "Invalid FTP PASV response"));
        var ip = $"{m.Groups[1].Value}.{m.Groups[2].Value}.{m.Groups[3].Value}.{m.Groups[4].Value}";
        var port = int.Parse(m.Groups[5].Value) * 256 + int.Parse(m.Groups[6].Value);
        var data = new TcpClient();
        await data.ConnectAsync(ip, port, cancel);
        return data;
    }

    private static Task SendCmdAsync(StreamWriter w, string cmd, CancellationToken cancel) => w.WriteLineAsync(cmd.AsMemory(), cancel);

    private static async Task<string> ReadReplyAsync(StreamReader r, CancellationToken cancel)
    {
        var line = await r.ReadLineAsync(cancel) ?? throw new IOException(Tr("FTP 连接已断开", "FTP connection closed"));
        if (line.Length >= 4 && line[3] == '-')
        {
            var code = line[..3];
            while (true)
            {
                var next = await r.ReadLineAsync(cancel);
                if (next is null) break;
                if (next.StartsWith(code + " ", StringComparison.Ordinal)) return next;
            }
        }
        return line;
    }
}

/// <summary>SFTP connection placeholder that verifies TCP + SSH-2.0 banner without bundling native SSH libs.</summary>
public sealed class SftpSource(SourceConfig config) : IMediaSource
{
    public string Id => config.Id;

    public async Task TestAsync(CancellationToken cancel)
    {
        var u = new Uri(config.Address.Contains("://", StringComparison.Ordinal) ? config.Address : $"sftp://{config.Address}");
        var port = u.Port > 0 ? u.Port : 22;
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(u.Host, port, cancel);
        using var r = new StreamReader(tcp.GetStream(), Encoding.ASCII);
        var banner = await r.ReadLineAsync(cancel);
        if (banner is null || !banner.StartsWith("SSH-2.0-", StringComparison.Ordinal))
            throw new IOException(Tr("目标端口不是 SSH/SFTP 服务", "Target port did not return an SSH-2.0 banner"));
    }

    public async IAsyncEnumerable<(string Uri, Track? Fresh)> EnumerateAsync(IReadOnlyDictionary<string, (long Size, long Modified)> known,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
    {
        await Task.CompletedTask;
        yield break;
    }

    public Stream Open(string path, CancellationToken cancel = default) =>
        throw new NotSupportedException(Tr("当前版本仅校验 SFTP SSH-2.0 握手，请使用 WebDAV/Jellyfin/FTP 或系统挂载盘符", "This build validates SSH-2.0 handshakes only; use WebDAV/Jellyfin/FTP or a mounted network drive for playback"));
    public Task<byte[]?> CoverAsync(string path, CancellationToken cancel) => Task.FromResult<byte[]?>(null);
    public Task<string?> LyricsAsync(string path, CancellationToken cancel) => Task.FromResult<string?>(null);
    public void Dispose() { }
}
