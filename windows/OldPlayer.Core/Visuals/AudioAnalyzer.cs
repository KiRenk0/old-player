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
    private readonly float[] _specL = new float[Points], _specR = new float[Points];
    private readonly float[] _level = new float[MaxBars], _peak = new float[MaxBars], _peakSpeed = new float[MaxBars];
    private readonly float[] _softL = new float[Points], _softR = new float[Points], _work = new float[Points + 64], _copy = new float[Points + 64];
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
        for (var i = 0; i < FftSize; i++) (_re[i], _im[i]) = (_left[i] * _window[i], _right[i] * _window[i]);
        Fft(_re, _im);
        var keep = (float)Math.Exp(-dt * 14);
        for (var k = 1; k < Points; k++)
        {
            var n = FftSize - k;
            double lr = (_re[k] + _re[n]) / 2, li = (_im[k] - _im[n]) / 2;
            double rr = (_im[k] + _im[n]) / 2, ri = (_re[n] - _re[k]) / 2;
            _specL[k] = Math.Max(Scale(lr, li, k), _specL[k] * keep);
            _specR[k] = Math.Max(Scale(rr, ri, k), _specR[k] * keep);
        }

        UpdateBars(sampleRate, bars, dt);
        UpdateBands(sampleRate, dt);
        FillTexture(bars, dt);

        var silent = Level < 0.002f && _peak.AsSpan(0, bars).IndexOfAnyInRange(0.004f, 2f) < 0;
        _silence = silent ? _silence + dt : 0;
        Idle = _silence > 4; // long enough for every trail to fade out
    }

    /// <summary>Maps -72..0 dB to 0..1, lifting highs a little because music falls off with frequency.</summary>
    private static float Scale(double re, double im, int k)
    {
        var magnitude = Math.Sqrt(re * re + im * im) / (FftSize / 4.0);
        var db = 20 * Math.Log10(magnitude + 1e-9) + 6.0 * Math.Log10(1 + k / 24.0);
        return (float)Math.Clamp((db + 72) / 72, 0, 1);
    }

    private void UpdateBars(int rate, int bars, double dt)
    {
        const double low = 40;
        var high = Math.Min(16000, rate * 0.45);
        for (var b = 0; b < bars; b++)
        {
            var from = low * Math.Pow(high / low, b / (double)bars) * FftSize / rate;
            var to = low * Math.Pow(high / low, (b + 1) / (double)bars) * FftSize / rate;
            float v = 0;
            if (to - from < 1.5)
            {
                // Bass bars are narrower than one FFT bin, so interpolate instead of repeating a value.
                var c = Math.Clamp((from + to) / 2, 1, Points - 2);
                var i = (int)c;
                var f = (float)(c - i);
                v = Both(i) * (1 - f) + Both(i + 1) * f;
            }
            else
                for (var k = Math.Max(1, (int)from); k <= Math.Min(Points - 1, (int)to); k++) v = Math.Max(v, Both(k));
            v = Math.Clamp((v - 0.18f) / 0.78f, 0, 1);
            v *= v * (3 - 2 * v) * 0.35f + 0.65f;

            _level[b] = v > _level[b] ? v : Math.Max(v, _level[b] - (float)(dt * 1.9));
            if (_level[b] >= _peak[b]) (_peak[b], _peakSpeed[b]) = (_level[b], -0.25f); // short hang before falling
            else
            {
                _peakSpeed[b] += (float)(dt * 1.6);
                _peak[b] = Math.Max(0, _peak[b] - Math.Max(0, _peakSpeed[b]) * (float)dt);
            }
        }

        float Both(int k) => Math.Max(_specL[k], _specR[k]);
    }

    private void UpdateBands(int rate, double dt)
    {
        var ease = 1 - (float)Math.Exp(-dt * 18);
        Bass += (Average(30, 150) - Bass) * ease;
        Mid += (Average(300, 2500) - Mid) * ease;
        Treble += (Average(4000, 12000) - Treble) * ease;
        double sum = 0;
        for (var i = FftSize - Points; i < FftSize; i++) sum += _left[i] * _left[i] + _right[i] * _right[i];
        Level += (Math.Clamp((float)Math.Sqrt(sum / (2 * Points)) * 2.6f, 0, 1) - Level) * ease;

        // A beat is bass energy clearly above its own recent average.
        var bass = Average(30, 150);
        _sinceBeat += dt;
        Beat *= (float)Math.Exp(-dt * 5);
        if (bass > 0.35f && bass > _bassAverage * 1.12f && _sinceBeat > 0.22) (Beat, _sinceBeat) = (1, 0);
        _bassAverage += (bass - _bassAverage) * (1 - (float)Math.Exp(-dt * 1.6));

        float Average(double from, double to)
        {
            int a = Math.Max(1, (int)(from * FftSize / rate)), b = Math.Min(Points - 1, Math.Max(a, (int)(to * FftSize / rate)));
            float total = 0;
            for (var k = a; k <= b; k++) total += (_specL[k] + _specR[k]) / 2;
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
        for (var i = 0; i < _work.Length; i++) _work[i] = source[Math.Clamp(start - 32 + i, 0, FftSize - 1)];
        for (var pass = 0; pass < 2; pass++)
        {
            _work.CopyTo(_copy, 0);
            float sum = 0;
            for (var i = 0; i < half * 2; i++) sum += _copy[i];
            for (var i = half; i < _work.Length - half; i++)
            {
                _work[i] = sum / (half * 2);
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

    private static void Fft(double[] re, double[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (re[i], re[j], im[i], im[j]) = (re[j], re[i], im[j], im[i]);
        }
        for (var len = 2; len <= n; len <<= 1)
        {
            var angle = -2 * Math.PI / len;
            double wr = Math.Cos(angle), wi = Math.Sin(angle);
            for (var i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (var k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = a + len / 2;
                    double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                    (re[b], im[b]) = (re[a] - tr, im[a] - ti);
                    re[a] += tr;
                    im[a] += ti;
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr);
                }
            }
        }
    }
}
