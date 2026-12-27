using OldPlayer.Core.Audio;

namespace OldPlayer.Tests;

public class DsdTests
{
    /// <summary>The bits of one channel as +1 and -1, with the markers checked.</summary>
    private static double[] Unpack(float[] dop, int channel)
    {
        var bits = new double[dop.Length / 2 * 16];
        for (var f = 0; f < dop.Length / 2; f++)
        {
            var word = (int)Math.Round(dop[f * 2 + channel] * 8388608.0) & 0xFFFFFF;
            Assert.Equal(f % 2 == 0 ? 0x05 : 0xFA, word >> 16);
            for (var b = 0; b < 16; b++) bits[f * 16 + b] = (word >> (15 - b) & 1) == 1 ? 1 : -1;
        }
        return bits;
    }

    /// <summary>Power by frequency, seen through a window with very low sides.</summary>
    private static double[] Spectrum(double[] x, int size)
    {
        double[] re = new double[size], im = new double[size];
        for (var i = 0; i < size; i++)
        {
            var t = 2 * Math.PI * i / size;
            re[i] = x[^(size - i)] * (0.35875 - 0.48829 * Math.Cos(t) + 0.14128 * Math.Cos(2 * t) - 0.01168 * Math.Cos(3 * t));
        }
        new Fourier(size).Run(re, im, false);
        return [.. re.Take(size / 2).Select((r, i) => r * r + im[i] * im[i])];
    }

    [Theory]
    [InlineData(1.0, 105)]
    [InlineData(0.1, 90)]
    public void A_tone_comes_back_out_of_the_bits(double level, double least)
    {
        const int size = 1 << 19;
        var frames = size / 16 + 4000;
        var perBin = DsdModulator.Rate * 16.0 / size;
        const int peak = 186;
        var tone = peak * perBin; // about 1 kHz, a whole number of waves, so that the window lets nothing leak
        var x = new float[frames * 2];
        for (var f = 0; f < frames; f++) x[f * 2] = (float)(level * Math.Sin(2 * Math.PI * tone * f / DsdModulator.Rate));
        var pcm = new DsdModulator(2);
        // In uneven pieces, as a sound card asks for them.
        for (int at = 0, i = 0; at < x.Length; i++) { var n = Math.Min((i % 3 + 1) * 334, x.Length - at); pcm.Process(x.AsSpan(at, n)); at += n; }

        var power = Spectrum(Unpack(x, 0), size);
        double signal = 0, noise = 0;
        for (var b = (int)(20 / perBin) + 5; b < 20000 / perBin; b++) if (Math.Abs(b - peak) <= 5) signal += power[b]; else noise += power[b];
        var ratio = 10 * Math.Log10(signal / noise);
        Assert.True(ratio > least, $"{ratio:0.0} dB between tone and noise");

        // Full scale is half of the bits.
        var bits = Unpack(x, 0);
        double re = 0, im = 0;
        const int whole = size;
        for (var i = 0; i < whole; i++) { var a = 2 * Math.PI * tone * i / (DsdModulator.Rate * 16.0); re += bits[^(whole - i)] * Math.Cos(a); im += bits[^(whole - i)] * Math.Sin(a); }
        Assert.Equal(level * 0.5, 2 * Math.Sqrt(re * re + im * im) / whole, level * 0.005);

        // The silent side is silent: as many ones as zeros.
        Assert.True(Math.Abs(Unpack(x, 1).Average()) < 1e-3);
    }

    [Fact]
    public void Loud_noise_does_not_upset_it()
    {
        var random = new Random(3);
        var x = new float[176400 * 2];
        for (var i = 0; i < x.Length; i++) x[i] = random.NextDouble() < 0.001 ? float.NaN : random.Next(2) * 4 - 2;
        var pcm = new DsdModulator(2);
        pcm.Process(x);
        var quiet = new float[176400 / 2 * 2];
        pcm.Process(quiet);
        // Back to rest afterwards.
        Assert.True(Math.Abs(Unpack(quiet, 0)[^160000..].Average()) < 1e-3);
    }
}
