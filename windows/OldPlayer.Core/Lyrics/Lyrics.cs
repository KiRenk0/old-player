using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace OldPlayer.Core.Lyrics;

public sealed record LyricWord(int StartMs, int EndMs, string Text);

public sealed record KaraokeToken(int StartMs, int EndMs, string Text, int CharStart, int CharLength);

public sealed record CountdownState(bool Active, int NextLineIndex, int RemainingMs, double Progress);

/// <param name="Right">Sung by the second voice of a duet, which stands on the right.</param>
/// <param name="Background">What the backing singers sing meanwhile.</param>
/// <param name="Roman">How the line is spoken, in Latin letters, where the lyrics themselves tell.</param>
/// <param name="Reading">What is shown of that: <see cref="Readings"/> makes it, from <paramref name="Roman"/> where there is one.</param>
public sealed record LyricLine(int StartMs, int EndMs, string Text, IReadOnlyList<LyricWord> Words, string? Translation, bool Right = false, LyricLine? Background = null, string? Roman = null, LyricLine? Reading = null)
{
    public bool HasWords => Words.Count > 1;

    /// <summary>How much of the line has been sung, 0..1, measured in characters.</summary>
    public double Progress(int ms)
    {
        if (ms <= StartMs) return 0;
        if (ms >= EndMs || !HasWords) return 1;
        double done = 0, total = Math.Max(1, Words.Sum(w => w.Text.Length));
        foreach (var w in Words)
        {
            if (ms >= w.EndMs) { done += w.Text.Length; continue; }
            if (ms > w.StartMs) done += w.Text.Length * (ms - w.StartMs) / (double)Math.Max(1, w.EndMs - w.StartMs);
            break;
        }
        return done / total;
    }

    private sealed record KaraokeCache(IReadOnlyList<KaraokeToken> Tokens, int[] CharPrefix, int TotalChars);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LyricLine, KaraokeCache> KaraokeCaches = new();

    private KaraokeCache GetKaraokeCache() => KaraokeCaches.GetValue(this, static line =>
    {
        var tokens = line.BuildKaraokeWords();
        var prefix = new int[tokens.Count + 1];
        for (var i = 0; i < tokens.Count; i++)
            prefix[i + 1] = prefix[i] + tokens[i].CharLength;
        return new KaraokeCache(tokens, prefix, Math.Max(1, prefix[^1]));
    });

    /// <summary>
    /// Word-by-word tokens for karaoke rendering. Uses true word timings when available;
    /// otherwise deterministically splits line-timed text (CJK chars + Latin words) and distributes duration.
    /// </summary>
    public IReadOnlyList<KaraokeToken> KaraokeWords() => GetKaraokeCache().Tokens;

    private List<KaraokeToken> BuildKaraokeWords()
    {
        if (Text.Length == 0) return [];
        if (HasWords)
        {
            var mapped = new List<KaraokeToken>(Words.Count);
            var cursor = 0;
            foreach (var w in Words)
            {
                if (w.Text.Length == 0) continue;
                var idx = Text.IndexOf(w.Text, cursor, StringComparison.Ordinal);
                int start, len;
                if (idx >= 0)
                {
                    start = idx;
                    len = w.Text.Length;
                    cursor = idx + len;
                }
                else
                {
                    start = Math.Min(cursor, Text.Length);
                    len = Math.Min(w.Text.Length, Math.Max(0, Text.Length - start));
                    cursor = start + len;
                }
                mapped.Add(new KaraokeToken(w.StartMs, Math.Max(w.StartMs, w.EndMs), w.Text, start, len));
            }
            if (mapped.Count > 0) return mapped;
        }

        var rawDur = EndMs - StartMs;
        var span = rawDur > 0 ? Math.Min(rawDur, Math.Max(1200, Math.Min(9500, rawDur))) : 3000;
        var effEnd = StartMs + span;

        var pieces = TokenizeKaraoke(Text);
        if (pieces.Count == 0) return [new KaraokeToken(StartMs, effEnd, Text, 0, Text.Length)];

        var weights = new double[pieces.Count];
        double totalWeight = 0;
        for (var i = 0; i < pieces.Count; i++)
        {
            weights[i] = TokenWeight(pieces[i].Text);
            totalWeight += weights[i];
        }
        if (totalWeight <= 0) totalWeight = 1;

        var tokens = new List<KaraokeToken>(pieces.Count);
        double acc = 0;
        for (var i = 0; i < pieces.Count; i++)
        {
            var p = pieces[i];
            var t0 = StartMs + (int)Math.Round(span * acc / totalWeight);
            acc += weights[i];
            var t1 = i == pieces.Count - 1 ? effEnd : StartMs + (int)Math.Round(span * acc / totalWeight);
            tokens.Add(new KaraokeToken(t0, Math.Max(t0 + 1, t1), p.Text, p.Start, p.Length));
        }
        return tokens;
    }

    /// <summary>Effective singing end time in ms (caps very long interlude gaps on line-timed lyrics).</summary>
    public int EffectiveEndMs
    {
        get
        {
            if (HasWords && Words.Count > 0) return Math.Max(StartMs, Words[^1].EndMs);
            var rawDur = EndMs - StartMs;
            if (rawDur <= 0) return StartMs;
            return StartMs + Math.Min(rawDur, Math.Max(1200, Math.Min(9500, rawDur)));
        }
    }

    /// <summary>Smooth 0..1 character progress using <see cref="KaraokeWords"/>.</summary>
    public double KaraokeProgress(int ms)
    {
        if (Text.Length == 0 || ms <= StartMs) return 0;
        var cache = GetKaraokeCache();
        var tokens = cache.Tokens;
        if (tokens.Count == 0) return ms >= EndMs ? 1 : 0;
        if (ms >= tokens[^1].EndMs) return 1;
        int lo = 0, hi = tokens.Count - 1, idx = tokens.Count;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            if (ms < tokens[mid].EndMs) { idx = mid; hi = mid - 1; }
            else lo = mid + 1;
        }
        if (idx >= tokens.Count) return 1;
        double done = cache.CharPrefix[idx];
        var t = tokens[idx];
        if (ms > t.StartMs)
            done += t.CharLength * (ms - t.StartMs) / (double)Math.Max(1, t.EndMs - t.StartMs);
        return Math.Clamp(done / cache.TotalChars, 0, 1);
    }

    private static bool IsCjk(char c) =>
        (c >= '\u4E00' && c <= '\u9FFF') ||
        (c >= '\u3400' && c <= '\u4DBF') ||
        (c >= '\u3040' && c <= '\u30FF') ||
        (c >= '\uAC00' && c <= '\uD7AF') ||
        (c >= '\u3005' && c <= '\u3007');

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '\'' or '’' or '-';

    private static List<(int Start, int Length, string Text)> TokenizeKaraoke(string text)
    {
        var list = new List<(int Start, int Length, string Text)>();
        var i = 0;
        var n = text.Length;
        while (i < n)
        {
            var start = i;
            var c = text[i];
            if (IsCjk(c))
            {
                i++;
            }
            else if (IsWordChar(c))
            {
                i++;
                while (i < n && !IsCjk(text[i]) && IsWordChar(text[i])) i++;
            }
            else
            {
                // Leading punctuation/whitespace before any token becomes its own token; otherwise attach to previous.
                i++;
                while (i < n && !IsCjk(text[i]) && !IsWordChar(text[i])) i++;
                if (list.Count > 0)
                {
                    var prev = list[^1];
                    list[^1] = (prev.Start, i - prev.Start, text[prev.Start..i]);
                    continue;
                }
            }
            // Attach trailing non-word, non-CJK characters (spaces, commas, periods) to this token.
            while (i < n && !IsCjk(text[i]) && !IsWordChar(text[i])) i++;
            list.Add((start, i - start, text[start..i]));
        }
        return list;
    }

    private static double TokenWeight(string s)
    {
        var cjk = 0;
        var letters = 0;
        foreach (var c in s)
        {
            if (IsCjk(c)) cjk++;
            else if (char.IsLetterOrDigit(c)) letters++;
        }
        if (cjk > 0) return cjk;
        if (letters > 0) return Math.Max(0.7, Math.Min(2.4, letters * 0.35));
        return 0.25;
    }
}

public sealed record LyricDocument(IReadOnlyList<LyricLine> Lines, bool Synced)
{
    public static readonly LyricDocument Empty = new([], false);
    private const int LeastRestMs = 4000;

    /// <summary>Index of the line being sung, or -1 before the first.</summary>
    public int IndexAt(int ms)
    {
        int lo = 0, hi = Lines.Count - 1, found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (Lines[mid].StartMs <= ms) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return found;
    }

    /// <summary>The rest before the first line or between two lines, shown as three dots.</summary>
    public CountdownState CountdownState(int ms)
    {
        if (!Synced || Lines.Count == 0) return new CountdownState(false, -1, 0, 0);
        if (ms < Lines[0].StartMs && Lines[0].StartMs >= LeastRestMs)
        {
            var gap = Math.Max(1, Lines[0].StartMs);
            var p = Math.Clamp(ms / (double)gap, 0, 1);
            return new CountdownState(true, 0, Lines[0].StartMs - ms, p);
        }
        var cur = IndexAt(ms);
        if (cur >= 0 && cur + 1 < Lines.Count)
        {
            var next = Lines[cur + 1];
            var curEnd = Lines[cur].EffectiveEndMs;
            if (ms > curEnd && ms < next.StartMs && next.StartMs - curEnd >= LeastRestMs)
            {
                var gap = Math.Max(1, next.StartMs - curEnd);
                var p = Math.Clamp((ms - curEnd) / (double)gap, 0, 1);
                return new CountdownState(true, cur + 1, next.StartMs - ms, p);
            }
        }
        return new CountdownState(false, -1, 0, 0);
    }
}

/// <summary>
/// LRC, enhanced LRC, SPL, TTML and SRT. The Kotlin port must agree with shared/testdata/core.json.
/// </summary>
public static partial class LyricParser
{
    private const int LastLineMs = 8000;

    [GeneratedRegex(@"[\[<](\d{1,3}):(\d{1,2})(?:[.:](\d{1,6}))?[\]>]")] private static partial Regex Stamp();
    [GeneratedRegex(@"^\s*\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.IgnoreCase | RegexOptions.Multiline)] private static partial Regex Offset();
    [GeneratedRegex(@"^\s*\[[a-zA-Z#]+:.*\]\s*$")] private static partial Regex MetaLine();
    [GeneratedRegex(@"(\d+):(\d{2}):(\d{2})[,.](\d{1,3})\s*-->\s*(\d+):(\d{2}):(\d{2})[,.](\d{1,3})")] private static partial Regex SrtTime();
    [GeneratedRegex(@"^\s*v([12]):\s*", RegexOptions.IgnoreCase)] private static partial Regex Singer();
    [GeneratedRegex(@"^\s*\[bg:\s*(.*)\]\s*$", RegexOptions.IgnoreCase)] private static partial Regex Backing();
    [GeneratedRegex(@"^\s*\[roman:\s*yes\s*\]", RegexOptions.IgnoreCase | RegexOptions.Multiline)] private static partial Regex RomanMark();
    [GeneratedRegex("<[^>]+>")] private static partial Regex Markup();

    public static LyricDocument Parse(string text)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim('\uFEFF', '\n', ' ');
        if (text.Length == 0) return LyricDocument.Empty;
        if (text.StartsWith('<') && text.Contains("<tt", StringComparison.Ordinal)) return ParseTtml(text);
        if (SrtTime().IsMatch(text)) return ParseSrt(text);
        return Stamp().IsMatch(text) ? ParseLrc(text) : Plain(text);
    }

    private static LyricDocument Plain(string text) =>
        new(text.Split('\n').Select(l => new LyricLine(0, 0, l.Trim(), [], null)).ToList(), false);

    private sealed class Draft
    {
        public int Start;
        public int? End;
        public string Text = "";
        public List<LyricWord> Words = [];
        public string? Translation, Roman;
        public bool Right;
        public Draft? Background;
    }

    private static LyricDocument ParseLrc(string text)
    {
        var offset = Offset().Match(text) is { Success: true } o ? int.Parse(o.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        var drafts = new List<Draft>();
        List<Draft> previous = [];

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) { previous = []; continue; }
            if (Backing().Match(line) is { Success: true } backing)
            {
                foreach (var d in previous) d.Background = BackingLine(backing.Groups[1].Value, d.Start - previous[^1].Start);
                continue;
            }
            var stamps = Stamp().Matches(line);
            if (stamps.Count == 0)
            {
                // SPL: a line with no time right after a timed one is its translation.
                if (!MetaLine().IsMatch(line))
                    foreach (var d in previous) d.Translation = d.Translation is null ? line : $"{d.Translation}\n{line}";
                continue;
            }
            if (stamps[0].Index != 0) continue;

            // Stamps packed at the front are repeats of the whole line; later ones time the words.
            var lead = new List<int>();
            var cursor = 0;
            var next = 0;
            while (next < stamps.Count && stamps[next].Index == cursor && (next == 0 || line[cursor] == '['))
            {
                lead.Add(Time(stamps[next]));
                cursor += stamps[next].Length;
                next++;
            }

            // "v1:" and "v2:" name the singers of a duet.
            var right = false;
            if (Singer().Match(line[cursor..]) is { Success: true } singer)
            {
                right = singer.Groups[1].Value == "2";
                cursor += singer.Length;
                if (next < stamps.Count && stamps[next].Index < cursor) cursor = stamps[next].Index;
            }

            previous = [];
            foreach (var start in lead)
            {
                var d = new Draft { Start = start, Right = right };
                var shift = start - lead[^1]; // word times are written for the last leading stamp
                var at = cursor;
                var time = start;
                for (var i = next; i < stamps.Count; i++)
                {
                    var stamp = Time(stamps[i]) + shift;
                    var piece = line[at..stamps[i].Index];
                    if (piece.Length > 0) d.Words.Add(new LyricWord(time, Math.Max(time, stamp), piece));
                    time = stamp;
                    at = stamps[i].Index + stamps[i].Length;
                }
                var tail = line[at..];
                if (tail.Length > 0) d.Words.Add(new LyricWord(time, -1, tail)); // closed by the next line
                else if (next < stamps.Count) d.End = time;
                d.Text = string.Concat(d.Words.Select(w => w.Text)).Trim();
                drafts.Add(d);
                previous.Add(d);
            }
        }
        return Finish(drafts, -offset, RomanMark().IsMatch(text));
    }

    /// <summary>[bg:&lt;00:12.00&gt;ooh &lt;00:12.50&gt;yeah&lt;00:13.00&gt;]</summary>
    private static Draft? BackingLine(string line, int shift)
    {
        var stamps = Stamp().Matches(line);
        if (stamps.Count == 0 || stamps[0].Index != 0) return null;
        var d = new Draft { Start = Time(stamps[0]) + shift };
        for (var i = 0; i < stamps.Count; i++)
        {
            var at = stamps[i].Index + stamps[i].Length;
            var last = i + 1 == stamps.Count;
            var piece = line[at..(last ? line.Length : stamps[i + 1].Index)];
            if (piece.Length > 0) d.Words.Add(new LyricWord(Time(stamps[i]) + shift, last ? -1 : Time(stamps[i + 1]) + shift, piece));
            else if (last) d.End = Time(stamps[i]) + shift;
        }
        return Unwrap(d) ? d : null;
    }

    /// <summary>Backing vocals are written in brackets, which the smaller letters replace. False when nothing is left.</summary>
    private static bool Unwrap(Draft d)
    {
        if (d.Words.Count == 0) return false;
        d.Words[0] = d.Words[0] with { Text = d.Words[0].Text.TrimStart('(', '（') };
        d.Words[^1] = d.Words[^1] with { Text = d.Words[^1].Text.TrimEnd().TrimEnd(')', '）') };
        d.Text = string.Concat(d.Words.Select(w => w.Text)).Trim();
        return d.Text.Length > 0;
    }

    /// <summary>
    /// Of several lines under one in another script, the only one in Latin letters is how it is spoken. A single one is taken for a
    /// translation. In a file marked by <see cref="LyricWriter"/> it is always the last one in Latin letters.
    /// </summary>
    private static void FindRoman(Draft d, bool marked)
    {
        if (d.Roman != null || d.Translation is null || !Foreign(d.Text)) return;
        var lines = d.Translation.Split('\n').ToList();
        var latin = lines.FindLastIndex(l => Latin(l) && !Foreign(l));
        if (latin < 0 || !marked && (lines.Count == 1 || lines.Where((l, i) => i != latin).Any(l => !Foreign(l)))) return;
        d.Roman = lines[latin];
        lines.RemoveAt(latin);
        d.Translation = lines.Count > 0 ? string.Join('\n', lines) : null;
    }

    private static bool Latin(string s) => s.Any(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '\u00C0' and <= '\u024F' or >= '\u1E00' and <= '\u1EFF');
    internal static bool Foreign(string s) => s.Any(c => c is >= '\u0370' and <= '\u1DFF' or >= '\u3005' and <= '\u3007' or >= '\u3040' and <= '\u30FA' or >= '\u30FC' and <= '\uD7FF' or >= '\uF900' and <= '\uFAFF' or >= '\uFF66' and <= '\uFF9D');

    private static LyricDocument Finish(List<Draft> drafts, int shift, bool roman = false)
    {
        // A second line with the same time is a translation of the first.
        var merged = new List<Draft>();
        foreach (var d in drafts.OrderBy(d => d.Start)) // OrderBy is stable, so file order survives
        {
            if (merged.Count > 0 && merged[^1].Start == d.Start && merged[^1].Text.Length > 0)
            {
                if (d.Text.Length > 0) merged[^1].Translation = merged[^1].Translation is { } t ? $"{t}\n{d.Text}" : d.Text;
                continue;
            }
            merged.Add(d);
        }

        var lines = new List<LyricLine>();
        for (var i = 0; i < merged.Count; i++)
        {
            var d = merged[i];
            var limit = i + 1 < merged.Count ? merged[i + 1].Start : d.Start + LastLineMs;
            var end = d.End ?? limit;
            FindRoman(d, roman);
            if (d.Text.Length == 0) continue; // blank timed lines only mark where the previous one ends
            lines.Add(Line(d, end, shift));
        }
        return new LyricDocument(lines, lines.Count > 0);
    }

    private static LyricLine Line(Draft d, int end, int shift)
    {
        var words = d.Words.Count > 1 || d.End != null
            ? d.Words.Select(w => new LyricWord(Math.Max(0, w.StartMs + shift), Math.Max(0, (w.EndMs < 0 ? end : w.EndMs) + shift), w.Text)).ToList()
            : [];
        return new LyricLine(Math.Max(0, d.Start + shift), Math.Max(0, end + shift), d.Text, words, d.Translation, d.Right,
            d.Background is { } b ? Line(b, b.End ?? Math.Max(b.Start, end), shift) : null, d.Roman);
    }

    private static int Time(Match m)
    {
        var fraction = m.Groups[3].Success ? m.Groups[3].Value : "0";
        var ms = (int)Math.Round(double.Parse("0." + fraction, CultureInfo.InvariantCulture) * 1000);
        return (int.Parse(m.Groups[1].Value) * 60 + int.Parse(m.Groups[2].Value)) * 1000 + ms;
    }

    private static LyricDocument ParseSrt(string text)
    {
        var drafts = new List<Draft>();
        foreach (var block in text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var lines = block.Trim().Split('\n');
            var at = Array.FindIndex(lines, l => SrtTime().IsMatch(l));
            if (at < 0) continue;
            var g = SrtTime().Match(lines[at]).Groups;
            var body = lines[(at + 1)..].Select(l => Markup().Replace(l, "").Trim()).Where(l => l.Length > 0).ToArray();
            if (body.Length == 0) continue;
            var start = Ms(g, 1);
            var end = Ms(g, 5);
            drafts.Add(new Draft
            {
                Start = start, End = end, Text = body[0], Words = [new LyricWord(start, end, body[0])],
                Translation = body.Length > 1 ? string.Join('\n', body[1..]) : null,
            });
        }
        return Finish(drafts, 0);

        static int Ms(GroupCollection g, int i) =>
            ((int.Parse(g[i].Value) * 60 + int.Parse(g[i + 1].Value)) * 60 + int.Parse(g[i + 2].Value)) * 1000
            + int.Parse(g[i + 3].Value.PadRight(3, '0'));
    }

    private static LyricDocument ParseTtml(string text)
    {
        XDocument xml;
        try { xml = XDocument.Parse(text, LoadOptions.PreserveWhitespace); }
        catch (System.Xml.XmlException) { return LyricDocument.Empty; }

        // The first person to sing stands on the left, everyone else on the right; a group sings from the left.
        var agents = xml.Descendants().Where(e => e.Name.LocalName == "agent").Select(e => (Id: Attribute(e, "id"), Type: Attribute(e, "type"))).ToList();
        string? first = null;
        var drafts = new List<Draft>();
        foreach (var p in xml.Descendants().Where(e => e.Name.LocalName == "p"))
        {
            var d = Spans(p);
            foreach (var span in p.Elements().Where(e => Attribute(e, "role") == "x-bg"))
            {
                var b = Spans(span);
                if (b.Words.Count == 0) continue;
                (b.Start, b.End) = (Clock(Attribute(span, "begin")) ?? b.Words[0].StartMs, Clock(Attribute(span, "end")) ?? b.Words[^1].EndMs);
                if (Unwrap(b)) d.Background = b;
            }
            var begin = Clock(Attribute(p, "begin")) ?? d.Words.FirstOrDefault()?.StartMs;
            if (begin is null) continue;
            d.Start = begin.Value;
            d.End = Clock(Attribute(p, "end")) ?? d.Words.LastOrDefault()?.EndMs;
            if (d.Words.Count > 0) d.Text = string.Concat(d.Words.Select(w => w.Text)).Trim();
            if (Attribute(p, "agent") is { } agent && agents.FirstOrDefault(a => a.Id == agent).Type is not ("group" or "other"))
            {
                first ??= agent;
                d.Right = agent != first;
            }
            drafts.Add(d);
        }
        return Finish(drafts, 0);
    }

    /// <summary>The timed words right inside <paramref name="p"/>, with its translation.</summary>
    private static Draft Spans(XElement p)
    {
        var d = new Draft();
        foreach (var node in p.Nodes())
        {
            if (node is XText gap)
            {
                // Spaces between spans separate words; indentation does not.
                if (d.Words.Count > 0 && gap.Value.Length > 0 && !gap.Value.Contains('\n'))
                    d.Words[^1] = d.Words[^1] with { Text = d.Words[^1].Text + gap.Value };
                else if (gap.Value.Trim().Length > 0) d.Text += gap.Value.Trim();
                continue;
            }
            if (node is not XElement span) continue;
            var role = Attribute(span, "role");
            if (role == "x-translation") { d.Translation = span.Value.Trim(); continue; }
            if (role is "x-roman" or "x-romanization") { d.Roman = span.Value.Trim() is { Length: > 0 } roman ? roman : null; continue; }
            if (role == "x-bg") continue;
            if (Clock(Attribute(span, "begin")) is { } b && Clock(Attribute(span, "end")) is { } e)
                d.Words.Add(new LyricWord(b, e, span.Value));
        }
        return d;
    }

    private static string? Attribute(XElement e, string local) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == local)?.Value;

    /// <summary>TTML clock: "12.5", "12.5s", "1:02.5" or "1:02:03.5".</summary>
    private static int? Clock(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        double total = 0;
        foreach (var part in s.TrimEnd('s').Split(':'))
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
            total = total * 60 + v;
        }
        return (int)Math.Round(total * 1000);
    }
}
