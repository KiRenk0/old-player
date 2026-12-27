using System.Text.Json;
using OldPlayer.Core.Audio;

namespace OldPlayer.Tests;

/// <summary>
/// Joins made-up songs. shared/testdata/mix.json holds what is decided for them; the C++ port for Android and iOS
/// (native/mix-check.cpp) must come to the same. Set OP_WRITE_TESTDATA=1 to write it anew after a deliberate change.
/// </summary>
[Collection("Voice model")]
public class MixTests
{
    private const int Rate = 44100;

    /// <summary>Drums on every beat, a bass on every bar, chords that change with the bars, and a tune if wanted.</summary>
    /// <param name="fadeIn">Seconds before the drums set in.</param>
    internal static (float[] Song, float[] Voice) Song(double bpm, double seconds, double offset, int key, double sings, double singsUntil, double fadeOut, double drumsFrom = 0)
    {
        var frames = (int)(seconds * Rate);
        var (song, voice) = (new float[frames * 2], new float[frames * 2]);
        var beat = 60 / bpm;
        int[] chords = [0, 9, 5, 7];
        for (var i = 0; i < frames; i++)
        {
            double t = i / (double)Rate - offset, v = 0, w = 0;
            if (t >= 0)
            {
                var n = (int)(t / beat);
                var since = t - n * beat;
                var root = 110 * Math.Pow(2, (key + chords[n / 4 % 4]) / 12.0);
                if (t >= drumsFrom)
                {
                    v += 0.5 * Math.Sin(2 * Math.PI * (50 * since + 8 * (1 - Math.Exp(-since * 30)))) * Math.Exp(-since * 14);
                    var half = since % (beat / 2);
                    v += 0.12 * Math.Sin(2 * Math.PI * 7919 * half + 40 * Math.Sin(2 * Math.PI * 3301 * half)) * Math.Exp(-half * 60);
                }
                foreach (var step in (int[])[0, 4, 7]) v += 0.06 * Math.Sin(2 * Math.PI * root * 2 * Math.Pow(2, step / 12.0) * t);
                v += 0.18 * Math.Sin(2 * Math.PI * root / 2 * t) * Math.Exp(-(t % (4 * beat)));
                if (t >= sings && t < singsUntil) w = 0.25 * Math.Sin(2 * Math.PI * root * 4 * t + 3 * Math.Sin(2 * Math.PI * 5.5 * t));
            }
            var left = seconds - i / (double)Rate;
            var g = fadeOut > 0 ? Math.Min(1, left / fadeOut) : 1;
            (song[2 * i], song[2 * i + 1]) = ((float)((v + w) * g), (float)((v * 0.9 + w) * g));
            (voice[2 * i], voice[2 * i + 1]) = ((float)(w * g), (float)(w * g));
        }
        return (song, voice);
    }

    private sealed record Case(string Name, double Bpm1, double Until, double Fade, double Bpm2, double Sings2, int Key2, double Drums2, bool Joined);

    private static readonly Case[] Cases =
    [
        new("same tempo", 120, 24, 0, 120, 10, 0, 0, false), new("a little faster", 118, 22, 0, 124, 12, 7, 0, false), new("much faster", 90, 24, 0, 131, 8, 3, 0, false),
        new("fades out", 100, 20, 9, 104, 14, 5, 0, false), new("soft beginning", 126, 26, 0, 122, 18, 0, 6, false), new("album", 120, 24, 0, 120, 10, 0, 0, true),
    ];

    private static Transition? Make(Case c, out float[] first, out float[] second)
    {
        var (a, voiceA) = Song(c.Bpm1, 40, 0.1, 0, 0, c.Until, c.Fade);
        var (b, voiceB) = Song(c.Bpm2, 40, 0.3, c.Key2, c.Sings2, 40, 0, c.Drums2);
        if (c.Joined) (b, voiceB) = (b[(int)(0.6 * Rate)..], voiceB[(int)(0.6 * Rate)..]);
        (first, second) = (a, b);
        // Which of the two is asked for can be told by the samples, which are cut out of the whole.
        float[]? Voices(float[] part)
        {
            foreach (var (song, voice) in new[] { (a, voiceA), (b, voiceB) })
                for (var at = 0; at + part.Length <= song.Length; at += 2)
                    if (song[at] == part[0] && song.AsSpan(at, part.Length).SequenceEqual(part)) return voice[at..(at + part.Length)];
            return null;
        }
        return SmartMix.Make(new MixPiece(a, 1_000_000), new MixPiece(b, 0), Rate, Voices, c.Joined);
    }

    [Fact]
    public void Decisions_match_the_shared_file()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(folder!.FullName, "shared", "testdata"))) folder = folder.Parent;
        var file = Path.Combine(folder.FullName, "shared", "testdata", "mix.json");
        var got = Cases.Select(c =>
        {
            var t = Make(c, out _, out _);
            return new
            {
                name = c.Name, input = new[] { c.Bpm1, c.Until, c.Fade, c.Bpm2, c.Sings2, c.Key2, c.Drums2, c.Joined ? 1 : 0 },
                result = t is null ? null : new
                {
                    onBeat = t.Report.OnBeat, beats = t.Report.Beats, cut = t.Cut, resume = t.Resume, frames = t.Samples.Length / 2, bpm1 = Math.Round(t.Report.FirstBpm, 2), bpm2 = Math.Round(t.Report.SecondBpm, 2),
                    second = t.Places.First(p => p.Second).At, samples = Enumerable.Range(0, 40).Select(i => Math.Round(t.Samples[(t.Samples.Length / 2 * i / 40 + 11) * 2], 4)).ToArray(),
                },
            };
        }).ToArray();
        var json = JsonSerializer.Serialize(got, new JsonSerializerOptions { WriteIndented = true }).ReplaceLineEndings("\n") + "\n";
        if (Environment.GetEnvironmentVariable("OP_WRITE_TESTDATA") == "1") File.WriteAllText(file, json);
        Assert.Equal(File.ReadAllText(file).ReplaceLineEndings("\n"), json);
    }

    [Theory]
    [InlineData(0), InlineData(1), InlineData(2), InlineData(3), InlineData(4)]
    public void Nothing_is_heard_at_the_seams(int which)
    {
        var t = Make(Cases[which], out var a, out var b);
        Assert.NotNull(t);
        var cut = (int)(t.Cut - 1_000_000);
        for (var i = 0; i < 64; i++) Assert.Equal(a[2 * (cut + i)], t.Samples[2 * i], 0.0002f);
        for (var i = 1; i < 64; i++) Assert.Equal(b[2 * ((int)t.Resume - i)], t.Samples[^(2 * i)], 0.0002f);
        Assert.All(t.Samples, s => Assert.True(float.IsFinite(s) && Math.Abs(s) < 2));
    }

    /// <summary>The bass drum strikes once per beat all the way, at a pace that glides from one song's to the other's.</summary>
    [Fact]
    public void Beats_run_on_through_the_transition()
    {
        var c = Cases[1];
        var t = Make(c, out var a, out var b)!;
        Assert.True(t.Report.OnBeat);
        Assert.InRange(t.Report.FirstBpm, c.Bpm1 - 0.15, c.Bpm1 + 0.15);
        Assert.InRange(t.Report.SecondBpm, c.Bpm2 - 0.15, c.Bpm2 + 0.15);
        int cut = (int)(t.Cut - 1_000_000), before = 4 * Rate, after = 4 * Rate;
        var all = a[(2 * (cut - before))..(2 * cut)].Concat(t.Samples).Concat(b[(2 * (int)t.Resume)..(2 * ((int)t.Resume + after))]).ToArray();
        // The attack of the drum is the only thing between 100 and 300 Hz that starts so suddenly.
        var energy = new double[all.Length / 2 / 220];
        double y = 0, z = 0;
        for (var i = 0; i < energy.Length * 220; i++)
        {
            y += 0.04 * (all[2 * i] - y);
            z += 0.012 * (y - z);
            energy[i / 220] += (y - z) * (y - z);
        }
        var hits = new List<double>();
        for (var i = 6; i < energy.Length - 1; i++)
        {
            var rise = energy[i] + energy[i + 1] - energy[i - 3] - energy[i - 4];
            if (rise > energy.Max() * 0.25 && (hits.Count == 0 || i / 200.45 - hits[^1] > 0.3)) hits.Add(i / 200.45);
        }
        var gaps = hits.Zip(hits.Skip(1), (p, q) => q - p).ToArray();
        Assert.InRange(gaps.Length, 14, 80);
        // Where the drums of both lie on each other one may be too soft for this measure, but none comes at a wrong time.
        Assert.InRange(gaps.Count(g => g > 0.7), 0, 2);
        Assert.All(gaps, g => Assert.InRange(g > 0.7 ? g / 2 : g, 60 / c.Bpm2 - 0.025, 60 / c.Bpm1 + 0.025));
    }

    [Fact]
    public void An_album_that_runs_through_is_left_alone() => Assert.Null(Make(Cases[5], out _, out _));

    [Fact]
    public void Two_voices_never_sing_at_once()
    {
        foreach (var c in Cases.Take(5)) Assert.InRange(Make(c, out _, out _)!.Report.VoiceClash, 0, 0.5);
    }

    private static string Save(string name, float[] stereo)
    {
        var file = Path.Combine(Path.GetTempPath(), $"oldplayer-{Guid.NewGuid():N}-{name}.wav");
        using var w = new BinaryWriter(File.Create(file));
        w.Write("RIFF"u8); w.Write(36 + stereo.Length * 4); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)3); w.Write((short)2);
        w.Write(Rate); w.Write(Rate * 8); w.Write((short)8); w.Write((short)32); w.Write("data"u8); w.Write(stereo.Length * 4);
        foreach (var s in stereo) w.Write(s);
        return file;
    }

    /// <summary>A sound card in a hurry: takes <paramref name="speed"/> seconds of sound every second.</summary>
    private sealed class QuickOutput(OutputRequest request, FillBuffer fill, List<float> heard, double speed) : IOutput
    {
        private Thread? _thread;
        private volatile bool _on;
        public int SampleRate => request.SampleRate;
        public int Channels => request.Channels;
        public long LatencyFrames => 0;
        public string Description => "quick";
        public bool IsDop => false;
        public bool FollowsSource => true;
        public event Action<Exception>? Broken { add { } remove { } }
        public bool Satisfies(OutputRequest r) => r.SampleRate == SampleRate && r.Channels == Channels;

        public void Play()
        {
            if (_on) return;
            _on = true;
            _thread = new Thread(() =>
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var block = new float[441 * Channels];
                for (long done = 0; _on;)
                {
                    if (done > clock.Elapsed.TotalSeconds * SampleRate * speed) { Thread.Sleep(1); continue; }
                    fill(block);
                    done += 441;
                    lock (heard) heard.AddRange(block);
                }
            }) { IsBackground = true };
            _thread.Start();
        }

        public void Pause() { _on = false; if (_thread != Thread.CurrentThread) _thread?.Join(); }
        public void Flush() { }
        public void Dispose() => Pause();
    }

    private static PlayItem Item(string file, int number) => new(file, dop => new FFmpegDecoder(file, dop)) { Mix = new MixInfo("album " + number, number) };

    [Fact]
    public void The_engine_plays_the_transition_as_planned()
    {
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(EngineTests).TypeHandle);
        var (a, _) = Song(120, 46, 0.1, 0, 0, 0, 0);
        var (b, _) = Song(123, 46, 0.3, 0, 0, 0, 0);
        string one = Save("a", a), two = Save("b", b);
        var previous = VoiceNet.Open;
        try
        {
            PlayItem first = Item(one, 1), second = Item(two, 5);
            var plan = SmartMix.Make(MixPlanner.Read(first, default, 1, Rate, SmartMix.TailSeconds, true, default), MixPlanner.Read(second, default, 1, Rate, SmartMix.HeadSeconds, false, default), Rate, null, false)!;
            var heard = new List<float>();
            var started = new List<object>();
            var asked = 0;
            using var done = new ManualResetEventSlim();
            using var engine = new PlaybackEngine(_ => asked++ == 0 ? second : null, (r, f) => new QuickOutput(r, f, heard, 6));
            engine.Apply(new EngineSettings { SmartMix = true });
            VoiceNet.Open = () => throw new IOException("no voices here");
            engine.ItemStarted += (i, _) => { lock (started) started.Add(i.Tag); };
            engine.Finished += done.Set;
            engine.Play(first);
            Assert.True(done.Wait(TimeSpan.FromSeconds(60)), "never finished");
            float[] all;
            lock (heard) all = [.. heard];
            var begin = Array.FindIndex(all, v => v != 0) / 2 * 2 - Array.FindIndex(a, v => v != 0) / 2 * 2;
            var cut = 2 * (int)plan.Cut;
            for (var i = 2 * Rate; i < cut; i += 997) Assert.Equal(a[i], all[begin + i], 0.0005f);
            // The limiter may hold back a sample or two where both songs sound.
            var off = 0;
            for (var i = 0; i < plan.Samples.Length; i += 997) if (Math.Abs(plan.Samples[i] - all[begin + cut + i]) > 0.0005f) off++;
            Assert.InRange(off, 0, plan.Samples.Length / 997 / 10);
            for (var i = 2 * (int)plan.Resume + Rate; i < b.Length; i += 997) Assert.Equal(b[i], all[begin + cut + plan.Samples.Length + i - 2 * (int)plan.Resume], 0.0005f);
            lock (started) Assert.Equal([one, two], started);
        }
        finally { VoiceNet.Open = previous; File.Delete(one); File.Delete(two); }
    }

    /// <summary>The way into a song is worked out for its beginning, so one that goes on elsewhere follows plainly.</summary>
    [Fact]
    public void A_song_that_goes_on_where_it_was_left_is_not_mixed()
    {
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(EngineTests).TypeHandle);
        var (a, _) = Song(120, 46, 0.1, 0, 0, 0, 0);
        var (b, _) = Song(123, 46, 0.3, 0, 0, 0, 0);
        string one = Save("a", a), two = Save("b", b);
        try
        {
            var heard = new List<float>();
            var second = Item(two, 5) with { From = TimeSpan.FromSeconds(30) };
            var asked = 0;
            using var done = new ManualResetEventSlim();
            using var engine = new PlaybackEngine(_ => asked++ == 0 ? second : null, (r, f) => new QuickOutput(r, f, heard, 6));
            engine.Apply(new EngineSettings { SmartMix = true, FadeMs = 200 });
            engine.Finished += done.Set;
            engine.Play(Item(one, 1));
            Assert.True(done.Wait(TimeSpan.FromSeconds(60)), "never finished");
            float[] all;
            lock (heard) all = [.. heard];
            var begin = Array.FindIndex(all, v => v != 0) / 2 * 2 - Array.FindIndex(a, v => v != 0) / 2 * 2;
            for (var i = 2 * Rate; i < a.Length; i += 997) Assert.Equal(a[i], all[begin + i], 0.0005f);
            for (var i = 60 * Rate; i < b.Length; i += 997) Assert.Equal(b[i], all[begin + a.Length + i - 60 * Rate], 0.0005f);
        }
        finally { File.Delete(one); File.Delete(two); }
    }

    [Fact]
    public void Skipping_to_another_song_leaves_no_gap()
    {
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(EngineTests).TypeHandle);
        var (a, _) = Song(120, 20, 0, 0, 0, 0, 0);
        var (b, _) = Song(100, 20, 0, 5, 0, 0, 0);
        string one = Save("a", a), two = Save("b", b);
        try
        {
            var heard = new List<float>();
            using var engine = new PlaybackEngine(_ => null, (r, f) => new QuickOutput(r, f, heard, 2));
            engine.Apply(new EngineSettings { SmartMix = true });
            engine.Play(Item(one, 1));
            Thread.Sleep(600);
            engine.Play(Item(two, 2));
            Thread.Sleep(600);
            Assert.InRange(engine.Position.TotalSeconds, 0.7, 19);
            engine.Stop();
            float[] all;
            lock (heard) all = [.. heard];
            var from = Array.FindIndex(all, v => v != 0) + Rate;
            // The chords never pause, so neither does the sound.
            for (var i = from; i + 882 < all.Length; i += 882) Assert.True(all.AsSpan(i, 882).ToArray().Max(Math.Abs) > 0.01, $"silent at {(i - from) / 2.0 / Rate:0.00} s");
        }
        finally { File.Delete(one); File.Delete(two); }
    }
}
