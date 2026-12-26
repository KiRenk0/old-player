namespace OldPlayer.Core.Audio;

/// <summary>
/// Cuts the voice out of a piece of music with <see cref="VoiceNet"/>. Works at any sample rate without resampling: window and
/// hop last as long as the network expects (4096 and 1024 at 44.1 kHz) and the spectrum is read on the network's own grid of
/// frequencies, so what is not voice stays exactly as it was. Keep in step with separator.cpp and VoiceSeparator.swift.
/// </summary>
public sealed class VoiceSeparator
{
    public const int Frames = VoiceNet.Frames;
    private const int Bins = VoiceNet.Bins;
    private const double GridHz = 44100.0 / 4096;

    private readonly VoiceNet _net;
    private readonly int _fft, _half;
    private readonly float[] _window, _cos, _sin, _re, _im, _mags = new float[VoiceNet.Size], _mask = new float[VoiceNet.Size];
    private readonly int[] _reversed, _readAt, _writeAt;
    private readonly float[] _readPart, _writePart, _tail;

    /// <summary>Samples from one frame to the next, and samples in a frame.</summary>
    public int Hop { get; }
    public int Window { get; }
    /// <summary>Samples <see cref="Run"/> wants to see.</summary>
    public int Span => (Frames - 1) * Hop + Window;

    public VoiceSeparator(VoiceNet net, int sampleRate)
    {
        _net = net;
        Hop = Math.Max(64, (int)Math.Round(1024.0 * sampleRate / 44100));
        Window = 4 * Hop;
        _fft = 4096;
        while (_fft < Window) _fft *= 2;
        _half = _fft / 2;
        _window = new float[Window];
        for (var i = 0; i < Window; i++) _window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Window));
        (_cos, _sin, _reversed) = (new float[_half], new float[_half], new int[_fft]);
        for (var i = 0; i < _half; i++) (_sin[i], _cos[i]) = ((float)Math.Sin(-2 * Math.PI * i / _fft), (float)Math.Cos(2 * Math.PI * i / _fft));
        for (var i = 1; i < _fft; i++) _reversed[i] = _reversed[i >> 1] >> 1 | ((i & 1) != 0 ? _half : 0);
        (_re, _im, _tail) = (new float[Frames * _fft], new float[Frames * _fft], new float[Window * 2]);

        (_readAt, _readPart) = (new int[Bins], new float[Bins]);
        for (var k = 0; k < Bins; k++)
        {
            var at = k * GridHz * _fft / sampleRate;
            _readAt[k] = at < _half ? (int)at : -1; // the network knows sounds this file cannot hold
            _readPart[k] = (float)(at - Math.Floor(at));
        }
        (_writeAt, _writePart) = (new int[_half + 1], new float[_half + 1]);
        for (var k = 0; k <= _half; k++)
        {
            var at = (double)k * sampleRate / _fft / GridHz;
            _writeAt[k] = at < Bins - 1 ? (int)at : -1; // above 11 kHz: as the top of what the network sees
            _writePart[k] = (float)(at - Math.Floor(at));
        }
    }

    /// <summary>Call before a piece that does not follow on from the last one.</summary>
    public void Reset() => Array.Clear(_tail);

    /// <summary>
    /// <paramref name="mix"/>: <see cref="Span"/> interleaved stereo samples, frame f starting at f * Hop. The voice of
    /// <paramref name="count"/> frames from <paramref name="first"/> on is written; calls must follow on from each other.
    /// Out come count * Hop finished samples, starting where frame <paramref name="first"/> starts. After <see cref="Reset"/>
    /// the first three hops are incomplete.
    /// </summary>
    public void Run(ReadOnlySpan<float> mix, int first, int count, Span<float> voice)
    {
        for (var f = 0; f < Frames; f++)
        {
            // Two real signals fit into one complex transform: left is the real part, right the imaginary one.
            Span<float> re = _re.AsSpan(f * _fft, _fft), im = _im.AsSpan(f * _fft, _fft);
            re.Clear();
            im.Clear();
            var from = mix.Slice(f * Hop * 2, Window * 2);
            for (var i = 0; i < Window; i++) (re[_reversed[i]], im[_reversed[i]]) = (from[2 * i] * _window[i], from[2 * i + 1] * _window[i]);
            Transform(re, im);
            var scale = 4096f / Window;
            Span<float> left = _mags.AsSpan(f * Bins, Bins), right = _mags.AsSpan((Frames + f) * Bins, Bins);
            float lastL = 0, lastR = 0;
            var last = -1;
            for (var k = 0; k < Bins; k++)
            {
                var at = _readAt[k];
                if (at < 0) { left[k] = right[k] = 0; continue; }
                var (l0, r0) = at == last ? (lastL, lastR) : Size(re, im, at);
                var (l1, r1) = Size(re, im, at + 1);
                (last, lastL, lastR) = (at + 1, l1, r1);
                left[k] = (l0 + (l1 - l0) * _readPart[k]) * scale;
                right[k] = (r0 + (r1 - r0) * _readPart[k]) * scale;
            }
        }
        _net.Run(_mags, _mask);

        for (var n = 0; n < count; n++)
        {
            var f = first + n;
            Span<float> re = _re.AsSpan(f * _fft, _fft), im = _im.AsSpan(f * _fft, _fft);
            ReadOnlySpan<float> left = _mask.AsSpan(f * Bins, Bins), right = _mask.AsSpan((Frames + f) * Bins, Bins);
            float topL = 0, topR = 0;
            for (var k = Bins - 64; k < Bins; k++) (topL, topR) = (topL + left[k] / 64, topR + right[k] / 64);
            for (var k = 0; k <= _half; k++)
            {
                var at = _writeAt[k];
                var ml = at < 0 ? topL : left[at] + (left[at + 1] - left[at]) * _writePart[k];
                var mr = at < 0 ? topR : right[at] + (right[at + 1] - right[at]) * _writePart[k];
                var o = _fft - k & _fft - 1;
                // Take the channels apart, scale each, put them together again.
                float sr = (re[k] + re[o]) * 0.5f, si = (im[k] - im[o]) * 0.5f, dr = (re[k] - re[o]) * 0.5f, di = (im[k] + im[o]) * 0.5f;
                (sr, si, dr, di) = (sr * ml, si * ml, dr * mr, di * mr);
                (re[k], im[k], re[o], im[o]) = (sr + dr, si + di, sr - dr, di - si);
            }
            // Backwards is forwards with the parts swapped.
            for (var i = 0; i < _fft; i++) if (_reversed[i] is var j && j > i) (re[i], re[j], im[i], im[j]) = (re[j], re[i], im[j], im[i]);
            Transform(im, re);
            for (var i = 0; i < Window; i++)
            {
                var w = _window[i] / (1.5f * _fft); // four overlapping squared windows add up to 1.5
                _tail[2 * i] += re[i] * w;
                _tail[2 * i + 1] += im[i] * w;
            }
            _tail.AsSpan(0, Hop * 2).CopyTo(voice[(n * Hop * 2)..]);
            _tail.AsSpan(Hop * 2).CopyTo(_tail);
            _tail.AsSpan((Window - Hop) * 2).Clear();
        }
    }

    private (float L, float R) Size(ReadOnlySpan<float> re, ReadOnlySpan<float> im, int k)
    {
        var o = _fft - k & _fft - 1;
        float a = re[k] + re[o], b = im[k] - im[o], c = im[k] + im[o], d = re[o] - re[k];
        return (MathF.Sqrt(a * a + b * b) * 0.5f, MathF.Sqrt(c * c + d * d) * 0.5f);
    }

    /// <summary>Input in bit-reversed order.</summary>
    private void Transform(Span<float> re, Span<float> im)
    {
        for (int size = 1, step = _half; size < _fft; size *= 2, step /= 2)
            for (var start = 0; start < _fft; start += 2 * size)
            {
                Span<float> ar = re.Slice(start, size), ai = im.Slice(start, size), br = re.Slice(start + size, size), bi = im.Slice(start + size, size);
                for (int i = 0, t = 0; i < ar.Length; i++, t += step)
                {
                    float c = _cos[t], s = _sin[t], x = br[i] * c - bi[i] * s, y = br[i] * s + bi[i] * c;
                    (br[i], bi[i], ar[i], ai[i]) = (ar[i] - x, ai[i] - y, ar[i] + x, ai[i] + y);
                }
            }
    }
}
