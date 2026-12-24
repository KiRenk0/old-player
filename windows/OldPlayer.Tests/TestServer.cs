using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OldPlayer.Core.Library;

namespace OldPlayer.Tests;

/// <summary>Serves a folder over WebDAV (/dav/) and as a small Subsonic server (/rest/). Local connections only.</summary>
public sealed class TestServer : IDisposable
{
    public const string User = "听众", Password = "p@ss:词";
    private readonly HttpListener _http = new();
    private readonly string _folder;
    private readonly CancellationTokenSource _closing = new();
    private readonly List<string> _songs;

    public ConcurrentQueue<string> Requests { get; } = new();
    public long BytesSent;
    public bool IgnoreRanges { get; set; }
    /// <summary>Accepts song requests but never answers them.</summary>
    public volatile bool Stall;
    /// <summary>The next so many song requests end in the middle.</summary>
    public int Breaks;
    public string Address { get; }

    public TestServer(string folder, int port = 0)
    {
        _folder = Path.GetFullPath(folder);
        _songs = [.. Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories).Where(AudioFiles.IsAudio).Order(StringComparer.Ordinal)];
        if (port == 0)
        {
            using var free = new TcpListener(IPAddress.Loopback, 0);
            free.Start();
            port = ((IPEndPoint)free.LocalEndpoint).Port;
        }
        Address = $"http://localhost:{port}";
        _http.Prefixes.Add(Address + "/");
        _http.Start();
        _ = Task.Run(async () =>
        {
            while (_http.IsListening)
            {
                HttpListenerContext c;
                try { c = await _http.GetContextAsync(); }
                catch (Exception) { return; }
                _ = Task.Run(async () =>
                {
                    try { await AnswerAsync(c); }
                    catch (Exception e) when (e is HttpListenerException or IOException or OperationCanceledException or ObjectDisposedException) { c.Response.Abort(); }
                });
            }
        });
    }

    private async Task AnswerAsync(HttpListenerContext c)
    {
        var path = Uri.UnescapeDataString(c.Request.RawUrl!.Split('?')[0]);
        Requests.Enqueue($"{c.Request.HttpMethod} {path}");
        if (path.StartsWith("/dav/", StringComparison.Ordinal)) await DavAsync(c, path["/dav/".Length..].TrimEnd('/'));
        else if (path.StartsWith("/rest/", StringComparison.Ordinal)) await RestAsync(c, path["/rest/".Length..].Replace(".view", ""));
        else { c.Response.StatusCode = 404; c.Response.Close(); }
    }

    private async Task DavAsync(HttpListenerContext c, string relative)
    {
        var login = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{User}:{Password}"));
        if (c.Request.Headers["Authorization"] != login) { c.Response.StatusCode = 401; c.Response.Close(); return; }
        var full = Path.GetFullPath(Path.Combine(_folder, relative));
        if (!full.StartsWith(_folder, StringComparison.Ordinal) || !Path.Exists(full)) { c.Response.StatusCode = 404; c.Response.Close(); return; }
        if (c.Request.HttpMethod == "GET") { await SendAsync(c, full); return; }
        if (c.Request.HttpMethod != "PROPFIND") { c.Response.StatusCode = 405; c.Response.Close(); return; }

        var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?><D:multistatus xmlns:D=\"DAV:\">");
        foreach (var item in Directory.EnumerateFileSystemEntries(full).Prepend(full))
        {
            var folder = Directory.Exists(item);
            var href = "/dav/" + string.Join('/', Path.GetRelativePath(_folder, item).Split('\\').Where(p => p != ".").Select(Uri.EscapeDataString)) + (folder ? "/" : "");
            xml.Append($"<D:response><D:href>{href.Replace("//", "/")}</D:href><D:propstat><D:prop>");
            xml.Append(folder ? "<D:resourcetype><D:collection/></D:resourcetype>" : $"<D:resourcetype/><D:getcontentlength>{new FileInfo(item).Length}</D:getcontentlength>");
            xml.Append($"<D:getlastmodified>{File.GetLastWriteTimeUtc(item):R}</D:getlastmodified></D:prop><D:status>HTTP/1.1 200 OK</D:status></D:propstat></D:response>");
        }
        c.Response.StatusCode = 207;
        await TextAsync(c, xml.Append("</D:multistatus>").ToString(), "application/xml");
    }

    private async Task RestAsync(HttpListenerContext c, string method)
    {
        // The listener reads query text in the system's code page, so take it apart here.
        var q = c.Request.RawUrl!.Split('?')[1].Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        var token = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(Password + q["s"])));
        if (q["u"] != User || q["t"] != token)
        {
            await JsonAsync(c, new { status = "failed", error = new { code = 40, message = "Wrong username or password" } });
            return;
        }
        var albums = _songs.GroupBy(s => Path.GetFileName(Path.GetDirectoryName(s))!).ToList();
        switch (method)
        {
            case "ping": await JsonAsync(c, new { status = "ok" }); break;
            case "getAlbumList2":
                await JsonAsync(c, new
                {
                    status = "ok", albumList2 = new { album = albums.Select((a, i) => new { id = $"al-{i}", name = a.Key }).Skip(int.Parse(q["offset"])).Take(int.Parse(q["size"])) },
                });
                break;
            case "getAlbum":
                var album = albums[int.Parse(q["id"][3..])];
                await JsonAsync(c, new
                {
                    status = "ok",
                    album = new
                    {
                        artist = "群星",
                        song = album.Select((s, i) => new
                        {
                            id = $"so.{_songs.IndexOf(s)}", title = Path.GetFileNameWithoutExtension(s), artist = "歌手", album = album.Key, track = i + 1,
                            suffix = Path.GetExtension(s).TrimStart('.'), duration = 5, size = new FileInfo(s).Length,
                        }),
                    },
                });
                break;
            case "download" when int.Parse(q["id"][3..]) is var n && n < _songs.Count: await SendAsync(c, _songs[n]); break;
            case "getLyricsBySongId":
                await JsonAsync(c, new { status = "ok", lyricsList = new { structuredLyrics = new[] { new { synced = true, line = new[] { new { start = 1500, value = "第一句" }, new { start = 61020, value = "第二句" } } } } } });
                break;
            default: await JsonAsync(c, new { status = "failed", error = new { code = 70, message = "Not found" } }); break;
        }
    }

    private async Task SendAsync(HttpListenerContext c, string file)
    {
        if (Stall && AudioFiles.IsAudio(file)) await Task.Delay(Timeout.Infinite, _closing.Token);
        var info = new FileInfo(file);
        long from = 0, to = info.Length - 1;
        c.Response.Headers["ETag"] = $"\"{info.LastWriteTimeUtc.Ticks:x}\"";
        c.Response.ContentType = "application/octet-stream";
        if (!IgnoreRanges && c.Request.Headers["Range"] is { } range)
        {
            var parts = range["bytes=".Length..].Split('-');
            from = long.Parse(parts[0]);
            if (parts[1].Length > 0) to = Math.Min(to, long.Parse(parts[1]));
            c.Response.StatusCode = 206;
            c.Response.Headers["Content-Range"] = $"bytes {from}-{to}/{info.Length}";
        }
        c.Response.ContentLength64 = to - from + 1;
        await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        input.Position = from;
        var data = new byte[to - from + 1];
        await input.ReadExactlyAsync(data);
        if (AudioFiles.IsAudio(file) && Interlocked.Decrement(ref Breaks) >= 0)
        {
            await c.Response.OutputStream.WriteAsync(data.AsMemory(0, data.Length / 2));
            c.Response.Abort();
            return;
        }
        Interlocked.Add(ref BytesSent, data.Length);
        await c.Response.OutputStream.WriteAsync(data);
        c.Response.Close();
    }

    private static Task JsonAsync(HttpListenerContext c, object answer) =>
        TextAsync(c, JsonSerializer.Serialize(new Dictionary<string, object> { ["subsonic-response"] = answer }), "application/json");

    private static async Task TextAsync(HttpListenerContext c, string text, string type)
    {
        var data = Encoding.UTF8.GetBytes(text);
        c.Response.ContentType = type;
        c.Response.ContentLength64 = data.Length;
        await c.Response.OutputStream.WriteAsync(data);
        c.Response.Close();
    }

    public void Dispose()
    {
        _closing.Cancel();
        _http.Close();
    }
}
