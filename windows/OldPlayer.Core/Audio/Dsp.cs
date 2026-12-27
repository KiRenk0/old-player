namespace OldPlayer.Core.Audio;

/// <summary>
/// Ten peaking filters (RBJ cookbook) in transposed direct form II, plus preamp.
/// android/core/src/main/java/com/oldplayer/core/audio/Dsp.kt implements the same maths; shared/testdata/core.json checks both.
/// </summary>
public sealed class Equalizer
{
    public static readonly double[] Frequencies = [31.25, 62.5, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
    private const double Q = 1.41;

    private sealed record Coefficients(
        bool Active,
        float Preamp,
        int ActiveCount,
        int[] ActiveIndex,
        double[] B0,
        double[] B1,
        double[] B2,
        double[] A1,
        double[] A2);

    private readonly int _rate, _channels;
    private readonly double[] _z1, _z2;
    private volatile Coefficients _current;
    private Coefficients? _lastCoeff;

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
        var idx = new int[n];
        double[] b0 = new double[n], b1 = new double[n], b2 = new double[n], a1 = new double[n], a2 = new double[n];
        var active = 0;
        for (var i = 0; i < n; i++)
        {
            // Bands at or above Nyquist, and flat bands, pass straight through.
            if (Frequencies[i] >= _rate * 0.49 || Math.Abs(gains[i]) < 0.01) continue;
            var a = Math.Pow(10, gains[i] / 40);
            var w = 2 * Math.PI * Frequencies[i] / _rate;
            var alpha = Math.Sin(w) / (2 * Q);
            var a0 = 1 + alpha / a;
            idx[active] = i;
            b0[active] = (1 + alpha * a) / a0;
            b1[active] = -2 * Math.Cos(w) / a0;
            b2[active] = (1 - alpha * a) / a0;
            a1[active] = b1[active];
            a2[active] = (1 - alpha / a) / a0;
            active++;
        }
        return new Coefficients(enabled, (float)Math.Pow(10, preampDb / 20), active, idx, b0, b1, b2, a1, a2);
    }

    public void Process(Span<float> samples)
    {
        var c = _current;
        if (!c.Active || samples.IsEmpty) return;
        var bands = Frequencies.Length;
        var active = c.ActiveCount;
        if (!ReferenceEquals(_lastCoeff, c))
        {
            for (var ch = 0; ch < _channels; ch++)
            {
                var chBase = ch * bands;
                for (var b = 0; b < bands; b++)
                {
                    var used = false;
                    for (var k = 0; k < active; k++)
                    {
                        if (c.ActiveIndex[k] == b) { used = true; break; }
                    }
                    if (!used) { _z1[chBase + b] = 0; _z2[chBase + b] = 0; }
                }
            }
            _lastCoeff = c;
        }
        var preamp = c.Preamp;
        if (active == 0)
        {
            if (preamp == 1f) return;
            for (var i = 0; i < samples.Length; i++) samples[i] *= preamp;
            return;
        }
        if (_channels == 2)
        {
            const int Chunk = 128;
            Span<double> xl = stackalloc double[Chunk];
            Span<double> xr = stackalloc double[Chunk];
            var frames = samples.Length >> 1;
            var offset = 0;
            while (offset < frames)
            {
                var count = Math.Min(Chunk, frames - offset);
                var sBase = offset << 1;
                for (var i = 0; i < count; i++)
                {
                    xl[i] = samples[sBase + (i << 1)] * preamp;
                    xr[i] = samples[sBase + (i << 1) + 1] * preamp;
                }
                for (var b = 0; b < active; b++)
                {
                    var b0 = c.B0[b]; var b1 = c.B1[b]; var b2 = c.B2[b];
                    var a1 = c.A1[b]; var a2 = c.A2[b];
                    var sl = c.ActiveIndex[b];
                    var sr = bands + sl;
                    var z1l = _z1[sl]; var z2l = _z2[sl];
                    var z1r = _z1[sr]; var z2r = _z2[sr];
                    for (var i = 0; i < count; i++)
                    {
                        var x = xl[i];
                        var y = b0 * x + z1l;
                        z1l = b1 * x - a1 * y + z2l;
                        z2l = b2 * x - a2 * y;
                        xl[i] = y;

                        var rx = xr[i];
                        var ry = b0 * rx + z1r;
                        z1r = b1 * rx - a1 * ry + z2r;
                        z2r = b2 * rx - a2 * ry;
                        xr[i] = ry;
                    }
                    _z1[sl] = z1l; _z2[sl] = z2l;
                    _z1[sr] = z1r; _z2[sr] = z2r;
                }
                for (var i = 0; i < count; i++)
                {
                    samples[sBase + (i << 1)] = (float)xl[i];
                    samples[sBase + (i << 1) + 1] = (float)xr[i];
                }
                offset += count;
            }
            return;
        }
        for (var i = 0; i < samples.Length; i++)
        {
            var chBase = (i % _channels) * bands;
            double x = samples[i] * preamp;
            for (var b = 0; b < active; b++)
            {
                var s = chBase + c.ActiveIndex[b];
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
    private sealed record State(bool Active, float Preamp, int Count, double[] B0, double[] B1, double[] B2, double[] A1, double[] A2);

    private readonly int _rate, _channels;
    private double[] _z1 = [], _z2 = [];
    private volatile State _current = new(false, 1f, 0, [], [], [], [], []);

    public ParametricEqualizer(int sampleRate, int channels) => (_rate, _channels) = (sampleRate, channels);

    public void Set(bool enabled, double preampDb, IReadOnlyList<ParametricBand> bands)
    {
        var cap = bands.Count;
        double[] b0a = new double[cap], b1a = new double[cap], b2a = new double[cap], a1a = new double[cap], a2a = new double[cap];
        var n = 0;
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
            b0a[n] = b0 / a0;
            b1a[n] = b1 / a0;
            b2a[n] = b2 / a0;
            a1a[n] = a1 / a0;
            a2a[n] = a2 / a0;
            n++;
        }
        _current = new State(enabled && n > 0, (float)Math.Pow(10, preampDb / 20.0), n, b0a, b1a, b2a, a1a, a2a);
    }

    public void Process(Span<float> samples)
    {
        var st = _current;
        if (!st.Active || samples.IsEmpty) return;
        var count = st.Count;
        if (_z1.Length != count * _channels)
        {
            _z1 = new double[count * _channels];
            _z2 = new double[count * _channels];
        }
        var preamp = st.Preamp;
        if (_channels == 2)
        {
            const int Chunk = 128;
            Span<double> xl = stackalloc double[Chunk];
            Span<double> xr = stackalloc double[Chunk];
            var frames = samples.Length >> 1;
            var offset = 0;
            while (offset < frames)
            {
                var n = Math.Min(Chunk, frames - offset);
                var sBase = offset << 1;
                for (var i = 0; i < n; i++)
                {
                    xl[i] = samples[sBase + (i << 1)] * preamp;
                    xr[i] = samples[sBase + (i << 1) + 1] * preamp;
                }
                for (var f = 0; f < count; f++)
                {
                    var b0 = st.B0[f]; var b1 = st.B1[f]; var b2 = st.B2[f];
                    var a1 = st.A1[f]; var a2 = st.A2[f];
                    var sr = count + f;
                    var z1l = _z1[f]; var z2l = _z2[f];
                    var z1r = _z1[sr]; var z2r = _z2[sr];
                    for (var i = 0; i < n; i++)
                    {
                        var x = xl[i];
                        var y = b0 * x + z1l;
                        z1l = b1 * x - a1 * y + z2l;
                        z2l = b2 * x - a2 * y;
                        xl[i] = y;

                        var rx = xr[i];
                        var ry = b0 * rx + z1r;
                        z1r = b1 * rx - a1 * ry + z2r;
                        z2r = b2 * rx - a2 * ry;
                        xr[i] = ry;
                    }
                    _z1[f] = z1l; _z2[f] = z2l;
                    _z1[sr] = z1r; _z2[sr] = z2r;
                }
                for (var i = 0; i < n; i++)
                {
                    samples[sBase + (i << 1)] = (float)xl[i];
                    samples[sBase + (i << 1) + 1] = (float)xr[i];
                }
                offset += n;
            }
            return;
        }
        for (var i = 0; i < samples.Length; i++)
        {
            var ch = i % _channels;
            double x = samples[i] * preamp;
            for (var f = 0; f < count; f++)
            {
                var s = ch * count + f;
                var y = st.B0[f] * x + _z1[s];
                _z1[s] = st.B1[f] * x - st.A1[f] * y + _z2[s];
                _z2[s] = st.B2[f] * x - st.A2[f] * y;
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
        var gain = _gain;
        var release = _release;
        if (channels == 2)
        {
            var limit = samples.Length - 1;
            for (var i = 0; i < limit; i += 2)
            {
                var l = samples[i];
                var r = samples[i + 1];
                var peak = Math.Max(Math.Abs(l), Math.Abs(r));
                gain = 1f - (1f - gain) * release;
                if (peak * gain > Ceiling) gain = Ceiling / peak;
                if (gain >= 0.99999f) continue;
                samples[i] = l * gain;
                samples[i + 1] = r * gain;
            }
            _gain = gain;
            return;
        }
        for (var i = 0; i + channels <= samples.Length; i += channels)
        {
            var peak = 0f;
            for (var c = 0; c < channels; c++) peak = Math.Max(peak, Math.Abs(samples[i + c]));
            gain = 1 - (1 - gain) * release;
            if (peak * gain > Ceiling) gain = Ceiling / peak;
            if (gain >= 0.99999f) continue;
            for (var c = 0; c < channels; c++) samples[i + c] *= gain;
        }
        _gain = gain;
    }
}

/// <summary>Auto takes the album's gain while an album is played in its order, and the song's otherwise.</summary>
public enum ReplayGainMode { Off, Track, Album, Auto }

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
        var clamped = Math.Clamp(speed, 0.25, 4.0); // half to double speed, with the pitch an octave off either way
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

    private static void AppendSpan(List<float> output, ReadOnlySpan<float> src)
    {
        if (src.IsEmpty) return;
        var start = output.Count;
        System.Runtime.InteropServices.CollectionsMarshal.SetCount(output, start + src.Length);
        src.CopyTo(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(output).Slice(start, src.Length));
    }

    public void Process(ReadOnlySpan<float> samples, List<float> output)
    {
        if (IsBypass)
        {
            AppendSpan(output, samples);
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
            AppendSpan(output, _prevTail);
        else if (_inputFrames > 0)
            AppendSpan(output, _input.AsSpan(0, _inputFrames * _channels));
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
            AppendSpan(output, _input.AsSpan(0, _overlap * _channels));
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
            var outStart = output.Count;
            var blockSamples = _overlap * _channels;
            System.Runtime.InteropServices.CollectionsMarshal.SetCount(output, outStart + blockSamples);
            var outSpan = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(output).Slice(outStart, blockSamples);
            if (_channels == 2)
            {
                for (var i = 0; i < _overlap; i++)
                {
                    var wUp = _hann[i];
                    var wDown = 1f - wUp;
                    var k = i << 1;
                    outSpan[k] = _prevTail[k] * wDown + _input[baseIdx + k] * wUp;
                    outSpan[k + 1] = _prevTail[k + 1] * wDown + _input[baseIdx + k + 1] * wUp;
                }
            }
            else
            {
                for (var i = 0; i < _overlap; i++)
                {
                    var wUp = _hann[i];
                    var wDown = 1f - wUp;
                    for (var c = 0; c < _channels; c++)
                    {
                        var k = i * _channels + c;
                        outSpan[k] = _prevTail[k] * wDown + _input[baseIdx + k] * wUp;
                    }
                }
            }
            Array.Copy(_input, (best + _overlap) * _channels, _prevTail, 0, _overlap * _channels);
            _nextPos += _overlap * _speed;

            var drop = Math.Min((int)Math.Floor(_nextPos) - _search - 1, _inputFrames); // at high speeds the next place may not have come in yet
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
        if (_channels == 2)
        {
            for (var pos = lo; pos <= hi; pos += 2)
            {
                double corr = 0, norm = 1e-9;
                var baseIdx = pos << 1;
                for (var i = 0; i < _overlap; i += 2)
                {
                    var k = i << 1;
                    var al = _prevTail[k]; var ar = _prevTail[k + 1];
                    var bl = _input[baseIdx + k]; var br = _input[baseIdx + k + 1];
                    corr += al * bl + ar * br;
                    norm += bl * bl + br * br;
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
