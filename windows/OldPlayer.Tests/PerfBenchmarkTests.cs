using System.Diagnostics;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;
using OldPlayer.Core.Lyrics;
using OldPlayer.Core.Visuals;
using Xunit;
using Xunit.Abstractions;

namespace OldPlayer.Tests;

public sealed class PerfBenchmarkTests(ITestOutputHelper output)
{
    [Fact]
    public void Database_Dsp_Lyrics_And_Analyzer_Benchmarks()
    {
        var tempDb = Path.Combine(Path.GetTempPath(), $"oldplayer-perf-{Guid.NewGuid():N}.db");
        try
        {
            using var db = new LibraryDb(tempDb);

            var tracks = new List<Track>(5000);
            for (var i = 0; i < 5000; i++)
            {
                tracks.Add(new Track
                {
                    Uri = $"file:///music/artist-{i % 100}/album-{i % 500}/track-{i}.flac",
                    Title = $"Track {i}",
                    Artist = $"Artist {i % 100}",
                    Album = $"Album {i % 500}",
                    AlbumArtist = $"Artist {i % 100}",
                    Genre = i % 2 == 0 ? "Rock" : "Jazz",
                    Year = 1990 + (i % 35),
                    TrackNo = (i % 12) + 1,
                    DurationMs = 180_000 + (i % 120) * 1000,
                    Codec = "FLAC",
                    SampleRate = 44100,
                    BitDepth = 16,
                    Channels = 2,
                    Size = 20_000_000,
                });
            }

            var sw = Stopwatch.StartNew();
            db.Upsert(tracks);
            var upsertMs = sw.Elapsed.TotalMilliseconds;

            var all = db.AllTracks();
            Assert.Equal(5000, all.Count);
            var ids = all.Select(t => t.Id).ToList();

            sw.Restart();
            db.SetAlbumGain(ids.Take(500), -4.5, 0.92);
            var albumGainMs = sw.Elapsed.TotalMilliseconds;

            var baseTime = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
            var history = new List<HistoryRow>(10000);
            for (var i = 0; i < 10000; i++)
                history.Add(new HistoryRow(ids[i % ids.Count], baseTime + i * 600_000L, 180_000));

            sw.Restart();
            var imported = db.ImportHistory(history);
            var importHistMs = sw.Elapsed.TotalMilliseconds;
            Assert.Equal(10000, imported);

            sw.Restart();
            var dups = db.ImportHistory(history.Take(2000));
            var importDupMs = sw.Elapsed.TotalMilliseconds;
            Assert.Equal(0, dups);

            sw.Restart();
            var recent = db.RecentHistory(100);
            var recentMs = sw.Elapsed.TotalMilliseconds;
            Assert.Equal(100, recent.Count);

            sw.Restart();
            var years = db.AvailableYears();
            var yearsMs = sw.Elapsed.TotalMilliseconds;
            Assert.NotEmpty(years);

            var pid = db.CreatePlaylist("Perf");
            db.SetPlaylist(pid, ids.Take(1000));
            sw.Restart();
            db.AddToPlaylist(pid, ids.Skip(1000).Take(10));
            var addPlMs = sw.Elapsed.TotalMilliseconds;
            Assert.Equal(1010, db.PlaylistTracks(pid).Count);

            // Lyrics KaraokeProgress benchmark (100k lookups)
            var line = new LyricLine(0, 6000, "你好世界Hello wonderful karaoke melody tonight", [], null);
            _ = line.KaraokeProgress(1000);
            sw.Restart();
            double sumProg = 0;
            for (var i = 0; i < 100_000; i++)
                sumProg += line.KaraokeProgress(i % 6000);
            var karaokeMs = sw.Elapsed.TotalMilliseconds;
            Assert.True(sumProg > 0);

            // DSP 10s stereo @ 44100 Hz
            const int sr = 44100;
            const int ch = 2;
            var audio = new float[sr * 10 * ch];
            for (var i = 0; i < audio.Length; i++)
                audio[i] = MathF.Sin(i * 0.03f) * 0.6f;

            var eq = new Equalizer(sr, ch);
            eq.Set(true, -1.0, [2, 1.5, 0, -1, 0, 1, 2, 1.5, 0.5, 2]);
            var buf = (float[])audio.Clone();
            sw.Restart();
            eq.Process(buf);
            var eqMs = sw.Elapsed.TotalMilliseconds;

            var peq = new ParametricEqualizer(sr, ch);
            peq.Set(true, -2.0,
            [
                new(FilterKind.LowShelf, 105, 3.0, 0.7),
                new(FilterKind.Peaking, 220, -1.5, 1.2),
                new(FilterKind.Peaking, 500, 1.0, 1.4),
                new(FilterKind.Peaking, 1000, -1.0, 2.0),
                new(FilterKind.Peaking, 2100, 2.5, 1.5),
                new(FilterKind.Peaking, 3400, -2.0, 2.5),
                new(FilterKind.Peaking, 5200, 1.8, 3.0),
                new(FilterKind.Peaking, 7500, -2.5, 3.5),
                new(FilterKind.HighShelf, 10000, 2.0, 0.7),
                new(FilterKind.Peaking, 14000, -1.0, 1.8),
            ]);
            buf = (float[])audio.Clone();
            sw.Restart();
            peq.Process(buf);
            var peqMs = sw.Elapsed.TotalMilliseconds;

            var limiter = new Limiter(sr, ch);
            buf = (float[])audio.Clone();
            sw.Restart();
            limiter.Process(buf);
            var limMs = sw.Elapsed.TotalMilliseconds;

            var meter = new LoudnessMeter(sr, ch);
            sw.Restart();
            meter.Add(audio);
            var loudMs = sw.Elapsed.TotalMilliseconds;
            Assert.True(meter.Peak > 0.5);

            // AudioAnalyzer 600 frames
            var analyzer = new AudioAnalyzer();
            var lSrc = new float[AudioAnalyzer.Points * 2];
            var rSrc = new float[AudioAnalyzer.Points * 2];
            for (var i = 0; i < lSrc.Length; i++)
            {
                lSrc[i] = MathF.Sin(i * 0.05f) * 0.5f;
                rSrc[i] = MathF.Cos(i * 0.04f) * 0.5f;
            }
            AudioAnalyzer.SnapshotSource src = (left, right) =>
            {
                lSrc.CopyTo(left);
                rSrc.CopyTo(right);
                return true;
            };
            analyzer.Update(src, sr, 64, 1.0 / 60.0);
            sw.Restart();
            for (var i = 0; i < 600; i++)
                analyzer.Update(src, sr, 64, 1.0 / 60.0);
            var analyzerMs = sw.Elapsed.TotalMilliseconds;

            output.WriteLine($"Upsert 5000 tracks:             {upsertMs:F2} ms");
            output.WriteLine($"SetAlbumGain 500 tracks:        {albumGainMs:F2} ms");
            output.WriteLine($"ImportHistory 10000 rows:       {importHistMs:F2} ms");
            output.WriteLine($"ImportHistory 2000 dup rows:    {importDupMs:F2} ms");
            output.WriteLine($"RecentHistory(100):             {recentMs:F2} ms");
            output.WriteLine($"AvailableYears:                 {yearsMs:F2} ms");
            output.WriteLine($"AddToPlaylist(+10 on 1000):     {addPlMs:F2} ms");
            output.WriteLine($"KaraokeProgress x100k:          {karaokeMs:F2} ms");
            output.WriteLine($"Equalizer 10s stereo (9 bands): {eqMs:F2} ms ({10_000 / eqMs:F0}x rt)");
            output.WriteLine($"ParametricEq 10s (10 bands):    {peqMs:F2} ms ({10_000 / peqMs:F0}x rt)");
            output.WriteLine($"Limiter 10s stereo:             {limMs:F2} ms ({10_000 / limMs:F0}x rt)");
            output.WriteLine($"LoudnessMeter 10s stereo:       {loudMs:F2} ms ({10_000 / loudMs:F0}x rt)");
            output.WriteLine($"AudioAnalyzer 600 frames:       {analyzerMs:F2} ms ({600_000 / analyzerMs:F0} fps)");
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(tempDb)) File.Delete(tempDb);
            if (File.Exists(tempDb + "-wal")) File.Delete(tempDb + "-wal");
            if (File.Exists(tempDb + "-shm")) File.Delete(tempDb + "-shm");
        }
    }
}
