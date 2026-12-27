using System.Globalization;
using System.Text;

namespace OldPlayer.Core.Lyrics;

/// <summary>Writes lyrics as LRC, so that <see cref="LyricParser"/> and other players read the same again. shared/testdata/lyric-edit.json checks all ports.</summary>
public static class LyricWriter
{
    private const int LastLineMs = 8000;

    /// <param name="words">With the times of the words (enhanced LRC) where there are any.</param>
    /// <param name="head">Tags for the top, such as ("ti", title). Empty ones are left out.</param>
    public static string Lrc(LyricDocument d, bool words, IEnumerable<(string Name, string Value)>? head = null)
    {
        if (!d.Synced) return string.Join('\n', d.Lines.Select(l => l.Text)) + "\n";
        var s = new StringBuilder();
        foreach (var (name, value) in head ?? [])
            if (value.Trim().Length > 0) s.Append($"[{name}:{value.Replace('\n', ' ').Replace(']', ')').Trim()}]\n");
        // Without a translation in another script beside it, nobody could tell a transliteration from one.
        if (d.Lines.Any(l => l.Roman != null && (l.Translation is null || l.Translation.Split('\n').Any(t => !LyricParser.Foreign(t))))) s.Append("[roman:yes]\n");
        var duet = d.Lines.Any(l => l.Right);
        // Two lines with one time would read as a line and its translation.
        var starts = new int[d.Lines.Count];
        for (var i = 0; i < starts.Length; i++) starts[i] = i == 0 ? Round(d.Lines[i].StartMs) : Math.Max(Round(d.Lines[i].StartMs), starts[i - 1] + 1);
        for (var i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i];
            var start = Stamp(starts[i] * 10, '[', ']');
            s.Append(start);
            if (duet) s.Append(l.Right ? "v2:" : "v1:");
            var timed = words && l.Words.Count > 0;
            if (timed) Words(s, l);
            else s.Append(l.Text);
            s.Append('\n');
            if (l.Background is { } b)
            {
                s.Append("[bg:");
                if (words && b.Words.Count > 0) Words(s, b);
                else s.Append(Stamp(b.StartMs, '<', '>')).Append(b.Text).Append(Stamp(b.EndMs, '<', '>'));
                s.Append("]\n");
            }
            foreach (var extra in new[] { l.Translation, l.Roman })
                foreach (var line in extra?.Split('\n') ?? []) s.Append(start).Append(line).Append('\n');
            // A stamp without words says where the singing ends.
            if (!timed && Round(l.EndMs) > starts[i] && (i + 1 < starts.Length ? Round(l.EndMs) < starts[i + 1] : l.EndMs != l.StartMs + LastLineMs)) s.Append(Stamp(l.EndMs, '[', ']')).Append('\n');
        }
        return s.ToString();
    }

    private static void Words(StringBuilder s, LyricLine l)
    {
        var at = int.MinValue;
        foreach (var w in l.Words)
        {
            if (at != int.MinValue && Round(at) != Round(w.StartMs)) s.Append(Stamp(at, '<', '>'));
            s.Append(Stamp(w.StartMs, '<', '>')).Append(w.Text);
            at = w.EndMs;
        }
        s.Append(Stamp(at, '<', '>'));
        if (Round(l.EndMs) > Round(at)) s.Append(Stamp(l.EndMs, '<', '>'));
    }

    private static int Round(int ms) => (Math.Max(0, ms) + 5) / 10;

    private static string Stamp(int ms, char open, char close)
    {
        var t = Round(ms);
        return string.Create(CultureInfo.InvariantCulture, $"{open}{t / 6000:00}:{t / 100 % 60:00}.{t % 100:00}{close}");
    }
}
