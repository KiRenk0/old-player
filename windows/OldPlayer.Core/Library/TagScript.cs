using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OldPlayer.Core.Library;

/// <summary>A song's tags as names and values, the ones with columns of their own included. Names follow TagLib's property map.</summary>
public static class TagFields
{
    public const string Title = "TITLE", Artist = "ARTIST", Album = "ALBUM", AlbumArtist = "ALBUMARTIST", Genre = "GENRE", Composer = "COMPOSER", Date = "DATE", TrackNo = "TRACKNUMBER", DiscNo = "DISCNUMBER";
    /// <summary>Offered in menus, in this order.</summary>
    public static readonly IReadOnlyList<string> Known = [Title, Artist, Album, AlbumArtist, TrackNo, "TOTALTRACKS", DiscNo, "TOTALDISCS", Date, Genre, Composer, "COMMENT", "LABEL", "COPYRIGHT", "ISRC", "BPM", "MOOD", "LYRICIST", "CONDUCTOR", "REMIXER", "GROUPING"];

    /// <summary>The name as it is stored: "album artist" and "Year" mean what a listener thinks they mean.</summary>
    public static string NameOf(string typed) => TagSet.NameOf(typed) switch
    {
        "ALBUM ARTIST" or "ALBUM_ARTIST" => AlbumArtist, "TRACK" or "TRACK NUMBER" => TrackNo, "DISC" or "DISC NUMBER" => DiscNo, "YEAR" => Date, var name => name,
    };

    public static SortedDictionary<string, string> Of(Track t)
    {
        var all = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in t.Tags.Items) all[name] = value;
        void Put(string name, string value) { if (value.Length > 0) all[name] = value; }
        Put(Title, t.Title);
        Put(Artist, t.Artist);
        Put(Album, t.Album);
        Put(AlbumArtist, t.AlbumArtist);
        Put(Genre, t.Genre);
        Put(Composer, t.Composer);
        if (!all.ContainsKey(Date) && t.Year > 0) Put(Date, t.Year.ToString(CultureInfo.InvariantCulture));
        if (t.TrackNo > 0) Put(TrackNo, t.TrackNo.ToString(CultureInfo.InvariantCulture));
        if (t.DiscNo > 0) Put(DiscNo, t.DiscNo.ToString(CultureInfo.InvariantCulture));
        return all;
    }

    /// <summary>The song as it would be with these tags instead of its own.</summary>
    public static Track Put(Track t, IReadOnlyDictionary<string, string> tags)
    {
        string Text(string name) => tags.GetValueOrDefault(name, "");
        int Number(string name) => (int)Math.Clamp(TitleFormat.Int(Text(name)), 0, 99999);
        return t with
        {
            Title = Text(Title), Artist = Text(Artist), Album = Text(Album), AlbumArtist = Text(AlbumArtist), Genre = Text(Genre), Composer = Text(Composer),
            Year = Text(Date) is { Length: >= 4 } date ? (int)TitleFormat.Int(date[..4]) : 0, TrackNo = Number(TrackNo), DiscNo = Number(DiscNo), Tags = TagSet.From(tags),
        };
    }
}

public enum TagAction { Set, Remove, Keep, Replace, Guess, Number, Case, Trim }

/// <summary>
/// One step of a tag script. What <c>Text</c> and <c>With</c> mean depends on the action: Set writes the pattern Text; Remove
/// drops Field; Keep drops all but the fields in Text; Replace puts With for Text; Guess reads the file name after the pattern
/// Text; Number counts from Text, afresh for each "album" or "disc" in With; Case makes With: title, first, upper or lower.
/// A Field of "*" means all of them.
/// </summary>
public sealed record TagStep(TagAction Do, string Field = "", string Text = "", string With = "");

/// <summary>A tag before and after. An empty New removes it.</summary>
public sealed record TagChange(Track Track, string Field, string Old, string New);

/// <summary>Changes the tags of many songs by steps. Only works out what would change; writing is up to the caller.</summary>
public static class TagScript
{
    /// <exception cref="FormatException">With a message for the user.</exception>
    public static IReadOnlyList<TagChange> Run(IReadOnlyList<Track> songs, IReadOnlyList<TagStep> steps)
    {
        var before = songs.Select(TagFields.Of).ToList();
        var now = before.Select(b => new SortedDictionary<string, string>(b, StringComparer.Ordinal)).ToList();
        foreach (var step in steps) Do(songs, now, step);
        var changes = new List<TagChange>();
        for (var i = 0; i < songs.Count; i++)
            foreach (var name in before[i].Keys.Union(now[i].Keys).Order(StringComparer.Ordinal))
                if ((before[i].GetValueOrDefault(name, ""), now[i].GetValueOrDefault(name, "")) is var (old, fresh) && old != fresh) changes.Add(new TagChange(songs[i], name, old, fresh));
        return changes;
    }

    private static void Do(IReadOnlyList<Track> songs, List<SortedDictionary<string, string>> all, TagStep step)
    {
        var field = step.Field.Trim() == "*" ? "*" : TagFields.NameOf(step.Field);
        if (field.Length == 0 && step.Do is not (TagAction.Keep or TagAction.Guess or TagAction.Number)) throw new FormatException(Tr("请填写字段名", "A field name is missing"));
        void Each(Func<string, string> change)
        {
            foreach (var tags in all)
                foreach (var name in field == "*" ? tags.Keys.ToArray() : tags.ContainsKey(field) ? [field] : [])
                    Write(tags, name, change(tags[name]));
        }
        switch (step.Do)
        {
            case TagAction.Set:
                if (field == "*") throw new FormatException(Tr("请填写字段名", "A field name is missing"));
                var pattern = TitleFormat.Parse(step.Text);
                for (var i = 0; i < all.Count; i++) Write(all[i], field, pattern.Apply(TagFields.Put(songs[i], all[i]), new FormatScene(TimeZoneInfo.Utc)));
                break;
            case TagAction.Remove: Each(_ => ""); break;
            case TagAction.Keep:
                var kept = step.Text.Split([';', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(TagFields.NameOf).ToHashSet();
                foreach (var tags in all) foreach (var name in tags.Keys.Where(n => !kept.Contains(n)).ToArray()) tags.Remove(name);
                break;
            case TagAction.Replace:
                if (step.Text.Length == 0) throw new FormatException(Tr("请填写要查找的文字", "The text to look for is missing"));
                Each(v => v.Replace(step.Text, step.With, StringComparison.Ordinal));
                break;
            case TagAction.Guess:
                var guess = NameGuess.Parse(step.Text);
                for (var i = 0; i < all.Count; i++) foreach (var (name, value) in guess.Read(songs[i].Uri) ?? []) Write(all[i], name, value);
                break;
            case TagAction.Number:
                if (field.Length == 0) field = TagFields.TrackNo;
                var first = step.Text.Trim().Length == 0 ? 1 : TitleFormat.Int(step.Text);
                var next = new Dictionary<string, long>();
                for (var i = 0; i < all.Count; i++)
                {
                    var group = step.With is "album" or "disc" ? TagFields.Put(songs[i], all[i]).AlbumKey + (step.With == "disc" ? "\u001f" + all[i].GetValueOrDefault(TagFields.DiscNo) : "") : "";
                    var n = next.GetValueOrDefault(group, first);
                    next[group] = n + 1;
                    Write(all[i], field, n.ToString(CultureInfo.InvariantCulture));
                }
                break;
            case TagAction.Case:
                Each(v => step.With switch { "upper" => v.ToUpperInvariant(), "lower" => v.ToLowerInvariant(), "first" => First(v), _ => TitleFormat.Caps(v, true) });
                break;
            case TagAction.Trim:
                Each(v => Regex.Replace(v, "[ \t\u3000]+", " ").Trim(' '));
                break;
        }
    }

    private static string First(string s)
    {
        var text = new StringBuilder();
        foreach (var r in s.EnumerateRunes()) text.Append(text.Length == 0 ? r.ToString().ToUpperInvariant() : r.ToString().ToLowerInvariant());
        return text.ToString();
    }

    private static void Write(SortedDictionary<string, string> tags, string name, string value)
    {
        if (value.Trim(' ').Length == 0) tags.Remove(name); else tags[name] = value;
    }

    // ---- keeping scripts -----------------------------------------------------------------------

    public static string Write(IEnumerable<TagStep> steps) => new JsonArray([.. steps.Select(s => (JsonNode)new JsonObject
        { ["do"] = s.Do.ToString().ToLowerInvariant(), ["field"] = s.Field, ["text"] = s.Text, ["with"] = s.With })]).ToJsonString();

    /// <summary>Steps this version does not know are left out.</summary>
    public static List<TagStep> Read(string json)
    {
        JsonArray? all;
        try { all = JsonNode.Parse(json) as JsonArray; } catch (System.Text.Json.JsonException) { return []; }
        static string Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
        return [.. (all ?? []).OfType<JsonObject>().Where(o => Enum.GetNames<TagAction>().Any(n => n.ToLowerInvariant() == Text(o["do"])))
            .Select(o => new TagStep(Enum.Parse<TagAction>(Text(o["do"]), true), Text(o["field"]), Text(o["text"]), Text(o["with"])))];
    }
}

/// <summary>Reads tags out of file names: "%artist%/%album%/%tracknumber% - %title%". A field that is to be ignored is called %dummy%.</summary>
public sealed class NameGuess
{
    private readonly Regex _regex;
    private readonly List<string> _fields;
    private NameGuess(Regex regex, List<string> fields) => (_regex, _fields) = (regex, fields);

    public static NameGuess Parse(string pattern)
    {
        var text = new StringBuilder("(?:^|/)");
        var fields = new List<string>();
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i] == '\\' ? '/' : pattern[i];
            if (c != '%') { text.Append("^$.|?*+()[]{}/-#".Contains(c) ? $"\\{c}" : c.ToString()); continue; }
            var end = pattern.IndexOf('%', i + 1);
            if (end < 0) throw new FormatException(Tr("缺少“%”", "Missing “%”"));
            var name = TagFields.NameOf(pattern[(i + 1)..end]);
            fields.Add(name is "DUMMY" ? "" : name);
            text.Append(name is TagFields.TrackNo or TagFields.DiscNo or TagFields.Date or "TOTALTRACKS" or "TOTALDISCS" ? "([0-9]+)" : "([^/]+?)");
            i = end;
        }
        if (fields.Count == 0) throw new FormatException(Tr("格式里要有 %字段%", "The pattern needs a %field%"));
        return new NameGuess(new Regex(text.Append('$').ToString(), RegexOptions.CultureInvariant), fields);
    }

    /// <summary>Null when the name does not look like the pattern.</summary>
    public IReadOnlyList<KeyValuePair<string, string>>? Read(string path)
    {
        path = path.Replace('\\', '/');
        if (path.LastIndexOf('.') is var dot && dot > path.LastIndexOf('/') + 1) path = path[..dot];
        var m = _regex.Match(path);
        if (!m.Success) return null;
        var found = new List<KeyValuePair<string, string>>();
        for (var i = 0; i < _fields.Count; i++)
            if (_fields[i].Length > 0 && m.Groups[i + 1].Value.Trim(' ') is { Length: > 0 } value)
                found.Add(new(_fields[i], _fields[i] is TagFields.TrackNo or TagFields.DiscNo ? TitleFormat.Int(value).ToString(CultureInfo.InvariantCulture) : value));
        return found;
    }
}
