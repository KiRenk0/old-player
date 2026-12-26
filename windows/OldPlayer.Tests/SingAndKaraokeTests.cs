using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.Tests;

public class SingAndKaraokeTests
{
    private const int Sr = 48000;

    private static float[] MakeStereo(int frames, Func<double, (float L, float R)> sample)
    {
        var buf = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var t = i / (double)Sr;
            var (l, r) = sample(t);
            buf[i * 2] = l;
            buf[i * 2 + 1] = r;
        }
        return buf;
    }

    private static double RmsDb(float[] buf, int startFrame = 0)
    {
        double sum = 0;
        var count = buf.Length - startFrame * 2;
        for (var i = startFrame * 2; i < buf.Length; i++)
            sum += buf[i] * buf[i];
        var rms = Math.Sqrt(sum / Math.Max(1, count));
        return 20.0 * Math.Log10(Math.Max(1e-9, rms));
    }

    [Fact]
    public void VocalRemover_bypass_is_bit_exact()
    {
        var input = MakeStereo(4096, t => ((float)Math.Sin(2 * Math.PI * 1000 * t), (float)Math.Sin(2 * Math.PI * 1000 * t)));
        var work = (float[])input.Clone();
        var vr = new VocalRemover(Sr, 2);
        vr.Set(false, 0f);
        vr.Process(work);
        Assert.Equal(input, work);

        vr.Set(true, 1.0f);
        vr.Process(work);
        Assert.Equal(input, work);
    }

    [Fact]
    public void VocalRemover_attenuates_center_1kHz_vocal()
    {
        var input = MakeStereo(Sr / 2, t => { var v = (float)(0.5 * Math.Sin(2 * Math.PI * 1000 * t)); return (v, v); });
        var work = (float[])input.Clone();
        var vr = new VocalRemover(Sr, 2);
        vr.Set(true, 0f);
        vr.Process(work);

        var lossDb = RmsDb(input, Sr / 6) - RmsDb(work, Sr / 6);
        Assert.True(lossDb > 14.0, $"Expected >14 dB reduction on centered 1kHz vocal, got {lossDb:F2} dB");
        Assert.All(work, s => Assert.True(float.IsFinite(s)));
    }

    [Fact]
    public void VocalRemover_preserves_80Hz_bass_and_hard_panned_instruments()
    {
        var bass = MakeStereo(Sr / 2, t => { var v = (float)(0.5 * Math.Sin(2 * Math.PI * 80 * t)); return (v, v); });
        var bassWork = (float[])bass.Clone();
        var vrBass = new VocalRemover(Sr, 2);
        vrBass.Set(true, 0f);
        vrBass.Process(bassWork);
        var bassLoss = RmsDb(bass, Sr / 6) - RmsDb(bassWork, Sr / 6);
        Assert.True(bassLoss < 2.0, $"Expected <2 dB bass loss at 80Hz, got {bassLoss:F2} dB");

        var side = MakeStereo(Sr / 2, t => ((float)(0.5 * Math.Sin(2 * Math.PI * 1000 * t)), 0f));
        var sideWork = (float[])side.Clone();
        var vrSide = new VocalRemover(Sr, 2);
        vrSide.Set(true, 0f);
        vrSide.Process(sideWork);
        var sideLoss = RmsDb(side, Sr / 6) - RmsDb(sideWork, Sr / 6);
        Assert.True(sideLoss < 5.0, $"Expected hard-panned stereo instrument preserved (<5 dB loss), got {sideLoss:F2} dB");
    }

    [Fact]
    public void VocalRemover_intermediate_level_and_mono_are_stable()
    {
        var input = MakeStereo(Sr / 2, t => { var v = (float)(0.5 * Math.Sin(2 * Math.PI * 1200 * t)); return (v, v); });
        var fullCut = (float[])input.Clone();
        var halfCut = (float[])input.Clone();

        var vr0 = new VocalRemover(Sr, 2);
        vr0.Set(true, 0f);
        vr0.Process(fullCut);

        var vr5 = new VocalRemover(Sr, 2);
        vr5.Set(true, 0.5f);
        vr5.Process(halfCut);

        Assert.True(RmsDb(halfCut, Sr / 6) > RmsDb(fullCut, Sr / 6) + 5.0);
        Assert.True(RmsDb(halfCut, Sr / 6) < RmsDb(input, Sr / 6) - 2.0);

        var mono = Enumerable.Range(0, 8192).Select(i => (float)(0.5 * Math.Sin(2 * Math.PI * 1000 * i / Sr))).ToArray();
        var vrMono = new VocalRemover(Sr, 1);
        vrMono.Set(true, 0f);
        vrMono.Process(mono);
        Assert.All(mono, s => Assert.True(float.IsFinite(s)));
    }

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
