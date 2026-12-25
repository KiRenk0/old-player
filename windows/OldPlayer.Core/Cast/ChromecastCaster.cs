using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using OldPlayer.Core.Library;

namespace OldPlayer.Core.Cast;

/// <summary>Minimal CastV2 protocol client (TLS port 8009, Default Media Receiver CC1AD845) + mDNS discovery.</summary>
public sealed class ChromecastCaster : IDisposable
{
    private const string ReceiverAppId = "CC1AD845";
    private const string NsConn = "urn:x-cast:com.google.cast.tp.connection";
    private const string NsRecv = "urn:x-cast:com.google.cast.receiver";
    private const string NsMedia = "urn:x-cast:com.google.cast.media";

    private TcpClient? _tcp;
    private SslStream? _ssl;
    private string _transportId = "";
    private int _requestId = 1;

    public static async Task<List<CastDevice>> DiscoverAsync(TimeSpan timeout, CancellationToken cancel)
    {
        var found = new Dictionary<string, CastDevice>(StringComparer.OrdinalIgnoreCase);
        using var udp = new UdpClient(0);
        var query = BuildMdnsQuery("_googlecast._tcp.local");
        await udp.SendAsync(query, query.Length, new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353));

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        cts.CancelAfter(timeout);
        while (!cts.IsCancellationRequested)
        {
            try
            {
                var pkt = await udp.ReceiveAsync(cts.Token);
                var ip = pkt.RemoteEndPoint.Address.ToString();
                var text = Encoding.UTF8.GetString(pkt.Buffer);
                if (text.Contains("googlecast", StringComparison.OrdinalIgnoreCase) && !found.ContainsKey(ip))
                {
                    var fn = ExtractTxtValue(text, "fn=") ?? $"Chromecast ({ip})";
                    found[ip] = new CastDevice($"cast:{ip}", fn, CastKind.Chromecast, ip);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException) { break; }
        }
        return [.. found.Values];
    }

    public static byte[] BuildMdnsQuery(string serviceName)
    {
        var buf = new List<byte> { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var label in serviceName.Split('.'))
        {
            var b = Encoding.UTF8.GetBytes(label);
            buf.Add((byte)b.Length);
            buf.AddRange(b);
        }
        buf.AddRange([0, 0, 12, 0, 1]); // PTR, IN
        return [.. buf];
    }

    private static string? ExtractTxtValue(string raw, string key)
    {
        var i = raw.IndexOf(key, StringComparison.Ordinal);
        if (i < 0) return null;
        var start = i + key.Length;
        var end = start;
        while (end < raw.Length && raw[end] >= 0x20 && raw[end] != 0x7F && raw[end] != ';') end++;
        var value = raw[start..end].Trim();
        return value.Length > 0 ? value : null;
    }

    // ---- CastV2 protobuf wire codec (field numbers from cast_channel.proto) ---------------------

    public static byte[] EncodeMessage(string sourceId, string destinationId, string ns, string payloadUtf8)
    {
        using var ms = new MemoryStream();
        WriteVarintField(ms, 1, 0); // protocol_version = CASTV2_1_0
        WriteStringField(ms, 2, sourceId);
        WriteStringField(ms, 3, destinationId);
        WriteStringField(ms, 4, ns);
        WriteVarintField(ms, 5, 0); // payload_type = STRING
        WriteStringField(ms, 6, payloadUtf8);
        return ms.ToArray();
    }

    public static (string Namespace, string Payload) DecodeMessage(byte[] data)
    {
        string ns = "", payload = "";
        var i = 0;
        while (i < data.Length)
        {
            var tag = ReadVarint(data, ref i);
            var field = (int)(tag >> 3);
            var wire = (int)(tag & 7);
            if (wire == 0) _ = ReadVarint(data, ref i);
            else if (wire == 2)
            {
                var len = (int)ReadVarint(data, ref i);
                var str = Encoding.UTF8.GetString(data, i, len);
                i += len;
                if (field == 4) ns = str;
                else if (field == 6) payload = str;
            }
            else break;
        }
        return (ns, payload);
    }

    private static void WriteVarintField(Stream s, int field, ulong val)
    {
        WriteVarint(s, (ulong)(field << 3));
        WriteVarint(s, val);
    }

    private static void WriteStringField(Stream s, int field, string val)
    {
        var bytes = Encoding.UTF8.GetBytes(val);
        WriteVarint(s, (ulong)((field << 3) | 2));
        WriteVarint(s, (ulong)bytes.Length);
        s.Write(bytes);
    }

    private static void WriteVarint(Stream s, ulong v)
    {
        while (v >= 0x80) { s.WriteByte((byte)((v & 0x7F) | 0x80)); v >>= 7; }
        s.WriteByte((byte)v);
    }

    private static ulong ReadVarint(byte[] buf, ref int i)
    {
        ulong result = 0;
        var shift = 0;
        while (i < buf.Length)
        {
            var b = buf[i++];
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
            shift += 7;
        }
        return result;
    }

    // ---- session control -----------------------------------------------------------------------

    public async Task CastTrackAsync(CastDevice device, string mediaUrl, Track track, CancellationToken cancel)
    {
        Dispose();
        _tcp = new TcpClient();
        await _tcp.ConnectAsync(device.Address, 8009, cancel);
        _ssl = new SslStream(_tcp.GetStream(), false, (_, _, _, _) => true); // Chromecast devices use self-signed device certs on LAN
        await _ssl.AuthenticateAsClientAsync(device.Address);

        await SendAsync("receiver-0", NsConn, """{"type":"CONNECT"}""", cancel);
        var launchId = _requestId++;
        await SendAsync("receiver-0", NsRecv, $"{{\"type\":\"LAUNCH\",\"appId\":\"{ReceiverAppId}\",\"requestId\":{launchId}}}", cancel);

        _transportId = "";
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        while (_transportId.Length == 0 && !cts.IsCancellationRequested)
        {
            var (ns, payload) = await ReceiveAsync(cts.Token);
            if (ns == NsRecv && payload.Contains("RECEIVER_STATUS", StringComparison.Ordinal))
            {
                using var doc = JsonDocument.Parse(payload);
                if (doc.RootElement.TryGetProperty("status", out var status)
                    && status.TryGetProperty("applications", out var apps)
                    && apps.GetArrayLength() > 0
                    && apps[0].TryGetProperty("transportId", out var tid))
                    _transportId = tid.GetString() ?? "";
            }
        }
        if (_transportId.Length == 0) throw new IOException(Tr("无法在 Chromecast 上启动播放应用", "Could not launch the receiver app on Chromecast"));

        await SendAsync(_transportId, NsConn, """{"type":"CONNECT"}""", cancel);
        var mime = CastMediaServer.MimeTypeFor(Path.GetFileName(track.Uri));
        var load = JsonSerializer.Serialize(new
        {
            type = "LOAD",
            requestId = _requestId++,
            autoplay = true,
            media = new
            {
                contentId = mediaUrl,
                contentType = mime,
                streamType = "BUFFERED",
                metadata = new { metadataType = 3, title = track.DisplayTitle, artist = track.DisplayArtist, albumName = track.DisplayAlbum },
            },
        });
        await SendAsync(_transportId, NsMedia, load, cancel);
    }

    public Task PauseAsync(CancellationToken cancel) => _transportId.Length > 0 && _ssl != null
        ? SendAsync(_transportId, NsMedia, $"{{\"type\":\"PAUSE\",\"requestId\":{_requestId++}}}", cancel) : Task.CompletedTask;

    public Task ResumeAsync(CancellationToken cancel) => _transportId.Length > 0 && _ssl != null
        ? SendAsync(_transportId, NsMedia, $"{{\"type\":\"PLAY\",\"requestId\":{_requestId++}}}", cancel) : Task.CompletedTask;

    public Task StopAsync(CancellationToken cancel) => _transportId.Length > 0 && _ssl != null
        ? SendAsync(_transportId, NsMedia, $"{{\"type\":\"STOP\",\"requestId\":{_requestId++}}}", cancel) : Task.CompletedTask;

    private async Task SendAsync(string dest, string ns, string json, CancellationToken cancel)
    {
        var body = EncodeMessage("sender-0", dest, ns, json);
        var len = new[] { (byte)(body.Length >> 24), (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length };
        await _ssl!.WriteAsync(len, cancel);
        await _ssl.WriteAsync(body, cancel);
        await _ssl.FlushAsync(cancel);
    }

    private async Task<(string Ns, string Payload)> ReceiveAsync(CancellationToken cancel)
    {
        var header = new byte[4];
        await _ssl!.ReadExactlyAsync(header, cancel);
        var len = (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3];
        var body = new byte[len];
        await _ssl.ReadExactlyAsync(body, cancel);
        return DecodeMessage(body);
    }

    public void Dispose()
    {
        _ssl?.Dispose();
        _ssl = null;
        _tcp?.Dispose();
        _tcp = null;
        _transportId = "";
    }
}
