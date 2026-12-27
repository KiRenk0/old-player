namespace OldPlayer.Core.Library;

/// <summary>How the listener wants the library shown. It only hides and groups: ratings and play counts of hidden songs stay.</summary>
public sealed record LibraryRules
{
    public static readonly LibraryRules None = new();
    /// <summary>Offered when splitting is switched on.</summary>
    public static readonly IReadOnlyList<string> UsualSeparators = [" / ", ";", "、", "&", "feat.", "ft."];

    /// <summary>What stands between two artists, such as "&amp;" or "feat.". Names are left whole when empty.</summary>
    public IReadOnlyList<string> ArtistSeparators { get; init; } = [];
    /// <summary>Names that hold a separator but are one artist, such as "Simon &amp; Garfunkel".</summary>
    public IReadOnlyList<string> ArtistExceptions { get; init; } = [];
    /// <summary>Whether "Rock / Pop" is listed under both.</summary>
    public bool SplitGenres { get; init; }
    public IReadOnlyList<string> ExcludedFolders { get; init; } = [];
    /// <summary>Songs shorter than this are not shown; 0 shows all.</summary>
    public int ShortestSeconds { get; init; }

    public bool Shows(Track t) => !(t.DurationMs > 0 && t.DurationMs < ShortestSeconds * 1000L) && !Excludes(t.Uri);

    public bool Excludes(string uri)
    {
        if (ExcludedFolders.Count == 0) return false;
        var path = uri.Replace('\\', '/').ToLowerInvariant();
        return ExcludedFolders.Any(f => f.Replace('\\', '/').TrimEnd('/').ToLowerInvariant() is { Length: > 0 } folder && path.StartsWith(folder + "/", StringComparison.Ordinal));
    }

    /// <summary>The artists named in one tag, in order and without repeats.</summary>
    public IReadOnlyList<string> Split(string names)
    {
        if (ArtistSeparators.Count == 0) return names.Length > 0 ? [names] : [];
        var parts = new List<string>();
        void Add(string part)
        {
            part = part.Trim(' ');
            // "A (feat. B)" leaves half a pair of brackets on each side.
            while (part.Length > 0 && (part[^1] is '(' or '[' || part[^1] == ')' && !part.Contains('(') || part[^1] == ']' && !part.Contains('['))) part = part[..^1].TrimEnd(' ');
            if (part.Length > 0 && !parts.Any(p => p.ToLowerInvariant() == part.ToLowerInvariant())) parts.Add(part);
        }
        var start = 0;
        for (var i = 0; i < names.Length;)
        {
            if (LongestAt(names, i, ArtistExceptions) is > 0 and var whole) { i += whole; continue; }
            if (LongestAt(names, i, ArtistSeparators) is > 0 and var gap) { Add(names[start..i]); i += gap; start = i; continue; }
            i++;
        }
        Add(names[start..]);
        return parts.Count > 0 ? parts : names.Length > 0 ? [names] : [];
    }

    /// <summary>Words only count where a word begins and ends: "ft" must not cut "Daft Punk".</summary>
    private static int LongestAt(string s, int at, IReadOnlyList<string> words)
    {
        var longest = 0;
        foreach (var w in words)
        {
            var end = at + w.Length;
            if (w.Length <= longest || end > s.Length || s[at..end].ToLowerInvariant() != w.ToLowerInvariant()) continue;
            if (char.IsLetterOrDigit(w[0]) && at > 0 && char.IsLetterOrDigit(s[at - 1])) continue;
            if (char.IsLetterOrDigit(w[^1]) && end < s.Length && char.IsLetterOrDigit(s[end])) continue;
            longest = w.Length;
        }
        return longest;
    }
}

public enum Facet { Artist, AlbumArtist, Album, Genre, Composer, Year, Decade, Format }

/// <summary>Songs that share a value. The key is empty for songs that have none.</summary>
public sealed record FacetGroup(string Key, IReadOnlyList<Track> Tracks);

/// <summary>The ways to look at the library. shared/testdata/views.json holds the answers all three ports must give.</summary>
public static class LibraryViews
{
    public static IReadOnlyList<string> ValuesOf(Track t, Facet facet, LibraryRules rules)
    {
        IReadOnlyList<string> values = facet switch
        {
            // Whole names go by the album's artist, as the artist list always has.
            Facet.Artist => rules.ArtistSeparators.Count == 0 ? [t.AlbumArtist.Length > 0 ? t.AlbumArtist : t.Artist] : rules.Split(t.Artist.Length > 0 ? t.Artist : t.AlbumArtist),
            Facet.AlbumArtist => [t.AlbumArtist.Length > 0 ? t.AlbumArtist : t.Artist],
            Facet.Album => [t.Album],
            Facet.Genre => rules.SplitGenres ? t.Genre.Split(" / ", StringSplitOptions.RemoveEmptyEntries) : [t.Genre],
            Facet.Composer => rules.Split(t.Composer),
            Facet.Year => [t.Year > 0 ? t.Year.ToString() : ""],
            Facet.Decade => [t.Year > 0 ? (t.Year / 10 * 10).ToString() : ""],
            _ => [t.Codec],
        };
        return values.Count > 0 ? values : [""];
    }

    /// <summary>In order of name, songs without a value last. A song with several values is in several groups.</summary>
    public static IReadOnlyList<FacetGroup> Group(IEnumerable<Track> tracks, Facet facet, LibraryRules rules)
    {
        var map = new Dictionary<string, (string Name, List<Track> Tracks)>();
        foreach (var t in tracks)
            foreach (var value in ValuesOf(t, facet, rules))
            {
                var key = value.ToLowerInvariant();
                if (!map.TryGetValue(key, out var group)) map[key] = group = (value, []);
                group.Tracks.Add(t);
            }
        return [.. map.Values.OrderBy(g => g.Name.Length == 0).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).Select(g => new FacetGroup(g.Name, g.Tracks))];
    }

    /// <summary>Songs that have one of the chosen values in every facet where something is chosen.</summary>
    public static IReadOnlyList<Track> Narrow(IEnumerable<Track> tracks, IReadOnlyDictionary<Facet, IReadOnlyCollection<string>> chosen, LibraryRules rules)
    {
        var wanted = chosen.Where(c => c.Value.Count > 0).Select(c => (c.Key, Keys: c.Value.Select(v => v.ToLowerInvariant()).ToHashSet())).ToList();
        return [.. tracks.Where(t => wanted.All(w => ValuesOf(t, w.Key, rules).Any(v => w.Keys.Contains(v.ToLowerInvariant()))))];
    }

    public static string NameOf(Facet facet) => facet switch
    {
        Facet.Artist => Tr("艺术家", "Artist"), Facet.AlbumArtist => Tr("专辑艺术家", "Album artist"), Facet.Album => Tr("专辑", "Album"), Facet.Genre => Tr("流派", "Genre"),
        Facet.Composer => Tr("作曲", "Composer"), Facet.Year => Tr("年份", "Year"), Facet.Decade => Tr("年代", "Decade"), _ => Tr("格式", "Format"),
    };

    public static string TitleOf(Facet facet, string key) => key.Length > 0 ? facet == Facet.Decade ? Tr($"{key} 年代", $"{key}s") : key : facet switch
    {
        Facet.Artist or Facet.AlbumArtist => Tr("未知艺术家", "Unknown artist"), Facet.Album => Tr("未知专辑", "Unknown album"), Facet.Genre => Tr("未知流派", "Unknown genre"),
        Facet.Composer => Tr("未知作曲", "Unknown composer"), Facet.Format => Tr("未知格式", "Unknown format"), _ => Tr("未知年份", "Unknown year"),
    };
}

/// <summary>A folder with songs somewhere below it.</summary>
public sealed class FolderNode(string name, string path)
{
    public string Name { get; private set; } = name;
    public string Path { get; } = path;
    public List<FolderNode> Folders { get; private set; } = [];
    public List<Track> Tracks { get; } = [];
    public bool Holds(Track t) => Path.Length == 0 || t.Uri.Replace('\\', '/').StartsWith(Path + "/", StringComparison.OrdinalIgnoreCase);
    public IEnumerable<Track> AllTracks => Folders.SelectMany(f => f.AllTracks).Concat(Tracks);

    /// <summary>The top holds no name; folders above the first one that matters are folded into its name.</summary>
    public static FolderNode Tree(IEnumerable<Track> tracks)
    {
        var top = new FolderNode("", "");
        foreach (var t in tracks)
        {
            var path = t.Uri.Replace('\\', '/');
            var at = top;
            // The server's id belongs to the first step of src://id/…
            var from = path.StartsWith("src://", StringComparison.Ordinal) ? 6 : path.StartsWith('/') ? 1 : 0;
            for (var slash = path.IndexOf('/', from); slash >= 0; slash = path.IndexOf('/', slash + 1))
            {
                var (name, full) = (path[(at.Path.Length > 0 ? at.Path.Length + 1 : 0)..slash], path[..slash]);
                var next = at.Folders.Find(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
                if (next is null) at.Folders.Add(next = new FolderNode(name, full));
                at = next;
            }
            at.Tracks.Add(t);
        }
        top.Folders = [.. top.Folders.Select(Fold)];
        top.Sort();
        return top;
    }

    private static FolderNode Fold(FolderNode f)
    {
        var name = f.Name;
        while (f.Tracks.Count == 0 && f.Folders.Count == 1) { f = f.Folders[0]; name += "/" + f.Name; }
        f.Name = name;
        return f;
    }

    private void Sort()
    {
        Folders = [.. Folders.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)];
        foreach (var f in Folders) f.Sort();
    }
}
