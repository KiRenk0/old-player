using System.Text.Encodings.Web;
using System.Text.Json;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.Tests;

/// <summary>
/// shared/testdata/core.json holds inputs with the answers this code gives. The Kotlin tests check the same file, so
/// the two ports cannot drift apart. Set OP_WRITE_TESTDATA=1 to write it anew after a deliberate change.
/// </summary>
public class SharedDataTests
{
    private static readonly string[] LyricCases =
    [
        "[ti:x]\n[offset:500]\n[00:10.00][00:30.00]副歌\n[00:20.5]second\n[00:20.50]第二句\n",
        "[00:01.00]<00:01.00>Hello <00:01.50>world<00:02.00>\n[00:03.00]next",
        "[00:01.00]Hello [00:01.50]world[00:02.00]",
        "[00:01.000]Hello <00:01.500>world<00:02.000>\n你好世界\n\nnot a translation",
        "[00:05.00][01:05.00]<01:05.00>twice <01:05.40>sung<01:06.00>",
        "[01:02:03]odd stamp\n[00:00.1]a\n[00:00.12]b\n[00:00.123456]c\n[00:09.00]\n[00:12.00]after a pause",
        "1\r\n00:00:01,000 --> 00:00:02,500\r\n<i>Hi</i>\r\nsecond line\r\n\r\n2\r\n00:00:03,000 --> 00:00:04,000\r\nBye\r\n",
        "just\nplain\ntext",
        "",
        "<tt xmlns=\"http://www.w3.org/ns/ttml\" xmlns:ttm=\"http://www.w3.org/ns/ttml#metadata\"><body><div>\n<p begin=\"1.0\" end=\"2.5\"><span begin=\"1.0\" end=\"1.4\">Hello</span> <span begin=\"1.5\" end=\"2.5\">you</span><span ttm:role=\"x-translation\">你好</span></p>\n<p begin=\"1:02.5\" end=\"0:01:04\">whole line</p>\n</div></body></tt>",
        "<tt broken",
    ];

    private const string Cue = "REM GENRE \"Rock\"\nREM DATE 2022\nPERFORMER \"Band\"\nTITLE \"Al bum\"\nFILE \"disc one.wav\" WAVE\n  TRACK 01 AUDIO\n    TITLE \"One\"\n    INDEX 01 00:00:00\n" +
        "  TRACK 02 AUDIO\n    TITLE \"Two\"\n    PERFORMER \"Guest\"\n    INDEX 00 03:00:00\n    INDEX 01 03:02:37\nFILE disc2.flac WAVE\n  TRACK 03 AUDIO\n    INDEX 01 00:00:00\n";

    /// <summary>The same numbers on every platform.</summary>
    private static float[] Noise(int count)
    {
        var x = new float[count];
        uint s = 12345;
        for (var i = 0; i < count; i++) { s = s * 1664525 + 1013904223; x[i] = (int)s / 2147483648f; }
        return x;
    }

    private static object Compute()
    {
        var eq = new Equalizer(48000, 2);
        eq.Set(true, -3, [6, -4, 3, 0, 5, -12, 2, 0, 8, -6]);
        var filtered = Noise(9600);
        eq.Process(filtered);
        var limited = Noise(9600).Select(v => v * 3).ToArray();
        new Limiter(48000, 2).Process(limited);
        var meter = new LoudnessMeter(44100, 2);
        meter.Add(Noise(44100 * 4).Select(v => v * 0.2f).ToArray());
        var cue = CueSheet.Parse(Cue);
        return new
        {
            lyrics = LyricCases.Select(text =>
            {
                var d = LyricParser.Parse(text);
                return new { text, synced = d.Synced, lines = d.Lines.Select(l => new { start = l.StartMs, end = l.EndMs, text = l.Text, translation = l.Translation, words = l.Words.Select(w => new { start = w.StartMs, end = w.EndMs, text = w.Text }) }) };
            }),
            cue = new { text = Cue, album = cue.Album, albumArtist = cue.AlbumArtist, genre = cue.Genre, year = cue.Year, tracks = cue.Tracks.Select(t => new { file = t.File, number = t.Number, title = t.Title, artist = t.Artist, start = t.Start.TotalSeconds, end = t.End?.TotalSeconds }) },
            encodings = new[] { (54936, "周杰伦 - 晴天 故事的小黄花"), (932, "さユり - 花の塔 君が持ってきた漫画"), (65001, "さユり 晴天") }
                .Select(e => new { bytes = Convert.ToHexString(System.Text.Encoding.GetEncoding(e.Item1).GetBytes(e.Item2)), text = e.Item2 }),
            dsp = new
            {
                equalizer = Enumerable.Range(0, 64).Select(i => filtered[i * 149]), limiter = Enumerable.Range(0, 64).Select(i => limited[i * 149]),
                loudness = LoudnessMeter.Integrated(meter), peak = meter.Peak,
            },
        };
    }

    [Fact]
    public void Answers_match_the_shared_file()
    {
        TextFile.Decode("x"u8.ToArray()); // registers the code pages
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(folder!.FullName, "shared"))) folder = folder.Parent;
        var file = Path.Combine(folder.FullName, "shared", "testdata", "core.json");
        var json = JsonSerializer.Serialize(Compute(), new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).ReplaceLineEndings("\n") + "\n";
        if (Environment.GetEnvironmentVariable("OP_WRITE_TESTDATA") == "1") File.WriteAllText(file, json);
        Assert.Equal(File.ReadAllText(file).ReplaceLineEndings("\n"), json);
    }
}
