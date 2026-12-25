namespace OldPlayer.Core.Audio;

/// <summary>
/// Ten peaking filters (RBJ cookbook) in transposed direct form II, plus preamp.
/// android/core/src/main/java/com/oldplayer/core/audio/Dsp.kt implements the same maths; shared/testdata/core.json checks both.
/// </summary>
public sealed class Equalizer
{
    public static readonly double[] Frequencies = [31.25, 62.5, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
    private const double Q = 1.41;

    private sealed record Coefficients(bool Active, float Preamp, double[] B0, double[] B1, double[] B2, double[] A1, double[] A2);

    private readonly int _rate, _channels;
    private readonly double[] _z1, _z2;
    private volatile Coefficients _current;

    public Equalizer(int sampleRate, int channels)
    {
        (_rate, _channels) = (sampleRate, channels);
        _z1 = new double[Frequencies.Length * channels];
        _z2 = new double[Frequencies.Length * channels];
        _current = Build(false, 0, new double[Frequencies.Length]);
    }

    /// <summary>Safe to call while audio is running.</summary>
    public void Set(bool enabled, double preampDb, IReadOnlyList<double> gainsDb) => _current = Build(enabled, preampDb, gainsDb);

    private Coefficients Build(bool enabled, double preampDb, IReadOnlyList<double> gains)
    {
        var n = Frequencies.Length;
        double[] b0 = new double[n], b1 = new double[n], b2 = new double[n], a1 = new double[n], a2 = new double[n];
        for (var i = 0; i < n; i++)
        {
            // Bands at or above Nyquist, and flat bands, pass straight through.
            if (Frequencies[i] >= _rate * 0.49 || Math.Abs(gains[i]) < 0.01) { b0[i] = 1; continue; }
            var a = Math.Pow(10, gains[i] / 40);
            var w = 2 * Math.PI * Frequencies[i] / _rate;
            var alpha = Math.Sin(w) / (2 * Q);
            var a0 = 1 + alpha / a;
            b0[i] = (1 + alpha * a) / a0;
            b1[i] = -2 * Math.Cos(w) / a0;
            b2[i] = (1 - alpha * a) / a0;
            a1[i] = b1[i];
            a2[i] = (1 - alpha / a) / a0;
        }
        return new Coefficients(enabled, (float)Math.Pow(10, preampDb / 20), b0, b1, b2, a1, a2);
    }

    public void Process(Span<float> samples)
    {
        var c = _current;
        if (!c.Active) return;
        var bands = Frequencies.Length;
        for (var i = 0; i < samples.Length; i++)
        {
            var channel = i % _channels;
            double x = samples[i] * c.Preamp;
            for (var b = 0; b < bands; b++)
            {
                var s = channel * bands + b;
                var y = c.B0[b] * x + _z1[s];
                _z1[s] = c.B1[b] * x - c.A1[b] * y + _z2[s];
                _z2[s] = c.B2[b] * x - c.A2[b] * y;
                x = y;
            }
            samples[i] = (float)x;
        }
    }
}

/// <summary>Instant-attack, slow-release peak limiter. Leaves audio below the ceiling untouched.</summary>
public sealed class Limiter(int sampleRate, int channels)
{
    private const float Ceiling = 0.989f; // -0.1 dBFS
    private readonly float _release = (float)Math.Exp(-1.0 / (0.15 * sampleRate));
    private float _gain = 1;

    public void Process(Span<float> samples)
    {
        for (var i = 0; i + channels <= samples.Length; i += channels)
        {
            var peak = 0f;
            for (var c = 0; c < channels; c++) peak = Math.Max(peak, Math.Abs(samples[i + c]));
            _gain = 1 - (1 - _gain) * _release;
            if (peak * _gain > Ceiling) _gain = Ceiling / peak;
            if (_gain >= 0.99999f) continue;
            for (var c = 0; c < channels; c++) samples[i + c] *= _gain;
        }
    }
}

public enum ReplayGainMode { Off, Track, Album }

public readonly record struct ReplayGain(double? TrackDb, double? TrackPeak, double? AlbumDb, double? AlbumPeak)
{
    /// <summary>Linear gain, lowered if needed so the known peak does not clip.</summary>
    public float LinearGain(ReplayGainMode mode, double preampDb)
    {
        if (mode == ReplayGainMode.Off) return 1;
        var useAlbum = mode == ReplayGainMode.Album && AlbumDb.HasValue;
        var db = useAlbum ? AlbumDb : TrackDb ?? AlbumDb;
        if (db is null) return 1;
        var gain = Math.Pow(10, (db.Value + preampDb) / 20);
        var peak = useAlbum ? AlbumPeak : TrackPeak ?? AlbumPeak;
        if (peak is > 0) gain = Math.Min(gain, 1 / peak.Value);
        return (float)gain;
    }
}
