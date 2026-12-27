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
            using var music = new CheckedPcm(decoder);
            var buffer = new float[16384 * decoder.OutputChannels];
            try
            {
                while (music.Read(buffer) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (music.Expected > 0) progress?.Report(Math.Min(1, music.Frames / music.Expected));
                }
                return music.Result();
            }
            catch (Exception e) when (e is DecoderException or IOException) { return new CheckResult(CheckVerdict.Damaged, e.Message); }
        }
    }
}

/// <summary>A bounded CUE range for offline work. Verify before DSP, including samples skipped when aligning two files.</summary>
internal sealed class CheckedPcm : IDisposable
{
    private readonly FFmpegDecoder _decoder;
    private readonly long? _limit, _declared;
    private readonly byte[]? _sum;
    private readonly IncrementalHash? _hash;
    private byte[] _raw = [];
    public long Frames { get; private set; }
    public double Expected { get; }
    public int Channels => _decoder.OutputChannels;

    public CheckedPcm(FFmpegDecoder decoder, Library.Track? song = null)
    {
        _decoder = decoder;
        decoder.RequireCleanInput();
        var start = song?.CueStartMs ?? 0;
        var rate = decoder.OutputRate;
        if (start > 0) decoder.Seek(TimeSpan.FromMilliseconds(start));
        // The scanner stores the last track's end in whole milliseconds. Read through EOF to keep its fractional tail.
        if (song?.CueEndMs is { } end && Math.Abs(end - decoder.Info.Duration.TotalMilliseconds) >= 1)
            _limit = (long)Math.Round(end * (rate / 1000.0)) - (long)Math.Round(start * (rate / 1000.0));
        Expected = _limit ?? ((decoder.Info.Duration.TotalSeconds - start / 1000.0) * rate);
        if (song?.IsCue == true || decoder.StreamInfo is not { Length: 34 } about) return;
        var count = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(about.AsSpan(10)) & 0xfffffffffUL;
        if (count != 0 && rate == decoder.Info.SampleRate) _declared = (long)count;
        if (rate == decoder.Info.SampleRate && Channels == decoder.Info.Channels && decoder.Info.BitDepth is > 0 and <= 24 && about[18..].Any(b => b != 0))
        {
            _sum = about[18..];
            _hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        }
    }

    public int Read(Span<float> buffer)
    {
        if (_limit is { } limit)
        {
            if (Frames >= limit) return 0;
            buffer = buffer[..((int)Math.Min(buffer.Length / Channels, limit - Frames) * Channels)];
        }
        var n = _decoder.Read(buffer);
        Frames += n;
        if (_hash == null || n == 0) return n;
        var bits = _decoder.Info.BitDepth;
        var width = (bits + 7) / 8;
        var scale = (double)(1L << (bits - 1));
        var samples = n * Channels;
        if (_raw.Length < samples * width) _raw = new byte[samples * width];
        for (var i = 0; i < samples; i++)
        {
            var v = (int)Math.Round(buffer[i] * scale);
            for (var b = 0; b < width; b++) _raw[i * width + b] = (byte)(v >> (8 * b));
        }
        _hash.AppendData(_raw, 0, samples * width);
        return n;
    }

    public CheckResult Result()
    {
        if (_decoder.Damage > 0) return new CheckResult(CheckVerdict.Damaged, Tr($"{_decoder.Damage} 处无法解码", $"{Lang.Many(_decoder.Damage, "place")} could not be decoded"));
        if (Frames == 0) return new CheckResult(CheckVerdict.Unreadable, Tr("没有声音数据", "No audio data"));
        if ((_limit ?? _declared) is { } count ? count != Frames : Expected - Frames > _decoder.OutputRate)
            return new CheckResult(CheckVerdict.Short, Tr("音频长度与声明不符", "Decoded length differs from the declared length"));
        if (_hash == null) return new CheckResult(CheckVerdict.Good, "");
        return _hash.GetHashAndReset().AsSpan().SequenceEqual(_sum) ? new CheckResult(CheckVerdict.Good, Tr("与文件内的 MD5 一致", "Matches the MD5 in the file"), true)
            : new CheckResult(CheckVerdict.Damaged, Tr("与文件内的 MD5 不一致", "Does not match the MD5 in the file"));
    }

    public void EnsureValid()
    {
        if (Result() is { Verdict: not CheckVerdict.Good } result) throw new InvalidDataException(result.Detail);
    }

    public void Dispose() => _hash?.Dispose();
}

/// <summary>How two songs differ, sample by sample.</summary>
/// <param name="Offset">Frames the second one starts later (or earlier, below zero) than the first.</param>
/// <param name="FirstAt">Where the first difference is, in seconds.</param>
/// <param name="Peak">The largest difference; 1 is full scale.</param>
public sealed record CompareResult(long FramesA, long FramesB, long Offset, long Compared, long Different, double? FirstAt, double Peak, string? Problem = null)
{
    /// <summary>Every sample of both is the same.</summary>
    public bool Same => Problem is null && Compared > 0 && Different == 0 && Offset == 0 && FramesA == FramesB;
    /// <summary>The music is the same, but one has something before or after it.</summary>
    public bool SameMusic => Problem is null && Different == 0 && Compared > 0;
}

/// <summary>Compares what two files sound like, not their bytes. Up to 24 bits are compared.</summary>
public static class BitCompare
{
    private const int Marker = 256; // frames that have to agree for an offset to be believed

    public static CompareResult Run(Func<FFmpegDecoder> openA, Func<FFmpegDecoder> openB, IProgress<double>? progress = null, CancellationToken cancel = default, Library.Track? songA = null, Library.Track? songB = null)
    {
        long offset;
        using (var a = openA())
        using (var b = openB())
        {
            if (a.Info.SampleRate != b.Info.SampleRate || a.Info.Channels != b.Info.Channels)
                return new CompareResult(0, 0, 0, 0, 0, null, 0, Tr("采样率或声道数不同，不能逐位比较", "Different sample rates or channels cannot be compared bit by bit"));
            if (!a.Info.FitsFloat || !b.Info.FitsFloat)
                return new CompareResult(0, 0, 0, 0, 0, null, 0, Tr("此格式超出逐位比较精度", "This source exceeds the precision of the bit comparison"));
            var (x, y) = (Start(a, songA), Start(b, songB));
            offset = FindOffset(x, y, a.OutputChannels, a.OutputRate) ?? 0;
        }
        using var one = openA();
        using var two = openB();
        using var left = new CheckedPcm(one, songA);
        using var right = new CheckedPcm(two, songB);
        var channels = one.OutputChannels;
        long lengthA = Skip(left, Math.Max(0, -offset)), lengthB = Skip(right, Math.Max(0, offset));
        var (p, q) = (new float[8192 * channels], new float[8192 * channels]);
        long compared = 0, different = 0;
        double? first = null;
        double peak = 0;
        var total = Math.Max(1, left.Expected);
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            var (n, m) = (left.Read(p), right.Read(q));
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
            if (n == 0 && m == 0)
            {
                left.EnsureValid();
                right.EnsureValid();
                return new CompareResult(lengthA, lengthB, offset, compared, different, first, peak);
            }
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
            {
                if (from + d + Marker <= framesB && b.Slice((from + d) * channels, Marker * channels).SequenceEqual(mark)) return d;
                if (d != 0 && from >= d && from - d + Marker <= framesB && b.Slice((from - d) * channels, Marker * channels).SequenceEqual(mark)) return -d;
            }
        }
        return null;
    }

    private static float[] Start(FFmpegDecoder d, Library.Track? song)
    {
        using var range = new CheckedPcm(d, song);
        var buffer = new float[(int)Math.Min((long)d.OutputRate * 6, 4_000_000 / d.OutputChannels) * d.OutputChannels];
        var count = range.Read(buffer) * d.OutputChannels;
        return count == buffer.Length ? buffer : buffer[..count];
    }

    private static long Skip(CheckedPcm d, long frames)
    {
        var buffer = new float[4096 * d.Channels];
        long done = 0;
        while (done < frames && d.Read(buffer.AsSpan(0, (int)Math.Min(4096, frames - done) * d.Channels)) is > 0 and var n) done += n;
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
