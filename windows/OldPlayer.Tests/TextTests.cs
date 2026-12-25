using System.Text;
using OldPlayer.Core.Library;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.Tests;

public class TextTests
{
    [Fact]
    public void Plain_lrc_with_repeats_offset_and_translation()
    {
        var d = LyricParser.Parse("[ti:x]\n[offset:500]\n[00:10.00][00:30.00]副歌\n[00:20.5]second\n[00:20.50]第二句\n");
        Assert.True(d.Synced);
        Assert.Equal([9500, 20000, 29500], d.Lines.Select(l => l.StartMs));
        Assert.Equal("第二句", d.Lines[1].Translation);
        Assert.Equal(20000, d.Lines[0].EndMs);
        Assert.False(d.Lines[0].HasWords);
    }

    [Theory]
    [InlineData("[00:01.00]<00:01.00>Hello <00:01.50>world<00:02.00>")]
    [InlineData("[00:01.00]Hello [00:01.50]world[00:02.00]")]
    [InlineData("[00:01.000]Hello <00:01.500>world<00:02.000>")]
    public void Word_timed_styles_agree(string text)
    {
        var line = Assert.Single(LyricParser.Parse(text).Lines);
        Assert.Equal("Hello world", line.Text);
        Assert.Equal(2000, line.EndMs);
        Assert.Equal([(1000, 1500), (1500, 2000)], line.Words.Select(w => (w.StartMs, w.EndMs)));
        Assert.Equal(0, line.Progress(1000));
        Assert.Equal(1, line.Progress(2000));
        Assert.InRange(line.Progress(1250), 0.2, 0.35);
    }

    [Fact]
    public void Spl_translation_without_a_time()
    {
        var line = Assert.Single(LyricParser.Parse("[00:01.00]Hello\n你好").Lines);
        Assert.Equal("你好", line.Translation);
    }

    [Fact]
    public void Ttml_words_spaces_and_translation()
    {
        var d = LyricParser.Parse("""
            <tt xmlns="http://www.w3.org/ns/ttml" xmlns:ttm="http://www.w3.org/ns/ttml#metadata"><body><div>
            <p begin="1.0" end="2.5"><span begin="1.0" end="1.4">Hello</span> <span begin="1.5" end="2.5">you</span><span ttm:role="x-translation">你好</span></p>
            </div></body></tt>
            """);
        var line = Assert.Single(d.Lines);
        Assert.Equal("Hello you", line.Text);
        Assert.Equal("你好", line.Translation);
        Assert.Equal(1500, line.Words[1].StartMs);
    }

    [Fact]
    public void Srt_and_plain_text()
    {
        var srt = LyricParser.Parse("1\n00:00:01,000 --> 00:00:02,500\n<i>Hi</i>\n\n2\n00:00:03,000 --> 00:00:04,000\nBye\n");
        Assert.Equal([("Hi", 2500), ("Bye", 4000)], srt.Lines.Select(l => (l.Text, l.EndMs)));
        var plain = LyricParser.Parse("a\nb");
        Assert.False(plain.Synced);
        Assert.Equal(2, plain.Lines.Count);
    }

    [Fact]
    public void IndexAt_finds_the_current_line()
    {
        var d = LyricParser.Parse("[00:01.00]a\n[00:02.00]b");
        Assert.Equal([-1, 0, 1, 1], new[] { 0, 1000, 2000, 99999 }.Select(d.IndexAt));
    }

    [Theory]
    [InlineData(54936, "周杰伦 - 晴天 故事的小黄花")]
    [InlineData(932, "さユり - 花の塔 君が持ってきた漫画")]
    [InlineData(65001, "さユり 晴天")]
    public void Legacy_encodings_are_recognised(int codePage, string text)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Assert.Equal(text, TextFile.Decode(Encoding.GetEncoding(codePage).GetBytes(text)));
    }

    [Fact]
    public void Cue_sheet_times_and_owners()
    {
        var c = CueSheet.Parse("""
            REM DATE 2022
            PERFORMER "Band"
            TITLE "Album"
            FILE "disc.wav" WAVE
              TRACK 01 AUDIO
                TITLE "One"
                INDEX 01 00:00:00
              TRACK 02 AUDIO
                TITLE "Two"
                PERFORMER "Guest"
                INDEX 00 03:59:00
                INDEX 01 04:01:37
            """);
        Assert.Equal(("Album", "Band", 2022), (c.Album, c.AlbumArtist, c.Year));
        Assert.Equal(["Band", "Guest"], c.Tracks.Select(t => t.Artist));
        Assert.Equal(241 + 37 / 75.0, c.Tracks[1].Start.TotalSeconds, 6);
        Assert.Equal(c.Tracks[1].Start, c.Tracks[0].End);
        Assert.Null(c.Tracks[1].End);
    }

    [Fact]
    public async Task LrcLib_caches_fetched_lyrics_by_track_and_duration()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"op-lrclib-{Guid.NewGuid():N}");
        try
        {
            var track = new Track { Uri = "a.flac", Title = "Song", Artist = "Artist", DurationMs = 180_000 };
            var other = track with { DurationMs = 190_000 };
            var calls = 0;
            Task<string?> Fetch(Track t, CancellationToken ct) { calls++; return Task.FromResult<string?>("[00:01.00]Hello"); }

            var first = await LrcLib.FindAsync(track, folder, default, Fetch);
            Assert.Equal(1, calls);
            Assert.True(first.Synced);
            Assert.Equal("Hello", first.Lines[0].Text);
            Assert.True(File.Exists(LrcLib.CachePath(folder, track)));

            var second = await LrcLib.FindAsync(track, folder, default, Fetch);
            Assert.Equal(1, calls); // served from disk
            Assert.Equal("Hello", second.Lines[0].Text);

            Assert.NotEqual(LrcLib.CachePath(folder, track), LrcLib.CachePath(folder, other));
            await LrcLib.FindAsync(other, folder, default, Fetch);
            Assert.Equal(2, calls);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
