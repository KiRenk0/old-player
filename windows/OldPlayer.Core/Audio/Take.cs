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
/// Puts the song and the voice from the microphone together for a recording. Both come in pieces whenever they do; what goes
/// out follows the clock. Nothing for a while counts as silence, so that both stay in step with the picture.
/// </summary>
public sealed class TakeMixer(int sampleRate)
{
    private const double LateSeconds = 0.35;
    private readonly Lock _lock = new();
    private readonly Limiter _limiter = new(sampleRate, 2);
    private readonly Track _music = new(), _voice = new();
    private long _out;

    public int SampleRate => sampleRate;
    public float VoiceGain { get; set; } = 1.25f;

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
            foreach (var t in (ReadOnlySpan<Track>)[_music, _voice])
            {
                if (t.Total < end) t.Silence(end - t.Total);
                t.AddTo(stereo, t == _voice ? VoiceGain : 1);
            }
            _out = end;
            _limiter.Process(stereo);
            return true;
        }
    }
}
