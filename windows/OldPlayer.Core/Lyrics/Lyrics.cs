using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace OldPlayer.Core.Lyrics;

public sealed record LyricWord(int StartMs, int EndMs, string Text);

public sealed record LyricLine(int StartMs, int EndMs, string Text, IReadOnlyList<LyricWord> Words, string? Translation)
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
}

public sealed record LyricDocument(IReadOnlyList<LyricLine> Lines, bool Synced)
{
    public static readonly LyricDocument Empty = new([], false);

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
        public string? Translation;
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

            previous = [];
            foreach (var start in lead)
            {
                var d = new Draft { Start = start };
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
        return Finish(drafts, -offset);
    }

    private static LyricDocument Finish(List<Draft> drafts, int shift)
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
            if (d.Text.Length == 0) continue; // blank timed lines only mark where the previous one ends
            var words = d.Words.Count > 1 || d.End != null
                ? d.Words.Select(w => new LyricWord(Math.Max(0, w.StartMs + shift), Math.Max(0, (w.EndMs < 0 ? end : w.EndMs) + shift), w.Text)).ToList()
                : [];
            lines.Add(new LyricLine(Math.Max(0, d.Start + shift), Math.Max(0, end + shift), d.Text, words, d.Translation));
        }
        return new LyricDocument(lines, lines.Count > 0);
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

        var drafts = new List<Draft>();
        foreach (var p in xml.Descendants().Where(e => e.Name.LocalName == "p"))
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
                if (role is "x-roman" or "x-bg") continue;
                if (Clock(Attribute(span, "begin")) is { } b && Clock(Attribute(span, "end")) is { } e)
                    d.Words.Add(new LyricWord(b, e, span.Value));
            }
            var begin = Clock(Attribute(p, "begin")) ?? d.Words.FirstOrDefault()?.StartMs;
            if (begin is null) continue;
            d.Start = begin.Value;
            d.End = Clock(Attribute(p, "end")) ?? d.Words.LastOrDefault()?.EndMs;
            if (d.Words.Count > 0) d.Text = string.Concat(d.Words.Select(w => w.Text)).Trim();
            drafts.Add(d);
        }
        return Finish(drafts, 0);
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
