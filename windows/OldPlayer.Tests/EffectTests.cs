using System.Text.Json;
using System.Text.Json.Nodes;
using OldPlayer.Core.Audio;

namespace OldPlayer.Tests;

/// <summary>The effects of the chain. shared/testdata/effects.json holds the answers the Kotlin and Swift tests compare with; OP_WRITE_TESTDATA=1 writes it.</summary>
public class EffectTests
{
    /// <summary>The same on all ports: a small generator that needs only whole numbers.</summary>
    private static float[] Noise(int count, uint seed = 1)
    {
        var x = seed;
        return [.. Enumerable.Range(0, count).Select(_ => { x = unchecked(x * 1664525 + 1013904223); return (int)(x >> 16) / 32768f - 1; })];
    }

    private static float[][] Impulse()
    {
        var n = Noise(1500, 7);
        return [[.. n.Select((v, i) => v * 0.1f * MathF.Pow(0.995f, i))], [.. n.Reverse().Select((v, i) => v * 0.1f * MathF.Pow(0.99f, i))]];
    }

    private static EffectChain Chain(int channels, params EffectSpec[] effects)
    {
        var chain = new EffectChain(48000, channels, new Equalizer(48000, channels), new ParametricEqualizer(48000, channels), (_, _) => Impulse());
        chain.Set(effects);
        return chain;
    }

    /// <summary>In pieces of odd sizes, as a sound card asks for them.</summary>
    private static float[] Run(EffectChain chain, float[] sound, int channels)
    {
        var copy = sound.ToArray();
        int[] sizes = [441, 64, 1000, 7, 480];
        for (int at = 0, i = 0; at < copy.Length; i++)
        {
            var n = Math.Min(sizes[i % 5] * channels, copy.Length - at);
            chain.Process(copy.AsSpan(at, n));
            at += n;
        }
        return copy;
    }

    private static readonly (string Name, int Channels, string Chain)[] Cases =
    [
        ("usual", 2, "[]"),
        ("channels", 2, """[{"kind":"Channels","values":{"balance":-30,"width":140,"swap":1}}]"""),
        ("fold", 6, """[{"kind":"Channels","values":{"fold":1}}]"""),
        ("crossfeed", 2, """[{"kind":"Crossfeed"}]"""),
        ("compressor", 2, """[{"kind":"Compressor","values":{"makeup":6}}]"""),
        ("echo", 2, """[{"kind":"Echo","values":{"delay":20,"feedback":60}}]"""),
        ("reverb", 2, """[{"kind":"Reverb","values":{"room":80,"mix":100}}]"""),
        ("reverb of one channel", 1, """[{"kind":"Reverb","values":{"mix":60}}]"""),
        ("convolution", 2, """[{"kind":"Convolution","file":"x","values":{"gain":-3,"mix":80}}]"""),
        ("limiter", 2, """[{"kind":"Limiter","values":{"gain":12}}]"""),
        ("several", 2, """[{"kind":"Echo","values":{"delay":30}},{"kind":"Equalizer"},{"kind":"Crossfeed","on":false},{"kind":"Crossfeed","values":{"amount":100}},{"kind":"Limiter"}]"""),
    ];

    [Fact]
    public void Answers_are_those_all_ports_share()
    {
        var file = Path.Combine(Find("shared"), "testdata", "effects.json");
        var json = JsonSerializer.Serialize(new
        {
            effects = Enum.GetValues<EffectKind>().Where(k => k != EffectKind.Vst3).Select(k => new { kind = k.ToString(), values = EffectBook.ValuesOf(k).Select(v => new { v.Name, v.Least, v.Most, v.Usual, v.Step }) }),
            cases = Cases.Select(c =>
            {
                var sound = Run(Chain(c.Channels, [.. EffectBook.Read(c.Chain)]), Noise(9600 * c.Channels), c.Channels);
                return new { name = c.Name, channels = c.Channels, chain = JsonNode.Parse(c.Chain), tidy = JsonNode.Parse(EffectBook.Write(EffectBook.Read(c.Chain))), sound = Enumerable.Range(0, 96).Select(i => Math.Round(sound[i * 199 % sound.Length], 6)) };
            }),
        }, new JsonSerializerOptions { WriteIndented = false, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }).Replace("{\"name\":", "\n{\"name\":").Replace("{\"kind\":\"", "\n{\"kind\":\"") + "\n";
        if (Environment.GetEnvironmentVariable("OP_WRITE_TESTDATA") == "1") File.WriteAllText(file, json);
        Assert.Equal(File.ReadAllText(file).ReplaceLineEndings("\n"), json);
    }

    internal static string Find(string folder)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, folder, "testdata"))) return Path.Combine(d.FullName, folder);
        throw new DirectoryNotFoundException(folder);
    }

    [Fact]
    public void The_usual_chain_gives_what_the_two_equalisers_gave()
    {
        double[] gains = [6, -4, 3, 0, 5, -12, 2, 0, 8, -6];
        List<ParametricBand> bands = [new(FilterKind.Peaking, 1000, 4, 1), new(FilterKind.LowShelf, 100, -3, 0.7)];
        Equalizer a = new(48000, 2), b = new(48000, 2);
        ParametricEqualizer pa = new(48000, 2), pb = new(48000, 2);
        foreach (var e in new[] { a, b }) e.Set(true, -3, gains);
        foreach (var e in new[] { pa, pb }) e.Set(true, -2, bands);
        var expected = Noise(9600);
        a.Process(expected);
        pa.Process(expected);
        Assert.Equal(expected, Run(new EffectChain(48000, 2, b, pb), Noise(9600), 2));
        Assert.Equal(Noise(9600), Run(Chain(2), Noise(9600), 2)); // and with both off nothing is touched
    }

    [Fact]
    public void Convolution_is_the_sum_it_stands_for()
    {
        var sound = Noise(4000);
        var response = Impulse()[0];
        var got = Run(Chain(1, new EffectSpec(EffectKind.Convolution, File: "x")), sound, 1);
        for (var i = 0; i < 4000 - Convolver.Block; i += 37)
        {
            double sum = 0;
            for (var k = 0; k <= Math.Min(i, response.Length - 1); k++) sum += (double)sound[i - k] * response[k];
            Assert.Equal(sum, got[i + Convolver.Block], 1e-4);
        }
    }

    [Theory]
    [InlineData(0), InlineData(12), InlineData(24)]
    public void Nothing_passes_the_ceiling(double gain)
    {
        // Long quiet stretches with bursts, which is where a limiter without foresight fails.
        var sound = Noise(96000).Select((v, i) => i / 4000 % 5 == 0 ? v * 1.5f : v * 0.05f).ToArray();
        var got = Run(Chain(2, new EffectSpec(EffectKind.Limiter).With("gain", gain)), sound, 2);
        Assert.True(got.Max(Math.Abs) <= Math.Pow(10, -1 / 20.0) + 1e-6, $"{got.Max(Math.Abs)}");
    }

    [Fact]
    public void Music_below_the_ceiling_only_comes_5_ms_later()
    {
        var sound = Noise(9600).Select(v => v * 0.8f).ToArray();
        var got = Run(Chain(2, new EffectSpec(EffectKind.Limiter)), sound, 2);
        const int late = 48000 / 200 * 2;
        Assert.All(got[..late], v => Assert.Equal(0, v));
        Assert.Equal(sound[..^late], got[late..]);
    }

    [Fact]
    public void Crossfeed_leaves_the_middle_alone()
    {
        var middle = Noise(2000).SelectMany(v => new[] { v, v }).ToArray();
        Assert.Equal(middle, Run(Chain(2, new EffectSpec(EffectKind.Crossfeed)), middle, 2));
    }

    [Fact]
    public void An_effect_keeps_ringing_while_others_change()
    {
        var echo = new EffectSpec(EffectKind.Echo).With("delay", 20);
        EffectChain moved = Chain(1, echo), alone = Chain(1, echo);
        float[] click = new float[600], rest = new float[1000], same = new float[1000];
        click[0] = 1;
        moved.Process(click.ToArray());
        alone.Process(click.ToArray());
        moved.Set([new EffectSpec(EffectKind.Channels), echo]);
        moved.Process(rest);
        alone.Process(same);
        Assert.Equal(same, rest);
        Assert.Equal(0.3f, rest[960 - 600]);
        moved.Reset();
        moved.Process(rest = new float[1000]);
        Assert.All(rest, v => Assert.Equal(0, v));
    }

    [Fact]
    public void A_chain_survives_being_written_down()
    {
        var chain = EffectBook.Tidy([new(EffectKind.Reverb, false), new EffectSpec(EffectKind.Echo).With("delay", 250), new(EffectKind.Equalizer), new(EffectKind.Convolution, File: "C:\\房间.wav")]);
        Assert.Equal([EffectKind.Reverb, EffectKind.Echo, EffectKind.Equalizer, EffectKind.Parametric, EffectKind.Convolution], chain.Select(e => e.Kind));
        var back = EffectBook.Read(EffectBook.Write(chain));
        Assert.Equal(EffectBook.Write(chain), EffectBook.Write(back));
        Assert.Equal((250.0, 35.0, false, "C:\\房间.wav"), (back[1]["delay"], back[1]["feedback"], back[0].On, back[4].File));

        // Things from elsewhere: unknown effects, wild numbers, no chain at all.
        back = EffectBook.Read("""[{"kind":"Warp"},{"kind":"Echo","values":{"delay":1e9,"mix":"loud"}},{"kind":"Equalizer"},{"kind":"Equalizer"},7]""");
        Assert.Equal([EffectKind.Echo, EffectKind.Equalizer, EffectKind.Parametric], back.Select(e => e.Kind));
        Assert.Equal((1000.0, 30.0), (back[0]["delay"], back[0]["mix"]));
        foreach (var bad in new[] { "", "{", "{}", "null" }) Assert.Equal(EffectBook.Usual.Select(e => e.Kind), EffectBook.Read(bad).Select(e => e.Kind));
        Assert.True(EffectBook.Tidy(Enumerable.Repeat(new EffectSpec(EffectKind.Echo), 40)).Count <= EffectBook.Most + 2);
    }
}
