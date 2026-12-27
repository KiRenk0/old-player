using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OldPlayer.Core.Library;

namespace OldPlayer.Core.Sources;

/// <summary>Pairing code and token gate for LAN remote control and optional library sharing.</summary>
public sealed class LanAuth
{
    private readonly HashSet<string> _tokens = [];
    public string PairCode { get; private set; }
    public bool ShareLibrary { get; set; }

    public LanAuth(string? fixedCode = null) => PairCode = fixedCode ?? RandomNumberGenerator.GetInt32(100000, 1000000).ToString();

    public string RotateCode() => PairCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();

    public string? TryPair(string? code)
    {
        if (string.IsNullOrEmpty(code) || !string.Equals(code.Trim(), PairCode, StringComparison.Ordinal)) return null;
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        lock (_tokens) _tokens.Add(token);
        return token;
    }

    public bool ValidateToken(string? token)
    {
        if (string.IsNullOrEmpty(token)) return false;
        lock (_tokens) return _tokens.Contains(token);
    }

    public void RevokeAll() { lock (_tokens) _tokens.Clear(); }

    public bool IsRouteAllowed(string path)
    {
        if (path.StartsWith("/api/library", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api/stream/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api/cover/", StringComparison.OrdinalIgnoreCase))
            return ShareLibrary;
        return true;
    }
}

public sealed record LanStatus(string Title, string Artist, string Album, bool Playing, long PositionMs, long DurationMs, float Volume);

/// <summary>Opt-in LAN-only HTTP server serving a bilingual web remote and optional shared library streaming.</summary>
public sealed class LanRemoteServer : IDisposable
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public LanAuth Auth { get; }
    private readonly Func<LanStatus> _status;
    private readonly Action<string> _control;
    private readonly Func<List<Track>> _tracks;
    private readonly Func<long, string?> _filePath;
    private HttpListener? _http;
    private CancellationTokenSource? _cts;
    public int Port { get; private set; }
    public bool IsRunning => _http?.IsListening == true;

    public LanRemoteServer(LanAuth auth, Func<LanStatus> status, Action<string> control, Func<List<Track>> tracks, Func<long, string?> filePath)
    {
        Auth = auth; _status = status; _control = control; _tracks = tracks; _filePath = filePath;
    }

    public void Start(int port = 0, bool loopbackOnly = false)
    {
        Stop();
        if (port <= 0)
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        Port = port;
        _http = new HttpListener();
        _http.Prefixes.Add(loopbackOnly ? $"http://127.0.0.1:{port}/" : $"http://+:{port}/");
        try { _http.Start(); }
        catch (HttpListenerException)
        {
            _http.Close();
            _http = new HttpListener();
            _http.Prefixes.Add($"http://127.0.0.1:{port}/");
            _http.Start();
        }
        _cts = new CancellationTokenSource();
        _ = AcceptAsync(_cts.Token);
    }

    public void Stop()
    {
        _cts?.Cancel();
        try { _http?.Stop(); _http?.Close(); } catch (ObjectDisposedException) { }
        _http = null;
    }

    private async Task AcceptAsync(CancellationToken cancel)
    {
        while (!cancel.IsCancellationRequested && _http is { IsListening: true } listener)
        {
            try
            {
                var ctx = await listener.GetContextAsync();
                _ = Task.Run(() => Handle(ctx), cancel);
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or OperationCanceledException) { break; }
        }
    }

    private void Handle(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var resp = ctx.Response;
        var path = req.Url?.AbsolutePath ?? "/";
        try
        {
            if (path == "/")
            {
                Write(resp, 200, "text/html; charset=utf-8", WebRemoteHtml);
                return;
            }
            if (path == "/api/pair")
            {
                var code = req.QueryString["code"];
                var token = Auth.TryPair(code);
                if (token is null) { WriteJson(resp, 403, new { error = Tr("配对码无效", "Invalid pairing code") }); return; }
                WriteJson(resp, 200, new { token, shareLibrary = Auth.ShareLibrary });
                return;
            }
            var tokenHdr = req.Headers["X-OldPlayer-Token"] ?? req.QueryString["token"];
            if (!Auth.ValidateToken(tokenHdr)) { WriteJson(resp, 401, new { error = Tr("需要配对令牌", "Pairing token required") }); return; }
            if (!Auth.IsRouteAllowed(path)) { WriteJson(resp, 403, new { error = Tr("曲库共享未开启", "Library sharing is turned off") }); return; }

            if (path == "/api/status") { WriteJson(resp, 200, _status()); return; }
            if (path == "/api/control")
            {
                var cmd = req.QueryString["cmd"] ?? "";
                _control(cmd);
                WriteJson(resp, 200, new { ok = true, status = _status() });
                return;
            }
            if (path == "/api/library")
            {
                var items = _tracks().Select(t => new { t.Id, title = t.DisplayTitle, artist = t.DisplayArtist, album = t.DisplayAlbum, t.DurationMs, t.Codec }).ToList();
                WriteJson(resp, 200, items);
                return;
            }
            if (path.StartsWith("/api/stream/", StringComparison.OrdinalIgnoreCase) && long.TryParse(path["/api/stream/".Length..], out var id))
            {
                var file = _filePath(id);
                if (file is null || !File.Exists(file)) { resp.StatusCode = 404; resp.Close(); return; }
                ServeFile(req, resp, file);
                return;
            }
            resp.StatusCode = 404;
            resp.Close();
        }
        catch (IOException) { try { resp.Close(); } catch { } }
    }

    private static void ServeFile(HttpListenerRequest req, HttpListenerResponse resp, string file)
    {
        var fi = new FileInfo(file);
        long start = 0, end = fi.Length - 1;
        var range = req.Headers["Range"];
        resp.AddHeader("Accept-Ranges", "bytes");
        if (!string.IsNullOrEmpty(range) && range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            var parts = range[6..].Split('-');
            if (long.TryParse(parts[0], out var s)) start = Math.Clamp(s, 0, Math.Max(0, fi.Length - 1));
            if (parts.Length > 1 && long.TryParse(parts[1], out var e)) end = Math.Clamp(e, start, Math.Max(0, fi.Length - 1));
            resp.StatusCode = 206;
            resp.AddHeader("Content-Range", $"bytes {start}-{end}/{fi.Length}");
        }
        else resp.StatusCode = 200;
        var len = Math.Max(0, end - start + 1);
        resp.ContentLength64 = len;
        using var fs = File.OpenRead(file);
        fs.Position = start;
        var buf = new byte[64 * 1024];
        var left = len;
        while (left > 0)
        {
            var n = fs.Read(buf, 0, (int)Math.Min(buf.Length, left));
            if (n <= 0) break;
            resp.OutputStream.Write(buf, 0, n);
            left -= n;
        }
        resp.Close();
    }

    private static void WriteJson(HttpListenerResponse resp, int code, object data) => Write(resp, code, "application/json; charset=utf-8", JsonSerializer.Serialize(data, Json));
    private static void Write(HttpListenerResponse resp, int code, string type, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        resp.StatusCode = code;
        resp.ContentType = type;
        resp.ContentLength64 = bytes.Length;
        resp.OutputStream.Write(bytes);
        resp.Close();
    }

    public void Dispose() => Stop();

    public const string WebRemoteHtml = """
<!DOCTYPE html><html lang="zh"><head><meta charset="utf-8"/><meta name="viewport" content="width=device-width,initial-scale=1"/>
<title>Old Player Remote</title><style>body{font-family:sans-serif;background:#12151a;color:#eef2f7;margin:24px;text-align:center}
button,input{font-size:16px;padding:10px 16px;margin:6px;border-radius:6px;border:1px solid #3c4858;background:#1e242e;color:#fff}
button{cursor:pointer}.title{font-size:20px;font-weight:600;margin:14px 0 4px}.dim{color:#98a4b3;font-size:14px}</style></head>
<body><h2>Old Player 遥控 / Remote</h2><div id="pair"><input id="code" placeholder="6位配对码 / Pair code"/><button onclick="pair()">配对 / Pair</button></div>
<div id="ctrl" style="display:none"><div class="title" id="t">-</div><div class="dim" id="a">-</div>
<div><button onclick="cmd('previous')">⏮</button><button onclick="cmd('toggle')">⏯</button><button onclick="cmd('next')">⏭</button><button onclick="cmd('mute')">🔇</button></div></div>
<script>let tok=localStorage.getItem('op_tok')||'';async function pair(){const c=document.getElementById('code').value;const r=await fetch('/api/pair?code='+encodeURIComponent(c));
const d=await r.json();if(d.token){tok=d.token;localStorage.setItem('op_tok',tok);show();}else alert(d.error||'Failed');}
async function cmd(c){await fetch('/api/control?cmd='+c,{headers:{'X-OldPlayer-Token':tok}});poll();}
async function poll(){if(!tok)return;const r=await fetch('/api/status',{headers:{'X-OldPlayer-Token':tok}});if(!r.ok)return;const s=await r.json();
document.getElementById('t').textContent=s.title||'Old Player';document.getElementById('a').textContent=s.artist||'';}
function show(){document.getElementById('pair').style.display='none';document.getElementById('ctrl').style.display='block';poll();setInterval(poll,2000);}if(tok)show();</script></body></html>
""";
}

/// <summary>Client helper for controlling and browsing another Old Player on the LAN.</summary>
public sealed class LanLinkClient(string baseUrl, string? token = null) : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly string _root = baseUrl.TrimEnd('/');
    public string? Token { get; private set; } = token;

    public async Task<string> PairAsync(string code, CancellationToken cancel)
    {
        var json = await _http.GetStringAsync($"{_root}/api/pair?code={Uri.EscapeDataString(code)}", cancel);
        using var doc = JsonDocument.Parse(json);
        return Token = doc.RootElement.GetProperty("token").GetString() ?? throw new UnauthorizedAccessException(Tr("配对失败", "Pairing failed"));
    }

    public async Task ControlAsync(string cmd, CancellationToken cancel)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{_root}/api/control?cmd={Uri.EscapeDataString(cmd)}");
        req.Headers.Add("X-OldPlayer-Token", Token ?? "");
        using var resp = await _http.SendAsync(req, cancel);
        Http.Check(resp);
    }

    public void Dispose() => _http.Dispose();
}
