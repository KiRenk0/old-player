using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using OldPlayer.Core.Library;

namespace OldPlayer.Core.Sources;

/// <summary>A release that may be the one.</summary>
public sealed record ReleaseHit(string Id, string Title, string Artist, string Date, string Country, string Format, int Tracks, int Score);

public sealed record ReleaseTrack(int Disc, int No, string Title, string Artist, long LengthMs, string RecordingId, string TrackId);

public sealed record ReleaseInfo(string Id, string GroupId, string Title, string Artist, string ArtistId, string Date, string Country, string Label, string CatalogNumber, string Barcode, string Genre,
    IReadOnlyList<ReleaseTrack> Tracks);

/// <summary>What a fingerprint is known as.</summary>
public sealed record SoundHit(string Id, double Score, string RecordingId, string Title, string Artist, IReadOnlyList<string> ReleaseIds);

/// <summary>
/// Looks tags up at MusicBrainz, and songs by their sound at AcoustID. Both are asked only after the user has switched this on:
/// MusicBrainz gets the artist, album and title, AcoustID a fingerprint and the length. shared/testdata/tools.json checks how the answers are read.
/// </summary>
public static class TagLookup
{
    // ---- asking --------------------------------------------------------------------------------

    public static async Task<IReadOnlyList<ReleaseHit>> Search(string artist, string album, int tracks, CancellationToken cancel) =>
        Hits(await OnlineCovers.AskMusicBrainz($"release/?query={Uri.EscapeDataString(QueryFor(artist, album, tracks))}&fmt=json&limit=15", cancel));

    public static async Task<IReadOnlyList<ReleaseHit>> SearchSong(string artist, string title, CancellationToken cancel) =>
        SongHits(await OnlineCovers.AskMusicBrainz($"recording/?query={Uri.EscapeDataString(SongQueryFor(artist, title))}&fmt=json&limit=15", cancel));

    public static async Task<ReleaseInfo?> Release(string id, CancellationToken cancel) =>
        ReadRelease(await OnlineCovers.AskMusicBrainz($"release/{Uri.EscapeDataString(id)}?inc=recordings+artist-credits+labels+release-groups+genres&fmt=json", cancel));

    /// <summary>Releases of a CD, by the lengths of its tracks.</summary>
    public static async Task<IReadOnlyList<ReleaseHit>> Disc(string discId, CancellationToken cancel) =>
        Hits(await OnlineCovers.AskMusicBrainz($"discid/{Uri.EscapeDataString(discId)}?inc=artist-credits&fmt=json", cancel));

    public static Task<byte[]?> Cover(string releaseId, CancellationToken cancel) => OnlineCovers.Front($"release/{Uri.EscapeDataString(releaseId)}/front-500", cancel);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <param name="key">The user's own application key from acoustid.org.</param>
    public static async Task<IReadOnlyList<SoundHit>> BySound(string key, string fingerprint, int seconds, CancellationToken cancel)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client"] = key, ["format"] = "json", ["duration"] = seconds.ToString(CultureInfo.InvariantCulture), ["fingerprint"] = fingerprint, ["meta"] = "recordings releaseids compress",
        });
        using var answer = await Http.PostAsync("https://api.acoustid.org/v2/lookup", form, cancel);
        return ReadSound(await answer.Content.ReadAsStringAsync(cancel));
    }

    public static string QueryFor(string artist, string album, int tracks)
    {
        var parts = new List<string>();
        if (album.Trim().Length > 0) parts.Add($"release:\"{OnlineCovers.EscapeQuery(album.Trim())}\"");
        if (artist.Trim().Length > 0) parts.Add($"artist:\"{OnlineCovers.EscapeQuery(artist.Trim())}\"");
        // Only moves the right edition up; a wrong number must not hide the album.
        return string.Join(" AND ", parts) + (tracks > 0 && parts.Count > 0 ? $" OR ({string.Join(" AND ", parts)} AND tracks:{tracks})" : "");
    }

    public static string SongQueryFor(string artist, string title) =>
        $"recording:\"{OnlineCovers.EscapeQuery(title.Trim())}\"" + (artist.Trim().Length > 0 ? $" AND artist:\"{OnlineCovers.EscapeQuery(artist.Trim())}\"" : "");

    // ---- reading the answers -------------------------------------------------------------------

    private static string Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    private static int Number(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? (int)d : 0;
    private static IEnumerable<JsonElement> List(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray()] : [];
    private static JsonElement Inner(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;

    /// <summary>"Queen feat. David Bowie": names and what stands between them.</summary>
    private static string Credit(JsonElement e) => string.Concat(List(e, "artist-credit").Select(c => (Text(c, "name") is { Length: > 0 } n ? n : Text(Inner(c, "artist"), "name")) + Text(c, "joinphrase")));

    private static T Parse<T>(string json, T nothing, Func<JsonElement, T> read)
    {
        try { using var doc = JsonDocument.Parse(json); return read(doc.RootElement); }
        catch (JsonException) { return nothing; }
    }

    private static ReleaseHit Hit(JsonElement r, int score) => new(Text(r, "id"), Text(r, "title"), Credit(r), Text(r, "date"), Text(r, "country"),
        string.Join(" + ", List(r, "media").Select(m => Text(m, "format")).Where(f => f.Length > 0)), Number(r, "track-count") is > 0 and var n ? n : List(r, "media").Sum(m => Number(m, "track-count")), score);

    public static IReadOnlyList<ReleaseHit> Hits(string json) => Parse<IReadOnlyList<ReleaseHit>>(json, [], root =>
        [.. List(root, "releases").Where(r => Text(r, "id").Length > 0).Select(r => Hit(r, Number(r, "score")))]);

    /// <summary>The releases a song is on, each once, in the order they came.</summary>
    public static IReadOnlyList<ReleaseHit> SongHits(string json) => Parse<IReadOnlyList<ReleaseHit>>(json, [], root =>
        [.. List(root, "recordings").SelectMany(s => List(s, "releases").Where(r => Text(r, "id").Length > 0)
            .Select(r => Hit(r, Number(s, "score")) is var h && h.Artist.Length == 0 ? h with { Artist = Credit(s) } : h)).DistinctBy(h => h.Id)]);

    public static ReleaseInfo? ReadRelease(string json) => Parse<ReleaseInfo?>(json, null, r =>
    {
        if (Text(r, "id") is not { Length: > 0 } id) return null;
        var tracks = new List<ReleaseTrack>();
        foreach (var (m, i) in List(r, "media").Select((m, i) => (m, i)))
            foreach (var t in List(m, "tracks"))
            {
                var song = Inner(t, "recording");
                tracks.Add(new ReleaseTrack(Number(m, "position") is > 0 and var disc ? disc : i + 1, Number(t, "position"), Text(t, "title") is { Length: > 0 } title ? title : Text(song, "title"),
                    Credit(t) is { Length: > 0 } by ? by : Credit(song) is { Length: > 0 } by2 ? by2 : Credit(r), Number(t, "length") is > 0 and var ms ? ms : Number(song, "length"), Text(song, "id"), Text(t, "id")));
            }
        var label = List(r, "label-info").FirstOrDefault();
        var group = Inner(r, "release-group");
        static string Genre(JsonElement e) => List(e, "genres").OrderByDescending(g => Number(g, "count")).Select(g => Text(g, "name")).FirstOrDefault() ?? "";
        return new ReleaseInfo(id, Text(group, "id"), Text(r, "title"), Credit(r), Text(Inner(List(r, "artist-credit").FirstOrDefault(), "artist"), "id"), Text(r, "date"), Text(r, "country"),
            Text(Inner(label, "label"), "name"), Text(label, "catalog-number"), Text(r, "barcode"), TitleFormat.Caps(Genre(r) is { Length: > 0 } g ? g : Genre(group), true), tracks);
    });

    /// <exception cref="InvalidDataException">With what AcoustID did not like, such as a wrong key.</exception>
    public static IReadOnlyList<SoundHit> ReadSound(string json)
    {
        var problem = Parse(json, "?", r => Text(r, "status") == "ok" ? "" : Text(Inner(r, "error"), "message") is { Length: > 0 } m ? m : "?");
        if (problem.Length > 0) throw new InvalidDataException(problem == "?" ? Tr("AcoustID 的回复无法识别", "The answer from AcoustID makes no sense") : $"AcoustID: {problem}");
        return Parse<IReadOnlyList<SoundHit>>(json, [], root => [.. List(root, "results").SelectMany(r => List(r, "recordings").Where(s => Text(s, "title").Length > 0).Select(s =>
            new SoundHit(Text(r, "id"), Inner(r, "score") is { ValueKind: JsonValueKind.Number } n ? n.GetDouble() : 0, Text(s, "id"), Text(s, "title"),
                string.Concat(List(s, "artists").Select(a => Text(a, "name") + Text(a, "joinphrase"))), [.. List(s, "releases").Select(x => Text(x, "id")).Where(x => x.Length > 0)])))
            .OrderByDescending(h => h.Score)]);
    }

    // ---- which song is which -------------------------------------------------------------------

    /// <summary>For each song the place of its track in the release, or -1. No track is given twice.</summary>
    public static int[] Match(IReadOnlyList<Track> songs, ReleaseInfo release)
    {
        var pairs = new List<(double Score, int Song, int Track)>();
        for (var s = 0; s < songs.Count; s++)
            for (var t = 0; t < release.Tracks.Count; t++)
                if (Likeness(songs[s], release.Tracks[t]) is var score && score >= 0.4) pairs.Add((score, s, t));
        var result = Enumerable.Repeat(-1, songs.Count).ToArray();
        var used = new HashSet<int>();
        foreach (var (_, s, t) in pairs.OrderByDescending(p => p.Score).ThenBy(p => p.Song).ThenBy(p => p.Track))
            if (result[s] < 0 && used.Add(t)) result[s] = t;
        return result;
    }

    /// <summary>From 0 to 1: half for the title, the rest for length and number.</summary>
    internal static double Likeness(Track song, ReleaseTrack track)
    {
        var title = Similar(song.Title.Length > 0 ? song.Title : TitleFields.Bare(TitleFields.NameOf(song.Uri)), track.Title);
        var length = song.DurationMs <= 0 || track.LengthMs <= 0 ? 0.5 : Math.Max(0, 1 - Math.Abs(song.DurationMs - track.LengthMs) / 15000.0);
        var number = song.TrackNo == track.No ? song.DiscNo == 0 || song.DiscNo == track.Disc ? 1 : 0.5 : 0;
        return Math.Round(0.5 * title + 0.3 * length + 0.2 * number, 6);
    }

    /// <summary>How alike two titles are, whatever their case and punctuation.</summary>
    internal static double Similar(string a, string b)
    {
        static int[] Plain(string s) => [.. s.ToLowerInvariant().EnumerateRunes().Where(Rune.IsLetterOrDigit).Select(r => r.Value).Take(200)];
        var (x, y) = (Plain(a), Plain(b));
        if (x.Length == 0 || y.Length == 0) return 0;
        var row = Enumerable.Range(0, y.Length + 1).ToArray();
        for (var i = 1; i <= x.Length; i++)
        {
            var corner = row[0];
            row[0] = i;
            for (var j = 1; j <= y.Length; j++)
            {
                var above = row[j];
                row[j] = Math.Min(Math.Min(above, row[j - 1]) + 1, corner + (x[i - 1] == y[j - 1] ? 0 : 1));
                corner = above;
            }
        }
        return 1 - row[y.Length] / (double)Math.Max(x.Length, y.Length);
    }

    /// <summary>The tags a song gets as this track. Only what the release knows is in it.</summary>
    public static SortedDictionary<string, string> TagsOf(ReleaseInfo r, ReleaseTrack t)
    {
        var tags = new SortedDictionary<string, string>(StringComparer.Ordinal);
        void Put(string name, string value) { if (value.Length > 0) tags[name] = value; }
        Put(TagFields.Title, t.Title);
        Put(TagFields.Artist, t.Artist);
        Put(TagFields.Album, r.Title);
        Put(TagFields.AlbumArtist, r.Artist);
        Put(TagFields.Date, r.Date);
        Put(TagFields.Genre, r.Genre);
        Put(TagFields.TrackNo, t.No > 0 ? t.No.ToString(CultureInfo.InvariantCulture) : "");
        Put("TOTALTRACKS", r.Tracks.Count(x => x.Disc == t.Disc).ToString(CultureInfo.InvariantCulture));
        Put(TagFields.DiscNo, t.Disc.ToString(CultureInfo.InvariantCulture));
        Put("TOTALDISCS", r.Tracks.Max(x => x.Disc).ToString(CultureInfo.InvariantCulture));
        Put("LABEL", r.Label);
        Put("CATALOGNUMBER", r.CatalogNumber);
        Put("BARCODE", r.Barcode);
        Put("MUSICBRAINZ_ALBUMID", r.Id);
        Put("MUSICBRAINZ_ALBUMARTISTID", r.ArtistId);
        Put("MUSICBRAINZ_RELEASEGROUPID", r.GroupId);
        Put("MUSICBRAINZ_TRACKID", t.RecordingId);
        Put("MUSICBRAINZ_RELEASETRACKID", t.TrackId);
        return tags;
    }
}
