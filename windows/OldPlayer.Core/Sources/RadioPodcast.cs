using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace OldPlayer.Core.Sources;

public sealed record RadioStation(string Id, string Name, string Url, string Group = "", string LogoUrl = "");
public sealed record IcyMeta(string Artist, string Title);
public sealed record PodcastEpisode(string Id, string Title, string AudioUrl, long PublishedAtMs, int DurationSeconds, long SizeBytes = 0, string Description = "");
public sealed record PodcastFeed(string Id, string Title, string FeedUrl, string Description = "", string ImageUrl = "", long UpdatedAtMs = 0, List<PodcastEpisode>? Episodes = null)
{
    public List<PodcastEpisode> Items => Episodes ?? [];
}

/// <summary>Parses PLS / M3U radio playlists and ICY StreamTitle metadata.</summary>
public static class RadioPlaylistParser
{
    public static List<RadioStation> ParsePls(string text)
    {
        var files = new Dictionary<int, string>();
        var titles = new Dictionary<int, string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("File", StringComparison.OrdinalIgnoreCase))
            {
                var eq = line.IndexOf('=');
                if (eq > 4 && int.TryParse(line[4..eq], out var idx))
                    files[idx] = line[(eq + 1)..].Trim();
            }
            else if (line.StartsWith("Title", StringComparison.OrdinalIgnoreCase))
            {
                var eq = line.IndexOf('=');
                if (eq > 5 && int.TryParse(line[5..eq], out var idx))
                    titles[idx] = line[(eq + 1)..].Trim();
            }
        }
        return files.OrderBy(kv => kv.Key)
            .Where(kv => IsStreamUrl(kv.Value))
            .Select(kv => new RadioStation($"pls-{kv.Key}", titles.GetValueOrDefault(kv.Key) is { Length: > 0 } t ? t : NameFromUrl(kv.Value), kv.Value))
            .ToList();
    }

    public static List<RadioStation> ParseM3u(string text)
    {
        var result = new List<RadioStation>();
        string? pending = null;
        var idx = 1;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                var comma = line.IndexOf(',');
                if (comma >= 0) pending = line[(comma + 1)..].Trim();
                continue;
            }
            if (line.StartsWith('#')) continue;
            if (!IsStreamUrl(line)) { pending = null; continue; }
            result.Add(new RadioStation($"m3u-{idx++}", !string.IsNullOrEmpty(pending) ? pending : NameFromUrl(line), line));
            pending = null;
        }
        return result;
    }

    public static IcyMeta? ParseIcy(string raw)
    {
        var m = Regex.Match(raw ?? "", @"StreamTitle='([^']*)'");
        if (!m.Success) return null;
        var full = m.Groups[1].Value.Trim();
        if (full.Length == 0) return null;
        var sep = full.IndexOf(" - ", StringComparison.Ordinal);
        return sep > 0 ? new IcyMeta(full[..sep].Trim(), full[(sep + 3)..].Trim()) : new IcyMeta("", full);
    }

    public static bool IsStreamUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https");

    private static string NameFromUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return url;
        var seg = u.Segments.LastOrDefault()?.Trim('/');
        return !string.IsNullOrEmpty(seg) ? Uri.UnescapeDataString(seg) : u.Host;
    }
}

/// <summary>Parses RSS 2.0 and Atom podcast feeds without external dependencies.</summary>
public static class PodcastParser
{
    private static readonly XNamespace Itunes = "http://www.itunes.com/dtds/podcast-1.0.dtd";

    public static PodcastFeed Parse(string xml, string feedUrl, string? id = null)
    {
        var doc = XDocument.Parse(xml);
        var root = doc.Root ?? throw new InvalidDataException(Tr("播客订阅源格式无效", "Invalid podcast feed format"));
        if (root.Name.LocalName.Equals("feed", StringComparison.OrdinalIgnoreCase))
            return ParseAtom(root, feedUrl, id);

        var ch = root.Element("channel") ?? root;
        var title = ch.Element("title")?.Value?.Trim() ?? feedUrl;
        var desc = ch.Element("description")?.Value?.Trim() ?? "";
        var img = ch.Element(Itunes + "image")?.Attribute("href")?.Value
                  ?? ch.Element("image")?.Element("url")?.Value?.Trim() ?? "";
        var episodes = new List<PodcastEpisode>();
        var idx = 0;
        foreach (var item in ch.Elements("item"))
        {
            var enc = item.Element("enclosure");
            var url = enc?.Attribute("url")?.Value?.Trim();
            if (string.IsNullOrEmpty(url)) continue;
            var epTitle = item.Element("title")?.Value?.Trim() ?? url;
            var pub = DateTimeOffset.TryParse(item.Element("pubDate")?.Value, out var dto) ? dto.ToUnixTimeMilliseconds() : 0;
            var dur = ParseDurationSeconds(item.Element(Itunes + "duration")?.Value);
            _ = long.TryParse(enc?.Attribute("length")?.Value, out var size);
            var epId = item.Element("guid")?.Value?.Trim() ?? $"{feedUrl}#{idx++}";
            var epDesc = item.Element("description")?.Value?.Trim() ?? "";
            episodes.Add(new PodcastEpisode(epId, epTitle, url, pub, dur, size, epDesc));
        }
        return new PodcastFeed(id ?? Guid.NewGuid().ToString("N"), title, feedUrl, desc, img, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), episodes);
    }

    private static PodcastFeed ParseAtom(XElement feed, string feedUrl, string? id)
    {
        var ns = feed.Name.Namespace;
        var title = feed.Element(ns + "title")?.Value?.Trim() ?? feedUrl;
        var desc = feed.Element(ns + "subtitle")?.Value?.Trim() ?? "";
        var img = feed.Element(ns + "logo")?.Value?.Trim() ?? "";
        var episodes = new List<PodcastEpisode>();
        var idx = 0;
        foreach (var entry in feed.Elements(ns + "entry"))
        {
            var enc = entry.Elements(ns + "link").FirstOrDefault(l => string.Equals(l.Attribute("rel")?.Value, "enclosure", StringComparison.OrdinalIgnoreCase));
            var url = enc?.Attribute("href")?.Value?.Trim();
            if (string.IsNullOrEmpty(url)) continue;
            var epTitle = entry.Element(ns + "title")?.Value?.Trim() ?? url;
            var pub = DateTimeOffset.TryParse(entry.Element(ns + "updated")?.Value ?? entry.Element(ns + "published")?.Value, out var dto) ? dto.ToUnixTimeMilliseconds() : 0;
            _ = long.TryParse(enc?.Attribute("length")?.Value, out var size);
            var epId = entry.Element(ns + "id")?.Value?.Trim() ?? $"{feedUrl}#{idx++}";
            episodes.Add(new PodcastEpisode(epId, epTitle, url, pub, 0, size, entry.Element(ns + "summary")?.Value?.Trim() ?? ""));
        }
        return new PodcastFeed(id ?? Guid.NewGuid().ToString("N"), title, feedUrl, desc, img, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), episodes);
    }

    public static int ParseDurationSeconds(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var parts = text.Trim().Split(':');
        if (parts.Length == 1) return int.TryParse(parts[0], out var s) ? Math.Max(0, s) : 0;
        if (parts.Length == 2 && int.TryParse(parts[0], out var m) && int.TryParse(parts[1], out var s2))
            return Math.Max(0, m * 60 + s2);
        if (parts.Length == 3 && int.TryParse(parts[0], out var h) && int.TryParse(parts[1], out var m3) && int.TryParse(parts[2], out var s3))
            return Math.Max(0, h * 3600 + m3 * 60 + s3);
        return 0;
    }

    public static async Task<PodcastFeed> FetchAsync(string feedUrl, CancellationToken cancel, string? id = null)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        var xml = await http.GetStringAsync(feedUrl, cancel);
        return Parse(xml, feedUrl, id);
    }
}

public static class RadioPodcastStore
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    public static List<RadioStation> ReadStations(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<RadioStation>>(json, Json) ?? []; }
        catch (JsonException) { return []; }
    }

    public static string WriteStations(IEnumerable<RadioStation> list) => JsonSerializer.Serialize(list, Json);

    public static List<PodcastFeed> ReadFeeds(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<PodcastFeed>>(json, Json) ?? []; }
        catch (JsonException) { return []; }
    }

    public static string WriteFeeds(IEnumerable<PodcastFeed> list) => JsonSerializer.Serialize(list, Json);
}
