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
        "[00:01.00]v1:<00:01.00>One <00:01.50>voice<00:02.00>\n[bg:<00:01.60>(ooh <00:01.80>yeah)<00:02.20>]\n[00:03.00]v2: the other",
        "<tt xmlns=\"http://www.w3.org/ns/ttml\" xmlns:ttm=\"http://www.w3.org/ns/ttml#metadata\" xmlns:xml=\"http://www.w3.org/XML/1998/namespace\"><head><metadata><ttm:agent type=\"person\" xml:id=\"v1\"/><ttm:agent type=\"person\" xml:id=\"v2\"/><ttm:agent type=\"group\" xml:id=\"v1000\"/></metadata></head><body><div>" +
            "<p begin=\"1.0\" end=\"2.0\" ttm:agent=\"v1\"><span begin=\"1.0\" end=\"2.0\">Me</span><span ttm:role=\"x-bg\"><span begin=\"1.5\" end=\"1.8\">(and</span> <span begin=\"1.8\" end=\"2.4\">you)</span></span></p>" +
            "<p begin=\"3.0\" end=\"4.0\" ttm:agent=\"v2\">You</p><p begin=\"5.0\" end=\"6.0\" ttm:agent=\"v1000\">All</p></div></body></tt>",
    ];

    private const string MotionSong = "[00:05.00]<00:05.00>First <00:06.50>line <00:06.90>here<00:07.50>\n[00:08.00]second\n[00:10.00]v2:third\n[00:12.00]<00:12.00>fourth <00:12.50>one<00:13.00>\n[00:19.00]after a rest";

    /// <summary>A minute hand for LyricMotion: 16 ms a frame, with a jump and some scrolling by hand.</summary>
    private static object Motion()
    {
        var d = LyricParser.Parse(MotionSong);
        var m = new LyricMotion();
        m.Lay(d, [60, 40, 40, 80, 40]);
        var frames = new List<object>();
        double ms = 4000;
        for (var n = 0; n < 700; n++)
        {
            if (n == 500) ms = 5200;
            if (n == 600) m.Browse(35);
            m.Step(0.016, Math.Floor(ms / 20) * 20, 1, 400, 30, n is >= 600 and < 640);
            ms += 16;
            if (n % 23 != 0) continue;
            frames.Add(new { n, current = m.Current, now = Round(m.Now), dots = new[] { Round(m.Dots.Y), Round(m.Dots.Scale), Round(m.Dots.Progress) },
                rows = Enumerable.Range(0, 5).Select(i => new[] { Round(m.Y(i)), Round(m.Active(i)), Round(m.Opacity(i)), Round(m.Blur(i)) }).ToArray() });
        }
        var words = d.Lines[0].KaraokeWords();
        double[] full = [50, 40, 45], bare = [44, 34, 45];
        return new
        {
            text = MotionSong, frames,
            left = LyricFlow.Place(full, bare, 100, false).Select(p => new[] { p.Row, p.X, p.Width }),
            right = LyricFlow.Place(full, bare, 100, true).Select(p => new[] { p.Row, p.X, p.Width }),
            edges = new[] { 5000, 5700, 6500, 6700, 7000, 7600 }.Select(t => { var e = LyricFlow.Edge(words, LyricFlow.Place(full, bare, 100, false), t, 8); return new[] { t, e.Row, Round(e.X) }; }),
            poses = new[] { 4900, 5300, 5750, 6200, 6600 }.Select(t => { var e = LyricFlow.Pose(words[0], false, 2, 5, t); return new[] { t, Round(e.Rise), Round(e.Scale), Round(e.Glow) }; }),
        };
        static double Round(double x) => Math.Round(x, 3);
    }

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
                return new { text, synced = d.Synced, lines = d.Lines.Select(l => new { start = l.StartMs, end = l.EndMs, text = l.Text, translation = l.Translation, words = Words(l), right = l.Right, background = l.Background is { } b ? new { start = b.StartMs, end = b.EndMs, text = b.Text, words = Words(b) } : null }) };
                static object Words(LyricLine l) => l.Words.Select(w => new { start = w.StartMs, end = w.EndMs, text = w.Text });
            }),
            motion = Motion(),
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
