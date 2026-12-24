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
        File.Copy(Path.Combine(Samples, name), to);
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

    public void Dispose() => Directory.Delete(_folder, true);
}
