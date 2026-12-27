using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Text;
using System.Xml.Linq;

namespace OldPlayer.Core.Cast;

public sealed record UpnpServer(string Id, string Name, string LocationUrl, string ContentDirectoryUrl);
public sealed record UpnpContainer(string Id, string Title);
public sealed record UpnpItem(string Id, string Title, string Artist, string Album, string MediaUrl, long DurationMs);
public sealed record UpnpBrowseResult(List<UpnpContainer> Containers, List<UpnpItem> Items);

/// <summary>Discovers and browses UPnP MediaServer:1 ContentDirectory services.</summary>
public static class UpnpMediaServerBrowser
{
    private const string ContentDirType = "urn:schemas-upnp-org:service:ContentDirectory:1";

    public static async Task<List<UpnpServer>> DiscoverAsync(TimeSpan timeout, CancellationToken cancel)
    {
        var locations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var udp = new UdpClient(0);
        udp.EnableBroadcast = true;
        var query = Encoding.ASCII.GetBytes(
            "M-SEARCH * HTTP/1.1\r\n" +
            "HOST: 239.255.255.250:1900\r\n" +
            "MAN: \"ssdp:discover\"\r\n" +
            "MX: 2\r\n" +
            "ST: urn:schemas-upnp-org:device:MediaServer:1\r\n\r\n");
        await udp.SendAsync(query, query.Length, new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900));

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        cts.CancelAfter(timeout);
        while (!cts.IsCancellationRequested)
        {
            try
            {
                var pkt = await udp.ReceiveAsync(cts.Token);
                foreach (var line in Encoding.ASCII.GetString(pkt.Buffer).Split('\n'))
                    if (line.TrimStart().StartsWith("LOCATION:", StringComparison.OrdinalIgnoreCase))
                        locations.Add(line[(line.IndexOf(':') + 1)..].Trim());
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException) { break; }
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var result = new List<UpnpServer>();
        foreach (var loc in locations)
        {
            try
            {
                var xml = await http.GetStringAsync(loc, cancel);
                if (ParseServerXml(loc, xml) is { } s) result.Add(s);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Xml.XmlException) { }
        }
        return result;
    }

    public static UpnpServer? ParseServerXml(string locationUrl, string xml)
    {
        var doc = XDocument.Parse(xml);
        var name = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "friendlyName")?.Value?.Trim();
        var udn = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "UDN")?.Value?.Trim() ?? locationUrl;
        var service = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "service"
            && e.Elements().Any(c => c.Name.LocalName == "serviceType" && c.Value.Contains("ContentDirectory", StringComparison.OrdinalIgnoreCase)));
        var ctrl = service?.Elements().FirstOrDefault(e => e.Name.LocalName == "controlURL")?.Value?.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(ctrl)) return null;
        return new UpnpServer(udn, name, locationUrl, new Uri(new Uri(locationUrl), ctrl).ToString());
    }

    public static async Task<UpnpBrowseResult> BrowseAsync(UpnpServer server, string objectId, CancellationToken cancel)
    {
        var soap = $"<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
            $"<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">" +
            $"<s:Body><u:Browse xmlns:u=\"{ContentDirType}\"><ObjectID>{SecurityElement.Escape(objectId)}</ObjectID>" +
            $"<BrowseFlag>BrowseDirectChildren</BrowseFlag><Filter>*</Filter><StartingIndex>0</StartingIndex><RequestedCount>200</RequestedCount><SortCriteria></SortCriteria>" +
            $"</u:Browse></s:Body></s:Envelope>";
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        using var req = new HttpRequestMessage(HttpMethod.Post, server.ContentDirectoryUrl)
        {
            Content = new StringContent(soap, Encoding.UTF8, "text/xml"),
        };
        req.Headers.Add("SOAPACTION", $"\"{ContentDirType}#Browse\"");
        using var resp = await http.SendAsync(req, cancel);
        var body = await resp.Content.ReadAsStringAsync(cancel);
        var doc = XDocument.Parse(body);
        var didl = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Result")?.Value ?? "";
        return ParseDidl(didl);
    }

    public static UpnpBrowseResult ParseDidl(string didlXml)
    {
        var containers = new List<UpnpContainer>();
        var items = new List<UpnpItem>();
        if (string.IsNullOrWhiteSpace(didlXml)) return new UpnpBrowseResult(containers, items);
        var doc = XDocument.Parse(didlXml);
        foreach (var c in doc.Descendants().Where(e => e.Name.LocalName == "container"))
        {
            var id = c.Attribute("id")?.Value ?? "";
            var title = c.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value?.Trim() ?? id;
            containers.Add(new UpnpContainer(id, title));
        }
        foreach (var it in doc.Descendants().Where(e => e.Name.LocalName == "item"))
        {
            var id = it.Attribute("id")?.Value ?? "";
            var res = it.Elements().FirstOrDefault(e => e.Name.LocalName == "res");
            var url = res?.Value?.Trim() ?? "";
            if (url.Length == 0) continue;
            var title = it.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value?.Trim() ?? url;
            var artist = it.Elements().FirstOrDefault(e => e.Name.LocalName == "creator")?.Value?.Trim() ?? "";
            var album = it.Elements().FirstOrDefault(e => e.Name.LocalName == "album")?.Value?.Trim() ?? "";
            var durMs = ParseDurationMs(res?.Attribute("duration")?.Value);
            items.Add(new UpnpItem(id, title, artist, album, url, durMs));
        }
        return new UpnpBrowseResult(containers, items);
    }

    public static long ParseDurationMs(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var clean = text.Trim();
        var dot = clean.IndexOf('.');
        var basePart = dot >= 0 ? clean[..dot] : clean;
        var parts = basePart.Split(':');
        if (parts.Length == 3 && int.TryParse(parts[0], out var h) && int.TryParse(parts[1], out var m) && int.TryParse(parts[2], out var s))
            return ((h * 3600L) + (m * 60L) + s) * 1000L;
        return 0;
    }
}

/// <summary>Opt-in LAN UPnP MediaRenderer receiver hosting description XML and AVTransport SOAP control.</summary>
public sealed class UpnpRendererHost : IDisposable
{
    private readonly Action<string> _onPlayUrl;
    private readonly Action _onPlay, _onPause, _onStop;
    private HttpListener? _http;
    private CancellationTokenSource? _cts;
    public int Port { get; private set; }
    public bool IsRunning => _http?.IsListening == true;

    public UpnpRendererHost(Action<string> onPlayUrl, Action onPlay, Action onPause, Action onStop)
    {
        _onPlayUrl = onPlayUrl; _onPlay = onPlay; _onPause = onPause; _onStop = onStop;
    }

    public void Start(int port = 0)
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
        _http.Prefixes.Add($"http://+:{port}/");
        try { _http.Start(); }
        catch (HttpListenerException)
        {
            _http.Close();
            _http = new HttpListener();
            _http.Prefixes.Add($"http://127.0.0.1:{port}/");
            _http.Start();
        }
        _cts = new CancellationTokenSource();
        _ = ServeAsync(_cts.Token);
    }

    public void Stop()
    {
        _cts?.Cancel();
        try { _http?.Stop(); _http?.Close(); } catch (ObjectDisposedException) { }
        _http = null;
    }

    private async Task ServeAsync(CancellationToken cancel)
    {
        while (!cancel.IsCancellationRequested && _http is { IsListening: true } listener)
        {
            try
            {
                var ctx = await listener.GetContextAsync();
                _ = Task.Run(() => HandleAsync(ctx), cancel);
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or OperationCanceledException) { break; }
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx)
    {
        var path = ctx.Request.Url?.AbsolutePath ?? "/";
        try
        {
            if (path == "/description.xml")
            {
                var xml = $"<?xml version=\"1.0\"?><root xmlns=\"urn:schemas-upnp-org:device-1-0\"><device>" +
                          $"<deviceType>urn:schemas-upnp-org:device:MediaRenderer:1</deviceType><friendlyName>Old Player</friendlyName>" +
                          $"<UDN>uuid:oldplayer-renderer-{Port}</UDN><serviceList><service>" +
                          $"<serviceType>urn:schemas-upnp-org:service:AVTransport:1</serviceType>" +
                          $"<serviceId>urn:upnp-org:serviceId:AVTransport</serviceId>" +
                          $"<controlURL>/control/avtransport</controlURL><eventSubURL>/event/avtransport</eventSubURL><SCPDURL>/scpd.xml</SCPDURL>" +
                          $"</service></serviceList></device></root>";
                WriteText(ctx.Response, "text/xml; charset=utf-8", xml);
                return;
            }
            if (path == "/control/avtransport")
            {
                using var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                var body = await sr.ReadToEndAsync();
                var action = ctx.Request.Headers["SOAPACTION"] ?? "";
                if (action.Contains("SetAVTransportURI", StringComparison.OrdinalIgnoreCase))
                {
                    var doc = XDocument.Parse(body);
                    var uri = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "CurrentURI")?.Value;
                    if (!string.IsNullOrEmpty(uri)) _onPlayUrl(uri);
                }
                else if (action.Contains("#Play", StringComparison.OrdinalIgnoreCase)) _onPlay();
                else if (action.Contains("#Pause", StringComparison.OrdinalIgnoreCase)) _onPause();
                else if (action.Contains("#Stop", StringComparison.OrdinalIgnoreCase)) _onStop();
                WriteText(ctx.Response, "text/xml; charset=utf-8", "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body/></s:Envelope>");
                return;
            }
            ctx.Response.StatusCode = 404;
            ctx.Response.Close();
        }
        catch (Exception e) when (e is System.Xml.XmlException or IOException)
        {
            ctx.Response.StatusCode = 400;
            ctx.Response.Close();
        }
    }

    private static void WriteText(HttpListenerResponse resp, string type, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        resp.ContentType = type;
        resp.ContentLength64 = bytes.Length;
        resp.OutputStream.Write(bytes);
        resp.Close();
    }

    public void Dispose() => Stop();
}
