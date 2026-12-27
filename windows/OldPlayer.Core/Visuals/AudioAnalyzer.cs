namespace OldPlayer.Core.Visuals;

/// <summary>
/// Turns the audio being heard into what the shaders read: the same 1024-point waveform and spectrum pair that
/// Windows Media Player handed its visualisations, plus bars with falling peaks and a beat pulse.
/// </summary>
public sealed class AudioAnalyzer
{
    public const int Points = 1024;
    private const int FftSize = Points * 2;
    public const int MaxBars = 128;

    private readonly float[] _left = new float[FftSize], _right = new float[FftSize];
    private readonly double[] _re = new double[FftSize], _im = new double[FftSize];
    private readonly float[] _window = new float[FftSize];
    private readonly double[] _turnRe = new double[FftSize / 2], _turnIm = new double[FftSize / 2];
    private readonly double[] _freqLift = new double[Points];
    private readonly int[] _bitRevA, _bitRevB;
    private readonly float[] _specL = new float[Points], _specR = new float[Points];
    private readonly float[] _level = new float[MaxBars], _peak = new float[MaxBars], _peakSpeed = new float[MaxBars];
    private readonly float[] _softL = new float[Points], _softR = new float[Points], _work = new float[Points + 64], _copy = new float[Points + 64];
    private readonly int[] _barLo = new int[MaxBars], _barHi = new int[MaxBars], _barIdx = new int[MaxBars];
    private readonly float[] _barFrac = new float[MaxBars];
    private readonly bool[] _barInterp = new bool[MaxBars];
    private int _cachedRate, _cachedBars;
    private float _bassAverage;
    private double _sinceBeat;

    /// <summary>RGBA float texture, 1024 x 2; layout described in shared/shaders/common.glsl.</summary>
    public float[] Texture { get; } = new float[Points * 2 * 4];
    public float Bass { get; private set; }
    public float Mid { get; private set; }
    public float Treble { get; private set; }
    public float Level { get; private set; }
    public float Beat { get; private set; }
    /// <summary>Nothing has moved for a while, so the renderer may stop drawing.</summary>
    public bool Idle { get; private set; }
    private double _silence;

    public AudioAnalyzer()
    {
        for (var i = 0; i < FftSize; i++) _window[i] = 0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / (FftSize - 1));
        for (var i = 0; i < FftSize / 2; i++)
        {
            var angle = -2 * Math.PI * i / FftSize;
            _turnRe[i] = Math.Cos(angle);
            _turnIm[i] = Math.Sin(angle);
        }
        for (var k = 0; k < Points; k++) _freqLift[k] = 6.0 * Math.Log10(1 + k / 24.0) + 72.0;
        var aList = new List<int>(FftSize / 2);
        var bList = new List<int>(FftSize / 2);
        for (int i = 1, j = 0; i < FftSize; i++)
        {
            var bit = FftSize >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { aList.Add(i); bList.Add(j); }
        }
        _bitRevA = [.. aList];
        _bitRevB = [.. bList];
    }

    public delegate bool SnapshotSource(Span<float> left, Span<float> right);

    public void Update(SnapshotSource source, int sampleRate, int bars, double dt)
    {
        dt = Math.Clamp(dt, 0.001, 0.1);
        bars = Math.Clamp(bars, 8, MaxBars);
        if (!source(_left, _right))
        {
            Array.Clear(_left);
            Array.Clear(_right);
        }

        // One complex FFT handles both channels: left in the real part, right in the imaginary part.
        for (var i = 0; i < FftSize; i++) { var w = _window[i]; _re[i] = _left[i] * w; _im[i] = _right[i] * w; }
        Fft(_re, _im);
        var keep = (float)Math.Exp(-dt * 14);
        for (var k = 1; k < Points; k++)
        {
            var n = FftSize - k;
            double lr = (_re[k] + _re[n]) * 0.5, li = (_im[k] - _im[n]) * 0.5;
            double rr = (_im[k] + _im[n]) * 0.5, ri = (_re[n] - _re[k]) * 0.5;
            var sl = Scale(lr, li, k);
            var sr = Scale(rr, ri, k);
            var pl = _specL[k] * keep;
            var pr = _specR[k] * keep;
            _specL[k] = sl > pl ? sl : pl;
            _specR[k] = sr > pr ? sr : pr;
        }

        UpdateBars(sampleRate, bars, dt);
        UpdateBands(sampleRate, dt);
        FillTexture(bars, dt);

        var silent = Level < 0.002f && _peak.AsSpan(0, bars).IndexOfAnyInRange(0.004f, 2f) < 0;
        _silence = silent ? _silence + dt : 0;
        Idle = _silence > 4; // long enough for every trail to fade out
    }

    /// <summary>Maps -72..0 dB to 0..1, lifting highs a little because music falls off with frequency.</summary>
    private float Scale(double re, double im, int k)
    {
        const double invNorm = 1.0 / (FftSize / 4.0);
        var magnitude = Math.Sqrt(re * re + im * im) * invNorm;
        var v = (20.0 * Math.Log10(magnitude + 1e-9) + _freqLift[k]) * (1.0 / 72.0);
        return v <= 0 ? 0 : v >= 1 ? 1 : (float)v;
    }

    private void EnsureBarMap(int rate, int bars)
    {
        if (rate == _cachedRate && bars == _cachedBars) return;
        _cachedRate = rate;
        _cachedBars = bars;
        const double low = 40;
        var ratio = Math.Min(16000, rate * 0.45) / low;
        var scale = (double)FftSize / rate;
        for (var b = 0; b < bars; b++)
        {
            var from = low * Math.Pow(ratio, b / (double)bars) * scale;
            var to = low * Math.Pow(ratio, (b + 1) / (double)bars) * scale;
            if (to - from < 1.5)
            {
                var c = Math.Clamp((from + to) * 0.5, 1, Points - 2);
                var idx = (int)c;
                _barInterp[b] = true;
                _barIdx[b] = idx;
                _barFrac[b] = (float)(c - idx);
            }
            else
            {
                _barInterp[b] = false;
                _barLo[b] = Math.Max(1, (int)from);
                _barHi[b] = Math.Min(Points - 1, (int)to);
            }
        }
    }

    private void UpdateBars(int rate, int bars, double dt)
    {
        EnsureBarMap(rate, bars);
        var fall = (float)(dt * 1.9);
        var accel = (float)(dt * 1.6);
        var fdt = (float)dt;
        for (var b = 0; b < bars; b++)
        {
            float v = 0;
            if (_barInterp[b])
            {
                // Bass bars are narrower than one FFT bin, so interpolate instead of repeating a value.
                var i = _barIdx[b];
                var f = _barFrac[b];
                v = Both(i) * (1 - f) + Both(i + 1) * f;
            }
            else
            {
                var lo = _barLo[b];
                var hi = _barHi[b];
                for (var k = lo; k <= hi; k++)
                {
                    var bk = Both(k);
                    if (bk > v) v = bk;
                }
            }
            v = Math.Clamp((v - 0.18f) / 0.78f, 0, 1);
            v *= v * (3 - 2 * v) * 0.35f + 0.65f;

            _level[b] = v > _level[b] ? v : Math.Max(v, _level[b] - fall);
            if (_level[b] >= _peak[b]) (_peak[b], _peakSpeed[b]) = (_level[b], -0.25f); // short hang before falling
            else
            {
                _peakSpeed[b] += accel;
                _peak[b] = Math.Max(0, _peak[b] - Math.Max(0, _peakSpeed[b]) * fdt);
            }
        }

        float Both(int k) => Math.Max(_specL[k], _specR[k]);
    }

    private void UpdateBands(int rate, double dt)
    {
        var ease = 1 - (float)Math.Exp(-dt * 18);
        var bass = Average(30, 150);
        Bass += (bass - Bass) * ease;
        Mid += (Average(300, 2500) - Mid) * ease;
        Treble += (Average(4000, 12000) - Treble) * ease;
        double sum = 0;
        for (var i = FftSize - Points; i < FftSize; i++) sum += _left[i] * _left[i] + _right[i] * _right[i];
        Level += (Math.Clamp((float)Math.Sqrt(sum / (2 * Points)) * 2.6f, 0, 1) - Level) * ease;

        // A beat is bass energy clearly above its own recent average.
        _sinceBeat += dt;
        Beat *= (float)Math.Exp(-dt * 5);
        if (bass > 0.35f && bass > _bassAverage * 1.12f && _sinceBeat > 0.22) (Beat, _sinceBeat) = (1, 0);
        _bassAverage += (bass - _bassAverage) * (1 - (float)Math.Exp(-dt * 1.6));

        float Average(double from, double to)
        {
            int a = Math.Max(1, (int)(from * FftSize / rate)), b = Math.Min(Points - 1, Math.Max(a, (int)(to * FftSize / rate)));
            float total = 0;
            for (var k = a; k <= b; k++) total += (_specL[k] + _specR[k]) * 0.5f;
            return total / (b - a + 1);
        }
    }

    /// <summary>
    /// Raw samples make a drawn curve look like fur. This keeps only the slow shape, evens out loud and quiet songs,
    /// and eases from frame to frame so neighbouring trails run parallel.
    /// </summary>
    private void Soften(float[] source, int start, float[] target, float ease)
    {
        const int half = 16;
        const float invWindow = 1f / (half * 2);
        for (var i = 0; i < _work.Length; i++) _work[i] = source[Math.Clamp(start - 32 + i, 0, FftSize - 1)];
        for (var pass = 0; pass < 2; pass++)
        {
            _work.CopyTo(_copy, 0);
            float sum = 0;
            for (var i = 0; i < half * 2; i++) sum += _copy[i];
            for (var i = half; i < _work.Length - half; i++)
            {
                _work[i] = sum * invWindow;
                sum += _copy[i + half] - _copy[i - half];
            }
        }
        for (var i = 0; i < Points; i++) target[i] += (MathF.Tanh(_work[i + 32] * 1.8f) - target[i]) * ease;
    }

    private void FillTexture(int bars, double dt)
    {
        // Start the waveform at a rising zero crossing so a steady tone stands still, as on a real oscilloscope.
        var start = FftSize - Points;
        for (var i = FftSize - Points; i > FftSize - Points - 700; i--)
            if (_left[i - 1] + _right[i - 1] < 0 && _left[i] + _right[i] >= 0) { start = i; break; }

        var ease = 1 - (float)Math.Exp(-dt * 16);
        Soften(_left, start, _softL, ease);
        Soften(_right, start, _softR, ease);
        var row = Points * 4;
        for (var i = 0; i < Points; i++)
        {
            Texture[i * 4] = Math.Clamp(_left[start + i], -1, 1);
            Texture[i * 4 + 1] = Math.Clamp(_right[start + i], -1, 1);
            Texture[i * 4 + 2] = _specL[i];
            Texture[i * 4 + 3] = _specR[i];
            var b = i * bars / Points;
            Texture[row + i * 4] = _level[b];
            Texture[row + i * 4 + 1] = _peak[b];
            Texture[row + i * 4 + 2] = _softL[i];
            Texture[row + i * 4 + 3] = _softR[i];
        }
    }

    private void Fft(double[] re, double[] im)
    {
        var n = re.Length;
        var aList = _bitRevA;
        var bList = _bitRevB;
        for (var i = 0; i < aList.Length; i++)
        {
            int x = aList[i], y = bList[i];
            (re[x], re[y], im[x], im[y]) = (re[y], re[x], im[y], im[x]);
        }
        for (var len = 2; len <= n; len <<= 1)
        {
            var half = len >> 1;
            var skip = n / len;
            for (var i = 0; i < n; i += len)
            {
                for (var k = 0; k < half; k++)
                {
                    int a = i + k, b = a + half;
                    var tw = k * skip;
                    double cr = _turnRe[tw], ci = _turnIm[tw];
                    double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
            }
        }
    }
}
