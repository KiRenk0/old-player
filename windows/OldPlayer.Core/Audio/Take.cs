namespace OldPlayer.Core.Audio;

/// <summary>What the camera picture of Selfie Sing can look like: a colour matrix, three rows of red, green, blue and an offset (0..1).</summary>
public sealed record SelfieEffect(string Id, string Chinese, string English, float[] Matrix)
{
    public static readonly SelfieEffect[] All =
    [
        new("none", "原色", "Original", [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0]),
        new("mono", "黑白", "Mono", [0.35f, 0.69f, 0.13f, -0.08f, 0.35f, 0.69f, 0.13f, -0.08f, 0.35f, 0.69f, 0.13f, -0.08f]),
        new("warm", "暖光", "Warm", [1.12f, 0.04f, 0, 0.02f, 0.02f, 1.02f, 0, 0, 0, 0.02f, 0.84f, 0]),
        new("cool", "冷光", "Cool", [0.86f, 0.02f, 0.04f, 0, 0, 1.0f, 0.04f, 0, 0, 0.04f, 1.14f, 0.02f]),
    ];
}

/// <summary>
/// Lightweight NLMS adaptive acoustic echo canceller for speaker bleed during Selfie Sing recording.
/// Operates directly on the time-aligned playback reference and microphone stereo buffers without allocations.
/// </summary>
public sealed class EchoCanceller
{
    private readonly float[] _weights;
    private readonly float[] _ref;
    private int _pos;
    private readonly float _step;
    private readonly float _eps;
    private readonly float _leakage;
    private float _refEnergy;
    private float _micEnergy;

    public int Taps => _weights.Length;

    public EchoCanceller(int taps = 256, float step = 0.35f, float eps = 1e-4f, float leakage = 0.99995f)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(taps, 8);
        _weights = new float[taps];
        _ref = new float[taps];
        _step = Math.Clamp(step, 0.01f, 1.0f);
        _eps = Math.Max(1e-7f, eps);
        _leakage = Math.Clamp(leakage, 0.99f, 1.0f);
    }

    public void Reset()
    {
        Array.Clear(_weights);
        Array.Clear(_ref);
        _pos = 0;
        _refEnergy = 0;
        _micEnergy = 0;
    }

    /// <summary>Cancels speaker bleed correlated with <paramref name="referenceStereo"/> from <paramref name="voiceStereo"/> in place.</summary>
    public void Process(Span<float> voiceStereo, ReadOnlySpan<float> referenceStereo)
    {
        var frames = Math.Min(voiceStereo.Length, referenceStereo.Length) / 2;
        var n = _weights.Length;
        for (var i = 0; i < frames; i++)
        {
            var x = 0.5f * (referenceStereo[2 * i] + referenceStereo[2 * i + 1]);
            var d = 0.5f * (voiceStereo[2 * i] + voiceStereo[2 * i + 1]);
            _ref[_pos] = x;

            float y = 0, power = 0;
            for (var k = 0; k < n; k++)
            {
                var idx = _pos - k;
                if (idx < 0) idx += n;
                var rk = _ref[idx];
                y += _weights[k] * rk;
                power += rk * rk;
            }
            if (!float.IsFinite(y)) y = 0;
            var e = d - y;

            _refEnergy = 0.995f * _refEnergy + 0.005f * x * x;
            _micEnergy = 0.995f * _micEnergy + 0.005f * d * d;
            if (power > _eps)
            {
                // Soft double-talk attenuation so near-end voice does not destabilize the filter.
                var mu = _micEnergy > 4f * _refEnergy + 1e-5f ? _step * 0.05f : _step;
                var gain = mu * e / (power + _eps);
                for (var k = 0; k < n; k++)
                {
                    var idx = _pos - k;
                    if (idx < 0) idx += n;
                    var w = _weights[k] * _leakage + gain * _ref[idx];
                    _weights[k] = float.IsFinite(w) ? Math.Clamp(w, -2f, 2f) : 0f;
                }
            }

            voiceStereo[2 * i] = Math.Clamp(voiceStereo[2 * i] - y, -1.5f, 1.5f);
            voiceStereo[2 * i + 1] = Math.Clamp(voiceStereo[2 * i + 1] - y, -1.5f, 1.5f);
            if (++_pos >= n) _pos = 0;
        }
    }
}

/// <summary>
/// Puts the song and the voice from the microphone together for a recording. Both come in pieces whenever they do; what goes
/// out follows the clock. Nothing for a while counts as silence, so that both stay in step with the picture.
/// </summary>
public sealed class TakeMixer(int sampleRate)
{
    private const double LateSeconds = 0.35;
    private readonly Lock _lock = new();
    private readonly Limiter _limiter = new(sampleRate, 2);
    private readonly EchoCanceller _aec = new(sampleRate >= 32000 ? 512 : 256);
    private readonly Track _music = new(), _voice = new();
    private float[] _musicBuf = [], _voiceBuf = [];
    private long _out;

    public int SampleRate => sampleRate;
    public float VoiceGain { get; set; } = 1.25f;
    /// <summary>When enabled, cancels playback speaker bleed from the microphone using an NLMS adaptive filter.</summary>
    public bool EchoCancellation { get; set; }

    private sealed class Track
    {
        private float[] _data = new float[1 << 16];
        private int _head, _count; // floats
        public long Total;         // frames that came in, or stand for silence

        public void Add(ReadOnlySpan<float> stereo)
        {
            if (_count + stereo.Length > _data.Length)
            {
                var larger = new float[Math.Max(_data.Length * 2, _count + stereo.Length)];
                for (var i = 0; i < _count; i++) larger[i] = _data[(_head + i) % _data.Length];
                (_data, _head) = (larger, 0);
            }
            for (var i = 0; i < stereo.Length; i++) _data[(_head + _count + i) % _data.Length] = stereo[i];
            _count += stereo.Length;
            Total += stereo.Length / 2;
        }

        public void AddTo(Span<float> stereo, float gain)
        {
            var count = Math.Min(_count, stereo.Length);
            for (var i = 0; i < count; i++) stereo[i] += _data[(_head + i) % _data.Length] * gain;
            _head = (_head + count) % _data.Length;
            _count -= count;
        }

        public void Silence(long frames) { while (frames > 0) { var n = (int)Math.Min(frames, 4096); Add(new float[n * 2]); frames -= n; } }

    }

    /// <summary>The song as it was heard until now, <paramref name="elapsed"/> seconds into the recording.</summary>
    public void AddMusic(ReadOnlySpan<float> stereo, double elapsed) => Add(_music, stereo, elapsed);
    /// <summary>What the microphone took up until now. Pass the time the last of it sounded.</summary>
    public void AddVoice(ReadOnlySpan<float> stereo, double elapsed) => Add(_voice, stereo, elapsed);

    private void Add(Track t, ReadOnlySpan<float> stereo, double elapsed)
    {
        lock (_lock)
        {
            // The first piece, and one after a pause, begins where it was heard.
            var begins = (long)(elapsed * sampleRate) - stereo.Length / 2;
            if (t.Total == 0 && begins < 0)
            {
                var skip = (int)Math.Min(-begins, stereo.Length / 2);
                stereo = stereo[(skip * 2)..];
                begins = 0;
            }
            if (t.Total == 0 || begins - t.Total > LateSeconds * sampleRate) t.Silence(begins - t.Total);
            t.Add(stereo);
        }
    }

    /// <summary>The next piece, once it can be complete: a little after it sounded.</summary>
    public bool Take(Span<float> stereo, double elapsed)
    {
        lock (_lock)
        {
            if ((_out + stereo.Length / 2) > (elapsed - LateSeconds - 0.05) * sampleRate) return false;
            stereo.Clear();
            var end = _out + stereo.Length / 2;
            if (_music.Total < end) _music.Silence(end - _music.Total);
            if (_voice.Total < end) _voice.Silence(end - _voice.Total);
            if (EchoCancellation)
            {
                if (_musicBuf.Length < stereo.Length) { _musicBuf = new float[stereo.Length]; _voiceBuf = new float[stereo.Length]; }
                var m = _musicBuf.AsSpan(0, stereo.Length);
                var v = _voiceBuf.AsSpan(0, stereo.Length);
                m.Clear();
                v.Clear();
                _music.AddTo(m, 1);
                _voice.AddTo(v, 1);
                _aec.Process(v, m);
                for (var i = 0; i < stereo.Length; i++) stereo[i] = m[i] + v[i] * VoiceGain;
            }
            else
            {
                _music.AddTo(stereo, 1);
                _voice.AddTo(stereo, VoiceGain);
            }
            _out = end;
            _limiter.Process(stereo);
            return true;
        }
    }
}
