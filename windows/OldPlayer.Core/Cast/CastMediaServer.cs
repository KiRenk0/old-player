using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace OldPlayer.Core.Cast;

/// <summary>
/// Ephemeral LAN HTTP server with random per-session token paths and Range support for DLNA/Chromecast.
/// Uses TcpListener instead of HttpListener so non-admin Windows users never hit URLACL errors.
/// </summary>
public sealed class CastMediaServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly string _token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
    private Func<Stream>? _openStream;
    private long _length;
    private string _contentType = "application/octet-stream";

    public int Port { get; }

    public CastMediaServer()
    {
        _listener = new TcpListener(IPAddress.Any, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoop);
    }

    public string SetTrack(string fileName, long length, Func<Stream> openStream)
    {
        _openStream = openStream;
        _length = length;
        _contentType = MimeTypeFor(fileName);
        return $"http://{LocalLanIp()}:{Port}/{_token}/{Uri.EscapeDataString(fileName)}";
    }

    public static string MimeTypeFor(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".mp3" => "audio/mpeg",
        ".flac" => "audio/flac",
        ".m4a" or ".mp4" or ".aac" => "audio/mp4",
        ".ogg" or ".oga" => "audio/ogg",
        ".opus" => "audio/ogg",
        ".wav" => "audio/wav",
        ".aif" or ".aiff" => "audio/aiff",
        ".wma" => "audio/x-ms-wma",
        _ => "application/octet-stream",
    };

    public static (long Start, long End)? ParseRange(string? header, long total)
    {
        if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) || total <= 0)
            return null;
        var spec = header["bytes=".Length..].Split(',')[0].Trim();
        var dash = spec.IndexOf('-');
        if (dash < 0) return null;
        var a = spec[..dash].Trim();
        var b = spec[(dash + 1)..].Trim();
        if (a.Length == 0 && long.TryParse(b, out var suffix) && suffix > 0)
            return (Math.Max(0, total - suffix), total - 1);
        if (!long.TryParse(a, out var start) || start < 0 || start >= total) return null;
        var end = long.TryParse(b, out var e) ? Math.Min(e, total - 1) : total - 1;
        return end >= start ? (start, end) : null;
    }

    public static string LocalLanIp()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address))
                        return ua.Address.ToString();
            }
        }
        catch (NetworkInformationException) { }
        return "127.0.0.1";
    }

    private async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception) { return; }
            _ = Task.Run(() => HandleClientAsync(client));
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        await using (var net = client.GetStream())
        {
            try
            {
                var reqLine = await ReadLineAsync(net);
                if (string.IsNullOrEmpty(reqLine)) return;
                var parts = reqLine.Split(' ');
                if (parts.Length < 2) return;
                var method = parts[0].ToUpperInvariant();
                var path = parts[1];
                string? rangeHeader = null;
                while (await ReadLineAsync(net) is { Length: > 0 } line)
                    if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                        rangeHeader = line["Range:".Length..].Trim();

                if (!path.StartsWith($"/{_token}/", StringComparison.Ordinal) || _openStream is null)
                {
                    await WriteTextAsync(net, "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    return;
                }

                var range = ParseRange(rangeHeader, _length);
                var start = range?.Start ?? 0;
                var end = range?.End ?? Math.Max(0, _length - 1);
                var sendLen = _length > 0 ? end - start + 1 : -1;

                var sb = new StringBuilder();
                sb.Append(range != null ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n");
                sb.Append($"Content-Type: {_contentType}\r\n");
                sb.Append("Accept-Ranges: bytes\r\n");
                if (range != null) sb.Append($"Content-Range: bytes {start}-{end}/{_length}\r\n");
                if (sendLen >= 0) sb.Append($"Content-Length: {sendLen}\r\n");
                sb.Append("Connection: close\r\n\r\n");
                await WriteTextAsync(net, sb.ToString());
                if (method == "HEAD") return;

                await using var stream = _openStream();
                if (start > 0 && stream.CanSeek) stream.Seek(start, SeekOrigin.Begin);
                var buf = new byte[64 * 1024];
                var remaining = sendLen >= 0 ? sendLen : long.MaxValue;
                while (remaining > 0 && !_stop.IsCancellationRequested)
                {
                    var take = (int)Math.Min(buf.Length, remaining);
                    var n = await stream.ReadAsync(buf.AsMemory(0, take), _stop.Token);
                    if (n <= 0) break;
                    await net.WriteAsync(buf.AsMemory(0, n), _stop.Token);
                    if (sendLen >= 0) remaining -= n;
                }
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException) { }
        }
    }

    private static async Task<string?> ReadLineAsync(NetworkStream s)
    {
        var bytes = new List<byte>(128);
        var b = new byte[1];
        while (bytes.Count < 4096)
        {
            var n = await s.ReadAsync(b.AsMemory(0, 1));
            if (n == 0) return bytes.Count == 0 ? null : Encoding.ASCII.GetString([.. bytes]);
            if (b[0] == '\n') break;
            if (b[0] != '\r') bytes.Add(b[0]);
        }
        return Encoding.ASCII.GetString([.. bytes]);
    }

    private static Task WriteTextAsync(NetworkStream s, string text) =>
        s.WriteAsync(Encoding.ASCII.GetBytes(text)).AsTask();

    public void Dispose()
    {
        _stop.Cancel();
        try { _listener.Stop(); } catch (SocketException) { }
        _stop.Dispose();
    }
}
