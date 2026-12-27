using OldPlayer.Core.Library;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.Tests;

public class SingAndKaraokeTests
{
    [Fact]
    public void Karaoke_tokenization_progress_and_countdown()
    {
        // Line-timed CJK
        var cjk = LyricParser.Parse("[00:05.00]晴天故事里\n[00:10.00]再见");
        var line = cjk.Lines[0];
        var tokens = line.KaraokeWords();
        Assert.Equal(5, tokens.Count);
        Assert.Equal(line.Text, string.Concat(tokens.Select(t => t.Text)));
        Assert.True(line.KaraokeProgress(5000) == 0);
        Assert.InRange(line.KaraokeProgress(7500), 0.3, 0.7);
        Assert.Equal(1.0, line.KaraokeProgress(10000));

        // Intro countdown (>= 4 s before first line)
        var cdIntro = cjk.CountdownState(1200);
        Assert.True(cdIntro.Active);
        Assert.Equal(0, cdIntro.NextLineIndex);
        Assert.Equal(3800, cdIntro.RemainingMs);
        Assert.InRange(cdIntro.Progress, 0.2, 0.3);

        // Line-timed English
        var eng = LyricParser.Parse("[00:01.00]Hello world tonight\n[00:05.00]Bye");
        var engTokens = eng.Lines[0].KaraokeWords();
        Assert.Equal(3, engTokens.Count);
        Assert.Equal("Hello world tonight", string.Concat(engTokens.Select(t => t.Text)));

        // True word-timed LRC keeps exact timings
        var enhanced = LyricParser.Parse("[00:01.00]<00:01.00>Hi <00:02.00>there<00:03.00>\n[00:08.00]Again");
        var enhTokens = enhanced.Lines[0].KaraokeWords();
        Assert.Equal(2, enhTokens.Count);
        Assert.Equal(1000, enhTokens[0].StartMs);
        Assert.Equal(2000, enhTokens[0].EndMs);
        Assert.Equal(2000, enhTokens[1].StartMs);
        Assert.Equal(3000, enhTokens[1].EndMs);

        // Interlude countdown (8000 - 3000 = 5000 >= 4000)
        var cdGap = enhanced.CountdownState(5500);
        Assert.True(cdGap.Active);
        Assert.Equal(1, cdGap.NextLineIndex);
        Assert.Equal(2500, cdGap.RemainingMs);
        Assert.InRange(cdGap.Progress, 0.45, 0.55);
    }

    [Fact]
    public void Lyric_switches_accept_old_names_but_prefer_current_values()
    {
        var old = Backup.Parse("""{"format":"oldplayer-backup","version":1,"exportedAt":1,"settings":{"lyricRoman":false,"lyricTranslation":false},"tracks":[],"playlists":[],"smartPlaylists":[],"history":[]}""").Settings;
        Assert.False(old.ShowReading);
        Assert.False(old.ShowTranslation);
        var both = Backup.Parse("""{"format":"oldplayer-backup","version":1,"exportedAt":1,"settings":{"lyricRoman":false,"showReading":true,"showTranslation":false,"lyricTranslation":true},"tracks":[],"playlists":[],"smartPlaylists":[],"history":[]}""").Settings;
        Assert.True(both.ShowReading);
        Assert.False(both.ShowTranslation);
    }

    [Fact]
    public void A_backup_that_still_names_a_lyric_style_can_be_read()
    {
        var parsed = Backup.Parse("""{"format":"oldplayer-backup","version":1,"exportedAt":1,"settings":{"lyricStyle":"retro","shuffle":true},"tracks":[],"playlists":[],"smartPlaylists":[],"history":[]}""");
        Assert.True(parsed.Settings.Shuffle);
    }

    [Fact]
    public void The_line_being_sung_comes_to_rest_at_its_place()
    {
        var d = LyricParser.Parse("[00:01.00]a\n[00:02.00]b\n[00:03.00]c\n[00:05.00]d");
        var m = new LyricMotion();
        m.Lay(d, [50, 50, 50, 50]);
        for (var i = 0; i < 300; i++) m.Step(1 / 60.0, 2000, 0, 500, 30, false);
        Assert.Equal(1, m.Current);
        Assert.Equal(150, m.Y(1), 1);
        Assert.Equal(100, m.Y(0), 1);
        Assert.True(m.Active(1) > 0.99 && m.Active(2) < 0.01);
        Assert.False(m.Step(1 / 60.0, 2000, 0, 500, 30, false));
        // The next one: those above set out before those below.
        m.Step(1 / 60.0, 3000, 1, 500, 30, false);
        for (var i = 0; i < 4; i++) m.Step(1 / 60.0, 3000, 1, 500, 30, false);
        Assert.True(100 - m.Y(0) > 200 - m.Y(2));
    }
}
