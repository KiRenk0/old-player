using NAudio.Wave;
using OldPlayer.Core;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;
using PlaybackState = OldPlayer.Core.Audio.PlaybackState;

namespace OldPlayer.Tests;

/// <summary>Fades, repeated parts, silence, pitch and the rest of what steers playback. The songs are WAV files made here, so their samples are known.</summary>
public sealed class ControlTests : IDisposable
{
    private const int Rate = 48000;
    private readonly string _folder = Directory.CreateTempSubdirectory("op-control").FullName;
    private readonly List<float> _heard = [];

    static ControlTests() => FFmpegDecoder.Initialize(Path.Combine(Environment.GetEnvironmentVariable("OP_TOOLS_WIN") ?? @"F:\oldplayer-tools", "ffmpeg-win", "bin"));
    public void Dispose() => Directory.Delete(_folder, true);

    /// <summary>Mono; <paramref name="sample"/> gets the frame.</summary>
    private string Wave(string name, double seconds, Func<int, float> sample)
    {
        var path = Path.Combine(_folder, name);
        using var w = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Rate, 1));
        for (var i = 0; i < (int)(seconds * Rate); i++) w.WriteSample(sample(i));
        return path;
    }
    /// <summary>Every frame has a value of its own, which tells where it comes from.</summary>
    private static float Ramp(int frame) => 0.1f + frame / 4e6f;
    private static int FrameOf(float v) => (int)Math.Round((v - 0.1f) * 4e6f);

    private static PlayItem Item(string path) => new(path, dop => new FFmpegDecoder(path, dop));
    private PlaybackEngine Engine(EngineSettings settings, params PlayItem[] next)
    {
        var queue = new Queue<PlayItem>(next);
        var engine = new PlaybackEngine(_ => queue.TryDequeue(out var i) ? i : null, (r, f) => new FakeOutput(r, f, _heard));
        engine.Apply(settings);
        return engine;
    }
    private float[] Heard() { lock (_heard) return [.. _heard]; }
    private float[] ToTheEnd(EngineSettings settings, params PlayItem[] items)
    {
        using var done = new ManualResetEventSlim();
        using var engine = Engine(settings, items[1..]);
        engine.Finished += done.Set;
        engine.Play(items[0]);
        Assert.True(done.Wait(30_000), "never finished");
        return [.. Heard().SkipWhile(v => v == 0)];
    }
    private static void Until(Func<bool> ok, string what)
    {
        for (var i = 0; i < 2000; i++) { if (ok()) return; Thread.Sleep(5); }
        Assert.Fail(what);
    }

    [Fact]
    public void Without_any_of_it_the_music_is_untouched()
    {
        var got = ToTheEnd(new EngineSettings(), Item(Wave("a.wav", 2, Ramp)));
        Assert.Equal(Enumerable.Range(0, 2 * Rate).Select(Ramp), got.Take(2 * Rate));
    }

    [Fact]
    public void A_part_repeats_without_a_gap_until_it_is_let_go()
    {
        using var engine = Engine(new EngineSettings());
        engine.Play(Item(Wave("a.wav", 4, Ramp)));
        engine.SetLoop(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1.5));
        Until(() => Heard().Length > 5 * Rate, "nothing heard");
        Assert.Equal((1.0, 1.5), (engine.LoopRange!.Value.From.TotalSeconds, engine.LoopRange.Value.To.TotalSeconds));
        Assert.InRange(engine.Position.TotalSeconds, 0.99, 1.52);
        var all = Heard().SkipWhile(v => v == 0 || FrameOf(v) < Rate).ToArray();
        for (var i = 0; i < 3 * Rate; i++) if (FrameOf(all[i]) != Rate + i % (Rate / 2)) Assert.Fail($"{i}: {FrameOf(all[i])}");
        using var done = new ManualResetEventSlim();
        engine.Finished += done.Set;
        engine.ClearLoop();
        Assert.True(done.Wait(30_000));
        Assert.Equal(4 * Rate - 1, FrameOf(Heard().Last(v => v != 0)));
    }

    [Fact]
    public void Pausing_fades_and_loses_little()
    {
        using var engine = Engine(new EngineSettings { FadeMs = 100 });
        engine.Play(Item(Wave("a.wav", 20, _ => 0.5f)));
        Until(() => Heard().Length > Rate, "nothing heard");
        engine.Pause();
        Assert.Equal(PlaybackState.Paused, engine.State);
        var before = Heard();
        var (end, place) = (before.Length, engine.Position);
        Assert.Equal(0, before[^1]);
        var sound = before.SkipWhile(v => v == 0).ToArray(); // a song itself begins at once
        var steps = sound.Skip(1).Zip(sound, (b, a) => Math.Abs(b - a));
        Assert.True(steps.Max() < 0.001f, $"a jump of {steps.Max()}");
        Thread.Sleep(50);
        Assert.Equal(place, engine.Position);
        engine.Resume();
        Until(() => Heard().Length > end + Rate, "nothing heard again");
        var after = Heard()[end..];
        Assert.True(after.Zip(after.Skip(1), (a, b) => Math.Abs(b - a)).Max() < 0.001f);
        Assert.Equal(0.5f, after[Rate / 2]);
        engine.Seek(TimeSpan.FromSeconds(10));
        Until(() => Heard().Length > end + 3 * Rate, "nothing heard after the jump");
        after = Heard()[end..];
        Assert.True(after.Zip(after.Skip(1), (a, b) => Math.Abs(b - a)).Max() < 0.001f);
    }

    [Fact]
    public void Long_silence_is_shortened_and_the_place_stays_right()
    {
        // One second of music, three of silence, one of music.
        var path = Wave("a.wav", 5, i => i < Rate || i >= 4 * Rate ? Ramp(i) : 0);
        var got = ToTheEnd(new EngineSettings { SkipSilence = true }, Item(path));
        var again = Array.FindIndex(got, Rate, v => v != 0);
        Assert.InRange(again - Rate, Rate / 2, Rate / 2 + 200);
        Assert.Equal(Enumerable.Range(4 * Rate + 64, Rate - 64).Select(Ramp), got.Skip(again + 64 - (FrameOf(got[again]) - 4 * Rate)).Take(Rate - 64));

        _heard.Clear();
        using var engine = Engine(new EngineSettings { SkipSilence = true });
        engine.Play(Item(path));
        Until(() => engine.Position.TotalSeconds > 4.2, "the place did not jump");
        Assert.True(Heard().Length < 3 * Rate);
    }

    [Fact]
    public void Pitch_changes_without_the_length()
    {
        var path = Wave("a.wav", 3, i => 0.4f * MathF.Sin(2 * MathF.PI * 440 * i / Rate));
        static double Pitch(float[] a) => a.Skip(Rate / 2).Take(Rate).Zip(a.Skip(Rate / 2 + 1), (x, y) => x < 0 && y >= 0 ? 1 : 0).Sum();
        foreach (var (semitones, speed) in new[] { (12.0, 1.0), (-12.0, 1.0), (7.0, 1.5), (12.0, 0.5), (-12.0, 2.0) })
        {
            _heard.Clear();
            var got = ToTheEnd(new EngineSettings { PitchSemitones = semitones, PlaybackSpeed = speed }, Item(path));
            var length = Array.FindLastIndex(got, v => Math.Abs(v) > 1e-4) + 1;
            Assert.InRange(length / (double)Rate, 3 / speed - 0.12, 3 / speed + 0.12);
            Assert.InRange(Pitch(got) / (440 * Math.Pow(2, semitones / 12)), 0.985, 1.015);
            Assert.True(got.Max() < 0.6f);
        }
    }

    [Fact]
    public void Songs_that_follow_each_other_are_not_crossfaded_when_smart()
    {
        string a = Wave("a.wav", 2, _ => 0.25f), b = Wave("b.wav", 2, _ => 0.5f);
        foreach (var follows in new[] { true, false })
        {
            _heard.Clear();
            var got = ToTheEnd(new EngineSettings { CrossfadeSeconds = 1, SmartCrossfade = true }, Item(a), Item(b) with { Follows = _ => follows });
            Assert.Equal(follows ? 4 * Rate : 3 * Rate, Array.FindLastIndex(got, v => v != 0) + 1, 2100.0);
            Assert.Equal(follows, got.All(v => v is 0 or 0.25f or 0.5f));
        }
    }

    [Fact]
    public void The_path_of_the_sound_is_told()
    {
        using var engine = Engine(new EngineSettings { VolumeLimit = 0.5, PitchSemitones = 2 });
        Assert.Null(engine.Path);
        engine.Play(Item(Wave("a.wav", 5, Ramp)));
        engine.SetEffects([new(EffectKind.Echo), new(EffectKind.Reverb, false)]);
        Until(() => Heard().Length > Rate / 2, "nothing heard");
        var path = engine.Path!;
        Assert.Equal((Rate, false, false), (path.OutputRate, path.Resampled, path.Untouched));
        Assert.Equal(3, path.Steps.Count); // pitch, echo, volume
        Assert.Contains("-12.0 dB", path.Steps[2]);
        Assert.Equal([EffectKind.Equalizer, EffectKind.Parametric, EffectKind.Echo, EffectKind.Reverb], engine.Effects.Select(e => e.Kind));
        engine.Apply(new EngineSettings());
        engine.SetEffects([]);
        Assert.True(engine.Path!.Untouched);
    }

    [Fact]
    public void The_better_resampler_keeps_a_tone_clean()
    {
        // 1 kHz from 44.1 to 48 kHz: what is left after taking the tone away is the error.
        var path = Path.Combine(_folder, "tone.wav");
        using (var w = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(44100, 1))) for (var i = 0; i < 44100; i++) w.WriteSample((float)(0.5 * Math.Sin(2 * Math.PI * 1000 * i / 44100)));
        double Error(bool best)
        {
            using var d = new FFmpegDecoder(path) { BestResampling = best };
            d.ConfigureOutput(Rate, 1);
            var got = new float[Rate];
            var n = d.Read(got);
            Assert.InRange(n, Rate - 100, Rate);
            double s = 0, c = 0, worst = 0;
            const int from = 9600, count = 28800; // whole periods
            for (var i = from; i < from + count; i++) { s += got[i] * Math.Sin(2 * Math.PI * i / 48) * 2 / count; c += got[i] * Math.Cos(2 * Math.PI * i / 48) * 2 / count; }
            for (var i = from; i < from + count; i++) worst = Math.Max(worst, Math.Abs(got[i] - s * Math.Sin(2 * Math.PI * i / 48) - c * Math.Cos(2 * Math.PI * i / 48)));
            Assert.Equal(0.5, Math.Sqrt(s * s + c * c), 3);
            return worst;
        }
        Assert.True(Error(true) < 1e-6, $"{Error(true)}");
        Assert.True(Error(false) < 1e-3, $"{Error(false)}");
    }

    [Fact]
    public void Dither_keeps_what_is_quieter_than_the_last_bit()
    {
        short[] Out(bool dither)
        {
            var provider = new DeviceProvider(new WaveFormat(Rate, 16, 1), 16, false, b => b.Fill(0.3f / 32768), dither);
            var bytes = new byte[Rate * 2];
            provider.Read(bytes, 0, bytes.Length);
            return System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(bytes).ToArray();
        }
        Assert.All(Out(false), v => Assert.Equal(0, v));
        var got = Out(true);
        Assert.All(got, v => Assert.InRange(v, (short)-1, (short)2));
        Assert.Equal(0.3, got.Average(v => (double)v), 0.02);
    }

    // ---- the player ----------------------------------------------------------------------------

    private (LibraryDb Db, Player Player, Track[] Songs) Player(params double[] seconds)
    {
        var db = new LibraryDb(":memory:");
        db.Upsert([.. seconds.Select((s, i) => new Track { Uri = Wave($"{i + 1}.wav", s, Ramp), Title = $"{i + 1}", Album = "A", TrackNo = i + 1, DiscNo = 1, DurationMs = (long)(s * 1000), TrackGain = -6, AlbumGain = -12 })]);
        return (db, new Player(db, (r, f) => new FakeOutput(r, f, _heard)), [.. db.AllTracks().OrderBy(t => t.TrackNo)]);
    }

    [Fact]
    public void Songs_go_on_where_they_were_left()
    {
        var (db, player, songs) = Player(60, 60);
        using var _ = db;
        using var __ = player;
        player.Remember = PlaceMemory.All;
        player.PlayAll(songs, 0, TimeSpan.FromSeconds(20));
        Until(() => player.Position.TotalSeconds > 20.2, "did not begin at 20 s");
        player.Next();
        Until(() => player.Current?.Title == "2" && player.Engine.CurrentItem != null && player.Position.TotalSeconds < 5, "the second did not begin");
        Assert.InRange(db.ResumeOf(songs[0].Id), 20_000, 40_000);
        Until(() => player.Engine.State == PlaybackState.Playing && ((QueueEntry)player.Engine.CurrentItem!.Tag).Track.Title == "2", "the second is not heard");
        player.PlayAll(songs, 0);
        Until(() => player.Engine.CurrentItem is { } i && ((QueueEntry)i.Tag).Track.Title == "1" && player.Position.TotalSeconds > 20, "the first began anew");
        Assert.Equal(0, db.ResumeOf(songs[1].Id)); // the first seconds are no place to go on from
        player.Remember = PlaceMemory.Long; // a minute is not long
        player.PlayAll(songs, 0);
        Until(() => player.Position.TotalSeconds is > 0.05 and < 15, "a short song remembered its place");
    }

    [Fact]
    public void The_marked_song_comes_next()
    {
        var (db, player, songs) = Player(4, 1, 1, 1); // time to mark one, and still short enough to be asked for several at a time
        using var _ = db;
        using var __ = player;
        var started = new List<string>();
        player.Started += t => { lock (started) started.Add(t.Title); };
        player.FollowCursor = true;
        player.PlayAll(songs[..3]);
        Until(() => { lock (started) return started.Count == 1; }, "nothing began");
        player.SetCursor(songs[3]); // not in the queue
        Until(() => { lock (started) return started.Count == 4; }, "stopped early");
        lock (started) Assert.Equal(["1", "4", "2", "3"], started);
        Assert.Equal(["1", "4", "2", "3"], player.Queue.Select(q => q.Track.Title));
    }

    [Fact]
    public void Levelling_takes_the_albums_gain_in_an_album()
    {
        foreach (var (order, gain) in new[] { (new[] { 0, 1 }, 0.251f), (new[] { 1, 0 }, 0.501f) })
        {
            _heard.Clear();
            var (db, player, songs) = Player(2, 2);
            using var _ = db;
            using var __ = player;
            player.Apply(new EngineSettings { ReplayGain = ReplayGainMode.Auto });
            player.PlayAll(order.Select(i => songs[i]));
            Until(() => Heard().Count(v => v != 0) > Rate, "nothing heard");
            Assert.Equal(gain, Heard().First(v => v != 0) / 0.1f, 0.01f);
        }
    }
}
