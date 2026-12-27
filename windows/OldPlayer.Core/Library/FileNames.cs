using System.Text;

namespace OldPlayer.Core.Library;

/// <summary>Turns a pattern into a path that every system accepts. shared/testdata/tools.json holds the answers all ports must give.</summary>
public static class FileNames
{
    private const int LongestName = 200; // bytes in UTF-8; file systems stop at 255
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Folders and name without an ending, separated by "/". Empty when nothing usable is left of the pattern.</summary>
    public static string Build(Track t, TitleFormat pattern, IReadOnlyDictionary<string, string>? extra = null) =>
        string.Join('/', pattern.Apply(t, new FormatScene(null, extra, true)).Split('/', '\\').Select(Clean).Where(p => p.Length > 0));

    /// <summary>One name out of any text. "." and ".." come out empty, so a pattern cannot climb out of its folder.</summary>
    public static string Clean(string name)
    {
        var text = new StringBuilder();
        var bytes = 0;
        foreach (var r in name.Trim(' ').EnumerateRunes())
        {
            var use = r.Value < 32 || r.Value == 127 || "<>:\"/\\|?*".Contains((char)Math.Min(r.Value, 0xFFFF)) ? new Rune('_') : r;
            bytes += use.Utf8SequenceLength;
            if (bytes > LongestName) break;
            text.Append(use.ToString());
        }
        var clean = text.ToString().TrimEnd(' ', '.');
        return Reserved.Contains(clean.Split('.')[0]) ? "_" + clean : clean;
    }

    /// <summary>Adds a number when the name is taken.</summary>
    public static string Free(string path, Func<string, bool> taken)
    {
        if (!taken(path)) return path;
        var dot = path.LastIndexOf('.') is var d && d > path.LastIndexOfAny(['/', '\\']) + 1 ? d : path.Length;
        for (var n = 2; ; n++)
            if ($"{path[..dot]} ({n}){path[dot..]}" is var other && !taken(other)) return other;
    }
}
