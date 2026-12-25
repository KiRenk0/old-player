using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace OldPlayer.Core.Plugins;

/// <summary>http.get and http.post of plugins: only to the hosts named in plugin.json, also after a redirect.</summary>
internal static class PluginWeb
{
    private const int Largest = 2_000_000;
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(20);
    // Redirects are followed by hand, because each new address has to be checked. No cookies, so plugins cannot see each other's.
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(10), AutomaticDecompression = DecompressionMethods.All }) { Timeout = Timeout.InfiniteTimeSpan };

    public static bool Allowed(Uri address, IReadOnlyList<string> hosts) => hosts.Contains(PluginManifest.Anywhere)
        ? address.Scheme is "http" or "https"
        : address.Scheme == "https" && hosts.Contains(address.IdnHost.ToLowerInvariant());

    public static JsonObject Send(JsonNode request, IReadOnlyList<string> hosts, CancellationToken closing)
    {
        if (!Uri.TryCreate(request["url"]!.GetValue<string>(), UriKind.Absolute, out var address)) throw new PluginException("Not an address: " + request["url"]);
        var method = request["method"]!.GetValue<string>();
        var body = request["body"]?.GetValue<string>();
        var headers = request["headers"]!.AsObject().Select(h => (h.Key, Value: h.Value!.GetValue<string>())).ToList();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(closing);
        limit.CancelAfter(Longest);
        try
        {
            for (var hop = 0; ; hop++)
            {
                if (!Allowed(address, hosts)) throw new PluginException($"{address.GetLeftPart(UriPartial.Authority)} is not allowed: \"hosts\" in plugin.json must name the host, and the address must start with https://");
                using var message = new HttpRequestMessage(method == "POST" ? HttpMethod.Post : HttpMethod.Get, address);
                if (method == "POST") message.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body ?? ""));
                foreach (var (name, value) in headers)
                {
                    if (name.Equals("host", StringComparison.OrdinalIgnoreCase)) throw new PluginException("The Host header cannot be set");
                    if (!message.Headers.TryAddWithoutValidation(name, value)) message.Content?.Headers.TryAddWithoutValidation(name, value);
                }
                if (message.Headers.UserAgent.Count == 0) message.Headers.TryAddWithoutValidation("User-Agent", "music-player/1.0");
                using var answer = Http.Send(message, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                if ((int)answer.StatusCode is 301 or 302 or 303 or 307 or 308 && answer.Headers.Location is { } to)
                {
                    if (hop == 5) throw new PluginException("Too many redirects");
                    var next = new Uri(address, to);
                    if (next.Authority != address.Authority || next.Scheme != address.Scheme) headers.Clear(); // they may hold a password for the first host
                    if ((int)answer.StatusCode is 301 or 302 or 303) (method, body) = ("GET", null);
                    address = next;
                    continue;
                }
                return new JsonObject { ["status"] = (int)answer.StatusCode, ["text"] = Read(answer, limit.Token) };
            }
        }
        catch (Exception e) when (e is HttpRequestException or IOException) { throw new PluginException($"{address.Host}: {e.Message}"); }
        catch (OperationCanceledException) when (!closing.IsCancellationRequested) { throw new PluginException($"{address.Host}: no answer in time"); }
        catch (Exception e) when (e is FormatException or UriFormatException) { throw new PluginException(e.Message); }
    }

    public static byte[] FetchBytes(string url, IReadOnlyList<string> hosts, CancellationToken closing)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address)) throw new PluginException("Not an address: " + url);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(closing);
        limit.CancelAfter(Longest);
        try
        {
            for (var hop = 0; ; hop++)
            {
                if (!Allowed(address, hosts)) throw new PluginException($"{address.GetLeftPart(UriPartial.Authority)} is not allowed: \"hosts\" in plugin.json must name the host, and the address must start with https://");
                using var message = new HttpRequestMessage(HttpMethod.Get, address);
                message.Headers.TryAddWithoutValidation("User-Agent", "music-player/1.0");
                using var answer = Http.Send(message, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                if ((int)answer.StatusCode is 301 or 302 or 303 or 307 or 308 && answer.Headers.Location is { } to)
                {
                    if (hop == 5) throw new PluginException("Too many redirects");
                    address = new Uri(address, to);
                    continue;
                }
                if (!answer.IsSuccessStatusCode) throw new PluginException($"{address.Host}: HTTP {(int)answer.StatusCode}");
                using var from = answer.Content.ReadAsStream(limit.Token);
                using var data = new MemoryStream();
                var buffer = new byte[16384];
                for (int n; (n = from.ReadAsync(buffer, limit.Token).AsTask().GetAwaiter().GetResult()) > 0;)
                {
                    data.Write(buffer, 0, n);
                    if (data.Length > Largest) throw new PluginException("The answer is larger than 2 MB");
                }
                return data.ToArray();
            }
        }
        catch (Exception e) when (e is HttpRequestException or IOException) { throw new PluginException($"{address.Host}: {e.Message}"); }
        catch (OperationCanceledException) when (!closing.IsCancellationRequested) { throw new PluginException($"{address.Host}: no answer in time"); }
    }

    private static string Read(HttpResponseMessage answer, CancellationToken cancel)
    {
        using var from = answer.Content.ReadAsStream(cancel);
        using var data = new MemoryStream();
        var buffer = new byte[16384];
        for (int n; (n = from.ReadAsync(buffer, cancel).AsTask().GetAwaiter().GetResult()) > 0;)
        {
            data.Write(buffer, 0, n);
            if (data.Length > Largest) throw new PluginException("The answer is larger than 2 MB");
        }
        Encoding encoding;
        try { encoding = Encoding.GetEncoding(answer.Content.Headers.ContentType?.CharSet?.Trim('"') ?? "utf-8"); }
        catch (ArgumentException) { encoding = Encoding.UTF8; }
        return encoding.GetString(data.GetBuffer(), 0, (int)data.Length).TrimStart('\uFEFF');
    }
}
