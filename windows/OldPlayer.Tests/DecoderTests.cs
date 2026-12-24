using OldPlayer.Core.Audio;

namespace OldPlayer.Tests;

public class DecoderTests
{
    private static readonly string Tools = Environment.GetEnvironmentVariable("OP_TOOLS_WIN") ?? @"F:\oldplayer-tools";
    private static readonly string Samples = Path.Combine(Tools, "samples");

    static DecoderTests() => FFmpegDecoder.Initialize(Path.Combine(Tools, "ffmpeg-win", "bin"));

    private static string Sample(string name) => Path.Combine(Samples, name);

    private static float[] ReadAll(FFmpegDecoder d)
    {
        var all = new List<float>();
        var block = new float[4096 * d.OutputChannels];
        int n;
        while ((n = d.Read(block)) > 0) all.AddRange(block.AsSpan(0, n * d.OutputChannels));
        return [.. all];
    }

    private static float[] ReadAll(string name)
    {
        using var d = new FFmpegDecoder(Sample(name));
        return ReadAll(d);
    }

    public static TheoryData<string> AllSamples()
    {
        var data = new TheoryData<string>();
        foreach (var f in Directory.GetFiles(Samples, "s.*")) data.Add(Path.GetFileName(f));
        return data;
    }

    [Theory, MemberData(nameof(AllSamples))]
    public void Every_format_decodes_to_the_right_length(string name)
    {
        using var d = new FFmpegDecoder(Sample(name));
        var seconds = ReadAll(d).Length / (double)d.OutputChannels / d.OutputRate;
        Assert.InRange(seconds, 3.9, 4.15);
        Assert.InRange(d.Info.Duration.TotalSeconds, 3.8, 4.3);
    }

    [Theory]
    [InlineData("s.flac")]
    [InlineData("s.alac.m4a")]
    [InlineData("s.wv")]
    [InlineData("s.tta")]
    [InlineData("s.aiff")]
    [InlineData("s.w64")]
    [InlineData("s.mka")]
    public void Lossless_formats_match_the_reference_exactly(string name) => Assert.Equal(ReadAll("ref.wav"), ReadAll(name));

    [Theory]
    [InlineData("s.flac")]
    [InlineData("s.wv")]
    [InlineData("s.alac.m4a")]
    [InlineData("s.tta")]
    public void Seek_is_sample_accurate(string name)
    {
        var reference = ReadAll("ref.wav");
        using var d = new FFmpegDecoder(Sample(name));
        d.Seek(TimeSpan.FromSeconds(1.5));
        var got = new float[2000];
        d.Read(got);
        Assert.Equal(reference.AsSpan(66150 * 2, 2000).ToArray(), got);
    }

    [Fact]
    public void Split_file_joins_without_a_seam()
    {
        var joined = ReadAll("gap1.flac").Concat(ReadAll("gap2.flac")).ToArray();
        Assert.Equal(ReadAll("gap.wav"), joined);
    }

    [Fact]
    public void Tracker_music_plays()
    {
        Assert.True(OldPlayer.Core.Library.AudioFiles.IsAudio("tracker.mod"));
        using var d = new FFmpegDecoder(Sample("tracker.mod"));
        Assert.InRange(d.Info.Duration.TotalSeconds, 30, 31.5);
        var all = ReadAll(d);
        Assert.InRange(all.Length / (double)d.OutputChannels / d.OutputRate, 30, 31.5);
        Assert.True(all.Max() > 0.05);
    }

    [Fact]
    public void Stream_input_equals_file_input()
    {
        using var d = new FFmpegDecoder(File.OpenRead(Sample("s.flac")), "s.flac");
        Assert.Equal(ReadAll("ref.wav"), ReadAll(d));
    }

    /// <summary>These come from FFmpeg's regression suite and are cut short, so compare samples, not length.</summary>
    [Theory]
    [InlineData("fate-luckynight-partial.ape")]
    [InlineData("fate-luckynight-partial.tak")]
    [InlineData("fate-luckynight-partial.wma")]
    [InlineData("fate-inside-mp7.mpc")]
    [InlineData("fate-inside-mp8.mpc")]
    public void Rare_formats_match_the_ffmpeg_command_line(string name)
    {
        const string exe = @"F:\ffmpeg-2026-07-27-git-a757b708ae-full_build\bin\ffmpeg.exe";
        var start = new System.Diagnostics.ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-v", "quiet", "-i", Sample(name), "-f", "f32le", "-" }) start.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(start)!;
        p.ErrorDataReceived += (_, _) => { };
        p.BeginErrorReadLine();
        var raw = new MemoryStream();
        p.StandardOutput.BaseStream.CopyTo(raw);
        var expected = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(raw.ToArray());
        var got = ReadAll(name);
        Assert.True(got.Length > 44100, $"only {got.Length} samples");
        Assert.InRange(got.Length, expected.Length - 20000, expected.Length + 20000);
        var worst = 0f;
        for (var i = 0; i < Math.Min(got.Length, expected.Length); i++) worst = Math.Max(worst, Math.Abs(got[i] - expected[i]));
        Assert.InRange(worst, 0, 1e-4f);
    }

    [Fact]
    public void Dsd_decodes_to_pcm_and_packs_as_dop()
    {
        var path = Path.Combine(Path.GetTempPath(), $"op-{Guid.NewGuid():N}.dsf");
        File.WriteAllBytes(path, DsfTone(1000, 0.4));
        try
        {
            using (var d = new FFmpegDecoder(path))
            {
                Assert.True(d.Info.IsDsd);
                Assert.Equal((2822400, 176400), (d.Info.SampleRate, d.OutputRate));
                var pcm = ReadAll(d);
                Assert.InRange(pcm.Length / 2 / 176400.0, 0.95, 1.05);
                var middle = pcm.AsSpan(pcm.Length / 4 & ~1, 176400 / 2);
                double sum = 0;
                foreach (var v in middle) sum += v * v;
                Assert.InRange(Math.Sqrt(sum / middle.Length), 0.25, 0.32); // 0.4 / sqrt 2 = 0.283
            }
            using (var d = new FFmpegDecoder(path, dop: true))
            {
                Assert.Equal(176400, d.OutputRate);
                var f = new float[200];
                Assert.Equal(100, d.Read(f));
                for (var i = 0; i < 100; i++)
                    for (var c = 0; c < 2; c++)
                        Assert.Equal(i % 2 == 0 ? 0x05 : 0xFA, (int)(f[i * 2 + c] * 8388608) >> 16 & 0xFF);
            }
        }
        finally { File.Delete(path); }
    }

    /// <summary>One second of DSD64 stereo from a second-order sigma-delta modulator.</summary>
    private static byte[] DsfTone(double hz, double amplitude)
    {
        const int rate = 2822400, block = 4096;
        var blocks = rate / 8 / block;
        var bits = new byte[blocks * block];
        double i1 = 0, i2 = 0, y = 1;
        for (var n = 0; n < bits.Length * 8; n++)
        {
            i1 += amplitude * Math.Sin(2 * Math.PI * hz * n / rate) - y;
            i2 += i1 - y;
            y = i2 >= 0 ? 1 : -1;
            if (y > 0) bits[n / 8] |= (byte)(1 << n % 8); // DSF stores the first bit lowest
        }
        var m = new MemoryStream();
        var w = new BinaryWriter(m);
        long data = 12L + bits.Length * 2;
        w.Write("DSD "u8); w.Write(28L); w.Write(28 + 52 + data); w.Write(0L);
        w.Write("fmt "u8); w.Write(52L); w.Write(1); w.Write(0); w.Write(2); w.Write(2); w.Write(rate); w.Write(1);
        w.Write((long)bits.Length * 8); w.Write(block); w.Write(0);
        w.Write("data"u8); w.Write(data);
        for (var b = 0; b < blocks; b++) for (var c = 0; c < 2; c++) w.Write(bits, b * block, block);
        return m.ToArray();
    }

    [Fact]
    public void Garbage_is_rejected_cleanly()
    {
        var bytes = new byte[50000];
        new Random(1).NextBytes(bytes);
        Assert.Throws<DecoderException>(() => new FFmpegDecoder(new MemoryStream(bytes), "junk.bin"));
    }
}
