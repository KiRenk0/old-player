using System.Text.Encodings.Web;
using System.Text.Json;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.Tests;

/// <summary>Transliterations, writing and timing. shared/testdata/lyric-edit.json holds the answers for all ports; OP_WRITE_TESTDATA=1 writes it.</summary>
public class LyricEditTests
{
    private static readonly string[] Texts =
    [
        "[00:01.00]君の名は\n[00:01.00]你的名字\n[00:01.00]kimi no na wa\n[00:04.00]さよなら\n[00:04.00]sayonara\n[00:04.00]再见",
        "[00:01.00]你好\n[00:01.00]hello\n[00:03.00]世界\nworld\nshìjiè",
        "[roman:yes]\n[00:01.00]你好\n[00:01.00]nǐ hǎo\n[00:03.00]안녕\n[00:03.00]annyeong\n[00:05.00]hello\n[00:05.00]hola",
        "[roman:yes]\n[00:01.00]春\n[00:01.00]spring\n[00:01.00]haru\n[00:02.00]夏\n[00:02.00]夏天\n[00:02.00]natsu",
        "[00:01.00]Привет\n[00:01.00]Privet\n[00:01.00]你好！",
        "<tt xmlns=\"http://www.w3.org/ns/ttml\" xmlns:ttm=\"http://www.w3.org/ns/ttml#metadata\"><body><div><p begin=\"1.0\" end=\"2.5\"><span begin=\"1.0\" end=\"1.4\">春</span><span begin=\"1.6\" end=\"2.2\">日</span><span ttm:role=\"x-roman\">haru hi</span><span ttm:role=\"x-translation\">spring day</span></p><p begin=\"3.0\" end=\"4.0\">終</p></div></body></tt>",
        "[00:01.00]v1:<00:01.00>One <00:01.50>voice<00:02.00>\n[bg:<00:01.60>(ooh <00:01.80>yeah)<00:02.20>]\n[00:03.00]v2:the other\n[00:05.00]\n[00:09.00]last\n[00:11.00]",
        "[100:01.239]late\n[100:02.234]later",
        "only\ntext",
    ];

    /// <summary>What a hand does: names of the methods with their numbers and texts.</summary>
    private static readonly (string Text, object[][] Steps)[] Hands =
    [
        ("晴天\n故事的小黄花\nrainy day", [["tap", 1000], ["tap", 3000], ["stop", 5000], ["tap", 8000], ["stop", 9500]]),
        ("晴天\nrainy day", [["byWord", 1], ["tap", 1000], ["tap", 1500], ["tap", 3000], ["tap", 3400], ["stop", 4000]]),
        ("one two\nthree four", [["byWord", 1], ["tap", 1000], ["tap", 1500], ["tap", 3000], ["undo"], ["undo"], ["tap", 1700], ["tap", 2900], ["byWord", 0], ["tap", 3100]]),
        ("[00:02.00]<00:02.00>a <00:02.50>b<00:03.00>\n[00:05.00]c", [["move", 0, -500], ["moveAll", 1000], ["text", 1, "see"], ["extras", 1, "看", "kàn", 1], ["insert", 1, "between"], ["select", 1], ["tap", 4000]]),
        ("[00:02.00]<00:02.00>a <00:02.50>b<00:03.00>\n[00:05.00]c", [["moveAll", -9000], ["remove", 1], ["text", 0, "a b"], ["text", 0, "other"]]),
        ("[00:02.00]a\n[00:05.00]b", [["clear"], ["tap", 100], ["stop", 50], ["select", 9], ["tap", 1], ["select", 0], ["tap", 6000]]),
        ("x", [["replace", "[00:01.00]p\n[00:02.00]q"], ["select", 1], ["tap", 500]]),
        ("same time first\nsecond", [["tap", 1000], ["tap", 1004], ["tap", 5]]),
    ];

    internal static void Do(LyricEditor e, object[] step)
    {
        int N(int i) => (int)step[i];
        string S(int i) => (string)step[i];
        switch (S(0))
        {
            case "tap": e.Tap(N(1)); break;
            case "stop": e.Stop(N(1)); break;
            case "undo": e.Undo(); break;
            case "byWord": e.SetByWord(N(1) == 1); break;
            case "select": e.Select(N(1)); break;
            case "move": e.Move(N(1), N(2)); break;
            case "moveAll": e.MoveAll(N(1)); break;
            case "text": e.SetText(N(1), S(2)); break;
            case "extras": e.SetExtras(N(1), S(2), S(3), N(4) == 1); break;
            case "insert": e.Insert(N(1), S(2)); break;
            case "remove": e.Remove(N(1)); break;
            case "clear": e.Clear(); break;
            case "replace": e.Replace(S(1)); break;
            default: throw new ArgumentException(S(0));
        }
    }

    private static object Compute() => new
    {
        texts = Texts.Select(text =>
        {
            var d = LyricParser.Parse(text);
            return new { text, romans = d.Lines.Select(l => l.Roman), translations = d.Lines.Select(l => l.Translation), lrc = LyricWriter.Lrc(d, false, [("ti", "Title]"), ("ar", "")]), words = LyricWriter.Lrc(d, true) };
        }),
        hands = Hands.Select(h =>
        {
            var e = new LyricEditor(LyricParser.Parse(h.Text));
            var after = new List<int[]>();
            foreach (var step in h.Steps) { Do(e, step); after.Add([e.Line, e.Word, e.Missing, e.CanSave ? 1 : 0]); }
            return new { text = h.Text, steps = h.Steps, after, result = LyricWriter.Lrc(e.Document(), true) };
        }),
        places = new[] { 0, 0.5, 1 }.Select(a => LyricFlow.Place([50.0, 40, 45], [44.0, 34, 45], 100, a).Select(p => p.X)),
    };

    [Fact]
    public void Answers_match_the_shared_file()
    {
        var file = Path.Combine(EffectTests.Find("shared"), "testdata", "lyric-edit.json");
        var json = JsonSerializer.Serialize(Compute(), new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).ReplaceLineEndings("\n") + "\n";
        if (Environment.GetEnvironmentVariable("OP_WRITE_TESTDATA") == "1") File.WriteAllText(file, json);
        Assert.Equal(File.ReadAllText(file).ReplaceLineEndings("\n"), json);
    }

    /// <summary>What is written reads the same again, down to the words.</summary>
    [Fact]
    public void Written_lyrics_read_the_same_again()
    {
        foreach (var text in Texts.Where((_, i) => i != 7)) // that one has finer times than LRC
        {
            var d = LyricParser.Parse(text);
            var again = LyricParser.Parse(LyricWriter.Lrc(d, true));
            Assert.Equal(d.Synced, again.Synced);
            Assert.Equal(JsonSerializer.Serialize(d.Lines), JsonSerializer.Serialize(again.Lines));
            var plain = LyricParser.Parse(LyricWriter.Lrc(d, false));
            Assert.Equal(d.Lines.Select(l => (l.Text, l.StartMs, l.Translation, l.Roman, l.Right)), plain.Lines.Select(l => (l.Text, l.StartMs, l.Translation, l.Roman, l.Right)));
        }
    }

    [Fact]
    public void Every_step_can_be_undone()
    {
        foreach (var (text, steps) in Hands)
        {
            var e = new LyricEditor(LyricParser.Parse(text));
            string Now() => JsonSerializer.Serialize(new { e.Lines, e.Line, e.Word });
            var before = Now();
            foreach (var s in steps.Where(s => (string)s[0] is not ("undo" or "select" or "byWord"))) Do(e, s);
            while (e.Undo()) { }
            Assert.Equal(before, Now());
        }
    }
}
