using System.Globalization;

namespace OldPlayer.Core.Library;

/// <summary>
/// A search with conditions, such as <c>artist IS Queen AND NOT %rating% LESS 4 SORT BY %date%</c>. Keywords are in
/// capitals. Text that names no field is an ordinary search and is left to the caller, so typing a title in capitals
/// keeps working.
/// </summary>
public sealed class TrackQuery
{
    private delegate bool Test(Track t, long now);

    private readonly Test _test;
    private readonly TitleFormat? _sort;
    private readonly bool _descending;
    private readonly FormatScene _scene;

    private TrackQuery(Test test, TitleFormat? sort, bool descending, FormatScene scene) => (_test, _sort, _descending, _scene) = (test, sort, descending, scene);

    public bool Sorts => _sort != null;
    public bool Matches(Track t, long? nowMs = null) => _test(t, nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    /// <summary>The matching songs, in the order the search asks for or else as they came.</summary>
    public IReadOnlyList<Track> Apply(IEnumerable<Track> tracks, long? nowMs = null)
    {
        var now = nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var hits = tracks.Where(t => _test(t, now));
        return _sort is null ? [.. hits] : Sort(hits, _sort, _descending, _scene);
    }

    /// <summary>Numbers come before text, and songs without a value come last whichever way it runs.</summary>
    public static IReadOnlyList<Track> Sort(IEnumerable<Track> tracks, TitleFormat by, bool descending, FormatScene? scene = null)
    {
        var keyed = tracks.Select(t =>
        {
            var text = by.Find(t, scene);
            var number = text is null ? null : Number(text, true);
            return (Track: t, Group: text is null ? 2 : number is null ? 1 : 0, Number: number ?? 0, Text: text ?? "");
        });
        var names = StringComparer.CurrentCultureIgnoreCase;
        var order = descending
            ? keyed.OrderBy(k => k.Group == 2).ThenByDescending(k => k.Group).ThenByDescending(k => k.Number).ThenByDescending(k => k.Text, names)
            : keyed.OrderBy(k => k.Group).ThenBy(k => k.Number).ThenBy(k => k.Text, names);
        return [.. order.Select(k => k.Track)];
    }

    /// <summary>Names of the extra tags that occur, so that they can be searched without percent signs.</summary>
    public static HashSet<string> NamesIn(IEnumerable<Track> tracks) => [.. tracks.SelectMany(t => t.Tags.Items).Select(i => i.Key.ToLowerInvariant())];

    /// <summary>Null with no error for an ordinary search; null with an error for a search that is not finished or makes no sense.</summary>
    public static TrackQuery? Parse(string text, IReadOnlySet<string>? tagNames, out string? error, FormatScene? scene = null)
    {
        error = null;
        var reader = new Reader(text, tagNames, scene ?? FormatScene.Plain);
        if (!reader.IsQuery) return null;
        try { return reader.All(); }
        catch (FormatException e) { error = e.Message; return null; }
    }

    /// <summary>For places that always hold a search: ordinary words look in every field, and one that makes no sense finds nothing.</summary>
    public static IReadOnlyList<Track> Find(string text, IReadOnlyCollection<Track> tracks, out bool sorted, long? nowMs = null, FormatScene? scene = null)
    {
        sorted = false;
        if (string.IsNullOrWhiteSpace(text)) return [.. tracks];
        if (Parse(text, NamesIn(tracks), out var error, scene) is { } q) { sorted = q.Sorts; return q.Apply(tracks, nowMs); }
        return error != null ? [] : [.. tracks.Where(t => Anywhere(t, text.Trim()))];
    }

    private static bool Has(string? text, string part) => text != null && text.Contains(part, StringComparison.CurrentCultureIgnoreCase);
    private static bool Same(string a, string b) => string.Equals(a.Trim(), b, StringComparison.CurrentCultureIgnoreCase);
    private static bool Anywhere(Track t, string part) => Has(t.Title, part) || Has(t.Artist, part) || Has(t.Album, part) || Has(t.AlbumArtist, part)
        || Has(t.Genre, part) || Has(t.Composer, part) || t.Tags.Items.Any(i => Has(i.Value, part));

    /// <summary>Reads "12", "-3.5" and "4:05" (as seconds). Unless the whole text must be a number, whatever follows is ignored.</summary>
    internal static double? Number(string s, bool whole)
    {
        s = s.Trim(' ');
        int i = s.StartsWith('-') ? 1 : 0, from = i;
        double n = 0;
        while (i < s.Length && char.IsAsciiDigit(s[i])) n = n * 10 + (s[i++] - '0');
        if (i == from) return null;
        while (i + 2 < s.Length && s[i] == ':' && char.IsAsciiDigit(s[i + 1]) && char.IsAsciiDigit(s[i + 2])) { n = n * 60 + (s[i + 1] - '0') * 10 + (s[i + 2] - '0'); i += 3; }
        if (i + 1 < s.Length && s[i] == '.' && char.IsAsciiDigit(s[i + 1]))
        {
            i++;
            for (var place = 0.1; i < s.Length && char.IsAsciiDigit(s[i]); place /= 10) n += (s[i++] - '0') * place;
        }
        return whole && i < s.Length ? null : s.StartsWith('-') ? -n : n;
    }

    /// <summary>The stretch of time meant by "2010", "2010-05", "2010-05-03" or a day with a time, as [From, To).</summary>
    internal static (long From, long To)? Span(string text, TimeZoneInfo zone)
    {
        var parts = text.Trim().Split('-', ' ', ':', 'T');
        if (parts.Length > 6 || parts[0].Length != 4) return null;
        var n = new[] { 1, 1, 1, 0, 0, 0 };
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length is 0 or > 4 || !parts[i].All(char.IsAsciiDigit)) return null;
            n[i] = int.Parse(parts[i], CultureInfo.InvariantCulture);
        }
        if (n[0] is < 1 or > 9998 || n[1] is < 1 or > 12 || n[2] < 1 || n[2] > DateTime.DaysInMonth(n[0], n[1]) || n[3] > 23 || n[4] > 59 || n[5] > 59) return null;
        var from = new DateTime(n[0], n[1], n[2], n[3], n[4], n[5], DateTimeKind.Unspecified);
        var to = parts.Length switch { 1 => from.AddYears(1), 2 => from.AddMonths(1), 3 => from.AddDays(1), 4 => from.AddHours(1), 5 => from.AddMinutes(1), _ => from.AddSeconds(1) };
        long Ms(DateTime d) => new DateTimeOffset(d, zone.GetUtcOffset(d)).ToUnixTimeMilliseconds();
        return (Ms(from), Ms(to));
    }

    // ---- reading -------------------------------------------------------------------------------

    private enum Kind { Word, Quoted, Field, Open, Close }
    private readonly record struct Token(Kind Kind, string Text);

    private sealed class Reader
    {
        private static readonly HashSet<string> Operators = ["HAS", "IS", "GREATER", "LESS", "EQUAL", "PRESENT", "MISSING", "BEFORE", "AFTER", "SINCE", "DURING"];
        private readonly List<Token> _tokens = [];
        private readonly IReadOnlySet<string>? _tagNames;
        private readonly FormatScene _scene;
        private readonly TimeZoneInfo _zone;
        private int _at;

        public Reader(string s, IReadOnlySet<string>? tagNames, FormatScene scene)
        {
            (_tagNames, _scene, _zone) = (tagNames, scene, scene.Zone ?? TimeZoneInfo.Local);
            for (var i = 0; i < s.Length;)
            {
                var c = s[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c is '(' or ')') { _tokens.Add(new Token(c == '(' ? Kind.Open : Kind.Close, c.ToString())); i++; continue; }
                if (c is '"' or '%' && s.IndexOf(c, i + 1) is > 0 and var end)
                {
                    _tokens.Add(new Token(c == '"' ? Kind.Quoted : Kind.Field, s[(i + 1)..end]));
                    i = end + 1;
                    continue;
                }
                var from = i;
                while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not ('(' or ')')) i++;
                _tokens.Add(new Token(Kind.Word, s[from..i]));
            }
            IsQuery = Looks();
        }

        public bool IsQuery { get; }

        private bool Is(int i, string word) => i < _tokens.Count && _tokens[i] == new Token(Kind.Word, word);
        private bool IsOperator(int i) => i < _tokens.Count && _tokens[i].Kind == Kind.Word && Operators.Contains(_tokens[i].Text);
        private int SortAt(int i) => !Is(i, "SORT") ? 0 : Is(i + 1, "BY") ? 2 : (Is(i + 1, "ASCENDING") || Is(i + 1, "DESCENDING")) && Is(i + 2, "BY") ? 3 : 0;
        private bool Ends(int i) => i >= _tokens.Count || _tokens[i].Kind is Kind.Open or Kind.Close || Is(i, "AND") || Is(i, "OR") || Is(i, "NOT") || SortAt(i) > 0;
        private bool NamesField(int from, int to) => to > from && (to - from == 1 && _tokens[from].Kind is Kind.Field or Kind.Quoted || Is(from, "*") && to - from == 1
            || Enumerable.Range(from, to - from).All(i => _tokens[i].Kind == Kind.Word) && Words(from, to).ToLowerInvariant() is var name && (TitleFields.IsKnown(name) || _tagNames?.Contains(name) == true));
        private string Words(int from, int to) => string.Join(' ', _tokens[from..to].Select(t => t.Text));

        private bool Looks()
        {
            for (int i = 0, start = 0; i < _tokens.Count; i++)
            {
                if (SortAt(i) > 0 && i + SortAt(i) < _tokens.Count) return true;
                if (Ends(i)) start = i + 1;
                else if (IsOperator(i) && NamesField(start, i)) return true;
            }
            return false;
        }

        public TrackQuery All()
        {
            Test test = _tokens.Count == 0 || SortAt(0) > 0 ? (_, _) => true : Or();
            TitleFormat? sort = null;
            var descending = false;
            if (SortAt(_at) is > 0 and var skip)
            {
                descending = Is(_at + 1, "DESCENDING");
                _at += skip;
                sort = Pattern(_at, _tokens.Count);
                _at = _tokens.Count;
            }
            if (_at < _tokens.Count) throw new FormatException(Tr($"看不懂“{_tokens[_at].Text}”", $"“{_tokens[_at].Text}” makes no sense here"));
            return new TrackQuery(test, sort, descending, _scene);
        }

        private Test Or()
        {
            var left = And();
            while (Is(_at, "OR")) { _at++; var (a, b) = (left, And()); left = (t, now) => a(t, now) || b(t, now); }
            return left;
        }

        private Test And()
        {
            var left = Not();
            while (Is(_at, "AND")) { _at++; var (a, b) = (left, Not()); left = (t, now) => a(t, now) && b(t, now); }
            return left;
        }

        private Test Not()
        {
            if (Is(_at, "NOT")) { _at++; var inner = Not(); return (t, now) => !inner(t, now); }
            if (_at < _tokens.Count && _tokens[_at].Kind == Kind.Open)
            {
                _at++;
                var inner = Or();
                if (_at >= _tokens.Count || _tokens[_at].Kind != Kind.Close) throw new FormatException(Tr("缺少“)”", "Missing “)”"));
                _at++;
                return inner;
            }
            return Term();
        }

        private Test Term()
        {
            var from = _at;
            while (!Ends(_at) && !IsOperator(_at)) _at++;
            if (!IsOperator(_at) || _at == from)
            {
                while (!Ends(_at)) _at++;
                if (_at == from) throw new FormatException(Tr("缺少条件", "A condition is missing"));
                var words = Words(from, _at);
                return words == "ALL" ? (_, _) => true : (t, _) => Anywhere(t, words);
            }
            var to = _at;
            var op = _tokens[_at++].Text;
            var get = Getter(from, to, out var time, out var zeroWhenMissing);
            if (op == "PRESENT") return (t, _) => get(t) != null;
            if (op == "MISSING") return (t, _) => get(t) is null;

            var start = _at;
            while (!Ends(_at)) _at++;
            if (start == _at) throw new FormatException(Tr($"{op} 后面缺少内容", $"Something is missing after {op}"));
            var value = Words(start, _at);
            switch (op)
            {
                case "HAS":
                    if (Is(from, "*") && to - from == 1) return (t, _) => Anywhere(t, value);
                    return (t, _) => Has(get(t), value);
                case "IS":
                    return (t, _) => get(t) is { } v && (Same(v, value) || v.Split(" / ").Any(p => Same(p, value)));
                case "GREATER" or "LESS" or "EQUAL":
                    var than = Number(value, true) ?? throw new FormatException(Tr($"“{value}”不是数字", $"“{value}” is not a number"));
                    return (t, _) => (get(t) is { } v ? Number(v, false) : zeroWhenMissing ? 0 : null) is { } n && (op == "GREATER" ? n > than : op == "LESS" ? n < than : Math.Abs(n - than) < 1e-6);
            }
            long? When(Track t) => time != null ? TitleFields.TimeOf(t, time) : get(t) is { } v ? Span(v, _zone)?.From : null;
            if (op == "DURING" && Is(start, "LAST")) return Last(start + 1, When);
            var span = Span(value, _zone) ?? throw new FormatException(Tr($"“{value}”不是日期，应当像 2024-05-31 这样写", $"“{value}” is not a date; write it like 2024-05-31"));
            return op switch
            {
                "BEFORE" => (t, _) => When(t) < span.From,
                "AFTER" => (t, _) => When(t) >= span.To,
                "SINCE" => (t, _) => When(t) >= span.From,
                _ => (t, _) => When(t) is { } at && at >= span.From && at < span.To,
            };
        }

        private Test Last(int from, Func<Track, long?> when)
        {
            var words = _tokens[from.._at].Select(t => t.Text).ToList();
            var count = words.Count == 2 ? Number(words[0], true) : words.Count == 1 ? 1 : null;
            long unit = words.LastOrDefault()?.TrimEnd('S') switch
            {
                "SECOND" => 1000, "MINUTE" => 60_000, "HOUR" => 3_600_000, "DAY" => 86_400_000, "WEEK" => 7 * 86_400_000L, "MONTH" => 30 * 86_400_000L, "YEAR" => 365 * 86_400_000L, _ => 0,
            };
            if (count is null || unit == 0) throw new FormatException(Tr("LAST 后面应当像 2 WEEKS 这样写", "Write LAST like LAST 2 WEEKS"));
            var length = (long)(count.Value * unit);
            return (t, now) => when(t) is { } at && at >= now - length;
        }

        /// <summary>A bare name asks for the stored tag, percent signs and quotes for what a pattern would show.</summary>
        private Func<Track, string?> Getter(int from, int to, out string? time, out bool zeroWhenMissing)
        {
            var name = Words(from, to).Trim().ToLowerInvariant();
            if (_tokens[from].Kind == Kind.Quoted && to - from == 1 && !TitleFields.IsKnown(name))
            {
                (time, zeroWhenMissing) = (null, false);
                var pattern = Pattern(from, to);
                // Text a function chose, as in $if(%x%,new,old), counts as there although it is not itself a field.
                var computes = Words(from, to).Contains('$');
                return t => pattern.Find(t, _scene) ?? (computes && pattern.Apply(t, _scene) is var text && text is not ("" or "?") ? text : null);
            }
            time = TitleFields.IsTime(name) ? name : null;
            zeroWhenMissing = name is "play_count" or "skip_count" or "rating";
            return _tokens[from].Kind == Kind.Field ? t => TitleFields.Find(t, name, _scene) : t => TitleFields.Raw(t, name, _scene.Zone);
        }

        private TitleFormat Pattern(int from, int to)
        {
            if (from >= to) throw new FormatException(Tr("缺少排序依据", "What to sort by is missing"));
            var text = Words(from, to);
            if (_tokens[from].Kind == Kind.Quoted) return TitleFormat.Parse(TitleFormat.IsPattern(text) ? text : $"%{text}%");
            if (_tokens[from..to].All(t => t.Kind == Kind.Word)) return TitleFormat.Parse($"%{text}%");
            return TitleFormat.Parse(string.Join(' ', _tokens[from..to].Select(t => t.Kind == Kind.Field ? $"%{t.Text}%" : t.Text)));
        }
    }
}
