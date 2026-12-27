using System.Globalization;
using System.Text.RegularExpressions;

namespace OldPlayer.Core.Library;

public sealed record CueTrack(string File, int Number, string Title, string Artist, TimeSpan Start, TimeSpan? End);

public sealed partial record CueSheet(string Album, string AlbumArtist, string Genre, int Year, IReadOnlyList<CueTrack> Tracks)
{
    [GeneratedRegex("^\\s*(\\S+)\\s*(.*?)\\s*$")] private static partial Regex LineRegex();
    [GeneratedRegex("^\"(.*?)\"|^(\\S+)")] private static partial Regex ValueRegex();
    [GeneratedRegex("^\"(.*)\"|^(.+?)\\s+\\S+$")] private static partial Regex FileRegex();

    public static CueSheet Parse(string text)
    {
        string album = "", albumArtist = "", genre = "", file = "";
        var year = 0;
        var tracks = new List<(string File, int No, string Title, string Artist, TimeSpan? Start)>();

        foreach (var raw in text.Split('\n'))
        {
            var m = LineRegex().Match(raw.TrimEnd('\r'));
            if (!m.Success) continue;
            var rest = m.Groups[2].Value;
            switch (m.Groups[1].Value.ToUpperInvariant())
            {
                case "REM":
                    if (rest.StartsWith("GENRE ", StringComparison.OrdinalIgnoreCase)) genre = Value(rest[6..]);
                    else if (rest.StartsWith("DATE ", StringComparison.OrdinalIgnoreCase))
                        year = int.TryParse(new string(Value(rest[5..]).Take(4).ToArray()), out var y) ? y : 0;
                    break;
                case "FILE":
                    var f = FileRegex().Match(rest);
                    file = f.Groups[1].Success ? f.Groups[1].Value : f.Groups[2].Value;
                    break;
                case "TRACK":
                    if (int.TryParse(rest.Split(' ')[0], out var no)) tracks.Add((file, no, "", "", null));
                    break;
                case "TITLE":
                    if (tracks.Count == 0) album = Value(rest);
                    else tracks[^1] = tracks[^1] with { Title = Value(rest) };
                    break;
                case "PERFORMER":
                    if (tracks.Count == 0) albumArtist = Value(rest);
                    else tracks[^1] = tracks[^1] with { Artist = Value(rest) };
                    break;
                case "INDEX":
                    var parts = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    // FILE may appear between INDEX 00 and 01; the file named last owns the track.
                    if (tracks.Count > 0 && parts.Length >= 2 && int.TryParse(parts[0], out var index) && index == 1)
                        tracks[^1] = tracks[^1] with { Start = Time(parts[1]), File = file };
                    break;
            }
        }

        var result = new List<CueTrack>();
        var usable = tracks.Where(t => t.Start != null).ToList();
        for (var i = 0; i < usable.Count; i++)
        {
            var t = usable[i];
            var end = i + 1 < usable.Count && usable[i + 1].File == t.File ? usable[i + 1].Start : null;
            result.Add(new CueTrack(t.File, t.No, t.Title, t.Artist.Length > 0 ? t.Artist : albumArtist, t.Start!.Value, end));
        }
        return new CueSheet(album, albumArtist, genre, year, result);
    }

    /// <summary>A sheet for one file that holds all of the tracks. Read back by <see cref="Parse"/>, shared/testdata/tools.json checks it.</summary>
    public static string Write(string file, string album, string albumArtist, string genre, int year, IReadOnlyList<(string Title, string Artist, TimeSpan Start)> tracks)
    {
        static string Quoted(string s) => $"\"{s.Replace('"', '\'').Replace('\n', ' ').Replace('\r', ' ')}\"";
        var text = new System.Text.StringBuilder();
        void Line(string s) => text.Append(s).Append("\r\n");
        if (genre.Length > 0) Line($"REM GENRE {Quoted(genre)}");
        if (year > 0) Line($"REM DATE {year}");
        if (albumArtist.Length > 0) Line($"PERFORMER {Quoted(albumArtist)}");
        if (album.Length > 0) Line($"TITLE {Quoted(album)}");
        Line($"FILE {Quoted(file)} WAVE");
        for (var i = 0; i < tracks.Count; i++)
        {
            var t = tracks[i];
            Line($"  TRACK {i + 1:00} AUDIO");
            if (t.Title.Length > 0) Line($"    TITLE {Quoted(t.Title)}");
            if (t.Artist.Length > 0) Line($"    PERFORMER {Quoted(t.Artist)}");
            var frames = (long)Math.Round(t.Start.TotalSeconds * 75);
            Line($"    INDEX 01 {frames / 4500:00}:{frames / 75 % 60:00}:{frames % 75:00}");
        }
        return text.ToString();
    }

    private static string Value(string s)
    {
        var m = ValueRegex().Match(s.Trim());
        return m.Groups[1].Success ? m.Groups[1].Value : s.Trim();
    }

    /// <summary>mm:ss:ff with 75 frames per second.</summary>
    private static TimeSpan? Time(string s)
    {
        var p = s.Split(':');
        if (p.Length != 3) return null;
        return int.TryParse(p[0], CultureInfo.InvariantCulture, out var m) && int.TryParse(p[1], out var sec) && int.TryParse(p[2], out var f)
            ? TimeSpan.FromSeconds(m * 60 + sec + f / 75.0) : null;
    }
}
