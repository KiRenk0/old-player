using System.Globalization;
using System.Text;

namespace OldPlayer.Core.Library;

/// <summary>What a pattern may look at besides the song itself.</summary>
/// <param name="Zone">Where dates are shown; the listener's own zone when null.</param>
/// <param name="Extra">Fields only the caller knows, such as the place in a list. They win over the song's.</param>
/// <param name="Names">The text becomes a path: slashes inside fields are not folders.</param>
public sealed record FormatScene(TimeZoneInfo? Zone = null, IReadOnlyDictionary<string, string>? Extra = null, bool Names = false)
{
    public static readonly FormatScene Plain = new();
}

/// <summary>
/// Builds text from a song: <c>%field%</c>, <c>[shown only if a field inside exists]</c>, <c>$function(a,b)</c> and
/// <c>'plain text'</c>. Every value also carries whether a field was found, which is what conditions look at.
/// Characters are counted as code points so that all three ports cut text at the same place.
/// </summary>
public sealed class TitleFormat
{
    private readonly record struct Value(string Text, bool Found);
    private sealed class Run(Track track, FormatScene scene)
    {
        public readonly Track Track = track;
        public readonly FormatScene Scene = scene;
        private Dictionary<string, Value>? _kept;
        public void Put(string key, Value value) => (_kept ??= [])[key] = value;
        public Value Get(string key) => _kept != null && _kept.TryGetValue(key, out var v) ? v : new Value("", false);
    }
    private delegate Value Node(Run run);
    private delegate Value Function(Run run, Node[] args);

    private readonly Node _root;
    private TitleFormat(Node root) => _root = root;

    public string Apply(Track t, FormatScene? scene = null) => _root(new Run(t, scene ?? FormatScene.Plain)).Text;

    /// <summary>Null when no field of the pattern was found.</summary>
    public string? Find(Track t, FormatScene? scene = null) => _root(new Run(t, scene ?? FormatScene.Plain)) is { Found: true } v ? v.Text : null;

    /// <summary>Whether text uses this language at all, rather than the older {title} marks.</summary>
    public static bool IsPattern(string text) => text.Contains('%') || text.Contains('$');

    /// <exception cref="FormatException">With a message for the user.</exception>
    public static TitleFormat Parse(string text) => new(new Reader(text).All());

    // ---- reading -------------------------------------------------------------------------------

    private sealed class Reader
    {
        private readonly string _s;
        private int _at;

        public Reader(string text)
        {
            // Line breaks only lay the pattern out, and lines starting with // are remarks.
            var lines = text.Replace("\r", "").Split('\n');
            _s = lines.Length == 1 && !text.StartsWith("//") ? text : string.Concat(lines.Where(l => !l.StartsWith("//")));
        }

        public Node All()
        {
            var node = Sequence("");
            if (_at < _s.Length) throw new FormatException(Tr($"多余的“{_s[_at]}”", $"Unexpected “{_s[_at]}”"));
            return node;
        }

        /// <summary>Reads up to one of <paramref name="ends"/>. Round brackets inside function arguments may be nested.</summary>
        private Node Sequence(string ends)
        {
            var parts = new List<Node>();
            var plain = new StringBuilder();
            var depth = 0;
            var inCall = ends.Contains(',');
            void Close()
            {
                if (plain.Length == 0) return;
                var text = plain.ToString();
                parts.Add(_ => new Value(text, false));
                plain.Clear();
            }
            while (_at < _s.Length)
            {
                var c = _s[_at];
                if (depth == 0 && ends.Contains(c)) break;
                _at++;
                switch (c)
                {
                    case '\'':
                        if (_at < _s.Length && _s[_at] == '\'') { plain.Append('\''); _at++; break; }
                        plain.Append(Until('\''));
                        break;
                    case '%':
                        Close();
                        var name = Until('%').Trim().ToLowerInvariant();
                        parts.Add(run => TitleFields.Find(run.Track, name, run.Scene) is { } v ? new Value(InName(run, name, v), true) : new Value("?", false));
                        break;
                    case '[':
                        Close();
                        var inner = Sequence("]");
                        Expect(']');
                        parts.Add(run => inner(run) is { Found: true } v ? v : new Value("", false));
                        break;
                    case ']':
                        throw new FormatException(Tr("多余的“]”", "Unexpected “]”"));
                    case '$':
                        Close();
                        parts.Add(Call());
                        break;
                    default:
                        if (inCall && c == '(') depth++;
                        if (inCall && c == ')') depth--;
                        plain.Append(c);
                        break;
                }
            }
            Close();
            if (parts.Count == 1) return parts[0];
            Node[] all = [.. parts];
            return run =>
            {
                var text = new StringBuilder();
                var found = false;
                foreach (var p in all)
                {
                    var v = p(run);
                    text.Append(v.Text);
                    found |= v.Found;
                }
                return new Value(text.ToString(), found);
            };
        }

        private Node Call()
        {
            var from = _at;
            while (_at < _s.Length && (char.IsAsciiLetterOrDigit(_s[_at]) || _s[_at] == '_')) _at++;
            var name = _s[from.._at].ToLowerInvariant();
            if (!Functions.TryGetValue(name, out var f)) throw new FormatException(Tr($"没有名为 ${name} 的函数", $"There is no function ${name}"));
            Expect('(');
            var args = new List<Node>();
            if (_at < _s.Length && _s[_at] == ')') _at++;
            else
                while (true)
                {
                    args.Add(Sequence(",)"));
                    if (_at >= _s.Length) throw new FormatException(Tr("缺少“)”", "Missing “)”"));
                    if (_s[_at++] == ')') break;
                }
            if (args.Count < f.Least || args.Count > f.Most) throw new FormatException(Tr($"${name} 的参数个数不对", $"Wrong number of arguments for ${name}"));
            Node[] fixedArgs = [.. args];
            return run => f.Do(run, fixedArgs);
        }

        private string Until(char end)
        {
            var to = _s.IndexOf(end, _at);
            if (to < 0) throw new FormatException(Tr($"缺少“{end}”", $"Missing “{end}”"));
            var text = _s[_at..to];
            _at = to + 1;
            return text;
        }

        private void Expect(char c)
        {
            if (_at >= _s.Length || _s[_at] != c) throw new FormatException(Tr($"缺少“{c}”", $"Missing “{c}”"));
            _at++;
        }
    }

    // ---- functions -----------------------------------------------------------------------------

    private const int Many = 64, LongestText = 10_000;
    private static readonly Dictionary<string, (int Least, int Most, Function Do)> Functions = Build();

    private static Dictionary<string, (int, int, Function)> Build()
    {
        var all = new Dictionary<string, (int, int, Function)>();
        void Add(string name, int least, int most, Function f) => all[name] = (least, most, f);
        // Text in, text out; whether a field was found follows the first argument.
        void Text(string name, int least, int most, Func<string[], string> f) => Add(name, least, most, (run, a) =>
        {
            var values = a.Select(n => n(run)).ToArray();
            return new Value(f([.. values.Select(v => v.Text)]), values.Length > 0 && values[0].Found);
        });
        void Number(string name, Func<long, long, long> f) => Add(name, 2, Many, (run, a) =>
        {
            var values = a.Select(n => n(run)).ToArray();
            return new Value(values.Skip(1).Aggregate(Int(values[0].Text), (x, v) => f(x, Int(v.Text))).ToString(CultureInfo.InvariantCulture), values.Any(v => v.Found));
        });
        void Test(string name, int least, int most, Func<Value[], bool> f) => Add(name, least, most, (run, a) => new Value("", f([.. a.Select(n => n(run))])));

        // choosing
        Add("if", 2, 3, (run, a) => a[0](run).Found ? a[1](run) : a.Length > 2 ? a[2](run) : new Value("", false));
        Add("if2", 2, 2, (run, a) => a[0](run) is { Found: true } v ? v : a[1](run));
        Add("if3", 1, Many, (run, a) =>
        {
            foreach (var n in a[..^1]) if (n(run) is { Found: true } v) return v;
            return a[^1](run);
        });
        Add("ifequal", 3, 4, (run, a) => Int(a[0](run).Text) == Int(a[1](run).Text) ? a[2](run) : a.Length > 3 ? a[3](run) : new Value("", false));
        Add("ifgreater", 3, 4, (run, a) => Int(a[0](run).Text) > Int(a[1](run).Text) ? a[2](run) : a.Length > 3 ? a[3](run) : new Value("", false));
        Add("iflonger", 3, 4, (run, a) => Runes(a[0](run).Text).Length > Int(a[1](run).Text) ? a[2](run) : a.Length > 3 ? a[3](run) : new Value("", false));
        Add("select", 2, Many, (run, a) => Int(a[0](run).Text) is var i && i >= 1 && i < a.Length ? a[(int)i](run) : new Value("", false));
        Test("and", 1, Many, v => v.All(x => x.Found));
        Test("or", 1, Many, v => v.Any(x => x.Found));
        Test("not", 1, 1, v => !v[0].Found);
        Test("xor", 2, Many, v => v.Count(x => x.Found) % 2 == 1);
        Test("greater", 2, 2, v => Int(v[0].Text) > Int(v[1].Text));
        Test("strcmp", 2, 2, v => v[0].Text == v[1].Text);
        Test("stricmp", 2, 2, v => v[0].Text.ToLowerInvariant() == v[1].Text.ToLowerInvariant());
        Test("longer", 2, 2, v => Runes(v[0].Text).Length > Runes(v[1].Text).Length);

        // arithmetic, whole numbers only
        Number("add", (x, y) => x + y);
        Number("sub", (x, y) => x - y);
        Number("mul", (x, y) => x * y);
        Number("div", (x, y) => y == 0 ? 0 : x / y);
        Number("mod", (x, y) => y == 0 ? 0 : x % y);
        Number("max", Math.Max);
        Number("min", Math.Min);
        Text("muldiv", 3, 3, a => (Int(a[2]) is var by && by != 0 ? Int(a[0]) * Int(a[1]) / by : 0).ToString(CultureInfo.InvariantCulture));

        // text
        Text("len", 1, 1, a => Runes(a[0]).Length.ToString(CultureInfo.InvariantCulture));
        Text("upper", 1, 1, a => a[0].ToUpperInvariant());
        Text("lower", 1, 1, a => a[0].ToLowerInvariant());
        Text("caps", 1, 1, a => Caps(a[0], true));
        Text("caps2", 1, 1, a => Caps(a[0], false));
        Text("trim", 1, 1, a => a[0].Trim(' '));
        Text("left", 2, 2, a => Cut(a[0], 0, Int(a[1])));
        Text("cut", 2, 2, a => Cut(a[0], 0, Int(a[1])));
        Text("right", 2, 2, a => Runes(a[0]).Length is var n ? Cut(a[0], n - Math.Clamp(Int(a[1]), 0, n), n) : "");
        Text("substr", 3, 3, a => Cut(a[0], Int(a[1]) - 1, Int(a[2]) - Math.Max(0, Int(a[1]) - 1)));
        Text("pad", 2, 3, a => a[0] + Fill(a, Int(a[1])));
        Text("pad_right", 2, 3, a => Fill(a, Int(a[1])) + a[0]);
        Text("padcut", 2, 3, a => Cut(a[0], 0, Int(a[1])) is var c ? c + Fill([c, .. a[1..]], Int(a[1])) : "");
        Text("num", 2, 2, a =>
        {
            var (n, width) = (Int(a[0]), (int)Math.Clamp(Int(a[1]), 0, 100));
            return n < 0 ? "-" + (-n).ToString(CultureInfo.InvariantCulture).PadLeft(width - 1, '0') : n.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
        });
        Text("replace", 3, Many, a =>
        {
            var s = a[0];
            for (var i = 1; i + 1 < a.Length; i += 2) if (a[i].Length > 0) s = Limit(s.Replace(a[i], a[i + 1], StringComparison.Ordinal));
            return s;
        });
        Text("repeat", 2, 2, a => a[0].Length == 0 ? "" : string.Concat(Enumerable.Repeat(a[0], (int)Math.Clamp(Int(a[1]), 0, LongestText / a[0].Length))));
        Text("insert", 3, 3, a => Runes(a[0]).Length is var n && Math.Clamp(Int(a[2]), 0, n) is var at ? Cut(a[0], 0, at) + a[1] + Cut(a[0], at, n) : "");
        Text("abbr", 1, 2, a => a.Length > 1 && Runes(a[0]).Length <= Int(a[1]) ? a[0] : string.Concat(a[0].Split([' ', '(', ')', '[', ']', '/', ',', '-'], StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.All(char.IsAsciiDigit) ? w : Runes(w)[0].ToString())));
        Text("longest", 1, Many, a => a.Aggregate((x, y) => Runes(y).Length > Runes(x).Length ? y : x));
        Text("shortest", 1, Many, a => a.Aggregate((x, y) => Runes(y).Length < Runes(x).Length ? y : x));
        Text("stripprefix", 1, Many, a => Prefix(a) is { } p ? a[0][(p.Length + 1)..] : a[0]);
        Text("swapprefix", 1, Many, a => Prefix(a) is { } p ? $"{a[0][(p.Length + 1)..]}, {a[0][..p.Length]}" : a[0]);
        Text("roman", 1, 1, a => Roman(Int(a[0])));
        Add("char", 1, 1, (run, a) => new Value(Int(a[0](run).Text) is var c && c > 0 && Rune.IsValid((int)Math.Min(c, int.MaxValue)) ? new Rune((int)c).ToString() : "", false));
        Add("tab", 0, 1, (run, a) => new Value(new string('\t', a.Length == 0 ? 1 : (int)Math.Clamp(Int(a[0](run).Text), 0, 100)), false));
        Add("crlf", 0, 0, (_, _) => new Value("\n", false));
        void Place(string name, Func<Rune[], Rune[], int> find) => Add(name, 2, 2, (run, a) =>
        {
            var at = find(Runes(a[0](run).Text), Runes(a[1](run).Text)) + 1;
            return new Value(at.ToString(CultureInfo.InvariantCulture), at > 0);
        });
        Place("strstr", (s, x) => x.Length == 0 ? -1 : s.AsSpan().IndexOf(x));
        Place("strchr", (s, x) => x.Length == 0 ? -1 : Array.IndexOf(s, x[0]));
        Place("strrchr", (s, x) => x.Length == 0 ? -1 : Array.LastIndexOf(s, x[0]));

        // paths and dates
        Text("filename", 1, 1, a => TitleFields.Bare(TitleFields.NameOf(a[0])));
        Text("ext", 1, 1, a => TitleFields.NameOf(a[0]) is var n && n.LastIndexOf('.') is var dot && dot >= 0 ? n[(dot + 1)..] : "");
        Text("directory", 1, 2, a =>
        {
            var parts = a[0].Split('/', '\\');
            var up = a.Length > 1 ? Int(a[1]) : 1;
            return up >= 1 && up < parts.Length ? parts[parts.Length - 1 - (int)up] : "";
        });
        Text("directory_path", 1, 1, a => a[0].LastIndexOfAny(['/', '\\']) is var cut && cut > 0 ? a[0][..cut] : "");
        Text("year", 1, 1, a => DatePart(a[0], 0, 4));
        Text("month", 1, 1, a => DatePart(a[0], 5, 2));
        Text("day_of_month", 1, 1, a => DatePart(a[0], 8, 2));
        Text("date", 1, 1, a => a[0].Length > 10 ? a[0][..10] : a[0]);
        Text("time", 1, 1, a => a[0].Length > 11 ? a[0][11..] : "");

        // several values in one tag, and variables
        Add("meta", 1, 2, (run, a) =>
        {
            var parts = Parts(run, a[0]);
            if (a.Length == 1) return parts.Length == 0 ? new Value("?", false) : new Value(string.Join(", ", parts), true);
            var i = Int(a[1](run).Text);
            return i >= 0 && i < parts.Length ? new Value(parts[(int)i], true) : new Value("?", false);
        });
        Add("meta_num", 1, 1, (run, a) => TitleFields.Values(run.Track, a[0](run).Text).Length is var n ? new Value(n.ToString(CultureInfo.InvariantCulture), n > 0) : default);
        Add("meta_sep", 2, 3, (run, a) =>
        {
            var parts = Parts(run, a[0]);
            var between = a[1](run).Text;
            if (parts.Length == 0) return new Value("?", false);
            if (a.Length < 3 || parts.Length < 2) return new Value(string.Join(between, parts), true);
            return new Value(string.Join(between, parts[..^1]) + a[2](run).Text + parts[^1], true);
        });
        Add("meta_test", 1, Many, (run, a) => new Value("", a.All(n => TitleFields.Values(run.Track, n(run).Text).Length > 0)));
        Add("info", 1, 1, (run, a) => a[0](run).Text.Trim().ToLowerInvariant() is var name && TitleFields.Find(run.Track, name, run.Scene) is { } v ? new Value(InName(run, name, v), true) : new Value("?", false));
        Add("put", 2, 2, (run, a) => { var v = a[1](run); run.Put(a[0](run).Text, v); return v; });
        Add("puts", 2, 2, (run, a) => { var v = a[1](run); run.Put(a[0](run).Text, v); return new Value("", v.Found); });
        Add("get", 1, 1, (run, a) => run.Get(a[0](run).Text));
        return all;
    }

    /// <summary>"AC/DC" is no folder in a folder, and several artists are listed the way people write them.</summary>
    private static string InName(Run run, string name, string value) =>
        run.Scene.Names && name is not ("path" or "__path") ? value.Replace(" / ", ", ").Replace('/', '_').Replace('\\', '_') : value;
    private static string[] Parts(Run run, Node name) => [.. TitleFields.Values(run.Track, name(run).Text).Select(v => InName(run, "", v))];

    private static Rune[] Runes(string s) => [.. s.EnumerateRunes()];
    private static string Limit(string s) => s.Length > LongestText ? s[..LongestText] : s;

    /// <summary>The whole number text starts with, or 0.</summary>
    internal static long Int(string s)
    {
        s = s.TrimStart(' ');
        var i = s.StartsWith('-') || s.StartsWith('+') ? 1 : 0;
        long n = 0;
        for (var digits = 0; i < s.Length && char.IsAsciiDigit(s[i]) && digits < 15; i++, digits++) n = n * 10 + (s[i] - '0');
        return s.StartsWith('-') ? -n : n;
    }

    private static string Cut(string s, long from, long count)
    {
        var runes = Runes(s);
        var a = Math.Clamp(from, 0, runes.Length);
        var b = Math.Clamp(a + Math.Max(0, count), a, runes.Length);
        return string.Concat(runes[(int)a..(int)b].Select(r => r.ToString()));
    }

    private static string Fill(string[] a, long width)
    {
        var with = a.Length > 2 && a[2].Length > 0 ? Runes(a[2])[0].ToString() : " ";
        return string.Concat(Enumerable.Repeat(with, (int)Math.Clamp(width - Runes(a[0]).Length, 0, 1000)));
    }

    internal static string Caps(string s, bool lowerRest)
    {
        var text = new StringBuilder();
        var inWord = false;
        foreach (var r in s.EnumerateRunes())
        {
            text.Append(!inWord ? r.ToString().ToUpperInvariant() : lowerRest ? r.ToString().ToLowerInvariant() : r.ToString());
            inWord = !(r.Value < 128 && " /\\()[]{}-_.,;:!?\"&+".Contains((char)r.Value));
        }
        return text.ToString();
    }

    private static string? Prefix(string[] a) => (a.Length > 1 ? a[1..] : ["A", "The"]).FirstOrDefault(p =>
        a[0].Length > p.Length + 1 && a[0][p.Length] == ' ' && a[0][..p.Length].ToLowerInvariant() == p.ToLowerInvariant());

    private static string DatePart(string s, int from, int count) =>
        s.Length >= from + count && s.AsSpan(from, count).IndexOfAnyExceptInRange('0', '9') < 0 ? s.Substring(from, count) : "";

    private static string Roman(long n)
    {
        if (n is < 1 or > 3999) return n.ToString(CultureInfo.InvariantCulture);
        var text = new StringBuilder();
        foreach (var (value, mark) in new[] { (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I") })
            for (; n >= value; n -= value) text.Append(mark);
        return text.ToString();
    }
}

/// <summary>The names a song's facts go by in patterns and searches.</summary>
public static class TitleFields
{
    /// <summary>Offered in menus, in this order.</summary>
    public static readonly IReadOnlyList<(string Name, string Zh, string En)> Known =
    [
        ("title", "标题", "Title"), ("artist", "艺术家", "Artist"), ("album", "专辑", "Album"), ("album artist", "专辑艺术家", "Album artist"),
        ("genre", "流派", "Genre"), ("composer", "作曲", "Composer"), ("date", "日期", "Date"), ("tracknumber", "音轨号", "Track number"),
        ("discnumber", "碟号", "Disc number"), ("length", "时长", "Length"), ("length_seconds", "时长（秒）", "Length in seconds"),
        ("codec", "格式", "Format"), ("samplerate", "采样率", "Sample rate"), ("bitspersample", "位深", "Bit depth"), ("channels", "声道", "Channels"),
        ("bitrate", "码率", "Bit rate"), ("rating", "星级", "Rating"), ("play_count", "播放次数", "Plays"), ("skip_count", "跳过次数", "Skips"),
        ("added", "添加时间", "Date added"), ("first_played", "首次播放", "First played"), ("last_played", "上次播放", "Last played"),
        ("last_modified", "修改时间", "Date modified"), ("filename", "文件名", "File name"), ("filename_ext", "带扩展名的文件名", "File name with extension"),
        ("directoryname", "文件夹名", "Folder name"), ("path", "路径", "Path"), ("filesize", "文件大小（字节）", "File size in bytes"), ("filesize_natural", "文件大小", "File size"),
        ("replaygain_track_gain", "单曲增益", "Track gain"), ("replaygain_album_gain", "专辑增益", "Album gain"),
    ];

    private static readonly HashSet<string> All = [.. Known.Select(k => k.Name), "albumartist", "track artist", "year", "track number", "disc number", "length_ms", "bitdepth",
        "replaygain_track_peak", "replaygain_album_peak"];
    public static bool IsKnown(string name) => All.Contains(name);

    /// <summary>Null when the song has no such thing. <paramref name="name"/> is in lower case.</summary>
    public static string? Find(Track t, string name, FormatScene scene)
    {
        if (name.StartsWith("__", StringComparison.Ordinal)) name = name[2..];
        if (scene.Extra?.GetValueOrDefault(name) is { } extra) return extra;
        return name switch
        {
            // What a listener would call them, even when the tag itself is empty.
            "title" => t.Title.Length > 0 ? t.Title : Some(Bare(NameOf(t.Uri))),
            "artist" => Some(t.Artist) ?? Some(t.AlbumArtist),
            "album artist" or "albumartist" => Some(t.AlbumArtist) ?? Some(t.Artist),
            "track artist" => t.Artist.Length > 0 && t.AlbumArtist.Length > 0 && t.Artist != t.AlbumArtist ? t.Artist : null,
            _ => Raw(t, name, scene.Zone),
        };
    }

    /// <summary>Exactly what is stored, for searches that ask whether a tag is there.</summary>
    public static string? Raw(Track t, string name, TimeZoneInfo? zone) => name switch
    {
        "title" => Some(t.Title),
        "artist" => Some(t.Artist),
        "album" => Some(t.Album),
        "album artist" or "albumartist" => Some(t.AlbumArtist),
        "genre" => Some(t.Genre),
        "composer" => Some(t.Composer),
        "date" => t.Tags["DATE"] ?? Count(t.Year),
        "year" => Count(t.Year),
        "tracknumber" => t.TrackNo > 0 ? t.TrackNo.ToString("00", CultureInfo.InvariantCulture) : null,
        "track number" => Count(t.TrackNo),
        "discnumber" or "disc number" => Count(t.DiscNo),
        "length" => t.DurationMs > 0 ? t.DurationText : null,
        "length_seconds" => t.DurationMs > 0 ? Whole(t.DurationMs / 1000) : null,
        "length_ms" => Count(t.DurationMs),
        "codec" => Some(t.Codec),
        "samplerate" => Count(t.SampleRate),
        "bitspersample" or "bitdepth" => Count(t.BitDepth),
        "channels" => t.Channels switch { <= 0 => null, 1 => "mono", 2 => "stereo", var n => $"{n}ch" },
        "bitrate" => Count(t.BitRate),
        "rating" => Count(t.Rating),
        "play_count" => Count(t.PlayCount),
        "skip_count" => Count(t.SkipCount),
        "added" or "first_played" or "last_played" or "last_modified" => TimeOf(t, name) is { } ms ? Moment(ms, zone) : null,
        "filename" => Some(Bare(NameOf(t.Uri))),
        "filename_ext" => Some(NameOf(t.Uri)),
        "directoryname" => t.Uri.Split('/', '\\') is { Length: > 1 } parts ? Some(parts[^2]) : null,
        "path" => Some(t.Uri),
        "filesize" => Count(t.Size),
        "filesize_natural" => t.Size > 0 ? Natural(t.Size) : null,
        "replaygain_track_gain" => Gain(t.TrackGain),
        "replaygain_album_gain" => Gain(t.AlbumGain),
        "replaygain_track_peak" => Peak(t.TrackPeak),
        "replaygain_album_peak" => Peak(t.AlbumPeak),
        _ => t.Tags[name],
    };

    /// <summary>Unix milliseconds for the fields that are moments, null for the rest and when it never happened.</summary>
    public static long? TimeOf(Track t, string name) => name switch
    {
        "added" => t.AddedAt > 0 ? t.AddedAt : null,
        "first_played" => t.FirstPlayedAt,
        "last_played" => t.LastPlayedAt,
        "last_modified" => t.ModifiedAt > 0 ? t.ModifiedAt : null,
        _ => null,
    };
    public static bool IsTime(string name) => name is "added" or "first_played" or "last_played" or "last_modified";

    internal static string[] Values(Track t, string name) =>
        Raw(t, name.Trim().ToLowerInvariant(), null)?.Split(" / ", StringSplitOptions.RemoveEmptyEntries) ?? [];

    internal static string NameOf(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
    internal static string Bare(string name) => name.LastIndexOf('.') is > 0 and var dot ? name[..dot] : name;

    private static string? Some(string s) => s.Length > 0 ? s : null;
    private static string? Count(long n) => n > 0 ? Whole(n) : null;
    private static string Whole(long n) => n.ToString(CultureInfo.InvariantCulture);
    private static string? Gain(double? v) => v is { } db ? db.ToString("+0.00;-0.00;+0.00", CultureInfo.InvariantCulture) + " dB" : null;
    private static string? Peak(double? v) => v?.ToString("0.000000", CultureInfo.InvariantCulture);
    private static string Moment(long ms, TimeZoneInfo? zone) =>
        TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(ms), zone ?? TimeZoneInfo.Local).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string Natural(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        var (n, unit) = bytes < 1 << 20 ? (bytes / 1024.0, "KB") : bytes < 1 << 30 ? (bytes / 1048576.0, "MB") : (bytes / 1073741824.0, "GB");
        return $"{n.ToString("0.0", CultureInfo.InvariantCulture)} {unit}";
    }
}
