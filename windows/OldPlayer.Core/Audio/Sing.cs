using System.Diagnostics;

namespace OldPlayer.Core.Audio;

/// <summary>Preparing: on, but the voice is not separated yet. TooSlow: this machine cannot keep up, so singing went off again.</summary>
public enum SingState { Off, Preparing, On, TooSlow, Failed }

/// <summary>What the ring buffer of the engine holds; frame numbers are absolute. A new epoch means a new start.</summary>
internal readonly record struct RingState(int Epoch, long Read, long Written, bool Drained);

/// <summary>
/// Runs <see cref="VoiceSeparator"/> along the ring buffer, ahead of what is being heard, and keeps the voice in a second ring
/// in which every frame has the same number as in the first. The device callback then plays mix - (1 - gain) * voice. So the
/// volume of the voice acts at once, and with the voice at 100 % the music is untouched, bit for bit.
/// </summary>
internal sealed class SingStage(Lock ringLock, Func<RingState> state, Action<long, Span<float>> copyMix)
{
    // Of the 64 frames looked at, 32 are used; what lies before and after them helps the network to judge.
    private const int Keep = 32, Before = 20, After = 12, LeastKeep = 8, LeastAfter = 4;
    private const double FadeSeconds = 0.06;

    private readonly AutoResetEvent _wake = new(false);
    private Thread? _thread;
    private volatile bool _wanted;
    private float _level = 1;

    // Guarded by ringLock.
    private float[] _voice = [];
    private int _rate, _capacity, _epoch;
    private long _from, _to;           // frames [from, to) of the voice are there

    // Used by the device callback only.
    private float[] _heard = [];
    private float _gain = 1;
    private int _holdEpoch = -1;
    private long _holdSince;

    public SingState State { get; private set; }
    public event Action<SingState>? StateChanged;

    /// <summary>The voice is wanted at another volume than its own, or was a moment ago.</summary>
    public bool Wanted => _wanted;

    public void Set(bool on, float level)
    {
        Volatile.Write(ref _level, Math.Clamp(level, 0f, 1f));
        if (on == _wanted) return;
        _wanted = on;
        if (!on) { Report(SingState.Off); _wake.Set(); return; }
        Report(SingState.Preparing);
        Start();
    }

    /// <summary>Tells the format of the ring; call whenever it changes, with nothing playing.</summary>
    public void Configure(int sampleRate, int capacityFrames)
    {
        lock (ringLock) (_rate, _capacity, _from, _to) = (sampleRate, capacityFrames, 0, 0);
        if (_wanted) Start();
    }

    public void Wake() => _wake.Set();

    private void Start()
    {
        lock (_wake)
        {
            if (_thread is { IsAlive: true } || _rate == 0) { _wake.Set(); return; }
            _thread = new Thread(Work) { IsBackground = true, Name = "voice", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }
    }

    private void Report(SingState s)
    {
        if (State == s) return;
        State = s;
        ThreadPool.QueueUserWorkItem(_ => StateChanged?.Invoke(s));
    }

    private void Work()
    {
        try
        {
            var net = new VoiceNet();
            VoiceSeparator? cutter = null;
            float[] mix = [], voice = [];
            int rate = 0, epoch = -1, slow = 0;
            long next = 0;                      // the frame to go on with
            var going = false;
            double cost = 0.12;                 // seconds for one look
            var waiting = Stopwatch.StartNew();
            var off = 0L;
            while (true)
            {
                if (!_wanted)
                {
                    // Leaves the music a moment to come back before the voice is gone, then frees 80 MB.
                    if (off == 0) off = Environment.TickCount64;
                    if (Environment.TickCount64 - off > 1500)
                        lock (_wake)
                        {
                            if (_wanted) { off = 0; continue; }
                            _thread = null;
                            lock (ringLock) (_from, _to, _voice) = (0, 0, []);
                            return;
                        }
                }
                else off = 0;

                RingState s;
                lock (ringLock)
                {
                    s = state();
                    if (rate != _rate)
                    {
                        (rate, cutter) = (_rate, new VoiceSeparator(net, _rate));
                        (mix, voice) = (new float[cutter.Span * 2], new float[(VoiceSeparator.Frames + 1) * cutter.Hop * 2]);
                        epoch = -1;
                    }
                    if (_voice.Length != _capacity * 2) (_voice, _from, _to) = (new float[_capacity * 2], 0, 0);
                    if (epoch != s.Epoch || _epoch != s.Epoch) (epoch, _epoch, _from, _to, going) = (s.Epoch, s.Epoch, 0, 0, false);
                }
                int hop = cutter!.Hop, window = cutter.Window;
                if (going && next * hop <= s.Read && s.Written > s.Read) going = false; // fell behind what is heard
                if (!going)
                {
                    // Aim at what will be heard once this look is done. The first three hops come out incomplete.
                    var at = s.Read == 0 ? 0 : Math.Min(s.Written, s.Read + (long)(cost * rate));
                    next = at / hop - 3;
                    cutter.Reset();
                }

                var last = s.Drained ? next + VoiceSeparator.Frames : (s.Written - window) / hop; // newest complete frame
                var urgent = going ? next * hop - s.Read < rate * 0.35 : waiting.ElapsedMilliseconds > 200;
                long start;
                int count;
                if (s.Drained && next * hop >= s.Written || s.Written == 0) count = 0;
                else if (last >= next + Keep + After - 1) count = Keep;
                else count = urgent ? (int)(last - LeastAfter - next + 1) : 0;
                if (count < (s.Drained ? 1 : LeastKeep))
                {
                    if (s.Written == 0) waiting.Restart();
                    _wake.WaitOne(10);
                    continue;
                }
                count = Math.Min(count, VoiceSeparator.Frames - LeastAfter);
                start = count == Keep && last >= next + Keep + After - 1 ? next - Before : Math.Min(next, last - VoiceSeparator.Frames + 1);

                lock (ringLock)
                {
                    if (state().Epoch != epoch) continue;
                    copyMix(start * hop, mix);
                }
                var watch = Stopwatch.GetTimestamp();
                cutter.Run(mix, (int)(next - start), count, voice);
                cost = Stopwatch.GetElapsedTime(watch).TotalSeconds;

                lock (ringLock)
                {
                    if (state().Epoch != epoch) continue;
                    if (!going) _from = Math.Max(0, (next + 3) * hop);
                    for (var i = 0; i < count * hop; i++)
                    {
                        var at = next * hop + i;
                        if (at < 0) continue;
                        var to = (int)(at % _capacity) * 2;
                        (_voice[to], _voice[to + 1]) = (voice[2 * i], voice[2 * i + 1]);
                    }
                    next += count;
                    _to = next * hop;
                    going = true;
                }
                waiting.Restart();
                if (_wanted) Report(SingState.On);
                slow = count >= Keep && cost > 0.9 * count * hop / rate ? slow + 1 : 0;
                if (slow >= 6)
                {
                    _wanted = false;
                    Report(SingState.TooSlow);
                }
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or OutOfMemoryException)
        {
            ErrorLog.Write("sing", e.Message, e);
            _wanted = false;
            lock (_wake) _thread = null;
            Report(SingState.Failed);
        }
    }

    // ---- device callback -----------------------------------------------------------------------

    /// <summary>At the very start, waits a moment for the voice so that a song does not begin with a burst of it. Under ringLock.</summary>
    public bool Hold(in RingState s)
    {
        if (!_wanted || s.Read != 0 || Volatile.Read(ref _level) >= 0.999f || s.Drained && s.Written == 0) return false;
        if (_epoch == s.Epoch && _to > _rate / 10) return false;
        if (_holdEpoch != s.Epoch) (_holdEpoch, _holdSince) = (s.Epoch, Environment.TickCount64);
        if (Environment.TickCount64 - _holdSince > 900) return false;
        _gain = GainFor(Volatile.Read(ref _level)); // begin with the voice where it should be
        return true;
    }

    /// <summary>Takes the voice for what is about to be heard. Under ringLock. Returns which of the frames have one.</summary>
    public (int From, int To) Take(in RingState s, int frames)
    {
        if (_voice.Length == 0 || _epoch != s.Epoch || !_wanted && _gain >= 1) return (0, 0);
        int from = (int)Math.Clamp(_from - s.Read, 0, frames), to = (int)Math.Clamp(_to - s.Read, 0, frames);
        if (to <= from) return (0, 0);
        if (_heard.Length < frames * 2) _heard = new float[frames * 2];
        var at = (int)((s.Read + from) % _capacity) * 2;
        var count = (to - from) * 2;
        var head = Math.Min(count, _voice.Length - at);
        _voice.AsSpan(at, head).CopyTo(_heard.AsSpan(from * 2));
        _voice.AsSpan(0, count - head).CopyTo(_heard.AsSpan(from * 2 + head));
        // The voice has to be back at its own volume before it runs out.
        _left = s.Drained && _to >= s.Written ? long.MaxValue : _to - s.Read;
        return (from, to);
    }
    private long _left;

    /// <summary>Louder and softer as the ear hears it, like the volume control.</summary>
    private static float GainFor(float level) => level >= 0.999f ? 1 : level * level;

    public void Mix(Span<float> audio, int from, int to)
    {
        var target = _wanted ? GainFor(Volatile.Read(ref _level)) : 1;
        var fade = (long)(FadeSeconds * _rate);
        var step = 1f / fade;
        if (to <= from) { _gain = Math.Min(1, _gain + step * audio.Length / 2); return; }
        for (var f = from; f < to; f++)
        {
            var goal = _left - f <= fade ? 1 : target;
            _gain = _gain < goal ? Math.Min(goal, _gain + step) : Math.Max(goal, _gain - step);
            if (_gain == 1) continue;
            var cut = 1 - _gain;
            audio[2 * f] -= cut * _heard[2 * f];
            audio[2 * f + 1] -= cut * _heard[2 * f + 1];
        }
    }
}
