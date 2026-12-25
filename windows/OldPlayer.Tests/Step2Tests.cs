using Microsoft.Data.Sqlite;
using OldPlayer.Core;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;
using OldPlayer.Core.Sources;

namespace OldPlayer.Tests;

public class Step2Tests
{
    [Fact]
    public void SmartPlaylists_EvaluateRulesAndPresets()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        const long day = 86_400_000L;
        var tracks = new[]
        {
            new Track { Id = 1, Uri = @"C:\m\old.flac", Title = "Old", Artist = "A", Year = 1995, Rating = 5, PlayCount = 10, LastPlayedAt = now - 40 * day, AddedAt = now - 60 * day },
            new Track { Id = 2, Uri = @"C:\m\new.mp3", Title = "New", Artist = "B", Year = 2022, Rating = 3, PlayCount = 2, LastPlayedAt = now - 2 * day, AddedAt = now - 5 * day },
            new Track { Id = 3, Uri = @"C:\m\noyear.mp3", Title = "NoYear", Artist = "C", Year = 0, Rating = 4, PlayCount = 0, LastPlayedAt = null, AddedAt = now - 100 * day },
        };

        var before2000 = SmartPlaylistEngine.Evaluate(tracks, SmartPlaylistPresets.All.First(p => p.En == "Before 2000").Spec, now);
        Assert.Equal([1L], before2000.Select(t => t.Id)); // untagged Year=0 must not match < 2000

        var notPlayed30 = SmartPlaylistEngine.Evaluate(tracks, SmartPlaylistPresets.All.First(p => p.En == "Not played in 30 days").Spec, now);
        Assert.Equal([1L, 3L], notPlayed30.Select(t => t.Id).Order());

        var rated4 = SmartPlaylistEngine.Evaluate(tracks, SmartPlaylistPresets.All.First(p => p.En == "Rated 4+ stars").Spec, now);
        Assert.Equal([1L, 3L], rated4.Select(t => t.Id));

        var anyRule = new SmartSpec(false, [new("year", ">=", "2020"), new("rating", "==", "5")], "title", false);
        Assert.Equal([2L, 1L], SmartPlaylistEngine.Evaluate(tracks, anyRule, now).Select(t => t.Id));
    }

    [Fact]
    public void LibraryDb_UpgradesV2ToV3AndPersistsSmartPlaylists()
    {
        var path = Path.Combine(Path.GetTempPath(), $"op-v2-{Guid.NewGuid():N}.db");
        try
        {
            using (var raw = new SqliteConnection($"Data Source={path}"))
            {
                raw.Open();
                using var cmd = raw.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE tracks(
                      id INTEGER PRIMARY KEY, uri TEXT NOT NULL, title TEXT NOT NULL, artist TEXT NOT NULL, album TEXT NOT NULL,
                      album_artist TEXT NOT NULL, genre TEXT NOT NULL, composer TEXT NOT NULL, year INTEGER NOT NULL,
                      track_no INTEGER NOT NULL, disc_no INTEGER NOT NULL, duration_ms INTEGER NOT NULL, codec TEXT NOT NULL,
                      sample_rate INTEGER NOT NULL, bit_depth INTEGER NOT NULL, channels INTEGER NOT NULL, bit_rate INTEGER NOT NULL,
                      cue_start_ms INTEGER NOT NULL, cue_end_ms INTEGER, track_gain REAL, track_peak REAL, album_gain REAL,
                      album_peak REAL, size INTEGER NOT NULL, modified_at INTEGER NOT NULL, added_at INTEGER NOT NULL,
                      play_count INTEGER NOT NULL DEFAULT 0, last_played_at INTEGER, rating INTEGER NOT NULL DEFAULT 0,
                      lyric_offset_ms INTEGER NOT NULL DEFAULT 0,
                      UNIQUE(uri, cue_start_ms));
                    CREATE TABLE playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, created_at INTEGER NOT NULL);
                    CREATE TABLE playlist_items(
                      playlist_id INTEGER NOT NULL REFERENCES playlists(id) ON DELETE CASCADE,
                      position INTEGER NOT NULL,
                      track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE,
                      PRIMARY KEY(playlist_id, position));
                    CREATE TABLE history(
                      id INTEGER PRIMARY KEY, track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE,
                      played_at INTEGER NOT NULL, listened_ms INTEGER NOT NULL);
                    CREATE INDEX history_time ON history(played_at);
                    PRAGMA user_version = 2;
                    """;
                cmd.ExecuteNonQuery();
            }

            using var db = new LibraryDb(path);
            var id = db.CreateSmartPlaylist("Favs", new SmartSpec(true, [new("rating", ">=", "4")]).ToJson());
            var list = db.SmartPlaylists();
            Assert.Single(list);
            Assert.Equal(id, list[0].Id);
            Assert.Equal("Favs", list[0].Name);
            db.UpdateSmartPlaylist(id, "Top", new SmartSpec(true, [new("rating", "==", "5")]).ToJson());
            Assert.Equal("Top", db.SmartPlaylists()[0].Name);
            db.DeleteSmartPlaylist(id);
            Assert.Empty(db.SmartPlaylists());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var ext in new[] { "", "-wal", "-shm" })
                if (File.Exists(path + ext)) File.Delete(path + ext);
        }
    }

    [Fact]
    public void M3u_ExportsAndMatchesByPathFileAndMeta()
    {
        var tracks = new[]
        {
            new Track { Id = 1, Uri = @"C:\Music\Rock\one.flac", Title = "One", Artist = "Band", DurationMs = 180_000 },
            new Track { Id = 2, Uri = @"C:\Music\Pop\two.mp3", Title = "Two", Artist = "Singer", DurationMs = 200_000 },
        };
        var text = M3u.Export(tracks, @"C:\Music");
        Assert.Contains("#EXTM3U", text);
        Assert.Contains("#EXTINF:180,Band - One", text);
        var entries = M3u.Parse(text);
        var (matched, total) = M3u.Match(entries, tracks, @"C:\Music");
        Assert.Equal(2, total);
        Assert.Equal([1L, 2L], matched.Select(t => t.Id));

        // Cross-platform metadata fallback (Windows playlist imported on Android-style uri).
        var foreign = M3u.Parse("#EXTM3U\n#EXTINF:200,Singer - Two\n/storage/emulated/0/different-name.mp3\n");
        var (metaMatch, _) = M3u.Match(foreign, tracks);
        Assert.Equal([2L], metaMatch.Select(t => t.Id));
    }

    [Fact]
    public void Backup_RoundTripsAndIsIdempotent()
    {
        using var src = new LibraryDb(":memory:");
        src.Upsert([new Track { Uri = @"C:\m\a.flac", Title = "Song A", Artist = "Art", Album = "Alb", DurationMs = 180_000 }]);
        var t1 = src.AllTracks().Single();
        src.SetRating(t1.Id, 5);
        src.SetLyricOffset(t1.Id, -300);
        src.RecordPlay(t1.Id, 180_000);
        var pl = src.CreatePlaylist("Roadtrip");
        src.SetPlaylist(pl, [t1.Id]);
        src.CreateSmartPlaylist("Loved", new SmartSpec(true, [new("rating", ">=", "4")]).ToJson());

        var json = Backup.ExportJson(src, new BackupSettings(Skin: "ipod", PlaybackSpeed: 1.25, OnlineCovers: false));
        var parsed = Backup.Parse(json);
        Assert.Equal("ipod", parsed.Settings.Skin);
        Assert.Equal(1.25, parsed.Settings.PlaybackSpeed);

        using var dst = new LibraryDb(":memory:");
        dst.Upsert([new Track { Uri = @"D:\Other\a.flac", Title = "Song A", Artist = "Art", Album = "Alb", DurationMs = 180_000 }]);
        var first = Backup.Restore(dst, parsed);
        Assert.Equal(1, first.TracksMatched);
        Assert.Equal(1, first.PlaylistsRestored);
        Assert.Equal(1, first.SmartPlaylistsRestored);
        Assert.Equal(1, first.HistoryAdded);
        var restored = dst.AllTracks().Single();
        Assert.Equal(5, restored.Rating);
        Assert.Equal(-300, restored.LyricOffsetMs);
        Assert.Equal(1, restored.PlayCount);

        var second = Backup.Restore(dst, parsed);
        Assert.Equal(0, second.PlaylistsRestored);
        Assert.Equal(0, second.SmartPlaylistsRestored);
        Assert.Equal(0, second.HistoryAdded);
    }

    [Fact]
    public void Duplicates_GroupsAndPrefersLossless()
    {
        var tracks = new[]
        {
            new Track { Id = 1, Uri = @"C:\m\a.mp3", Title = "Hello", Artist = "World", Codec = "MP3", BitRate = 320, DurationMs = 180_000 },
            new Track { Id = 2, Uri = @"C:\m\a.flac", Title = "hello", Artist = " world ", Codec = "FLAC", BitDepth = 16, SampleRate = 44100, DurationMs = 181_000 },
            new Track { Id = 3, Uri = @"C:\m\cue.flac", Title = "Part", Artist = "X", CueStartMs = 0, DurationMs = 60_000 },
            new Track { Id = 4, Uri = @"C:\m\cue.flac", Title = "Part", Artist = "X", CueStartMs = 60_000, DurationMs = 60_000 },
            new Track { Id = 5, Uri = @"C:\m\x.wav", Title = "One", Artist = "P", Size = 9999, DurationMs = 10_000 },
            new Track { Id = 6, Uri = @"C:\m\y.wav", Title = "Two", Artist = "Q", Size = 9999, DurationMs = 10_000 },
        };

        var groups = DuplicateFinder.Find(tracks);
        Assert.Equal(2, groups.Count);
        var metaGroup = groups.First(g => g.Tracks.Any(t => t.Id == 1));
        Assert.Equal(2L, metaGroup.Recommended.Id); // FLAC beats MP3
        var sizeGroup = groups.First(g => g.Tracks.Any(t => t.Id == 5));
        Assert.Equal(2, sizeGroup.Tracks.Count);
    }

    [Fact]
    public async Task OnlineCovers_ParsesMbidAndCachesHitAndMiss()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"op-cov-{Guid.NewGuid():N}");
        try
        {
            var mbid = OnlineCovers.ParseMbid("""{"release-groups":[{"id":"11111111-2222-3333-4444-555555555555"}]}""");
            Assert.Equal("11111111-2222-3333-4444-555555555555", mbid);

            var track = new Track { Uri = "a.flac", Album = "Abbey", Artist = "Fab" };
            var calls = 0;
            byte[] fake = [1, 2, 3, 4];
            var first = await OnlineCovers.FindAsync(track, dir, CancellationToken.None, (_, _, _) => { calls++; return Task.FromResult<byte[]?>(fake); });
            var second = await OnlineCovers.FindAsync(track, dir, CancellationToken.None, (_, _, _) => { calls++; return Task.FromResult<byte[]?>(fake); });
            Assert.Equal(fake, first);
            Assert.Equal(fake, second);
            Assert.Equal(1, calls);

            var missTrack = new Track { Uri = "b.flac", Album = "Missing", Artist = "Nobody" };
            var missCalls = 0;
            Assert.Null(await OnlineCovers.FindAsync(missTrack, dir, CancellationToken.None, (_, _, _) => { missCalls++; return Task.FromResult<byte[]?>(null); }));
            Assert.Null(await OnlineCovers.FindAsync(missTrack, dir, CancellationToken.None, (_, _, _) => { missCalls++; return Task.FromResult<byte[]?>(null); }));
            Assert.Equal(1, missCalls);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void TimeStretcher_ScalesLengthAndPreservesPitch()
    {
        const int rate = 44100;
        const double freq = 440.0;
        var input = new float[rate * 2]; // 2 seconds mono
        for (var i = 0; i < input.Length; i++) input[i] = (float)Math.Sin(2 * Math.PI * freq * i / rate);

        var stretcher = new TimeStretcher(rate, 1);
        var outBuf = new List<float>();

        // 1.0x bypass keeps exact length
        stretcher.Process(input, outBuf);
        Assert.Equal(input.Length, outBuf.Count);

        // 2.0x halves length while keeping ~440 Hz zero-crossing rate
        outBuf.Clear();
        stretcher.SetSpeed(2.0);
        stretcher.Process(input, outBuf);
        stretcher.Flush(outBuf);
        var ratio2 = outBuf.Count / (double)input.Length;
        Assert.InRange(ratio2, 0.45, 0.56);
        var hz2 = EstimateHz(outBuf, rate);
        Assert.InRange(hz2, 410, 470);

        // 0.5x doubles length while keeping ~440 Hz pitch
        outBuf.Clear();
        stretcher.SetSpeed(0.5);
        stretcher.Process(input, outBuf);
        stretcher.Flush(outBuf);
        var ratioHalf = outBuf.Count / (double)input.Length;
        Assert.InRange(ratioHalf, 1.85, 2.15);
        var hzHalf = EstimateHz(outBuf, rate);
        Assert.InRange(hzHalf, 410, 470);
    }

    private static double EstimateHz(List<float> samples, int rate)
    {
        var start = samples.Count / 4;
        var end = samples.Count * 3 / 4;
        var crossings = 0;
        for (var i = start + 1; i < end; i++)
            if (samples[i - 1] <= 0 && samples[i] > 0) crossings++;
        return crossings / ((end - start) / (double)rate);
    }

    [Fact]
    public void ErrorLog_WritesReadsAndClears()
    {
        var path = Path.Combine(Path.GetTempPath(), $"op-log-{Guid.NewGuid():N}.log");
        try
        {
            ErrorLog.Init(path);
            ErrorLog.Clear();
            ErrorLog.Write("test", "hello error");
            var content = ErrorLog.ReadAll();
            Assert.Contains("[test] hello error", content);
            ErrorLog.Clear();
            Assert.Equal("", ErrorLog.ReadAll());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void SmbBrowser_NormalizesAndFiltersShares()
    {
        Assert.Equal(("NAS", null), SmbBrowser.NormalizeServer(@"\\NAS"));
        Assert.Equal(("192.168.1.10", @"\\192.168.1.10\Music"), SmbBrowser.NormalizeServer("smb://192.168.1.10/Music"));
        Assert.True(SmbBrowser.IsBrowsableShare("Music", 0));
        Assert.False(SmbBrowser.IsBrowsableShare("IPC$", 0));
        Assert.False(SmbBrowser.IsBrowsableShare("C$", 0));
        Assert.False(SmbBrowser.IsBrowsableShare("Printer", 1));
        Assert.Equal(@"\\NAS\Music", SmbBrowser.ParentUnc(@"\\NAS\Music\Jazz"));
        Assert.Null(SmbBrowser.ParentUnc(@"\\NAS\Music"));
    }
}
