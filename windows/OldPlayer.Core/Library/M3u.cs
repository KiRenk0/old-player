using System.Text;

namespace OldPlayer.Core.Library;

public sealed record M3uEntry(string PathOrUri, string? TitleHint, string? ArtistHint, int? DurationSeconds);

public static class M3u
{
    public static string Export(IEnumerable<Track> tracks, string? baseDirectory = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("#EXTM3U");
        foreach (var t in tracks)
        {
            var secs = t.DurationMs > 0 ? (int)Math.Round(t.DurationMs / 1000.0) : -1;
            var label = t.Artist.Length > 0 ? $"{t.Artist} - {t.DisplayTitle}" : t.DisplayTitle;
            sb.AppendLine($"#EXTINF:{secs},{label}");
            sb.AppendLine(FormatPath(t.Uri, baseDirectory));
        }
        return sb.ToString();
    }

    private static string FormatPath(string uri, string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory) || uri.StartsWith("src://", StringComparison.OrdinalIgnoreCase) || uri.StartsWith("content:", StringComparison.OrdinalIgnoreCase))
            return uri;
        try
        {
            var fullBase = Path.GetFullPath(baseDirectory);
            var fullUri = Path.GetFullPath(uri);
            if (string.Equals(Path.GetPathRoot(fullBase), Path.GetPathRoot(fullUri), StringComparison.OrdinalIgnoreCase))
                return Path.GetRelativePath(fullBase, fullUri);
        }
        catch (ArgumentException) { }
        return uri;
    }

    public static List<M3uEntry> Parse(byte[] bytes) => Parse(TextFile.Decode(bytes));

    public static List<M3uEntry> Parse(string text)
    {
        var entries = new List<M3uEntry>();
        string? title = null, artist = null;
        int? duration = null;
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                var body = line["#EXTINF:".Length..];
                var comma = body.IndexOf(',');
                if (comma >= 0)
                {
                    if (int.TryParse(body[..comma].Trim(), out var sec) && sec >= 0) duration = sec;
                    var info = body[(comma + 1)..].Trim();
                    var dash = info.IndexOf(" - ", StringComparison.Ordinal);
                    if (dash > 0) { artist = info[..dash].Trim(); title = info[(dash + 3)..].Trim(); }
                    else { artist = null; title = info; }
                }
                continue;
            }
            if (line.StartsWith('#')) continue;
            entries.Add(new M3uEntry(line, title, artist, duration));
            title = artist = null;
            duration = null;
        }
        return entries;
    }

    public static (List<Track> Matched, int Total) Match(IReadOnlyList<M3uEntry> entries, IReadOnlyList<Track> library, string? baseDirectory = null)
    {
        var byUri = new Dictionary<string, Track>(StringComparer.OrdinalIgnoreCase);
        var byFile = new Dictionary<string, List<Track>>(StringComparer.OrdinalIgnoreCase);
        var byArtistTitle = new Dictionary<string, List<Track>>(StringComparer.OrdinalIgnoreCase);
        var byTitle = new Dictionary<string, List<Track>>(StringComparer.OrdinalIgnoreCase);

        foreach (var t in library)
        {
            byUri.TryAdd(NormalizeSlash(t.Uri), t);
            var file = FileNameOf(t.Uri);
            if (file.Length > 0) Add(byFile, file, t);
            if (t.Title.Length > 0)
            {
                Add(byTitle, t.Title.Trim(), t);
                if (t.Artist.Length > 0) Add(byArtistTitle, $"{t.Artist.Trim()}\u001f{t.Title.Trim()}", t);
            }
        }

        var matched = new List<Track>();
        foreach (var e in entries)
        {
            var raw = UnwrapFileUri(e.PathOrUri);
            var norm = NormalizeSlash(raw);
            Track? hit = null;

            if (byUri.TryGetValue(norm, out var exact)) hit = exact;
            else if (!string.IsNullOrEmpty(baseDirectory) && !IsAbsolute(raw))
            {
                try
                {
                    var combined = NormalizeSlash(Path.GetFullPath(Path.Combine(baseDirectory, raw)));
                    if (byUri.TryGetValue(combined, out var rel)) hit = rel;
                }
                catch (ArgumentException) { }
            }

            if (hit is null)
            {
                var name = FileNameOf(raw);
                if (name.Length > 0 && byFile.TryGetValue(name, out var candidates))
                    hit = PickByDuration(candidates, e.DurationSeconds);
            }

            if (hit is null && !string.IsNullOrWhiteSpace(e.TitleHint))
            {
                if (!string.IsNullOrWhiteSpace(e.ArtistHint) && byArtistTitle.TryGetValue($"{e.ArtistHint}\u001f{e.TitleHint}", out var at))
                    hit = PickByDuration(at, e.DurationSeconds);
                else if (byTitle.TryGetValue(e.TitleHint, out var tt))
                    hit = PickByDuration(tt, e.DurationSeconds);
            }

            if (hit != null) matched.Add(hit);
        }
        return (matched, entries.Count);
    }

    private static void Add(Dictionary<string, List<Track>> map, string key, Track t)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = [];
        list.Add(t);
    }

    private static Track PickByDuration(List<Track> list, int? seconds)
    {
        if (list.Count == 1 || seconds is null or <= 0) return list[0];
        return list.OrderBy(t => Math.Abs(t.DurationMs / 1000.0 - seconds.Value)).First();
    }

    private static string UnwrapFileUri(string value)
    {
        if (!value.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) return value;
        try { return new Uri(value).LocalPath; } catch (UriFormatException) { return value; }
    }

    private static bool IsAbsolute(string value) =>
        value.StartsWith("src://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("content:", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith(@"\\", StringComparison.Ordinal) || (value.Length >= 2 && value[1] == ':') || value.StartsWith('/');

    private static string NormalizeSlash(string s) => s.Replace('\\', '/');

    private static string FileNameOf(string path)
    {
        var s = NormalizeSlash(path);
        var i = s.LastIndexOf('/');
        return i >= 0 ? s[(i + 1)..] : s;
    }
}
