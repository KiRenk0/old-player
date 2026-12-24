namespace OldPlayer.Core.Audio;

/// <summary>
/// Integrated loudness after EBU R128 / ITU-R BS.1770-4: K-weighting, 400 ms blocks every 100 ms, absolute gate at
/// -70 LUFS and relative gate at -10 LU. ReplayGain 2.0 aims for -18 LUFS.
/// </summary>
public sealed class LoudnessMeter
{
    public const double TargetLufs = -18;
    private readonly int _channels, _step;
    private readonly double[] _b1, _a1, _b2, _a2, _z;
    private readonly List<double> _steps = []; // mean square of each 100 ms step
    private double _sum;
    private int _count;

    public double Peak { get; private set; }

    public LoudnessMeter(int sampleRate, int channels)
    {
        _channels = channels;
        _step = sampleRate / 10;
        _z = new double[channels * 4];

        var k = Math.Tan(Math.PI * 1681.974450955533 / sampleRate);
        const double q = 0.7071752369554196;
        var vh = Math.Pow(10, 3.999843853973347 / 20);
        var vb = Math.Pow(vh, 0.4996667741545416);
        var a0 = 1 + k / q + k * k;
        _b1 = [(vh + vb * k / q + k * k) / a0, 2 * (k * k - vh) / a0, (vh - vb * k / q + k * k) / a0];
        _a1 = [2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0];

        k = Math.Tan(Math.PI * 38.13547087602444 / sampleRate);
        const double q2 = 0.5003270373238773;
        a0 = 1 + k / q2 + k * k;
        _b2 = [1, -2, 1];
        _a2 = [2 * (k * k - 1) / a0, (1 - k / q2 + k * k) / a0];
    }

    public void Add(ReadOnlySpan<float> samples)
    {
        for (var i = 0; i + _channels <= samples.Length; i += _channels)
        {
            for (var c = 0; c < _channels; c++)
            {
                double x = samples[i + c];
                Peak = Math.Max(Peak, Math.Abs(x));
                var z = c * 4;
                var y = _b1[0] * x + _z[z];
                _z[z] = _b1[1] * x - _a1[0] * y + _z[z + 1];
                _z[z + 1] = _b1[2] * x - _a1[1] * y;
                var w = _b2[0] * y + _z[z + 2];
                _z[z + 2] = _b2[1] * y - _a2[0] * w + _z[z + 3];
                _z[z + 3] = _b2[2] * y - _a2[1] * w;
                _sum += w * w;
            }
            if (++_count < _step) continue;
            _steps.Add(_sum / _step);
            (_sum, _count) = (0, 0);
        }
    }

    private IEnumerable<double> Blocks()
    {
        for (var i = 3; i < _steps.Count; i++) yield return (_steps[i] + _steps[i - 1] + _steps[i - 2] + _steps[i - 3]) / 4;
    }

    private static double Lufs(double energy) => -0.691 + 10 * Math.Log10(energy);

    /// <summary>Loudness of one or several tracks taken together (an album). Null for silence.</summary>
    public static double? Integrated(params IEnumerable<LoudnessMeter> parts)
    {
        var blocks = parts.SelectMany(p => p.Blocks()).Where(e => e > 0 && Lufs(e) > -70).ToList();
        if (blocks.Count == 0) return null;
        var gate = Lufs(blocks.Average()) - 10;
        return Lufs(blocks.Where(e => Lufs(e) > gate).Average());
    }

    /// <summary>Reads a file, or the part of it a CUE track covers.</summary>
    public static LoudnessMeter Measure(FFmpegDecoder decoder, TimeSpan start, TimeSpan? end, CancellationToken cancel)
    {
        if (decoder.OutputChannels > 2) decoder.ConfigureOutput(decoder.OutputRate, 2);
        if (start > TimeSpan.Zero) decoder.Seek(start);
        var meter = new LoudnessMeter(decoder.OutputRate, decoder.OutputChannels);
        var left = end is { } e ? (long)((e - start).TotalSeconds * decoder.OutputRate) * decoder.OutputChannels : long.MaxValue;
        var buffer = new float[16384 * decoder.OutputChannels];
        while (left > 0)
        {
            cancel.ThrowIfCancellationRequested();
            var n = decoder.Read(buffer.AsSpan(0, (int)Math.Min(left, buffer.Length))) * decoder.OutputChannels;
            if (n <= 0) break;
            meter.Add(buffer.AsSpan(0, n));
            left -= n;
        }
        return meter;
    }
}
