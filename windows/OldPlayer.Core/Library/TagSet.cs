namespace OldPlayer.Core.Library;

/// <summary>
/// A song's tags beyond the ones the library has columns for. Names are in capitals. Compares by content, because
/// songs are records and lists look them up by equality.
/// </summary>
public sealed class TagSet : IEquatable<TagSet>
{
    public static readonly TagSet Empty = new([]);
    private const int Most = 64, LongestValue = 1000;

    // Kept elsewhere: in columns, in the lyric view, or as the cover.
    private static readonly HashSet<string> Elsewhere =
    [
        "TITLE", "ARTIST", "ALBUM", "ALBUMARTIST", "ALBUM ARTIST", "ALBUM_ARTIST", "GENRE", "COMPOSER", "YEAR", "TRACK", "TRACKNUMBER", "DISC", "DISCNUMBER",
        "UNSYNCEDLYRICS", "UNSYNCED LYRICS", "SYNCEDLYRICS", "METADATA_BLOCK_PICTURE", "COVERART", "COVERARTMIME",
        // What containers say about themselves.
        "MAJOR_BRAND", "MINOR_VERSION", "COMPATIBLE_BRANDS", "HANDLER_NAME", "VENDOR_ID", "CREATION_TIME",
    ];

    /// <summary>TagLib and FFmpeg call some tags differently; TagLib's names win.</summary>
    private static readonly Dictionary<string, string> SameAs = new()
    {
        ["PUBLISHER"] = "LABEL", ["ENCODER"] = "ENCODING", ["ENCODED_BY"] = "ENCODEDBY", ["ENCODED-BY"] = "ENCODEDBY", ["TRACKTOTAL"] = "TOTALTRACKS", ["DISCTOTAL"] = "TOTALDISCS",
        ["ALBUM-SORT"] = "ALBUMSORT", ["ARTIST-SORT"] = "ARTISTSORT", ["TITLE-SORT"] = "TITLESORT", ["SORT_ALBUM"] = "ALBUMSORT", ["SORT_ARTIST"] = "ARTISTSORT", ["SORT_NAME"] = "TITLESORT",
        ["TBPM"] = "BPM", ["TMPO"] = "BPM", ["TSRC"] = "ISRC", ["TMOO"] = "MOOD", ["TKEY"] = "INITIALKEY", ["TEXT"] = "LYRICIST", ["TPE4"] = "REMIXER", ["TMED"] = "MEDIA",
        ["TIT3"] = "SUBTITLE", ["TDOR"] = "ORIGINALDATE", ["GRP1"] = "GROUPING",
        ["MUSICBRAINZ ALBUM ID"] = "MUSICBRAINZ_ALBUMID", ["MUSICBRAINZ ARTIST ID"] = "MUSICBRAINZ_ARTISTID", ["MUSICBRAINZ ALBUM ARTIST ID"] = "MUSICBRAINZ_ALBUMARTISTID",
        ["MUSICBRAINZ RELEASE GROUP ID"] = "MUSICBRAINZ_RELEASEGROUPID", ["MUSICBRAINZ RELEASE TRACK ID"] = "MUSICBRAINZ_RELEASETRACKID", ["MUSICBRAINZ TRACK ID"] = "MUSICBRAINZ_TRACKID",
        ["MUSICBRAINZ DISC ID"] = "MUSICBRAINZ_DISCID", ["ACOUSTID ID"] = "ACOUSTID_ID", ["ACOUSTID FINGERPRINT"] = "ACOUSTID_FINGERPRINT",
    };
    private static readonly string[] ElsewhereStarts = ["LYRICS", "REPLAYGAIN_", "ITUN", "COVER ART"];

    private readonly SortedDictionary<string, string> _items;
    private TagSet(IEnumerable<KeyValuePair<string, string>> items)
    {
        _items = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in items) _items[name] = value;
    }

    public int Count => _items.Count;
    public IEnumerable<KeyValuePair<string, string>> Items => _items;
    public string? this[string name] => _items.Count == 0 ? null : _items.GetValueOrDefault(name.ToUpperInvariant());

    /// <summary>Rows as they were stored.</summary>
    public static TagSet Stored(IEnumerable<KeyValuePair<string, string>> rows) => new(rows);

    /// <summary>The name a tag goes by here, whatever its file calls it.</summary>
    internal static string NameOf(string rawName)
    {
        var name = rawName.Trim().ToUpperInvariant();
        if (name.StartsWith("WM/", StringComparison.Ordinal)) name = name[3..];
        return SameAs.GetValueOrDefault(name, name);
    }

    /// <summary>Picks what is worth keeping from everything a file says. Repeated names become one value, joined with " / ".</summary>
    /// <param name="whole">Keeps long and numerous values too, for copying tags from file to file.</param>
    public static TagSet From(IEnumerable<KeyValuePair<string, string>> raw, bool whole = false)
    {
        var kept = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (rawName, rawValue) in raw)
        {
            var name = NameOf(rawName);
            var value = rawValue.Trim('\0', ' ', '\r', '\n');
            // "3/12" holds the album's length as well, which has no column.
            if (name is "TRACK" or "TRACKNUMBER" or "DISC" or "DISCNUMBER" && value.IndexOf('/') is > 0 and var slash)
                (name, value) = (name.StartsWith('T') ? "TOTALTRACKS" : "TOTALDISCS", value[(slash + 1)..].Trim(' ').TrimStart('0'));
            if (name.Length is 0 or > 60 || value.Length == 0 || value.Contains('\uFFFD') || Elsewhere.Contains(name) || ElsewhereStarts.Any(s => name.StartsWith(s, StringComparison.Ordinal))) continue;
            if (name == "DATE" && value.Length <= 4) continue; // the year has its own column
            if (!whole && value.Length > LongestValue) value = value[..LongestValue];
            if (!kept.TryGetValue(name, out var values)) kept[name] = values = [];
            if (!values.Contains(value)) values.Add(value);
        }
        return kept.Count == 0 ? Empty : new TagSet(kept.Take(whole ? int.MaxValue : Most).Select(k => KeyValuePair.Create(k.Key, string.Join(" / ", k.Value))));
    }

    public bool Equals(TagSet? other) => other != null && (ReferenceEquals(this, other) || _items.Count == other._items.Count && _items.SequenceEqual(other._items));
    public override bool Equals(object? obj) => Equals(obj as TagSet);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var (name, value) in _items) { hash.Add(name); hash.Add(value); }
        return hash.ToHashCode();
    }
}
