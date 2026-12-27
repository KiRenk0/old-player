using System.Security.Cryptography;

namespace OldPlayer.Core.Audio;

public enum CheckVerdict { Good, Damaged, Short, Unreadable }

/// <param name="Proven">The file carries a checksum of its music and the music matches it.</param>
public sealed record CheckResult(CheckVerdict Verdict, string Detail, bool Proven = false);

/// <summary>Reads a song from end to end, looking for damage.</summary>
public static class FileCheck
{
    public static CheckResult Run(Func<FFmpegDecoder> open, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        FFmpegDecoder decoder;
        try { decoder = open(); }
        catch (Exception e) when (e is DecoderException or IOException or UnauthorizedAccessException) { return new CheckResult(CheckVerdict.Unreadable, e.Message); }
        using (decoder)
        {
            var info = decoder.Info;
            var sum = decoder.StreamInfo is { Length: 34 } about ? about[18..] : null;
            var hash = sum != null && sum.Any(b => b != 0) && info.BitDepth is > 0 and <= 24 ? IncrementalHash.CreateHash(HashAlgorithmName.MD5) : null;
            var buffer = new float[16384 * decoder.OutputChannels];
            byte[] raw = [];
            var width = (info.BitDepth + 7) / 8;
            var scale = (double)(1L << Math.Max(0, info.BitDepth - 1));
            long frames = 0;
            var expected = info.Duration.TotalSeconds;
            try
            {
                for (int n; (n = decoder.Read(buffer)) > 0; frames += n)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (expected > 0) progress?.Report(Math.Min(1, frames / (double)decoder.OutputRate / expected));
                    if (hash is null) continue;
                    var samples = n * decoder.OutputChannels;
                    if (raw.Length < samples * width) raw = new byte[samples * width];
                    for (var i = 0; i < samples; i++)
                    {
                        var v = (int)Math.Round(buffer[i] * scale);
                        for (var b = 0; b < width; b++) raw[i * width + b] = (byte)(v >> (8 * b));
                    }
                    hash.AppendData(raw, 0, samples * width);
                }
            }
            catch (Exception e) when (e is DecoderException or IOException) { return new CheckResult(CheckVerdict.Damaged, e.Message); }
            var seconds = frames / (double)decoder.OutputRate;
            if (decoder.Damage > 0) return new CheckResult(CheckVerdict.Damaged, Tr($"{decoder.Damage} 处无法解码", $"{Lang.Many(decoder.Damage, "place")} did not decode"));
            if (frames == 0) return new CheckResult(CheckVerdict.Unreadable, Tr("没有声音数据", "There is no sound in it"));
            // Some containers round their length; a second is more than any of them is off by.
            if (expected - seconds > 1) return new CheckResult(CheckVerdict.Short, Tr($"应有 {expected:0.0} 秒，实际只有 {seconds:0.0} 秒", $"{seconds:0.0} of {expected:0.0} seconds are there"));
            if (hash is null) return new CheckResult(CheckVerdict.Good, "");
            return hash.GetHashAndReset().AsSpan().SequenceEqual(sum) ? new CheckResult(CheckVerdict.Good, Tr("与文件内的 MD5 一致", "Matches the MD5 in the file"), true)
                : new CheckResult(CheckVerdict.Damaged, Tr("与文件内的 MD5 不一致", "Does not match the MD5 in the file"));
        }
    }
}

/// <summary>How two songs differ, sample by sample.</summary>
/// <param name="Offset">Frames the second one starts later (or earlier, below zero) than the first.</param>
/// <param name="FirstAt">Where the first difference is, in seconds.</param>
/// <param name="Peak">The largest difference; 1 is full scale.</param>
public sealed record CompareResult(long FramesA, long FramesB, long Offset, long Compared, long Different, double? FirstAt, double Peak, string? Problem = null)
{
    /// <summary>Every sample of both is the same.</summary>
    public bool Same => Problem is null && Different == 0 && Offset == 0 && FramesA == FramesB;
    /// <summary>The music is the same, but one has something before or after it.</summary>
    public bool SameMusic => Problem is null && Different == 0 && Compared > 0;
}

/// <summary>Compares what two files sound like, not their bytes. Up to 24 bits are compared.</summary>
public static class BitCompare
{
    private const int Marker = 256; // frames that have to agree for an offset to be believed

    public static CompareResult Run(Func<FFmpegDecoder> openA, Func<FFmpegDecoder> openB, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        long offset;
        using (var a = openA())
        using (var b = openB())
        {
            if (a.Info.SampleRate != b.Info.SampleRate || a.Info.Channels != b.Info.Channels)
                return new CompareResult(0, 0, 0, 0, 0, null, 0, Tr("采样率或声道数不同，不能逐位比较", "Different sample rates or channels cannot be compared bit by bit"));
            var (x, y) = (Start(a, 6), Start(b, 6));
            offset = FindOffset(x, y, a.OutputChannels, a.OutputRate) ?? 0;
        }
        using var one = openA();
        using var two = openB();
        var channels = one.OutputChannels;
        long lengthA = Skip(one, Math.Max(0, -offset)), lengthB = Skip(two, Math.Max(0, offset));
        var (p, q) = (new float[8192 * channels], new float[8192 * channels]);
        long compared = 0, different = 0;
        double? first = null;
        double peak = 0;
        var total = Math.Max(1, one.Info.Duration.TotalSeconds * one.OutputRate);
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            var (n, m) = (Full(one, p), Full(two, q));
            (lengthA, lengthB) = (lengthA + n, lengthB + m);
            var both = Math.Min(n, m) * channels;
            for (var i = 0; i < both; i++)
            {
                var d = Math.Abs((double)p[i] - q[i]);
                if (d == 0) continue;
                different++;
                first ??= (lengthA - n + i / channels) / (double)one.OutputRate;
                peak = Math.Max(peak, d);
            }
            compared += both;
            progress?.Report(Math.Min(1, lengthA / total));
            if (n == 0 && m == 0) return new CompareResult(lengthA, lengthB, offset, compared, different, first, peak);
        }
    }

    /// <summary>How many frames later the same music starts in <paramref name="b"/>; null when it is not found within a second.</summary>
    public static long? FindOffset(ReadOnlySpan<float> a, ReadOnlySpan<float> b, int channels, int most)
    {
        var (framesA, framesB) = (a.Length / channels, b.Length / channels);
        // A stretch that is not silence and not the same sample over and over. The first may reach into something only one of them has.
        var tries = 0;
        for (var from = 0; from + Marker <= framesA && tries < 20; from += Marker)
        {
            var mark = a.Slice(from * channels, Marker * channels);
            if (mark.ToArray().Distinct().Take(17).Count() < 17) continue;
            tries++;
            for (var d = 0; d <= most; d++)
                foreach (var at in d == 0 ? [from] : new[] { from + d, from - d })
                    if (at >= 0 && at + Marker <= framesB && b.Slice(at * channels, Marker * channels).SequenceEqual(mark)) return at - from;
        }
        return null;
    }

    private static float[] Start(FFmpegDecoder d, int seconds)
    {
        var buffer = new float[d.OutputRate * d.OutputChannels * seconds];
        return buffer[..(Full(d, buffer) * d.OutputChannels)];
    }

    private static long Skip(FFmpegDecoder d, long frames)
    {
        var buffer = new float[4096 * d.OutputChannels];
        long done = 0;
        while (done < frames && d.Read(buffer.AsSpan(0, (int)Math.Min(4096, frames - done) * d.OutputChannels)) is > 0 and var n) done += n;
        return done;
    }

    private static int Full(FFmpegDecoder d, Span<float> buffer)
    {
        var done = 0;
        while (done * d.OutputChannels < buffer.Length && d.Read(buffer[(done * d.OutputChannels)..]) is > 0 and var n) done += n;
        return done;
    }
}

/// <summary>A blind test: is there a difference anybody can hear? X is one of the two, drawn afresh for every round.</summary>
public sealed class AbxTest(Func<bool> draw)
{
    public int Rounds { get; private set; }
    public int Right { get; private set; }
    /// <summary>Whether X is A in this round. For whoever plays the music, not for whoever listens.</summary>
    public bool XIsA { get; private set; } = draw();

    public void Answer(bool saysA)
    {
        Rounds++;
        if (saysA == XIsA) Right++;
        XIsA = draw();
    }

    public double Chance => ChanceOf(Right, Rounds);

    /// <summary>How likely somebody who only guesses gets this many right, or more.</summary>
    public static double ChanceOf(int right, int rounds)
    {
        double sum = 0, term = Math.Pow(0.5, rounds); // C(n, 0) / 2^n
        for (var k = 0; k <= rounds; k++)
        {
            if (k >= right) sum += term;
            term *= (rounds - k) / (double)(k + 1);
        }
        return Math.Min(1, sum);
    }
}
