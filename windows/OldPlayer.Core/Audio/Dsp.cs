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

public enum FilterKind { Peaking, LowShelf, HighShelf }

public sealed record ParametricBand(FilterKind Kind, double Frequency, double GainDb, double Q, bool Enabled = true);

public sealed record ParametricProfile(string Name, double PreampDb, List<ParametricBand> Bands);

/// <summary>Arbitrary-band RBJ cookbook parametric EQ (PK / LSC / HSC) for AutoEq headphone correction.</summary>
public sealed class ParametricEqualizer
{
    private sealed record Coeff(double B0, double B1, double B2, double A1, double A2);
    private sealed record State(bool Active, float Preamp, Coeff[] Filters);

    private readonly int _rate, _channels;
    private double[] _z1 = [], _z2 = [];
    private volatile State _current = new(false, 1f, []);

    public ParametricEqualizer(int sampleRate, int channels) => (_rate, _channels) = (sampleRate, channels);

    public void Set(bool enabled, double preampDb, IReadOnlyList<ParametricBand> bands)
    {
        var list = new List<Coeff>(bands.Count);
        foreach (var b in bands)
        {
            if (!b.Enabled || b.Frequency <= 0 || b.Frequency >= _rate * 0.49 || b.Q <= 0 || Math.Abs(b.GainDb) < 0.01) continue;
            var a = Math.Pow(10, b.GainDb / 40.0);
            var w = 2.0 * Math.PI * b.Frequency / _rate;
            var cosW = Math.Cos(w);
            var sinW = Math.Sin(w);
            var alpha = sinW / (2.0 * b.Q);
            double b0, b1, b2, a0, a1, a2;
            switch (b.Kind)
            {
                case FilterKind.LowShelf:
                {
                    var sq = 2.0 * Math.Sqrt(a) * alpha;
                    b0 = a * ((a + 1) - (a - 1) * cosW + sq);
                    b1 = 2 * a * ((a - 1) - (a + 1) * cosW);
                    b2 = a * ((a + 1) - (a - 1) * cosW - sq);
                    a0 = (a + 1) + (a - 1) * cosW + sq;
                    a1 = -2 * ((a - 1) + (a + 1) * cosW);
                    a2 = (a + 1) + (a - 1) * cosW - sq;
                    break;
                }
                case FilterKind.HighShelf:
                {
                    var sq = 2.0 * Math.Sqrt(a) * alpha;
                    b0 = a * ((a + 1) + (a - 1) * cosW + sq);
                    b1 = -2 * a * ((a - 1) + (a + 1) * cosW);
                    b2 = a * ((a + 1) + (a - 1) * cosW - sq);
                    a0 = (a + 1) - (a - 1) * cosW + sq;
                    a1 = 2 * ((a - 1) - (a + 1) * cosW);
                    a2 = (a + 1) - (a - 1) * cosW - sq;
                    break;
                }
                default:
                {
                    b0 = 1 + alpha * a;
                    b1 = -2 * cosW;
                    b2 = 1 - alpha * a;
                    a0 = 1 + alpha / a;
                    a1 = b1;
                    a2 = 1 - alpha / a;
                    break;
                }
            }
            list.Add(new Coeff(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0));
        }
        _current = new State(enabled && list.Count > 0, (float)Math.Pow(10, preampDb / 20.0), [.. list]);
    }

    public void Process(Span<float> samples)
    {
        var st = _current;
        if (!st.Active) return;
        var count = st.Filters.Length;
        if (_z1.Length != count * _channels)
        {
            _z1 = new double[count * _channels];
            _z2 = new double[count * _channels];
        }
        for (var i = 0; i < samples.Length; i++)
        {
            var ch = i % _channels;
            double x = samples[i] * st.Preamp;
            for (var f = 0; f < count; f++)
            {
                var c = st.Filters[f];
                var s = ch * count + f;
                var y = c.B0 * x + _z1[s];
                _z1[s] = c.B1 * x - c.A1 * y + _z2[s];
                _z2[s] = c.B2 * x - c.A2 * y;
                x = y;
            }
            samples[i] = (float)x;
        }
    }
}

/// <summary>Parses EqualizerAPO / AutoEq ParametricEQ.txt profiles.</summary>
public static class AutoEqParser
{
    public static ParametricProfile Parse(string text, string fallbackName = "AutoEq")
    {
        double preamp = 0;
        var bands = new List<ParametricBand>();
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("Preamp:", StringComparison.OrdinalIgnoreCase))
            {
                var m = System.Text.RegularExpressions.Regex.Match(line, @"[-+]?\d+(?:\.\d+)?");
                if (m.Success && double.TryParse(m.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var db))
                    preamp = db;
                continue;
            }
            if (!line.StartsWith("Filter", StringComparison.OrdinalIgnoreCase)) continue;
            var fm = System.Text.RegularExpressions.Regex.Match(
                line,
                @"Filter\s+\d*\s*:\s*(ON|OFF)\s+(PK|PEQ|LSC|LSQ|LS|HSC|HSQ|HS)\s+Fc\s+([\d.]+)\s*Hz\s+Gain\s+([-+]?[\d.]+)\s*dB(?:\s+Q\s+([\d.]+))?",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!fm.Success) continue;
            var enabled = fm.Groups[1].Value.Equals("ON", StringComparison.OrdinalIgnoreCase);
            var kind = fm.Groups[2].Value.ToUpperInvariant() switch
            {
                "LS" or "LSC" or "LSQ" => FilterKind.LowShelf,
                "HS" or "HSC" or "HSQ" => FilterKind.HighShelf,
                _ => FilterKind.Peaking,
            };
            var fc = double.Parse(fm.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
            var gain = double.Parse(fm.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture);
            var q = fm.Groups[5].Success ? double.Parse(fm.Groups[5].Value, System.Globalization.CultureInfo.InvariantCulture) : 0.707;
            bands.Add(new ParametricBand(kind, fc, gain, q, enabled));
        }
        return new ParametricProfile(fallbackName, preamp, bands);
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

/// <summary>
/// Pitch-preserving time stretcher (WSOLA) with Hann overlap-add.
/// android/core/src/main/java/com/oldplayer/core/audio/Dsp.kt implements the same algorithm.
/// </summary>
public sealed class TimeStretcher
{
    private readonly int _channels;
    private readonly int _window;
    private readonly int _overlap;
    private readonly int _search;
    private readonly float[] _hann;
    private readonly float[] _prevTail;
    private float[] _input;
    private int _inputFrames;
    private double _nextPos;
    private double _speed = 1.0;
    private bool _primed;

    public TimeStretcher(int sampleRate, int channels)
    {
        _channels = channels;
        var w = Math.Max(64, sampleRate / 25);
        _window = (w & ~1);
        _overlap = _window / 2;
        _search = Math.Max(16, sampleRate / 100);
        _hann = new float[_overlap];
        for (var i = 0; i < _overlap; i++)
            _hann[i] = (float)(0.5 * (1.0 - Math.Cos(Math.PI * i / _overlap)));
        _prevTail = new float[_overlap * channels];
        _input = new float[(_window * 4 + _search * 2) * channels];
    }

    public double Speed => _speed;
    public bool IsBypass => Math.Abs(_speed - 1.0) < 1e-4;

    public void SetSpeed(double speed)
    {
        var clamped = Math.Clamp(speed, 0.5, 2.0);
        if (Math.Abs(clamped - _speed) < 1e-4) return;
        _speed = clamped;
        Reset();
    }

    public void Reset()
    {
        _inputFrames = 0;
        _nextPos = 0;
        _primed = false;
        Array.Clear(_prevTail);
    }

    public void Process(ReadOnlySpan<float> samples, List<float> output)
    {
        if (IsBypass)
        {
            for (var i = 0; i < samples.Length; i++) output.Add(samples[i]);
            return;
        }
        AppendInput(samples);
        Drain(output, flush: false);
    }

    public void Flush(List<float> output)
    {
        if (IsBypass) return;
        Drain(output, flush: true);
        if (_primed)
        {
            for (var i = 0; i < _prevTail.Length; i++) output.Add(_prevTail[i]);
        }
        else if (_inputFrames > 0)
        {
            var n = _inputFrames * _channels;
            for (var i = 0; i < n; i++) output.Add(_input[i]);
        }
        Reset();
    }

    private void AppendInput(ReadOnlySpan<float> samples)
    {
        var addFrames = samples.Length / _channels;
        if (addFrames <= 0) return;
        var needed = (_inputFrames + addFrames) * _channels;
        if (needed > _input.Length)
        {
            var next = new float[Math.Max(needed, _input.Length * 2)];
            Array.Copy(_input, 0, next, 0, _inputFrames * _channels);
            _input = next;
        }
        samples[..(addFrames * _channels)].CopyTo(_input.AsSpan(_inputFrames * _channels));
        _inputFrames += addFrames;
    }

    private void Drain(List<float> output, bool flush)
    {
        if (!_primed)
        {
            if (_inputFrames < _window) return;
            for (var i = 0; i < _overlap * _channels; i++) output.Add(_input[i]);
            Array.Copy(_input, _overlap * _channels, _prevTail, 0, _overlap * _channels);
            _nextPos = _overlap * _speed;
            _primed = true;
        }

        while (true)
        {
            var expected = (int)Math.Round(_nextPos);
            var maxStart = _inputFrames - _window;
            if (!flush && expected + _search > maxStart) break;
            if (flush && expected > maxStart) break;

            var lo = Math.Max(0, expected - _search);
            var hi = Math.Min(maxStart, expected + _search);
            if (lo > hi) break;

            var best = expected >= lo && expected <= hi ? FindBestOffset(lo, hi) : Math.Clamp(expected, lo, hi);
            var baseIdx = best * _channels;
            for (var i = 0; i < _overlap; i++)
            {
                var wUp = _hann[i];
                var wDown = 1f - wUp;
                for (var c = 0; c < _channels; c++)
                {
                    var k = i * _channels + c;
                    output.Add(_prevTail[k] * wDown + _input[baseIdx + k] * wUp);
                }
            }
            Array.Copy(_input, (best + _overlap) * _channels, _prevTail, 0, _overlap * _channels);
            _nextPos += _overlap * _speed;

            var drop = (int)Math.Floor(_nextPos) - _search - 1;
            if (drop > _overlap)
            {
                var keep = _inputFrames - drop;
                if (keep > 0) Array.Copy(_input, drop * _channels, _input, 0, keep * _channels);
                _inputFrames = Math.Max(0, keep);
                _nextPos -= drop;
            }
        }
    }

    private int FindBestOffset(int lo, int hi)
    {
        var bestOffset = lo;
        var bestScore = double.NegativeInfinity;
        for (var pos = lo; pos <= hi; pos += 2)
        {
            double corr = 0, norm = 1e-9;
            var baseIdx = pos * _channels;
            for (var i = 0; i < _overlap; i += 2)
            {
                for (var c = 0; c < _channels; c++)
                {
                    var a = _prevTail[i * _channels + c];
                    var b = _input[baseIdx + i * _channels + c];
                    corr += a * b;
                    norm += b * b;
                }
            }
            var score = corr / Math.Sqrt(norm);
            if (score > bestScore)
            {
                bestScore = score;
                bestOffset = pos;
            }
        }
        return bestOffset;
    }
}

/// <summary>
/// Ultra-low-overhead, zero-latency, zero-allocation real-time vocal attenuator (Apple Music Sing style).
/// Uses an exact-complementary 3-band TPT State-Variable Filter (180 Hz / 6800 Hz) with adaptive Mid/Side attenuation.
/// Mirrors android/core/src/main/java/com/oldplayer/core/audio/Dsp.kt and ios/OldPlayerCore/.../Dsp.swift.
/// </summary>
public sealed class VocalRemover
{
    private readonly int _channels;
    private readonly double _a1Low, _a2Low, _a3Low;
    private readonly double _a1High, _a2High, _a3High;
    private readonly double _k;
    private readonly double _envAlpha;
    private readonly double _gainAlpha;

    private double _ic1Low, _ic2Low;
    private double _ic1High, _ic2High;
    private double _eM, _eS;
    private double _currentGain = 1.0;

    private volatile bool _enabled;
    private float _vocalLevel = 1f;

    public VocalRemover(int sampleRate, int channels)
    {
        _channels = Math.Max(1, channels);
        var sr = Math.Max(8000, sampleRate);
        _k = Math.Sqrt(2.0); // Q = 0.7071 (Butterworth)

        var g1 = Math.Tan(Math.PI * Math.Min(180.0, sr * 0.45) / sr);
        _a1Low = 1.0 / (1.0 + g1 * (g1 + _k));
        _a2Low = g1 * _a1Low;
        _a3Low = g1 * _a2Low;

        var g2 = Math.Tan(Math.PI * Math.Min(6800.0, sr * 0.45) / sr);
        _a1High = 1.0 / (1.0 + g2 * (g2 + _k));
        _a2High = g2 * _a1High;
        _a3High = g2 * _a2High;

        _envAlpha = 1.0 - Math.Exp(-1.0 / (0.015 * sr));
        _gainAlpha = 1.0 - Math.Exp(-1.0 / (0.005 * sr));
    }

    public bool Enabled => _enabled;
    public float VocalLevel => Volatile.Read(ref _vocalLevel);

    /// <summary>Safe to call while audio is running. <paramref name="vocalLevel"/>: 0 = max removal, 1 = full vocal.</summary>
    public void Set(bool enabled, float vocalLevel)
    {
        Volatile.Write(ref _vocalLevel, Math.Clamp(vocalLevel, 0f, 1f));
        _enabled = enabled;
    }

    public void Reset()
    {
        _ic1Low = _ic2Low = 0;
        _ic1High = _ic2High = 0;
        _eM = _eS = 0;
        _currentGain = 1.0;
    }

    public void Process(Span<float> samples)
    {
        var level = Volatile.Read(ref _vocalLevel);
        if (!_enabled || level >= 0.999f) return;

        var minGain = 0.04 + 0.96 * level;
        var ch = _channels;

        if (ch >= 2)
        {
            for (var i = 0; i + ch <= samples.Length; i += ch)
            {
                double l = samples[i];
                double r = samples[i + 1];
                var m = 0.5 * (l + r);
                var s = 0.5 * (l - r);

                // SVF #1 (180 Hz) on Mid -> exact low + rest split
                var v3Low = m - _ic2Low;
                var v1Low = _a1Low * _ic1Low + _a2Low * v3Low;
                var v2Low = _ic2Low + _a2Low * _ic1Low + _a3Low * v3Low;
                _ic1Low = 2.0 * v1Low - _ic1Low;
                _ic2Low = 2.0 * v2Low - _ic2Low;
                var low = v2Low;
                var rest = m - low;

                // SVF #2 (6800 Hz) on rest -> exact vocal + air split (low + vocal + air == m)
                var v3High = rest - _ic2High;
                var v1High = _a1High * _ic1High + _a2High * v3High;
                var v2High = _ic2High + _a2High * _ic1High + _a3High * v3High;
                _ic1High = 2.0 * v1High - _ic1High;
                _ic2High = 2.0 * v2High - _ic2High;
                var vocal = v2High;
                var air = rest - vocal;

                _eM += _envAlpha * (vocal * vocal - _eM);
                _eS += _envAlpha * (s * s - _eS);
                var centerRatio = _eM / (_eM + _eS + 1e-7);
                var targetGain = minGain + (1.0 - minGain) * 0.22 * (1.0 - centerRatio);
                _currentGain += _gainAlpha * (targetGain - _currentGain);

                var mOut = low + vocal * _currentGain + air * (0.35 + 0.65 * _currentGain);
                var sOut = s * (1.0 + 0.18 * (1.0 - _currentGain));
                samples[i] = (float)(mOut + sOut);
                samples[i + 1] = (float)(mOut - sOut);
            }
        }
        else
        {
            for (var i = 0; i < samples.Length; i++)
            {
                double x = samples[i];
                var v3Low = x - _ic2Low;
                var v1Low = _a1Low * _ic1Low + _a2Low * v3Low;
                var v2Low = _ic2Low + _a2Low * _ic1Low + _a3Low * v3Low;
                _ic1Low = 2.0 * v1Low - _ic1Low;
                _ic2Low = 2.0 * v2Low - _ic2Low;
                var low = v2Low;
                var rest = x - low;

                var v3High = rest - _ic2High;
                var v1High = _a1High * _ic1High + _a2High * v3High;
                var v2High = _ic2High + _a2High * _ic1High + _a3High * v3High;
                _ic1High = 2.0 * v1High - _ic1High;
                _ic2High = 2.0 * v2High - _ic2High;
                var vocal = v2High;
                var air = rest - vocal;

                _currentGain += _gainAlpha * (minGain - _currentGain);
                samples[i] = (float)(low + vocal * (0.25 + 0.75 * _currentGain) + air);
            }
        }
    }
}
