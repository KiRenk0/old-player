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

        // Intro countdown (>= 2.4s before first line)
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
        Assert.NotNull(eng.Lines[0].ActiveWordState(2500));

        // True word-timed LRC keeps exact timings
        var enhanced = LyricParser.Parse("[00:01.00]<00:01.00>Hi <00:02.00>there<00:03.00>\n[00:08.00]Again");
        var enhTokens = enhanced.Lines[0].KaraokeWords();
        Assert.Equal(2, enhTokens.Count);
        Assert.Equal(1000, enhTokens[0].StartMs);
        Assert.Equal(2000, enhTokens[0].EndMs);
        Assert.Equal(2000, enhTokens[1].StartMs);
        Assert.Equal(3000, enhTokens[1].EndMs);

        // Interlude countdown (8000 - 3000 = 5000 >= 2400)
        var cdGap = enhanced.CountdownState(5500);
        Assert.True(cdGap.Active);
        Assert.Equal(1, cdGap.NextLineIndex);
        Assert.Equal(2500, cdGap.RemainingMs);
        Assert.InRange(cdGap.Progress, 0.45, 0.55);
    }

    [Fact]
    public void BackupSettings_round_trips_LyricStyle()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"op-bak-k-{Guid.NewGuid():N}.db");
        try
        {
            using var db = new LibraryDb(dbPath);
            var json = Backup.ExportJson(db, new BackupSettings(LyricStyle: LyricStyles.RetroKaraoke));
            var parsed = Backup.Parse(json);
            Assert.Equal(LyricStyles.RetroKaraoke, parsed.Settings.LyricStyle);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { if (File.Exists(dbPath)) File.Delete(dbPath); } catch (IOException) { }
        }
    }
}
