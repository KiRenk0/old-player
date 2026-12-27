using System.Numerics;

namespace OldPlayer.Core.Audio;

/// <summary>
/// Turns PCM at 176.4 kHz into DSD64, packed as DoP frames of the same rate: sixteen bits for each sample and a marker above them.
/// A fifth-order noise shaper moves the noise of the single bit above the audible range.
/// </summary>
public sealed class DsdModulator
{
    public const int Rate = 176400;
    private const int Up = 16, Taps = 16, Order = 5;
    /// <summary>Full scale becomes half of the bits, which is the zero level of DSD and keeps the shaper stable.</summary>
    private const double Level = 0.5;

    private static readonly double[][] Phases = Interpolator();
    private static readonly (double[] Error, double[] Past) Shape = NoiseShape();

    private readonly int _channels;
    private readonly double[][] _in, _error, _shaped;
    private readonly int[] _at;
    private bool _odd;

    public DsdModulator(int channels)
    {
        _channels = channels;
        double[][] Lines(int length) => [.. Enumerable.Range(0, channels).Select(_ => new double[length])];
        // The past of the input is kept twice in a row, so that a window of it is always in one piece.
        (_in, _error, _shaped, _at) = (Lines(2 * Taps), Lines(Order), Lines(Order), new int[channels]);
    }

    /// <summary>In place, whole frames. Silence has to pass as well: a DAC that loses the markers falls back to PCM.</summary>
    public void Process(Span<float> x)
    {
        for (var i = 0; i + _channels <= x.Length; i += _channels)
        {
            var marker = _odd ? 0xFA : 0x05;
            _odd = !_odd;
            for (var c = 0; c < _channels; c++)
            {
                var bits = Bits(c, double.IsFinite(x[i + c]) ? Math.Clamp(x[i + c], -1f, 1f) * Level : 0);
                x[i + c] = ((marker << 24 | bits << 8) >> 8) / 8388608f; // sign-extended 24 bits
            }
        }
    }

    private int Bits(int channel, double sample)
    {
        double[] line = _in[channel], error = _error[channel], shaped = _shaped[channel];
        var at = _at[channel] = _at[channel] == 0 ? Taps - 1 : _at[channel] - 1;
        line[at] = line[at + Taps] = sample;
        var (b, a) = Shape;
        double e0 = error[0], e1 = error[1], e2 = error[2], e3 = error[3], e4 = error[4], w0 = shaped[0], w1 = shaped[1], w2 = shaped[2], w3 = shaped[3], w4 = shaped[4];
        var bits = 0;
        for (var p = 0; p < Up; p++)
        {
            var taps = Phases[p];
            var u = 0.0;
            for (var k = 0; k < Taps; k++) u += taps[k] * line[at + k];
            var w = b[0] * e0 + b[1] * e1 + b[2] * e2 + b[3] * e3 + b[4] * e4 - a[0] * w0 - a[1] * w1 - a[2] * w2 - a[3] * w3 - a[4] * w4;
            var y = u + w;
            var one = y >= 0;
            var e = (one ? 1 : -1) - y;
            if (Math.Abs(e) > 8) (e, w, e0, e1, e2, e3, w0, w1, w2, w3) = (0, 0, 0, 0, 0, 0, 0, 0, 0, 0); // it ran away: begin anew
            (e4, e3, e2, e1, e0) = (e3, e2, e1, e0, e);
            (w4, w3, w2, w1, w0) = (w3, w2, w1, w0, w);
            bits = bits << 1 | (one ? 1 : 0);
        }
        (error[0], error[1], error[2], error[3], error[4]) = (e0, e1, e2, e3, e4);
        (shaped[0], shaped[1], shaped[2], shaped[3], shaped[4]) = (w0, w1, w2, w3, w4);
        return bits;
    }

    /// <summary>A windowed sinc cut into sixteen phases, each with a sum of one. The latest sample comes first.</summary>
    private static double[][] Interpolator()
    {
        const double beta = 9;
        static double Bessel(double x) { double sum = 1, term = 1; for (var k = 1; k < 40; k++) { term *= x / (2 * k) * (x / (2 * k)); sum += term; } return sum; }
        var phases = new double[Up][];
        for (var p = 0; p < Up; p++)
        {
            var taps = new double[Taps];
            for (var k = 0; k < Taps; k++)
            {
                var t = k - Taps / 2.0 + (p + 0.5) / Up; // in samples of the input, from the middle of the window
                var edge = 2 * t / Taps;
                taps[k] = Math.Abs(edge) >= 1 ? 0 : (t == 0 ? 1 : Math.Sin(Math.PI * t) / (Math.PI * t)) * Bessel(beta * Math.Sqrt(1 - edge * edge)) / Bessel(beta);
            }
            var total = taps.Sum();
            phases[p] = [.. taps.Select(v => v / total)];
        }
        return phases;
    }

    /// <summary>
    /// The noise passes (1 - 1/z) five times, with two pairs of zeros moved to where they help most below 22 kHz, over the poles of a
    /// Butterworth high-pass whose gain at the top is 1.5. More would be quieter in the audible range, but not stable with one bit.
    /// </summary>
    private static (double[], double[]) NoiseShape()
    {
        static double[] Times(double[] p, params double[] q)
        {
            var r = new double[p.Length + q.Length - 1];
            for (var i = 0; i < p.Length; i++) for (var j = 0; j < q.Length; j++) r[i + j] += p[i] * q[j];
            return r;
        }
        static double[] Poles(double corner)
        {
            var warped = Math.Tan(corner / 2);
            double[] a = [1];
            for (var k = 0; k < Order / 2; k++)
            {
                var s = warped * Complex.FromPolarCoordinates(1, Math.PI * (0.5 + (2 * k + 1) / (2.0 * Order)));
                var z = (1 + s) / (1 - s);
                a = Times(a, 1, -2 * z.Real, z.Real * z.Real + z.Imaginary * z.Imaginary);
            }
            return Times(a, 1, -(1 - warped) / (1 + warped));
        }
        const double band = Math.PI / 64;
        var zeros = Times(Times(Times([1], 1, -1), 1, -2 * Math.Cos(0.5385 * band), 1), 1, -2 * Math.Cos(0.9062 * band), 1);
        static double Top(double[] p) => p.Select((v, i) => i % 2 == 0 ? v : -v).Sum(); // at half the rate of the bits
        double low = 1e-4, high = 1;
        for (var i = 0; i < 80; i++)
        {
            var middle = (low + high) / 2;
            if (Top(zeros) / Top(Poles(middle)) < 1.5) low = middle; else high = middle;
        }
        var poles = Poles(low);
        return ([.. Enumerable.Range(1, Order).Select(k => zeros[k] - poles[k])], poles[1..]);
    }
}
