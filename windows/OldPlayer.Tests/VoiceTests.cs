using System.Diagnostics;
using System.Text.Json;
using OldPlayer.Core.Audio;
using Xunit.Abstractions;

namespace OldPlayer.Tests;

// These tests replace the process-wide model loader. Real-time playback also needs the CPU to itself.
[CollectionDefinition("Voice model", DisableParallelization = true)]
public sealed class VoiceModelCollection { }

/// <summary>Taking the voice out of the music. shared/testdata/voice.json holds what ONNX Runtime gets from the same network.</summary>
[Collection("Voice model")]
public class VoiceTests(ITestOutputHelper log)
{
    internal static readonly string Shared = FindShared();
    private static string FindShared()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "shared", "sing", "voice.bin"))) folder = folder.Parent;
        return Path.Combine(folder.FullName, "shared");
    }

    internal static VoiceNet Net() => new(File.ReadAllBytes(Path.Combine(Shared, "sing", "voice.bin")));

    [Fact]
    public void The_network_gives_the_reference_answers()
    {
        var mags = new float[VoiceNet.Size];
        for (var c = 0; c < 2; c++)
            for (var t = 0; t < 64; t++)
                for (var f = 0; f < 1024; f++)
                    mags[(c * 64 + t) * 1024 + f] = (float)(40 * Math.Abs(Math.Sin(.013 * (f + 1) * (1 + .3 * c) + .21 * t)) * Math.Exp(-f / 220.0));
        var net = Net();
        var mask = new float[VoiceNet.Size];
        net.Run(mags, mask);
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 5; i++) net.Run(mags, mask);
        log.WriteLine($"{watch.Elapsed.TotalMilliseconds / 5:0} ms for {64 * 1024 / 44.1:0} ms of music, of which 743 are new");

        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Shared, "testdata", "voice.json")));
        var want = json.RootElement.GetProperty("mask").EnumerateArray().Select(v => v.GetSingle()).ToArray();
        var at = json.RootElement.GetProperty("at").EnumerateArray().Select(a => (a[0].GetInt32() * 64 + a[1].GetInt32()) * 1024 + a[2].GetInt32()).ToArray();
        var worst = at.Select((p, i) => Math.Abs(mask[p] - want[i])).Max();
        log.WriteLine($"largest difference {worst}");
        Assert.True(worst < 1e-3, $"off by {worst}");
        Assert.Equal(json.RootElement.GetProperty("mean").GetDouble(), mask.Average(), 4);
    }

    /// <summary>Plays through the engine like a listener would and takes off the silence it started with.</summary>
    private static (float[] Heard, SingState State) Play(string file, float level, bool sing = true)
    {
        var previous = VoiceNet.Open;
        try
        {
            VoiceNet.Open = () => File.OpenRead(Path.Combine(Shared, "sing", "voice.bin"));
            return PlayWithModel(file, level, sing);
        }
        finally { VoiceNet.Open = previous; }
    }

    private static (float[] Heard, SingState State) PlayWithModel(string file, float level, bool sing)
    {
        var heard = new List<float>();
        using var done = new ManualResetEventSlim();
        using var engine = new PlaybackEngine(_ => null, (r, f) => new FakeOutput(r, f, heard));
        engine.SetSing(sing, level);
        engine.Finished += done.Set;
        var state = SingState.Off;
        engine.SingStateChanged += s => { if (s != SingState.Off) state = s; };
        engine.Play(new PlayItem(file, dop => new FFmpegDecoder(file, dop)));
        Assert.True(done.Wait(TimeSpan.FromSeconds(60)), "never finished");
        lock (heard) return ([.. heard], state);
    }

    private static int Begin(float[] a) => Array.FindIndex(a, v => v != 0) / 2 * 2;
    private static float[] Read(string file)
    {
        using var d = new FFmpegDecoder(file);
        var all = new float[d.OutputRate * 60 * d.OutputChannels];
        return all[..(d.Read(all) * d.OutputChannels)];
    }

    [Fact]
    public void With_the_voice_at_full_volume_the_music_is_untouched()
    {
        var file = Path.Combine(Tools, "samples", "ref.wav");
        var expected = Read(file);
        var (heard, state) = Play(file, 1);
        Assert.Equal(SingState.On, state);
        Assert.Equal(expected, heard.AsSpan(Begin(heard) - Begin(expected), expected.Length).ToArray());
    }

    /// <summary>Real songs with their real voices (MUSDB18 excerpts, kept outside the repository).</summary>
    [Theory, InlineData("00"), InlineData("04"), InlineData("08")]
    public void The_voice_goes_and_the_band_stays(string name)
    {
        var file = Path.Combine(Tools, "samples", "sing", name + ".mix.wav");
        if (!File.Exists(file)) return;
        float[] mix = Read(file), voice = Read(file.Replace(".mix.", ".voc."));
        var (heard, _) = Play(file, 0);
        // The hold at the start is silence; find where the music lines up.
        var band = mix.Zip(voice, (m, v) => m - v).ToArray();
        var length = Math.Min(band.Length, voice.Length);
        var best = double.MinValue;
        double kept = 0;
        for (var offset = Math.Max(0, Begin(heard) - 4410 * 2); offset < Begin(heard) + 4410 * 2 && offset + length <= heard.Length; offset += 2)
        {
            double error = 0, power = 0;
            for (var i = 0; i < length; i += 101 * 2) { var e = heard[offset + i] - band[i]; error += e * e; power += band[i] * band[i]; }
            var sdr = 10 * Math.Log10(power / error);
            if (sdr <= best) continue;
            best = sdr;
            double cross = 0, own = 0;
            for (var i = 0; i < length; i++) { cross += heard[offset + i] * voice[i]; own += voice[i] * voice[i]; }
            kept = 20 * Math.Log10(Math.Abs(cross / own));
        }
        double loud = 0, all = 0;
        for (var i = 0; i < length; i++) { loud += voice[i] * voice[i]; all += band[i] * band[i]; }
        var before = 10 * Math.Log10(all / loud);
        log.WriteLine($"{name}: band {before:0.0} dB over the voice before, {best:0.0} dB after; {kept:0.0} dB of the voice left");
        Assert.True(best > before + 4, $"{best} from {before}");
    }

    private static readonly string Tools = Environment.GetEnvironmentVariable("OP_TOOLS_WIN") ?? @"F:\oldplayer-tools";
    static VoiceTests() => FFmpegDecoder.Initialize(Path.Combine(Tools, "ffmpeg-win", "bin"));
}
