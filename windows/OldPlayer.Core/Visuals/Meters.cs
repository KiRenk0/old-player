namespace OldPlayer.Core.Visuals;

/// <summary>Normalised peak buckets for a song's waveform progress bar.</summary>
public static class WaveformPeaks
{
    public const int DefaultBuckets = 160;

    /// <summary>Computes normalised peak magnitudes in [0, 1] directly from interleaved PCM samples.</summary>
    public static float[] FromSamples(ReadOnlySpan<float> interleaved, int channels, int buckets = DefaultBuckets)
    {
        if (buckets <= 0) return [];
        var output = new float[buckets];
        if (channels <= 0 || interleaved.Length < channels) return output;
        var frames = interleaved.Length / channels;
        for (var f = 0; f < frames; f++)
        {
            var bucket = Math.Min(buckets - 1, (int)((long)f * buckets / frames));
            float peak = 0;
            var offset = f * channels;
            for (var c = 0; c < channels; c++)
            {
                var value = MathF.Abs(interleaved[offset + c]);
                if (value > peak) peak = value;
            }
            if (peak > output[bucket]) output[bucket] = peak;
        }
        Normalise(output);
        return output;
    }

    public static void Normalise(float[] buckets)
    {
        float max = 0;
        for (var i = 0; i < buckets.Length; i++)
            if (buckets[i] > max) max = buckets[i];
        if (max <= 1e-6f) return;
        for (var i = 0; i < buckets.Length; i++) buckets[i] = Math.Clamp(buckets[i] / max, 0f, 1f);
    }
}

/// <summary>Accumulates waveform peaks incrementally while decoding a song in chunks.</summary>
public sealed class WaveformBuilder
{
    private readonly long _totalFrames;
    private readonly float[] _buckets;
    private long _frameCursor;

    public int Buckets => _buckets.Length;

    public WaveformBuilder(long totalFrames, int buckets = WaveformPeaks.DefaultBuckets)
    {
        _totalFrames = Math.Max(1, totalFrames);
        _buckets = new float[Math.Max(1, buckets)];
    }

    public void Add(ReadOnlySpan<float> interleaved, int channels)
    {
        if (channels <= 0) return;
        var frames = interleaved.Length / channels;
        for (var f = 0; f < frames; f++)
        {
            var idx = _frameCursor + f;
            var bucket = Math.Min(_buckets.Length - 1, (int)(idx * _buckets.Length / _totalFrames));
            float peak = 0;
            var offset = f * channels;
            for (var c = 0; c < channels; c++)
            {
                var value = MathF.Abs(interleaved[offset + c]);
                if (value > peak) peak = value;
            }
            if (peak > _buckets[bucket]) _buckets[bucket] = peak;
        }
        _frameCursor += frames;
    }

    public float[] Build()
    {
        var copy = (float[])_buckets.Clone();
        WaveformPeaks.Normalise(copy);
        return copy;
    }
}

/// <summary>Instantaneous reading of VU, Peak, spectrum and spectrogram history.</summary>
public sealed record MeterFrame(
    float VuLeft, float VuRight, float VuLeftDb, float VuRightDb,
    float PeakLeft, float PeakRight, float HoldLeft, float HoldRight,
    bool ClipLeft, bool ClipRight,
    float[] Spectrum, float[] SpectrumPeaks, float[] Spectrogram, int SpectrogramHead);

/// <summary>
/// Studio-style stereo VU/Peak meter, 48-band logarithmic spectrum and 96-column spectrogram history.
/// Mirrors Android Meters.kt and iOS Meters.swift.
/// </summary>
public sealed class MeterAnalyser
{
    public const int SpectrumBands = 48;
    public const int SpectrogramColumns = 96;
    private const double VuTau = 0.30;
    private const double HoldSeconds = 0.6;
    private const double HoldDecayDbPerSec = 18.0;
    private const double ClipLatchSeconds = 1.5;
    private const float ClipThreshold = 0.995f;

    private readonly float[] _spectrum = new float[SpectrumBands];
    private readonly float[] _spectrumPeaks = new float[SpectrumBands];
    private readonly float[] _spectrogram = new float[SpectrogramColumns * SpectrumBands];
    private readonly double[] _re = new double[512];
    private readonly double[] _im = new double[512];
    private readonly float[] _window = new float[512];
    private int _spectrogramHead;

    private double _vuLeft, _vuRight;
    private double _peakLeft, _peakRight;
    private double _holdLeft, _holdRight;
    private double _holdTimerL, _holdTimerR;
    private double _clipTimerL, _clipTimerR;

    public MeterAnalyser()
    {
        for (var i = 0; i < _window.Length; i++)
            _window[i] = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * i / (_window.Length - 1));
    }

    public void Reset()
    {
        _vuLeft = _vuRight = _peakLeft = _peakRight = _holdLeft = _holdRight = 0;
        _holdTimerL = _holdTimerR = _clipTimerL = _clipTimerR = 0;
        Array.Clear(_spectrum);
        Array.Clear(_spectrumPeaks);
        Array.Clear(_spectrogram);
        _spectrogramHead = 0;
    }

    public MeterFrame Step(ReadOnlySpan<float> left, ReadOnlySpan<float> right, int sampleRate, double dt, bool freeze = false)
    {
        if (freeze) return Snapshot();
        dt = Math.Clamp(dt, 0.001, 0.25);

        var rmsL = Rms(left);
        var rmsR = Rms(right);
        var rawL = Peak(left);
        var rawR = Peak(right);

        var alpha = 1.0 - Math.Exp(-dt / VuTau);
        _vuLeft += (Math.Min(1.0, rmsL) - _vuLeft) * alpha;
        _vuRight += (Math.Min(1.0, rmsR) - _vuRight) * alpha;

        StepPeak(rawL, dt, ref _peakLeft, ref _holdLeft, ref _holdTimerL, ref _clipTimerL);
        StepPeak(rawR, dt, ref _peakRight, ref _holdRight, ref _holdTimerR, ref _clipTimerR);

        if (left.Length >= 64) StepSpectrum(left, right, Math.Max(8000, sampleRate), dt);
        return Snapshot();
    }

    public MeterFrame Snapshot() => new(
        (float)_vuLeft, (float)_vuRight, ToDb(_vuLeft), ToDb(_vuRight),
        (float)_peakLeft, (float)_peakRight, (float)_holdLeft, (float)_holdRight,
        _clipTimerL > 0, _clipTimerR > 0,
        _spectrum, _spectrumPeaks, _spectrogram, _spectrogramHead);

    private void StepSpectrum(ReadOnlySpan<float> left, ReadOnlySpan<float> right, int sampleRate, double dt)
    {
        const int n = 512;
        var srcLen = Math.Min(left.Length, right.Length);
        for (var i = 0; i < n; i++)
        {
            var s = i < srcLen ? (left[srcLen - 1 - Math.Min(srcLen - 1, n - 1 - i)] + right[srcLen - 1 - Math.Min(srcLen - 1, n - 1 - i)]) * 0.5f : 0f;
            _re[i] = s * _window[i];
            _im[i] = 0;
        }
        Fft(_re, _im);

        const int half = n / 2;
        const double minHz = 40;
        var maxHz = Math.Min(16000.0, sampleRate * 0.45);
        var decay = (float)(dt * 1.8);
        var colOffset = _spectrogramHead * SpectrumBands;
        for (var b = 0; b < SpectrumBands; b++)
        {
            var from = minHz * Math.Pow(maxHz / minHz, b / (double)SpectrumBands) * n / sampleRate;
            var to = minHz * Math.Pow(maxHz / minHz, (b + 1) / (double)SpectrumBands) * n / sampleRate;
            var lo = Math.Clamp((int)from, 1, half - 1);
            var hi = Math.Clamp((int)Math.Ceiling(to), lo, half - 1);
            double maxMag = 0;
            for (var k = lo; k <= hi; k++)
            {
                var mag = Math.Sqrt(_re[k] * _re[k] + _im[k] * _im[k]) / (n * 0.25);
                if (mag > maxMag) maxMag = mag;
            }
            var db = 20.0 * Math.Log10(maxMag + 1e-9) + 5.0 * Math.Log10(1.0 + b / 8.0);
            var norm = (float)Math.Clamp((db + 68.0) / 68.0, 0.0, 1.0);
            _spectrum[b] = norm > _spectrum[b] ? norm : Math.Max(norm, _spectrum[b] - decay);
            _spectrumPeaks[b] = _spectrum[b] >= _spectrumPeaks[b]
                ? _spectrum[b]
                : Math.Max(_spectrum[b], _spectrumPeaks[b] - (float)(dt * 0.45));
            _spectrogram[colOffset + b] = norm;
        }
        _spectrogramHead = (_spectrogramHead + 1) % SpectrogramColumns;
    }

    private static void StepPeak(double raw, double dt, ref double peak, ref double hold, ref double holdTimer, ref double clipTimer)
    {
        raw = Math.Clamp(raw, 0.0, 1.0);
        peak = raw >= peak ? raw : Math.Max(raw, peak * Math.Exp(-dt * 6.0));
        if (raw >= hold)
        {
            hold = raw;
            holdTimer = HoldSeconds;
        }
        else if (holdTimer > 0)
        {
            holdTimer = Math.Max(0.0, holdTimer - dt);
        }
        else
        {
            var holdDb = 20.0 * Math.Log10(Math.Max(hold, 1e-5)) - HoldDecayDbPerSec * dt;
            hold = holdDb <= -60.0 ? 0.0 : Math.Pow(10.0, holdDb / 20.0);
        }
        clipTimer = raw >= ClipThreshold ? ClipLatchSeconds : Math.Max(0.0, clipTimer - dt);
    }

    private static double Rms(ReadOnlySpan<float> samples)
    {
        if (samples.Length == 0) return 0;
        double sum = 0;
        for (var i = 0; i < samples.Length; i++) sum += samples[i] * (double)samples[i];
        return Math.Sqrt(sum / samples.Length);
    }

    private static double Peak(ReadOnlySpan<float> samples)
    {
        float max = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            var v = MathF.Abs(samples[i]);
            if (v > max) max = v;
        }
        return max;
    }

    private static float ToDb(double v) => (float)(20.0 * Math.Log10(Math.Max(v, 1e-5)));

    private static void Fft(double[] re, double[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (var len = 2; len <= n; len <<= 1)
        {
            var ang = -2.0 * Math.PI / len;
            double wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (var i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (var j = 0; j < len / 2; j++)
                {
                    int a = i + j, b = a + len / 2;
                    double tr = re[b] * cr - im[b] * ci;
                    double ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr; im[b] = im[a] - ti;
                    re[a] += tr; im[a] += ti;
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr);
                }
            }
        }
    }
}
