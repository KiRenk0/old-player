using System.Text.Encodings.Web;
using System.Text.Json;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.Tests;

/// <summary>
/// shared/testdata/readings.json holds lines with the readings this code gives them; the Kotlin and Swift tests check the same
/// file. Set OP_WRITE_TESTDATA=1 to write it anew after a deliberate change. All of the lines were written for this test.
/// </summary>
public class ReadingTests
{
    private static readonly string Shared = Find();

    private static string Find()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(folder!.FullName, "shared", "testdata"))) folder = folder.Parent;
        return Path.Combine(folder.FullName, "shared");
    }

    static ReadingTests() => Readings.Open = () => File.OpenRead(Path.Combine(Shared, "readings", "readings.dat"));

    private static readonly string[] Japanese =
    [
        "夜空に浮かぶ星を数えて、君の名前を呼んだ", "何も言えずに泣いていた一人きりの部屋で", "今日もきっと会えないけど、明日はどこへ行こう", "抱きしめたいのに届かない、愛しているよ",
        "僕らは何度でも生まれ変わって、また君に会いに行く", "いつまでもキラキラと輝くメロディー", "Baby 君だけを見つめてる", "二人で歩いた帰り道、コーヒーの香り", "走り出した未来へ、さあ行こう！",
        "何を信じて生きていくんだろう", "こんにちは、ありがとう、さようなら", "ヴァイオリンとファンタジーのパーティー", "ちょっと待って、マッチを買ってきて", "雨が降ったら、雨宿り", "人々の声、日々の暮らし", "お元気ですか？ 100回目の夢",
        "本を読んでから、電話に出る", "あっ、見て！ずっとずっと前から", "言葉にできない想いを歌にして", "何でだろう、何人いるの",
    ];

    private static readonly string[] Others =
    [
        "慢慢地长大，重新开始，银行行长", "我还在等你的回答，还给你一个拥抱", "都说了不要为难，因为爱你", "重要的是我们一起走过的长长的路", "覺得難過的時候就聽著音樂睡著了", "音乐响起，快乐的人 (oh yeah)",
        "你說過會記得我，長髮飄飄", "得到了，值得吗？", "사랑해요 너를 좋아해", "같이 걸을까 우리의 밤", "한국말 신라 독립 좋다 없어 읽어요", "굳이 많이 앉아 꽃잎 국물 십리", "Я помню чудное мгновенье, ещё", "Объять щёку", "Μπορεί να είναι αγάπη",
        "plain English, nothing to read", "", "鲜の每日", "♪～",
    ];

    private static readonly (string Text, bool Chinese)[] Songs =
    [
        ("[00:01.00]<00:01.00>君<00:01.40>を<00:01.60>見<00:01.90>つめて<00:02.60>\n[00:03.00]夜の空\n夜晚的天空\n[00:06.00]Baby\n[00:08.00]永遠", false),
        ("[00:01.00]君を見つめて\n[00:01.00]kimi wo mitsumete\n[00:01.00]凝视着你\n[00:04.00]夜の空\n[00:04.00]yoru no sora", false),
        ("[00:01.00]夜色慢慢\n[00:03.00]The night\n[00:05.00]v2:重来", true),
        ("[roman:yes]\n[00:01.00]夜色\n[00:01.00]The night\n[00:01.00]ye se\n[00:03.00]สวัสดี\n[00:03.00]Hello\n[00:03.00]sawatdi\n[00:05.00]สวัสดี\n[00:05.00]你好", false),
        ("[00:01.00]夜色慢慢\n[00:03.00]사랑해\n사랑\n[00:05.00]さよなら 再见", false),
        ("<tt xmlns=\"http://www.w3.org/ns/ttml\" xmlns:ttm=\"http://www.w3.org/ns/ttml#metadata\"><body><div><p begin=\"1.0\" end=\"3.0\"><span begin=\"1.0\" end=\"2.0\">運命</span><span begin=\"2.0\" end=\"3.0\">の人</span>" +
            "<span ttm:role=\"x-roman\">sadame no hito</span><span ttm:role=\"x-translation\">命中注定的人</span><span ttm:role=\"x-bg\"><span begin=\"2.5\" end=\"2.8\">(ひと)</span></span></p></div></body></tt>", false),
    ];

    private static object Compute()
    {
        static object[] Lines(string[] all, bool japanese) => all.Select(l => (object)new { text = l, pieces = Readings.Of(l, japanese).Select(p => new object[] { p.Start, p.Length, p.Text }) }).ToArray();
        static object? Shown(LyricLine? l) => l is null ? null : new { start = l.StartMs, end = l.EndMs, text = l.Text, words = l.Words.Select(w => new object[] { w.StartMs, w.EndMs, w.Text }) };
        return new
        {
            japanese = Lines(Japanese, true), others = Lines(Others, false),
            songs = Songs.Select(s => new
            {
                text = s.Text, chinese = s.Chinese,
                lines = Readings.Add(LyricParser.Parse(s.Text), s.Chinese).Lines.Select(l => new { text = l.Text, translation = l.Translation, roman = l.Roman, reading = Shown(l.Reading), background = Shown(l.Background?.Reading) }),
            }),
        };
    }

    [Fact]
    public void Readings_match_the_shared_file()
    {
        var file = Path.Combine(Shared, "testdata", "readings.json");
        var json = JsonSerializer.Serialize(Compute(), new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).ReplaceLineEndings("\n") + "\n";
        if (Environment.GetEnvironmentVariable("OP_WRITE_TESTDATA") == "1") File.WriteAllText(file, json);
        Assert.Equal(File.ReadAllText(file).ReplaceLineEndings("\n"), json);
    }

    /// <summary>Somebody who edits lyrics saves their own words, not the ones made here; romaji that came with them stays.</summary>
    [Fact]
    public void Made_readings_are_never_saved()
    {
        const string plain = "[00:01.00]夜の空\n[00:03.00]君を見つめて\n[00:03.00]凝视着你\n", given = "[00:01.00]夜の空\n[00:01.00]yoru no sora\n";
        static string Saved(string text) => LyricWriter.Lrc(new LyricEditor(Readings.Add(LyricParser.Parse(text), true)).Document(), true);
        Assert.Equal(LyricWriter.Lrc(LyricParser.Parse(plain), true), Saved(plain));
        Assert.DoesNotContain("yoru", Saved(plain));
        Assert.Equal("yoru no sora", LyricParser.Parse(Saved(given)).Lines[0].Roman);
        Assert.Null(LyricParser.Parse(Saved(given)).Lines[0].Translation);
    }

    [Theory]
    [InlineData("君だけを見つめてる", "kimi dake o mitsumeteru")]
    [InlineData("明日はどこへ行こう", "ashita wa doko e ikou")]
    [InlineData("切符とマッチ", "kippu to matchi")]
    public void Japanese_is_read(string line, string reading) => Assert.Equal(reading, string.Join(' ', Readings.Of(line, true).Select(p => p.Text)));

    [Theory]
    [InlineData("银行行长", "yín háng háng zhǎng")]
    [InlineData("重新开始", "chóng xīn kāi shǐ")]
    [InlineData("독립", "dongnip")]
    public void Chinese_and_Korean_are_read(string line, string reading) => Assert.Equal(reading, string.Join(' ', Readings.Of(line, false).Select(p => p.Text)));
}
