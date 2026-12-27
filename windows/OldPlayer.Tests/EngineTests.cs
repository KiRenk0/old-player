using OldPlayer.Core;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;

namespace OldPlayer.Tests;

/// <summary>Pulls audio on demand and records it, standing in for a sound card.</summary>
internal sealed class FakeOutput(OutputRequest request, FillBuffer fill, List<float> heard) : IOutput
{
    private Timer? _timer;
    public int SampleRate => request.SampleRate;
    public int Channels => request.Channels;
    public long LatencyFrames => 0;
    public string Description => "fake";
    public bool IsDop => request.Dop;
    public bool FollowsSource => true;
    public event Action<Exception>? Broken { add { } remove { } }
    public bool Satisfies(OutputRequest r) => r.SampleRate == SampleRate && r.Channels == Channels && r.Dop == request.Dop;

    public void Play() => _timer = new Timer(_ =>
    {
        lock (heard)
        {
            if (_timer is null) return;
            var block = new float[441 * Channels];
            fill(block);
            heard.AddRange(block);
        }
    }, null, 0, 2);

    public void Pause()
    {
        lock (heard) { _timer?.Dispose(); _timer = null; }
    }

    public void Flush() { }
    public void Dispose() => Pause();
}

public class EngineTests
{
    private static readonly string Tools = Environment.GetEnvironmentVariable("OP_TOOLS_WIN") ?? @"F:\oldplayer-tools";
    private static string Sample(string name) => Path.Combine(Tools, "samples", name);

    static EngineTests() => FFmpegDecoder.Initialize(Path.Combine(Tools, "ffmpeg-win", "bin"));

    private static PlayItem Item(string file, double start = 0, double? end = null) => new(file,
        dop => new FFmpegDecoder(Sample(file), dop), TimeSpan.FromSeconds(start), end is { } e ? TimeSpan.FromSeconds(e) : null);

    private static float[] Decode(string file)
    {
        using var d = new FFmpegDecoder(Sample(file));
        var all = new float[(int)(d.OutputRate * 10L) * d.OutputChannels];
        return all[..(d.Read(all) * d.OutputChannels)];
    }

    private static (float[] Heard, List<string> Started) Run(EngineSettings settings, params PlayItem[] items)
    {
        var queue = new Queue<PlayItem>(items);
        var heard = new List<float>();
        var started = new List<string>();
        using var done = new ManualResetEventSlim();
        using var engine = new PlaybackEngine(_ => queue.TryDequeue(out var i) ? i : null, (r, f) => new FakeOutput(r, f, heard));
        engine.Apply(settings);
        engine.ItemStarted += (i, _) => { lock (started) started.Add((string)i.Tag); };
        engine.Finished += done.Set;
        engine.Play(queue.Dequeue());
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "never finished");
        lock (heard) return ([.. heard], started);
    }

    /// <summary>Whatever the songs are, the device keeps one format, and the markers never break off.</summary>
    [Fact]
    public void Everything_can_leave_as_DSD()
    {
        var settings = new EngineSettings { Output = OutputKind.WasapiExclusive, PcmToDsd = true };
        var (heard, started) = Run(settings, Item("s.flac", 0, 1), Item("s.24.96.flac", 0, 1));
        Assert.Equal(2, started.Count);
        Assert.True(heard.Length / 2 > 2 * DsdModulator.Rate * 0.95, $"{heard.Length / 2} frames");
        var markers = heard.Where((_, i) => i % 2 == 0).Select(v => (int)Math.Round(v * 8388608.0) >> 16 & 0xFF).ToArray();
        for (var i = 1; i < markers.Length; i++) Assert.Equal(0x05 ^ 0xFA, markers[i] ^ markers[i - 1]);
        Assert.False((settings with { BitPerfect = true }).MakesDsd);
        Assert.False((settings with { Output = OutputKind.WasapiShared }).MakesDsd);
    }

    private static int FirstSound(float[] a) => Array.FindIndex(a, v => v != 0) / 2 * 2;

    /// <summary>Four-second songs fit into the buffer whole, so the engine asks for the next but one before the next is heard.</summary>
    [Fact]
    public async Task Short_songs_play_once_each_and_in_order()
    {
        using var db = new LibraryDb(":memory:");
        var heard = new List<float>();
        using var player = new Player(db, (r, f) => new FakeOutput(r, f, heard));
        var started = new List<string>();
        var done = new TaskCompletionSource();
        player.TrackChanged += t => { lock (started) started.Add(Path.GetFileName(t.Uri)); };
        player.Engine.Finished += () => done.TrySetResult();
        string[] names = ["s.flac", "s.wv", "s.tta", "gap1.flac", "s.aiff", "s.w64"];
        player.PlayAll(names.Select(n => new Track { Uri = Sample(n), Title = n }));
        await Task.Delay(300);
        player.Repeat = RepeatMode.All; // makes the engine throw away what it opened ahead and ask again
        player.Repeat = RepeatMode.Off;
        await done.Task.WaitAsync(TimeSpan.FromSeconds(60));
        await Task.Delay(300);
        lock (started) Assert.Equal(names, started.Distinct());
        lock (started) Assert.Equal(names.Length, started.Count);
    }

    [Fact]
    public async Task Another_queue_is_taken_up_where_it_was_left_and_early_skips_are_counted()
    {
        using var db = new LibraryDb(":memory:");
        db.Upsert([.. new[] { "s.flac", "s.tta", "s.wv" }.Select(n => new Track { Uri = Sample(n), Title = n, DurationMs = 60_000 })]);
        var songs = db.AllTracks();
        using var player = new Player(db, (r, f) => new FakeOutput(r, f, []));

        // Nothing plays: the place is kept, and nothing starts.
        player.SwitchQueue(songs, 1, TimeSpan.FromSeconds(1.5));
        await Task.Delay(200);
        Assert.Equal((songs[1].Id, 1.5, PlaybackState.Stopped), (player.Current!.Id, player.Position.TotalSeconds, player.Engine.State));

        var started = new TaskCompletionSource<Track>();
        player.Started += t => started.TrySetResult(t);
        player.TogglePlay();
        Assert.Equal(songs[1].Id, (await started.Task.WaitAsync(TimeSpan.FromSeconds(10))).Id);
        started = new TaskCompletionSource<Track>();
        player.SwitchQueue([songs[2], songs[0]], 0, TimeSpan.Zero); // plays on
        Assert.Equal(songs[2].Id, (await started.Task.WaitAsync(TimeSpan.FromSeconds(10))).Id);
        Assert.Equal(2, player.Queue.Count);

        player.Next(); // at once: only looking for a song
        Assert.All(db.AllTracks(), t => Assert.Equal(0, t.SkipCount));
        Assert.Equal([false, true, true, false], new long[] { 1999, 2000, 30_000, 30_001 }.Select(ms => LibraryDb.CountsAsSkip(ms, 300_000)));
        Assert.False(LibraryDb.CountsAsSkip(5000, 10_000)); // half of it was heard
    }

    [Fact]
    public void Two_halves_play_as_one_unbroken_file()
    {
        var expected = Decode("gap.wav");
        var (heard, started) = Run(new EngineSettings(), Item("gap1.flac"), Item("gap2.flac"));
        var offset = FirstSound(heard) - FirstSound(expected);
        Assert.Equal(expected, heard.AsSpan(offset, expected.Length).ToArray());
        Assert.Equal(["gap1.flac", "gap2.flac"], started);
    }

    [Fact]
    public void Cue_range_is_cut_exactly()
    {
        var expected = Decode("ref.wav").AsSpan(44100 * 2, 44100 * 2).ToArray();
        var (heard, _) = Run(new EngineSettings(), Item("s.flac", 1, 2));
        var offset = FirstSound(heard) - FirstSound(expected);
        Assert.Equal(expected, heard.AsSpan(offset, expected.Length).ToArray());
        Assert.All(heard.Skip(offset + expected.Length), v => Assert.Equal(0, v));
    }

    [Fact]
    public void A_different_sample_rate_reopens_the_device_and_continues()
    {
        var (_, started) = Run(new EngineSettings(), Item("s.flac"), Item("s.24.96.flac"));
        Assert.Equal(["s.flac", "s.24.96.flac"], started);
    }

    [Fact]
    public void Crossfade_overlaps_without_a_level_jump()
    {
        var (heard, started) = Run(new EngineSettings { CrossfadeSeconds = 1 }, Item("ref.wav"), Item("s.flac"));
        var seconds = heard.Skip(FirstSound(heard)).Reverse().SkipWhile(v => v == 0).Count() / 2 / 44100.0;
        Assert.InRange(seconds, 6.9, 7.1); // 4 + 4 - 1
        Assert.True(heard.Max(Math.Abs) <= 1);
        Assert.Equal(2, started.Count);
    }

    [Fact]
    public void A_broken_file_is_skipped()
    {
        var broken = new PlayItem("broken", _ => throw new DecoderException("bad"));
        var (_, started) = Run(new EngineSettings(), Item("s.flac"), broken, Item("gap1.flac"));
        Assert.Equal(["s.flac", "gap1.flac"], started);
    }

    [Fact]
    public async Task Restore_resumes_from_saved_position_and_clamps_near_end()
    {
        using var db = new LibraryDb(":memory:");
        var heard = new List<float>();
        using var player = new Player(db, (r, f) => new FakeOutput(r, f, heard));
        var track = new Track { Uri = Sample("s.flac"), Title = "S", DurationMs = 4000 };

        player.Restore([track], 0, TimeSpan.FromSeconds(2));
        Assert.Equal(TimeSpan.FromSeconds(2), player.Position);

        var started = new TaskCompletionSource();
        player.Started += _ => started.TrySetResult();
        player.TogglePlay();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(SpinWait.SpinUntil(() => player.Engine.State == PlaybackState.Playing, TimeSpan.FromSeconds(10)));
        Assert.True(player.Position >= TimeSpan.FromSeconds(1.5), $"expected >= 1.5s, got {player.Position}");

        player.Stop();
        Assert.True(SpinWait.SpinUntil(() => player.Engine.State == PlaybackState.Stopped, TimeSpan.FromSeconds(5)));
        Assert.Equal(TimeSpan.Zero, player.Position);

        player.Restore([track], 0, TimeSpan.FromSeconds(3.8));
        Assert.Equal(TimeSpan.Zero, player.Position); // clamped near end
    }

    [Fact]
    public async Task ClearQueue_stops_playback_and_empties_state()
    {
        using var db = new LibraryDb(":memory:");
        var heard = new List<float>();
        using var player = new Player(db, (r, f) => new FakeOutput(r, f, heard));
        var started = new TaskCompletionSource();
        player.TrackChanged += _ => started.TrySetResult();
        player.PlayAll([new Track { Uri = Sample("s.flac") }, new Track { Uri = Sample("gap1.flac") }]);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        player.ClearQueue();
        Assert.Empty(player.Queue);
        Assert.Null(player.Current);
        Assert.True(SpinWait.SpinUntil(() => player.Engine.State == PlaybackState.Stopped, TimeSpan.FromSeconds(5)));
        Assert.Equal(TimeSpan.Zero, player.Position);
    }

    [Fact]
    public async Task Sleep_after_track_stops_gapless_advance()
    {
        using var db = new LibraryDb(":memory:");
        var heard = new List<float>();
        using var player = new Player(db, (r, f) => new FakeOutput(r, f, heard));
        var started = new List<string>();
        var finished = new TaskCompletionSource();
        player.TrackChanged += t => { lock (started) started.Add(t.Title); };
        player.Engine.Finished += () => finished.TrySetResult();
        player.PlayAll([
            new Track { Uri = Sample("gap1.flac"), Title = "One" },
            new Track { Uri = Sample("gap2.flac"), Title = "Two" },
        ]);
        await Task.Delay(50);
        player.SetSleepTimer(null, afterTrack: true);
        Assert.True(player.SleepAfterTrack);
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await Task.Delay(100);
        Assert.False(player.SleepAfterTrack);
        lock (started) Assert.Equal(["One"], started);
    }

    [Fact]
    public async Task Timed_sleep_timer_pauses_playback()
    {
        using var db = new LibraryDb(":memory:");
        var heard = new List<float>();
        using var player = new Player(db, (r, f) => new FakeOutput(r, f, heard));
        var started = new TaskCompletionSource();
        player.TrackChanged += _ => started.TrySetResult();
        player.PlayAll([new Track { Uri = Sample("s.flac"), Title = "S" }]);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        player.SetSleepTimer(TimeSpan.FromMilliseconds(150));
        Assert.NotNull(player.SleepUntil);
        Assert.True(SpinWait.SpinUntil(() => player.Engine.State == PlaybackState.Paused && player.SleepUntil is null, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Equalizer_boosts_only_its_band()
    {
        double Gain(double hz)
        {
            var eq = new Equalizer(48000, 1);
            var gains = new double[10];
            gains[5] = 6; // 1 kHz
            eq.Set(true, 0, gains);
            var x = Enumerable.Range(0, 48000).Select(i => (float)(0.1 * Math.Sin(2 * Math.PI * hz * i / 48000))).ToArray();
            eq.Process(x);
            return 20 * Math.Log10(x.Skip(24000).Max(Math.Abs) / 0.1);
        }
        Assert.Equal(6, Gain(1000), 1);
        Assert.Equal(0, Gain(60), 1);
        Assert.Equal(0, Gain(15000), 1);
    }

    [Fact]
    public void Limiter_holds_the_ceiling_and_ignores_quiet_audio()
    {
        var quiet = new[] { 0.5f, -0.5f, 0.25f, 0.9f };
        var copy = quiet.ToArray();
        new Limiter(44100, 2).Process(copy);
        Assert.Equal(quiet, copy);
        var loud = Enumerable.Range(0, 2000).Select(i => 2f * MathF.Sin(i * 0.1f)).ToArray();
        new Limiter(44100, 2).Process(loud);
        Assert.InRange(loud.Max(MathF.Abs), 0.5f, 0.99f);
    }

    [Fact]
    public void Replay_gain_avoids_clipping()
    {
        Assert.Equal(1, new ReplayGain(-6, 1, null, null).LinearGain(ReplayGainMode.Off, 0));
        Assert.Equal(0.501, new ReplayGain(-6, 1, null, null).LinearGain(ReplayGainMode.Track, 0), 3);
        Assert.Equal(1.25, new ReplayGain(6, 0.8, null, null).LinearGain(ReplayGainMode.Track, 0), 3);
        Assert.Equal(0.708, new ReplayGain(-6, 1, -3, 1).LinearGain(ReplayGainMode.Album, 0), 3);
    }
}

public class LibraryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"op-lib-{Guid.NewGuid():N}");
    private static readonly string Samples = Path.Combine(Environment.GetEnvironmentVariable("OP_TOOLS_WIN") ?? @"F:\oldplayer-tools", "samples");

    public LibraryTests()
    {
        FFmpegDecoder.Initialize(Path.Combine(Samples, "..", "ffmpeg-win", "bin"));
        Directory.CreateDirectory(_folder);
    }

    private string Copy(string name)
    {
        var to = Path.Combine(_folder, name);
        File.Copy(Path.Combine(Samples, Path.GetFileName(name)), to);
        return to;
    }

    [Fact]
    public void Scan_adds_updates_and_forgets_but_keeps_play_counts()
    {
        using var db = new LibraryDb(":memory:");
        var scanner = new LibraryScanner(db);
        var mp3 = Copy("s.mp3");
        Copy("s.flac");
        Copy("s.ac3"); // TagLib does not know this one
        Assert.Equal(3, scanner.Scan([_folder], null, default).Added);
        Assert.Equal(0, scanner.Scan([_folder], null, default).Added);

        var track = db.AllTracks().Single(t => t.Uri == mp3);
        Assert.Equal(("Sample s.mp3", "Old Player", "Test Tones"), (track.Title, track.Artist, track.Album));
        db.RecordPlay(track.Id, 4000);

        TagService.Write(mp3, new TagEdit { Title = "改名", Artist = "甲 / 乙", Year = 2009 });
        File.SetLastWriteTimeUtc(mp3, DateTime.UtcNow.AddSeconds(5));
        Assert.Equal(1, scanner.Scan([_folder], null, default).Added);
        var after = db.AllTracks().Single(t => t.Uri == mp3);
        Assert.Equal((track.Id, 1, "改名", "甲 / 乙", 2009), (after.Id, after.PlayCount, after.Title, after.Artist, after.Year));

        File.Delete(mp3);
        Assert.Equal(1, scanner.Scan([_folder], null, default).Removed);
        Assert.Equal(2, db.AllTracks().Count);
    }

    [Fact]
    public void Excluded_folders_are_not_read_but_known_songs_stay()
    {
        using var db = new LibraryDb(":memory:");
        var scanner = new LibraryScanner(db);
        Directory.CreateDirectory(Path.Combine(_folder, "Talk"));
        var known = Copy(Path.Combine("Talk", "s.mp3"));
        scanner.Scan([_folder], null, default);
        db.SetRating(db.AllTracks()[0].Id, 5);
        Copy("s.flac");
        Copy(Path.Combine("Talk", "s.ogg"));

        var rules = new LibraryRules { ExcludedFolders = [Path.Combine(_folder, "talk")] };
        var result = scanner.Scan([_folder], null, default, rules);
        Assert.Equal((1, 0), (result.Added, result.Removed));
        Assert.Equal(5, db.AllTracks().Single(t => t.Uri == known).Rating);
        Assert.Equal("s.flac", Path.GetFileName(Assert.Single(db.AllTracks(), rules.Shows).Uri));
        Assert.Equal(1, scanner.Scan([_folder], null, default).Added); // no longer excluded
    }

    [Fact]
    public void An_unplugged_drive_does_not_empty_the_library()
    {
        using var db = new LibraryDb(":memory:");
        Copy("s.flac");
        var scanner = new LibraryScanner(db);
        scanner.Scan([_folder], null, default);
        var away = _folder + "-away";
        Directory.Move(_folder, away);
        try { Assert.Equal(0, scanner.Scan([_folder], null, default).Removed); }
        finally { Directory.Move(away, _folder); }
        Assert.Single(db.AllTracks());
    }

    [Fact]
    public void Cue_sheet_splits_a_file()
    {
        using var db = new LibraryDb(":memory:");
        Copy("s.flac");
        File.WriteAllText(Path.Combine(_folder, "disc.cue"),
            "TITLE \"Disc\"\nFILE \"s.wav\" WAVE\nTRACK 01 AUDIO\nTITLE \"A\"\nINDEX 01 00:00:00\nTRACK 02 AUDIO\nTITLE \"B\"\nINDEX 01 00:02:00\n");
        new LibraryScanner(db).Scan([_folder], null, default);
        var tracks = db.AllTracks().OrderBy(t => t.CueStartMs).ToList();
        Assert.Equal([("A", 0L, 2000L), ("B", 2000L, 2000L)], tracks.Select(t => (t.Title, t.CueStartMs, t.DurationMs)));
        Assert.All(tracks, t => Assert.Equal("Disc", t.Album));
    }

    [Theory]
    [InlineData("s.flac")]
    [InlineData("s.mp3")]
    [InlineData("s.m4a")]
    [InlineData("s.ogg")]
    [InlineData("s.opus")]
    [InlineData("s.wv")]
    [InlineData("s.aiff")]
    [InlineData("s.wma")]
    public void Tag_edit_keeps_audio_and_round_trips(string name)
    {
        var path = Copy(name);
        var before = Pcm(path);
        TagService.Write(path, new TagEdit { Title = "标题", Lyrics = "[00:01.00]词", Cover = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3] });
        Assert.Equal("标题", TagService.Read(path).Title);
        Assert.Equal("[00:01.00]词", TagService.ReadLyrics(path));
        Assert.Equal(7, TagService.ReadCover(path)!.Length);
        Assert.Equal(before, Pcm(path));
        Assert.Single(Directory.GetFiles(_folder)); // no temp file left behind
    }

    private static float[] Pcm(string path)
    {
        using var d = new FFmpegDecoder(path);
        var all = new float[d.OutputRate * 6 * d.OutputChannels];
        return all[..(d.Read(all) * d.OutputChannels)];
    }

    [Fact]
    public void Tags_TagLib_cannot_read_come_from_FFmpeg()
    {
        // Some shops leave an empty "hdlr" among the iTunes items. Turn the composer into one, the rest of it into free space.
        var path = Path.Combine(_folder, "odd.m4a");
        File.Copy(Path.Combine(Samples, "s.alac.m4a"), path);
        TagService.Write(path, new TagEdit { Title = "标题", Artist = "歌手", Album = "专辑", Composer = "作曲的人", TrackNo = 7 });
        var data = File.ReadAllBytes(path);
        var at = data.AsSpan().LastIndexOf((ReadOnlySpan<byte>)[0xA9, (byte)'w', (byte)'r', (byte)'t']) - 4;
        Assert.True(at > 0);
        var size = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(at));
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(at), 8);
        "hdlr"u8.CopyTo(data.AsSpan(at + 4));
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(at + 8), size - 8);
        "free"u8.CopyTo(data.AsSpan(at + 12));
        File.WriteAllBytes(path, data);
        Assert.ThrowsAny<Exception>(() => TagLib.File.Create(path));

        var t = TagService.Read(path);
        Assert.Equal(("标题", "歌手", "专辑", 7), (t.Title, t.Artist, t.Album, t.TrackNo));
        TagService.Write(path, new TagEdit { Title = "新标题" });
        t = TagService.Read(path);
        Assert.Equal(("新标题", "歌手", "专辑", 7), (t.Title, t.Artist, t.Album, t.TrackNo));
    }

    [Fact]
    public void Rename_plan_reports_clashes_and_undoes()
    {
        var a = Copy("s.mp3");
        var b = Copy("gap1.flac");
        Track T(string uri, string title) => new() { Uri = uri, Title = title, TrackNo = 1 };
        var clash = BatchRename.Plan([T(a, "x"), T(Path.Combine(_folder, "other.mp3"), "x")], "{title}");
        Assert.Equal([null, "与另一首重名"], clash.Select(s => s.Problem));
        Assert.EndsWith("\\y.mp3", BatchRename.Plan([new Track { Uri = a, Title = "y" }], "{track} - {title}")[0].To);
        var undo = BatchRename.Apply(BatchRename.Plan([T(a, "甲:乙"), T(b, "丙")], "{track} {title}"));
        Assert.True(File.Exists(Path.Combine(_folder, "01 甲_乙.mp3")));
        BatchRename.Apply(undo);
        Assert.True(File.Exists(a) && File.Exists(b));
    }

    [Fact]
    public void Playlists_history_and_statistics()
    {
        using var db = new LibraryDb(":memory:");
        db.Upsert([new Track { Uri = "a", Title = "A", Artist = "X" }, new Track { Uri = "b", Title = "B", Artist = "Y" }]);
        var ids = db.AllTracks().Select(t => t.Id).ToList();
        var list = db.CreatePlaylist("最爱");
        db.AddToPlaylist(list, [ids[1], ids[0], ids[1]]);
        Assert.Equal(["B", "A", "B"], db.PlaylistTracks(list).Select(t => t.Title));
        Assert.Equal(3, db.Playlists().Single().Count);
        db.RecordPlay(ids[1], 1000);
        db.RecordPlay(ids[1], 1000);
        db.RecordPlay(ids[0], 500);
        Assert.Equal(new PlayStat("Y", 2, 2000), db.TopPlayed("artist", DateTimeOffset.UnixEpoch, 5)[0]);
        Assert.Equal((3, 2500L), db.Totals(DateTimeOffset.UnixEpoch));
        Assert.Equal(3, db.RecentHistory(10).Count);
        Assert.True(LibraryDb.CountsAsPlay(100_000, 200_000));
        Assert.False(LibraryDb.CountsAsPlay(50_000, 200_000));
    }

    [Fact]
    public void Upgrades_v1_database_and_preserves_history_playlists_and_per_track_lyric_offset()
    {
        var path = Path.Combine(_folder, "v1.db");
        using (var raw = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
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
                INSERT INTO tracks(id,uri,title,artist,album,album_artist,genre,composer,year,track_no,disc_no,duration_ms,codec,sample_rate,bit_depth,channels,bit_rate,cue_start_ms,size,modified_at,added_at,play_count,rating)
                VALUES(7,'/m/old.flac','Old','Singer','Album','','','',2001,1,1,180000,'flac',44100,16,2,900,0,100,200,300,3,4);
                INSERT INTO playlists(id,name,created_at) VALUES(1,'Keep',300);
                INSERT INTO playlist_items(playlist_id,position,track_id) VALUES(1,0,7);
                INSERT INTO history(track_id,played_at,listened_ms) VALUES(7,400,180000);
                PRAGMA user_version = 0;
                """;
            cmd.ExecuteNonQuery();
        }

        using (var db = new LibraryDb(path))
        {
            var t = Assert.Single(db.AllTracks());
            Assert.Equal((7L, 3, 4, 0), (t.Id, t.PlayCount, t.Rating, t.LyricOffsetMs));
            Assert.Equal(7L, Assert.Single(db.PlaylistTracks(1)).Id);
            Assert.Equal((1, 180_000L), db.Totals(DateTimeOffset.UnixEpoch));

            db.SetLyricOffset(7, 750);
            Assert.Equal(750, Assert.Single(db.AllTracks()).LyricOffsetMs);

            db.Upsert([t with { Title = "New", Size = 101 }]);
            var after = Assert.Single(db.AllTracks());
            Assert.Equal(("New", 3, 4, 750), (after.Title, after.PlayCount, after.Rating, after.LyricOffsetMs));
        }

        using (var check = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            check.Open();
            using var cmd = check.CreateCommand();
            cmd.CommandText = "PRAGMA user_version";
            Assert.Equal(4, Convert.ToInt32(cmd.ExecuteScalar()));
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    [Fact]
    public async Task FolderWatcher_debounces_audio_changes_and_ignores_unrelated_files()
    {
        var count = 0;
        var fired = new TaskCompletionSource();
        using var watcher = new FolderWatcher(() =>
        {
            Interlocked.Increment(ref count);
            fired.TrySetResult();
        }, TimeSpan.FromMilliseconds(150));
        watcher.Watch([_folder]);

        File.WriteAllText(Path.Combine(_folder, "note.png"), "ignored");
        await Task.Delay(350);
        Assert.Equal(0, Volatile.Read(ref count));

        Copy("s.flac");
        Copy("gap1.flac");
        await fired.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await Task.Delay(300);
        Assert.Equal(1, Volatile.Read(ref count));
    }

    public void Dispose() => Directory.Delete(_folder, true);
}
