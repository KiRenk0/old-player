using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Text;
using System.Xml.Linq;
using OldPlayer.Core.Library;

namespace OldPlayer.Core.Cast;

public enum CastKind { Dlna, Chromecast }

public sealed record CastDevice(string Id, string Name, CastKind Kind, string Address, string ControlUrl = "");

public static class DlnaCaster
{
    private const string AvTransportType = "urn:schemas-upnp-org:service:AVTransport:1";

    public static async Task<List<CastDevice>> DiscoverAsync(TimeSpan timeout, CancellationToken cancel)
    {
        var locations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var udp = new UdpClient(0);
        udp.EnableBroadcast = true;
        var query = Encoding.ASCII.GetBytes(
            "M-SEARCH * HTTP/1.1\r\n" +
            "HOST: 239.255.255.250:1900\r\n" +
            "MAN: \"ssdp:discover\"\r\n" +
            "MX: 2\r\n" +
            "ST: urn:schemas-upnp-org:device:MediaRenderer:1\r\n\r\n");
        var target = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
        await udp.SendAsync(query, query.Length, target);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        cts.CancelAfter(timeout);
        while (!cts.IsCancellationRequested)
        {
            try
            {
                var packet = await udp.ReceiveAsync(cts.Token);
                var text = Encoding.ASCII.GetString(packet.Buffer);
                foreach (var line in text.Split('\n'))
                {
                    if (line.TrimStart().StartsWith("LOCATION:", StringComparison.OrdinalIgnoreCase))
                        locations.Add(line[(line.IndexOf(':') + 1)..].Trim());
                }
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException) { break; }
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var devices = new List<CastDevice>();
        foreach (var loc in locations)
        {
            try
            {
                var xml = await http.GetStringAsync(loc, cancel);
                if (ParseDeviceXml(loc, xml) is { } d) devices.Add(d);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Xml.XmlException) { }
        }
        return devices;
    }

    public static CastDevice? ParseDeviceXml(string locationUrl, string xml)
    {
        var doc = XDocument.Parse(xml);
        var name = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "friendlyName")?.Value?.Trim();
        var udn = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "UDN")?.Value?.Trim() ?? locationUrl;
        var service = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "service"
            && e.Elements().Any(c => c.Name.LocalName == "serviceType" && c.Value.Contains("AVTransport", StringComparison.OrdinalIgnoreCase)));
        var controlPath = service?.Elements().FirstOrDefault(e => e.Name.LocalName == "controlURL")?.Value?.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(controlPath)) return null;
        var baseUri = new Uri(locationUrl);
        var controlUrl = new Uri(baseUri, controlPath).ToString();
        return new CastDevice(udn, name, CastKind.Dlna, baseUri.Host, controlUrl);
    }

    public static string BuildSetUriSoap(string mediaUrl, Track track, string mimeType)
    {
        var didl = $"""
            <DIDL-Lite xmlns="urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:upnp="urn:schemas-upnp-org:metadata-1-0/upnp/">
              <item id="1" parentID="0" restricted="1">
                <dc:title>{SecurityElement.Escape(track.DisplayTitle)}</dc:title>
                <dc:creator>{SecurityElement.Escape(track.DisplayArtist)}</dc:creator>
                <upnp:album>{SecurityElement.Escape(track.DisplayAlbum)}</upnp:album>
                <upnp:class>object.item.audioItem.musicTrack</upnp:class>
                <res protocolInfo="http-get:*:{mimeType}:*">{SecurityElement.Escape(mediaUrl)}</res>
              </item>
            </DIDL-Lite>
            """;
        return BuildSoap("SetAVTransportURI",
            $"<InstanceID>0</InstanceID><CurrentURI>{SecurityElement.Escape(mediaUrl)}</CurrentURI><CurrentURIMetaData>{SecurityElement.Escape(didl)}</CurrentURIMetaData>");
    }

    public static string BuildSoap(string action, string body) =>
        $"<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
        $"<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">" +
        $"<s:Body><u:{action} xmlns:u=\"{AvTransportType}\">{body}</u:{action}></s:Body></s:Envelope>";

    public static async Task CastTrackAsync(CastDevice device, string mediaUrl, Track track, CancellationToken cancel)
    {
        var mime = CastMediaServer.MimeTypeFor(Path.GetFileName(track.Uri));
        await SendSoapAsync(device.ControlUrl, "SetAVTransportURI", BuildSetUriSoap(mediaUrl, track, mime), cancel);
        await SendSoapAsync(device.ControlUrl, "Play", BuildSoap("Play", "<InstanceID>0</InstanceID><Speed>1</Speed>"), cancel);
    }

    public static Task PauseAsync(CastDevice device, CancellationToken cancel) =>
        SendSoapAsync(device.ControlUrl, "Pause", BuildSoap("Pause", "<InstanceID>0</InstanceID>"), cancel);

    public static Task ResumeAsync(CastDevice device, CancellationToken cancel) =>
        SendSoapAsync(device.ControlUrl, "Play", BuildSoap("Play", "<InstanceID>0</InstanceID><Speed>1</Speed>"), cancel);

    public static Task StopAsync(CastDevice device, CancellationToken cancel) =>
        SendSoapAsync(device.ControlUrl, "Stop", BuildSoap("Stop", "<InstanceID>0</InstanceID>"), cancel);

    private static async Task SendSoapAsync(string controlUrl, string action, string xml, CancellationToken cancel)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        using var req = new HttpRequestMessage(HttpMethod.Post, controlUrl)
        {
            Content = new StringContent(xml, Encoding.UTF8, "text/xml"),
        };
        req.Headers.Add("SOAPACTION", $"\"{AvTransportType}#{action}\"");
        using var resp = await http.SendAsync(req, cancel);
        resp.EnsureSuccessStatusCode();
    }
}
