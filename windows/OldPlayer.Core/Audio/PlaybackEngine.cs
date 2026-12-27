using System.Diagnostics;

namespace OldPlayer.Core.Audio;

public enum PlaybackState { Stopped, Playing, Paused }

/// <summary>One thing to play. Start/End cut a CUE track out of a longer file.</summary>
public sealed record PlayItem(
    object Tag, Func<bool, FFmpegDecoder> Open, TimeSpan Start = default, TimeSpan? End = null, ReplayGain Gain = default)
{
    /// <summary>Whether it continues the item given, as the next song of an album does. A smart crossfade leaves such a join alone.</summary>
    public Func<PlayItem, bool>? Follows { get; init; }
    /// <summary>Whether it stands among songs of its album; see <see cref="ReplayGainMode.Auto"/>.</summary>
    public bool InAlbum { get; init; }
    /// <summary>Where to begin when it comes after another one, for songs that remember their place.</summary>
    public TimeSpan From { get; init; }
    /// <summary>Lets <see cref="SmartMix"/> join it to its neighbours; null where reading a file twice costs too much.</summary>
    public MixInfo? Mix { get; init; }
}

public sealed record EngineSettings
{
    public OutputKind Output { get; init; } = OutputKind.WasapiShared;
    public string? DeviceId { get; init; }
    public int LatencyMs { get; init; } = 100;
    /// <summary>Skips EQ, limiter, ReplayGain and software volume. Only meaningful for exclusive outputs.</summary>
    public bool BitPerfect { get; init; }
    public bool Dop { get; init; }
    /// <summary>Turns everything into DSD64, after the effects, and sends it as DoP. For exclusive outputs that are not bit-perfect.</summary>
    public bool PcmToDsd { get; init; }
    public bool MakesDsd => PcmToDsd && !BitPerfect && Output != OutputKind.WasapiShared;
    public double CrossfadeSeconds { get; init; }
    /// <summary>Joins songs by beat, key and voice instead of a plain crossfade, see <see cref="Audio.SmartMix"/>.</summary>
    public bool SmartMix { get; init; }
    public ReplayGainMode ReplayGain { get; init; } = ReplayGainMode.Off;
    public double ReplayGainPreampDb { get; init; }
    public double PlaybackSpeed { get; init; } = 1.0;
    /// <summary>From -12 to 12. Does not change the speed.</summary>
    public double PitchSemitones { get; init; }
    /// <summary>Fades out and in when music is paused, stopped, jumped in or replaced; 0 for not at all.</summary>
    public int FadeMs { get; init; }
    /// <summary>Does not crossfade between songs of an album that follow each other.</summary>
    public bool SmartCrossfade { get; init; }
    public bool SkipSilence { get; init; }
    public bool BestResampling { get; init; }
    /// <summary>For exclusive outputs with 16 or 24 bits.</summary>
    public bool Dither { get; init; }
    /// <summary>What the volume control reaches at its end, from 0 to 1.</summary>
    public double VolumeLimit { get; init; } = 1;
}

/// <summary>What happens to the sound between the file and the device.</summary>
public sealed record SignalPath(SourceInfo Source, int OutputRate, int OutputChannels, string Output, bool Resampled, bool Untouched, IReadOnlyList<string> Steps);

/// <summary>
/// Decode thread -> ring buffer -> device callback. The next item is opened early and appended to the same
/// ring, so consecutive tracks of the same format join with no gap. Position and visuals follow what the
/// device has actually played, not what has been decoded.
/// </summary>
public sealed class PlaybackEngine : IDisposable
{
    private sealed class Voice(PlayItem item, FFmpegDecoder decoder) : IDisposable
    {
        public PlayItem Item => item;
        public FFmpegDecoder Decoder => decoder;
        public long FramesRead;             // output frames since item start
        public long FrameLimit = long.MaxValue;
        public float Gain = 1;
        public TimeSpan StartedAt;
        public TimeSpan Length => (item.End ?? decoder.Info.Duration) - item.Start;

        public int Read(Span<float> buffer)
        {
            var channels = decoder.OutputChannels;
            var frames = (int)Math.Min(buffer.Length / channels, FrameLimit - FramesRead);
            if (frames <= 0) return 0;
            var got = decoder.Read(buffer[..(frames * channels)]);
            FramesRead += got;
            if (Gain != 1) for (var i = 0; i < got * channels; i++) buffer[i] *= Gain;
            return got;
        }

        public void Dispose() => decoder.Dispose();
    }

    /// <summary>From ring frame <c>AtFrame</c> on, <c>Voice</c> is what the listener hears.</summary>
    private sealed record Segment(long AtFrame, long ItemFrame, PlayItem Item, SourceInfo Info, TimeSpan Length, double Speed = 1.0);

    private readonly Lock _control = new();   // serialises Play/Seek/Stop/settings
    private readonly Lock _ringLock = new();  // guards ring indices and segments; held only briefly
    private readonly AutoResetEvent _wake = new(false);
    private readonly Func<PlayItem, PlayItem?> _next;

    private EngineSettings _settings = new();
    private IOutput? _output;
    private Thread? _thread;
    private volatile bool _stopThread;

    private float[] _ring = [];
    private long _written, _read;             // absolute frames
    private readonly List<Segment> _segments = [];
    private Segment? _audible;
    private bool _drained;                    // decoder side finished, nothing more will be written
    private PlayItem? _reopenWith;            // next item needs a different device format
    private bool _endRaised;

    private Equalizer? _eq;
    private ParametricEqualizer? _peq;
    private EffectChain? _chain;
    private IReadOnlyList<EffectSpec> _effects = EffectBook.Usual;
    private sealed record Loop(PlayItem Item, TimeSpan From, TimeSpan To);
    private volatile Loop? _loop;
    private float _fade = 1;                  // moves towards _fadeTarget, one step a frame
    private volatile float _fadeTarget = 1;
    private readonly ManualResetEventSlim _silent = new(false);
    private readonly SingStage _sing;
    private int _epoch;                       // counts the starts, so that the voice of an old one is never used
    private Limiter? _limiter;
    private bool _eqEnabled;
    private double _eqPreamp;
    private double[] _eqGains = new double[10];
    private bool _peqEnabled;
    private double _peqPreamp;
    private List<ParametricBand> _peqBands = [];
    private float _volume = 1, _appliedVolume = 1;
    private volatile bool _nextInvalidated;
    private volatile bool _dspBypass;
    private DsdModulator? _toDsd;

    private readonly Func<OutputRequest, FillBuffer, IOutput> _createOutput;

    /// <param name="createOutput">Tests pass a stand-in for the sound card.</param>
    /// <param name="next">Told after which item the new one will be heard. Items are asked for well before they are heard, short ones several at a time.</param>
    public PlaybackEngine(Func<PlayItem, PlayItem?> next, Func<OutputRequest, FillBuffer, IOutput>? createOutput = null) =>
        (_next, _createOutput, _sing) = (next, createOutput ?? OutputFactory.Create, new SingStage(_ringLock, RingNow, CopyMix));

    public AudioTap Tap { get; } = new();
    public PlaybackState State { get; private set; }
    public string OutputDescription { get; private set; } = "";
    public SourceInfo? CurrentInfo => _audible?.Info;
    public PlayItem? CurrentItem => _audible?.Item;

    /// <summary>Raised on a worker thread when the listener starts hearing a different item.</summary>
    public event Action<PlayItem, SourceInfo>? ItemStarted;
    public event Action<PlaybackState>? StateChanged;
    /// <summary>The queue ran out and everything has been heard.</summary>
    public event Action? Finished;
    public event Action<PlayItem?, Exception>? Failed;
    /// <summary>A device was opened; tells its id. Under the engine's lock, so only pass it on.</summary>
    public event Action<string>? DeviceOpened;

    public float Volume
    {
        get => _volume;
        set => _volume = Math.Clamp(value, 0, 1);
    }

    public void SetEqualizer(bool enabled, double preampDb, IReadOnlyList<double> gains)
    {
        (_eqEnabled, _eqPreamp, _eqGains) = (enabled, preampDb, gains.ToArray());
        _eq?.Set(enabled, preampDb, _eqGains);
    }

    public void SetParametricEq(bool enabled, double preampDb, IReadOnlyList<ParametricBand> bands)
    {
        (_peqEnabled, _peqPreamp, _peqBands) = (enabled, preampDb, [.. bands]);
        _peq?.Set(enabled, preampDb, _peqBands);
    }

    /// <summary>Sing: separates the voice from the music while it plays. <paramref name="vocalLevel"/> 1 leaves it alone, 0 takes it out.</summary>
    public void SetSing(bool enabled, float vocalLevel)
    {
        _sing.Set(enabled, vocalLevel);
        _wake.Set();
    }

    public SingState SingState => _sing.State;
    public event Action<SingState>? SingStateChanged { add => _sing.StateChanged += value; remove => _sing.StateChanged -= value; }

    /// <summary>False where the samples must not be touched (bit-perfect) or are not stereo.</summary>
    public bool CanSing => !_dspBypass && _output is not { Channels: not 2 };

    public bool IsDspBypass => _dspBypass;

    public IReadOnlyList<EffectSpec> Effects => _effects;

    /// <summary>The order of the effects. May read a file, so not from the window's thread.</summary>
    public void SetEffects(IReadOnlyList<EffectSpec> effects)
    {
        lock (_control)
        {
            _effects = EffectBook.Tidy(effects);
            _chain?.Set(_effects);
        }
    }

    // ---- repeating a part ----------------------------------------------------------------------

    /// <summary>The part that is repeated, when it is one of the item being heard.</summary>
    public (TimeSpan From, TimeSpan To)? LoopRange => _loop is { } l && ReferenceEquals(l.Item, _audible?.Item) ? (l.From, l.To) : null;

    /// <summary>Plays a part of the current item over and over, without a gap. Nothing happens when the part is shorter than a twentieth of a second.</summary>
    public void SetLoop(TimeSpan from, TimeSpan to)
    {
        lock (_control)
        {
            if (_audible is not { } s || to - from < TimeSpan.FromMilliseconds(50) || s.Length > TimeSpan.Zero && from > s.Length - TimeSpan.FromMilliseconds(50)) return;
            _loop = new Loop(s.Item, from, to);
            var at = Position;
            // Music beyond the end has been decoded already, so begin anew.
            StartLocked(s.Item, at >= from && at < to - TimeSpan.FromMilliseconds(20) ? at : from, State == PlaybackState.Paused);
        }
    }

    public void ClearLoop()
    {
        _loop = null;
        _wake.Set();
    }

    // ---- what happens to the sound -------------------------------------------------------------

    public SignalPath? Path
    {
        get
        {
            if (_audible is not { } s || _output is not { } o) return null;
            var (rate, untouched) = (s.Info.IsDsd ? 176400 : s.Info.SampleRate, _dspBypass);
            var steps = new List<string>();
            static string Khz(int r) => $"{r / 1000.0:0.#} kHz";
            var dsdPassed = o.IsDop && _toDsd is null;
            var resampled = !dsdPassed && rate != o.SampleRate;
            if (s.Info.IsDsd && !dsdPassed) steps.Add(Tr($"DSD 转 PCM {Khz(rate)}", $"DSD to PCM {Khz(rate)}"));
            if (resampled) steps.Add(Tr($"重采样 {Khz(rate)} → {Khz(o.SampleRate)}", $"Resampled {Khz(rate)} → {Khz(o.SampleRate)}") + (_settings.BestResampling ? " (SoX)" : ""));
            if (!dsdPassed && s.Info.Channels != o.Channels) steps.Add(Tr($"声道 {s.Info.Channels} → {o.Channels}", $"Channels {s.Info.Channels} → {o.Channels}"));
            if (!untouched)
            {
                var gain = 20 * Math.Log10(GainOf(s.Item));
                if (Math.Abs(gain) > 0.005) steps.Add(Tr($"响度平衡 {gain:+0.0;-0.0} dB", $"Levelling {gain:+0.0;-0.0} dB"));
                if (_settings.SkipSilence) steps.Add(Tr("跳过静音", "Silence left out"));
                if (Math.Abs(s.Speed - 1) > 1e-4) steps.Add(Tr($"速度 {s.Speed:0.##}x", $"Speed {s.Speed:0.##}x"));
                if (Tempo.RatioOf(_settings.PitchSemitones) != 1) steps.Add(Tr($"音高 {_settings.PitchSemitones:+0.##;-0.##} 半音", $"Pitch {_settings.PitchSemitones:+0.##;-0.##} semitones"));
                if (SingState != SingState.Off) steps.Add(Tr("人声分离", "Voice separation"));
                foreach (var e in _effects)
                    if (e.Kind switch { EffectKind.Equalizer => _eqEnabled, EffectKind.Parametric => _peqEnabled && _peqBands.Count > 0, EffectKind.Convolution => e.On && e.File.Length > 0, _ => e.On }) steps.Add(EffectBook.NameOf(e.Kind));
                var volume = Loudness();
                if (volume < 0.99999f) steps.Add(volume <= 0 ? Tr("音量：静音", "Volume: muted") : Tr($"音量 {20 * Math.Log10(volume):0.0} dB", $"Volume {20 * Math.Log10(volume):0.0} dB"));
            }
            if (_toDsd != null) steps.Add(Tr("PCM 转 DSD64（DoP）", "PCM to DSD64 (DoP)"));
            return new SignalPath(s.Info, o.SampleRate, o.Channels, o.Description, resampled, steps.Count == 0, steps);
        }
    }

    /// <summary>The curve matches perceived loudness.</summary>
    public float Loudness() { var v = _volume * (float)Math.Clamp(_settings.VolumeLimit, 0, 1); return v * v; }

    private float GainOf(PlayItem item) => item.Gain.LinearGain(
        _settings.ReplayGain != ReplayGainMode.Auto ? _settings.ReplayGain : item.InAlbum ? ReplayGainMode.Album : ReplayGainMode.Track, _settings.ReplayGainPreampDb);

    // ---- fades ---------------------------------------------------------------------------------

    /// <summary>Waits until nothing is heard any more. Under _control, which only the player's worker takes for long.</summary>
    private void FadeOutLocked()
    {
        if (_settings.FadeMs <= 0 || _dspBypass || _output is not { } o || _endRaised) return;
        _silent.Reset();
        _fadeTarget = 0;
        if (_silent.Wait(_settings.FadeMs + 500)) Thread.Sleep((int)(o.LatencyFrames * 1000 / o.SampleRate));
    }

    public void Apply(EngineSettings settings)
    {
        lock (_control)
        {
            var old = _settings;
            if (settings.SmartMix != _settings.SmartMix) InvalidateNext();
            _settings = settings;
            // The rest takes effect while the music goes on.
            static EngineSettings Device(EngineSettings s) => new()
            {
                Output = s.Output, DeviceId = s.DeviceId, LatencyMs = s.LatencyMs, BitPerfect = s.BitPerfect, Dop = s.Dop, PcmToDsd = s.PcmToDsd, BestResampling = s.BestResampling, Dither = s.Dither,
            };
            var reopen = Device(old) != Device(settings);
            if (!reopen || _audible is not { } current || State == PlaybackState.Stopped) return;
            var (at, wasPaused) = (Position, State == PlaybackState.Paused);
            StartLocked(current.Item, at, wasPaused);
        }
    }

    public TimeSpan Position
    {
        get
        {
            lock (_ringLock)
            {
                if (_audible is not { } s || _output is not { } o) return TimeSpan.Zero;
                var frame = Math.Max(0, HeardFrame(o) - s.AtFrame) * s.Speed + s.ItemFrame;
                var max = s.Length > TimeSpan.Zero ? s.Length.TotalSeconds : double.MaxValue;
                return TimeSpan.FromSeconds(Math.Min(max, frame / o.SampleRate));
            }
        }
    }

    public TimeSpan Duration => _audible?.Length ?? TimeSpan.Zero;

    private long HeardFrame(IOutput o) => Math.Max(0, _read - o.LatencyFrames);

    public void Play(PlayItem item, TimeSpan from = default)
    {
        lock (_control) StartLocked(item, from, false);
    }

    public void Pause()
    {
        lock (_control)
        {
            if (State != PlaybackState.Playing) return;
            SetState(PlaybackState.Paused); // first, so the button does not wait for the fade
            FadeOutLocked();
            _output?.Pause();
        }
    }

    public void Resume()
    {
        lock (_control)
        {
            if (State != PlaybackState.Paused) return;
            _fadeTarget = 1;
            _output?.Play();
            SetState(PlaybackState.Playing);
        }
    }

    public void Stop()
    {
        lock (_control)
        {
            if (State == PlaybackState.Playing) FadeOutLocked();
            Teardown();
            CloseOutput();
            _loop = null;
            lock (_ringLock) _audible = null;
            SetState(PlaybackState.Stopped);
        }
    }

    public void Seek(TimeSpan position)
    {
        lock (_control)
        {
            if (_audible is not { } s) return;
            var max = s.Length > TimeSpan.Zero ? s.Length : position;
            StartLocked(s.Item, position < TimeSpan.Zero ? TimeSpan.Zero : position > max ? max : position,
                State == PlaybackState.Paused);
        }
    }

    /// <summary>Call after the queue changes so an already opened next item is thrown away.</summary>
    public void InvalidateNext()
    {
        _nextInvalidated = true;
        _wake.Set();
    }

    private void StartLocked(PlayItem item, TimeSpan from, bool paused)
    {
        Voice? voice = null;
        try
        {
            voice = OpenVoice(item); // may take a while over a network; the old song goes on until the new one is there
            // A smart transition slips into the new song by itself.
            if (SlipInto(voice, from, paused)) return;
            if (State == PlaybackState.Playing) FadeOutLocked();
            Teardown();
            EnsureOutput(voice.Decoder);
            Prepare(voice, from);
            if (_loop is { } loop && !ReferenceEquals(loop.Item, item)) _loop = null;
            _chain!.Reset();
            // A song begins as it is; in the middle of one the fade has to come in again.
            (_fade, _fadeTarget) = (from > TimeSpan.Zero && _settings.FadeMs > 0 ? 0 : 1, 1);
            var info = voice.Decoder.Info; // `voice` is cleared below, before the event below may run

            lock (_ringLock)
            {
                var rate = _output!.SampleRate;
                // Five seconds: one ahead of what is heard, three when singing, and the past the separation looks back at.
                var size = rate * 5 * _output.Channels;
                if (_ring.Length != size) _ring = new float[size];
                _epoch++;
                _written = _read = 0;
                _drained = _endRaised = false;
                _reopenWith = null;
                _segments.Clear();
                var changed = _audible is null || !ReferenceEquals(_audible.Item, item);
                var initSpeed = _dspBypass ? 1.0 : Math.Clamp(_settings.PlaybackSpeed, 0.5, 2.0);
                _audible = new Segment(0, (long)(from.TotalSeconds * rate), item, info, voice.Length, initSpeed);
                if (changed) ThreadPool.QueueUserWorkItem(_ => ItemStarted?.Invoke(item, info));
            }
            Tap.Reset(_output.SampleRate, _output.Channels);
            _sing.Configure(_output.SampleRate, _ring.Length / _output.Channels);
            _stopThread = false;
            _nextInvalidated = false;
            var first = voice;
            _thread = new Thread(() => DecodeLoop(first))
            {
                IsBackground = true, Name = "decode", Priority = ThreadPriority.AboveNormal,
            };
            _thread.Start();
            voice = null; // now owned by the thread

            if (paused) SetState(PlaybackState.Paused);
            else
            {
                _output.Play();
                SetState(PlaybackState.Playing);
            }
        }
        catch (Exception e)
        {
            voice?.Dispose();
            Teardown();
            CloseOutput();
            lock (_ringLock) _audible = null;
            SetState(PlaybackState.Stopped);
            if (e is not OperationCanceledException) ThreadPool.QueueUserWorkItem(_ => Failed?.Invoke(item, e));
        }
    }

    private const double SlipSeconds = 0.9;

    /// <summary>
    /// Another song was asked for while one is playing: the sound goes on, the old song fades away under the beginning of the new one.
    /// False when that is not possible here; then the new song starts the plain way.
    /// </summary>
    private bool SlipInto(Voice voice, TimeSpan from, bool paused)
    {
        if (!_settings.SmartMix || paused || State != PlaybackState.Playing || _dspBypass || _output is not { Channels: 2 } || !Compatible(voice)
            || _audible is not { } old || ReferenceEquals(old.Item, voice.Item) || _sing.Wanted || Math.Abs(_settings.PlaybackSpeed - 1) > 1e-4 || _settings.PitchSemitones != 0) return false;
        _stopThread = true; // the decoder of the old song stops, what it has already written goes on sounding
        _wake.Set();
        _thread?.Join();
        _thread = null;
        _loop = null;
        Prepare(voice, from);
        var rate = _output.SampleRate;
        var head = new float[(int)(SlipSeconds * rate) * 2];
        var got = voice.Read(head);
        var info = voice.Decoder.Info;
        lock (_ringLock)
        {
            var left = (int)Math.Min(_written - _read, got);
            for (var f = 0; f < got; f++)
            {
                var up = (float)Math.Sin(Math.Min(1, f / (0.12 * rate)) * Math.PI / 2);
                var down = f < left ? (float)Math.Cos(Math.Min(1, f / (double)left) * Math.PI / 2) : 0;
                var at = (int)((_read + f) % (_ring.Length / 2)) * 2;
                for (var c = 0; c < 2; c++) head[2 * f + c] = head[2 * f + c] * up + (down > 0 ? _ring[at + c] * down * down : 0);
            }
            _epoch++;
            _read = 0;
            _written = got;
            head.AsSpan(0, got * 2).CopyTo(_ring);
            _drained = _endRaised = false;
            _reopenWith = null;
            _segments.Clear();
            _audible = new Segment(0, (long)(from.TotalSeconds * rate), voice.Item, info, voice.Length);
        }
        ThreadPool.QueueUserWorkItem(_ => ItemStarted?.Invoke(voice.Item, info));
        _stopThread = false;
        _nextInvalidated = false;
        _thread = new Thread(() => DecodeLoop(voice)) { IsBackground = true, Name = "decode", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        return true;
    }

    private Voice OpenVoice(PlayItem item)
    {
        var dop = _settings is { Dop: true, BitPerfect: true } && _settings.Output != OutputKind.WasapiShared;
        return new Voice(item, item.Open(dop));
    }

    private void EnsureOutput(FFmpegDecoder decoder)
    {
        var wanted = _settings.MakesDsd ? DsdRequest() : new OutputRequest(_settings.Output, _settings.DeviceId, _settings.LatencyMs,
            decoder.OutputRate, decoder.OutputChannels, decoder.Info.BitDepth, decoder.IsDop, _settings.BitPerfect, _settings.Dither);
        if (_output != null && _output.Satisfies(wanted)) return;
        CloseOutput();
        _toDsd = _settings.MakesDsd ? new DsdModulator(wanted.Channels) : null;
        _output = _createOutput(wanted, FillDevice);
        _output.Broken += OnOutputBroken;
        OutputDescription = _output.Description;
        _eq = new Equalizer(_output.SampleRate, _output.Channels);
        _eq.Set(_eqEnabled, _eqPreamp, _eqGains);
        _peq = new ParametricEqualizer(_output.SampleRate, _output.Channels);
        _peq.Set(_peqEnabled, _peqPreamp, _peqBands);
        _chain = new EffectChain(_output.SampleRate, _output.Channels, _eq, _peq, ImpulseFile.Read);
        _chain.Set(_effects);
        _limiter = new Limiter(_output.SampleRate, _output.Channels);
        _dspBypass = _settings.BitPerfect && _settings.Output != OutputKind.WasapiShared;
        DeviceOpened?.Invoke(_output.DeviceId);
    }

    private void Prepare(Voice voice, TimeSpan from)
    {
        var rate = _output!.SampleRate;
        voice.Decoder.BestResampling = _settings.BestResampling;
        voice.Decoder.ConfigureOutput(rate, _output.Channels);
        var start = voice.Item.Start + from;
        if (start > TimeSpan.Zero) voice.Decoder.Seek(start);
        if (voice.Item.End is { } end) voice.FrameLimit = (long)Math.Round((end - voice.Item.Start).TotalSeconds * rate);
        voice.FramesRead = (long)(from.TotalSeconds * rate);
        voice.StartedAt = from;
        voice.Gain = _dspBypass ? 1 : GainOf(voice.Item);
    }

    // ---- decode thread -------------------------------------------------------------------------

    private void DecodeLoop(Voice current)
    {
        Voice? next = null;
        PlayItem? failing = current.Item;
        var channels = _output!.Channels;
        var rate = _output.SampleRate;
        var block = new float[2048 * channels];
        var mix = new float[block.Length];
        var stretcher = new Tempo(rate, channels);
        var silence = new SilenceGate(rate, channels);
        var activeSpeed = _dspBypass ? 1.0 : Math.Clamp(_settings.PlaybackSpeed, 0.5, 2.0);
        var activePitch = _dspBypass ? 1.0 : Tempo.RatioOf(_settings.PitchSemitones);
        stretcher.Set(activeSpeed, activePitch);
        var stretched = new List<float>(block.Length * 2);
        var nextAsked = false;
        var quiet = false;
        long fadeTotal = 0, fadeDone = 0;     // non-zero while crossfading into `next`
        MixPlanner? planner = null;
        Transition? join = null;              // worked out: how to get into `next`, which stands ready behind it
        try
        {
            while (!_stopThread)
            {
                if (_nextInvalidated && fadeTotal == 0)
                {
                    _nextInvalidated = false;
                    next?.Dispose();
                    next = null;
                    nextAsked = false;
                    planner?.Dispose();
                    (planner, join) = (null, null);
                }

                var wantedSpeed = _dspBypass ? 1.0 : Math.Clamp(_settings.PlaybackSpeed, 0.5, 2.0);
                var wantedPitch = _dspBypass ? 1.0 : Tempo.RatioOf(_settings.PitchSemitones);
                if (Math.Abs(wantedSpeed - activeSpeed) > 1e-4 || wantedPitch != activePitch)
                {
                    if (!stretcher.IsBypass)
                    {
                        stretched.Clear();
                        stretcher.Flush(stretched);
                        if (stretched.Count > 0) WriteWaiting(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(stretched), channels);
                    }
                    (activeSpeed, activePitch) = (wantedSpeed, wantedPitch);
                    stretcher.Set(activeSpeed, activePitch);
                    lock (_ringLock)
                        _segments.Add(new Segment(_written, current.FramesRead, current.Item, current.Decoder.Info, current.Length, activeSpeed));
                }

                if (!HasRoom(block.Length / channels)) { _wake.WaitOne(20); continue; }

                var loop = _loop is { } l && ReferenceEquals(l.Item, current.Item) && fadeTotal == 0 ? l : null;
                var loopEnd = loop is null ? long.MaxValue : (long)(loop.To.TotalSeconds * rate);
                if (current.FramesRead >= loopEnd) { Rewind(loop!); continue; }

                var remaining = loop != null ? long.MaxValue : current.Length > TimeSpan.Zero
                    ? (long)(current.Length.TotalSeconds * rate) - current.FramesRead : long.MaxValue;
                var smart = _settings.SmartMix && !_dspBypass && channels == 2 && current.Item.Mix != null;
                var fade = _dspBypass || smart ? 0 : (long)(_settings.CrossfadeSeconds * rate);

                // A transition takes some seconds to work out and may begin well before the end.
                if (!nextAsked && remaining < (smart ? rate * 100L : fade + rate * 5L))
                {
                    nextAsked = true;
                    next = OpenNext(current.Item, ref failing);
                    failing = current.Item;
                    if (smart && next is { Item.Mix: not null, StartedAt.Ticks: 0 } && Compatible(next) && !Equals(next.Item.Tag, current.Item.Tag) && Math.Min(current.Length.TotalSeconds, next.Length.TotalSeconds) > 40)
                        planner = new MixPlanner(current.Item, current.StartedAt, current.Gain, next.Item, next.Gain, rate, _settings.BestResampling);
                }
                if (planner is { Done: true })
                {
                    join = planner.Result;
                    planner = null;
                    if (join?.Cut <= current.FramesRead) join = null; // too late, or the listener has jumped past it
                    // The second song goes on behind the transition; reading up to there leaves it on the very sample.
                    while (join != null && next!.FramesRead < join.Resume && !_stopThread)
                        if (next.Read(mix.AsSpan(0, (int)Math.Min(mix.Length / channels, join.Resume - next.FramesRead) * channels)) == 0) break;
                }
                if (join != null && current.FramesRead >= join.Cut)
                {
                    PlayJoin(join, current, next!, stretcher, stretched, activeSpeed);
                    current.Dispose();
                    (current, next, join) = (next!, null, null);
                    silence.Reset();
                    nextAsked = false;
                    failing = current.Item;
                    continue;
                }

                if (_settings.SmartCrossfade && fadeTotal == 0 && next?.Item.Follows?.Invoke(current.Item) == true) fade = 0;
                if (fadeTotal == 0 && fade > 0 && next != null && remaining <= fade && Compatible(next))
                {
                    fadeTotal = Math.Max(1, Math.Min(fade, remaining));
                    fadeDone = 0;
                    AddSegment(next, activeSpeed);
                }

                var stop = Math.Min(loopEnd, join?.Cut ?? long.MaxValue);
                var frames = current.Read(block.AsSpan(0, (int)Math.Min(block.Length / channels, stop - current.FramesRead) * channels));
                if (frames == 0 && loop != null) { Rewind(loop); continue; }
                if (fadeTotal > 0)
                {
                    // Keep reading the new track even if the old one ended slightly early.
                    var count = frames > 0 ? frames : (int)Math.Min(block.Length / channels, fadeTotal - fadeDone);
                    if (frames == 0) Array.Clear(block);
                    var got = count > 0 ? next!.Read(mix.AsSpan(0, count * channels)) : 0;
                    for (var f = 0; f < count; f++)
                    {
                        var t = Math.Min(1.0, (fadeDone + f) / (double)fadeTotal) * Math.PI / 2;
                        float down = (float)Math.Cos(t), up = (float)Math.Sin(t);
                        for (var c = 0; c < channels; c++)
                        {
                            var i = f * channels + c;
                            block[i] = block[i] * down + (f < got ? mix[i] * up : 0);
                        }
                    }
                    fadeDone += count;
                    if (count > 0) WriteStretched(stretcher, block.AsSpan(0, count * channels), stretched, channels);
                    if (fadeDone < fadeTotal && count > 0) continue;
                    current.Dispose();
                    (current, next) = (next!, null);
                    fadeTotal = 0;
                    nextAsked = false;
                    failing = current.Item;
                    continue;
                }

                if (frames > 0)
                {
                    if (!_settings.SkipSilence || _dspBypass)
                    {
                        silence.Reset();
                        WriteStretched(stretcher, block.AsSpan(0, frames * channels), stretched, channels);
                        continue;
                    }
                    var skipped = silence.Skipping;
                    var (keep, resume) = silence.Look(block, frames);
                    if (keep > 0) WriteStretched(stretcher, block.AsSpan(0, keep * channels), stretched, channels);
                    if (resume < frames && (skipped || resume > keep))
                    {
                        lock (_ringLock) _segments.Add(new Segment(_written, current.FramesRead - frames + resume, current.Item, current.Decoder.Info, current.Length, activeSpeed));
                    }
                    if (resume < frames) WriteStretched(stretcher, block.AsSpan(resume * channels, (frames - resume) * channels), stretched, channels);
                    continue;
                }

                // End of this item.
                if (!stretcher.IsBypass)
                {
                    stretched.Clear();
                    stretcher.Flush(stretched);
                    if (stretched.Count > 0) WriteWaiting(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(stretched), channels);
                }
                if (!nextAsked) next = OpenNext(current.Item, ref failing);
                if (next is null) break;
                if (!Compatible(next))
                {
                    lock (_ringLock) _reopenWith = next.Item;
                    break;
                }
                AddSegment(next, activeSpeed);
                current.Dispose();
                (current, next) = (next, null);
                silence.Reset();
                nextAsked = false;
                failing = current.Item;
            }
        }
        catch (OperationCanceledException) { quiet = true; } // reading was called off: something new is about to start
        catch (Exception e)
        {
            var item = failing;
            ThreadPool.QueueUserWorkItem(_ => Failed?.Invoke(item, e));
        }
        finally
        {
            current.Dispose();
            next?.Dispose();
            planner?.Dispose();
            if (!quiet) lock (_ringLock) _drained = true;
        }

        void Rewind(Loop part)
        {
            current.Decoder.Seek(current.Item.Start + part.From);
            current.FramesRead = (long)(part.From.TotalSeconds * rate);
            current.StartedAt = part.From;
            AddSegment(current, activeSpeed);
        }
    }

    private void PlayJoin(Transition join, Voice first, Voice second, Tempo stretcher, List<float> scratch, double speed)
    {
        const int piece = 2048;
        var place = 0;
        for (var at = 0; at < join.Samples.Length / 2 && !_stopThread; at += piece)
        {
            while (!HasRoom(piece) && !_stopThread) _wake.WaitOne(20);
            // The tempo changes on the way, so the place is told anew all the time.
            for (; place < join.Places.Count && join.Places[place].At <= at; place++)
                AddSegment(join.Places[place].Second ? second : first, join.Places[place].ItemFrame, speed);
            WriteStretched(stretcher, join.Samples.AsSpan(2 * at, 2 * Math.Min(piece, join.Samples.Length / 2 - at)), scratch, 2);
        }
        AddSegment(second, second.FramesRead, speed);
    }

    /// <summary>Skips items that will not open, reporting each one, so a bad file never stops the queue.</summary>
    private Voice? OpenNext(PlayItem after, ref PlayItem? failing)
    {
        for (var attempts = 0; attempts < 50 && !_stopThread; attempts++)
        {
            var item = _next(after);
            if (item is null) return null;
            failing = after = item;
            try
            {
                var voice = OpenVoice(item);
                if (Compatible(voice)) Prepare(voice, item.From);
                return voice;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                ThreadPool.QueueUserWorkItem(_ => Failed?.Invoke(item, e));
            }
        }
        return null;
    }

    private OutputRequest DsdRequest() => new(_settings.Output, _settings.DeviceId, _settings.LatencyMs, DsdModulator.Rate, 2, 24, true);

    private bool Compatible(Voice v) => _output!.Satisfies(_settings.MakesDsd ? DsdRequest() : new OutputRequest(_settings.Output, _settings.DeviceId,
        _settings.LatencyMs, v.Decoder.IsDop || _output.FollowsSource ? NativeRate(v.Decoder) : _output.SampleRate,
        _output.FollowsSource ? v.Decoder.Info.Channels : _output.Channels, v.Decoder.Info.BitDepth, v.Decoder.IsDop, _settings.BitPerfect, _settings.Dither));

    private static int NativeRate(FFmpegDecoder d) =>
        d.IsDop ? d.OutputRate : d.Info.IsDsd ? 176400 : d.Info.SampleRate;

    private void WriteStretched(Tempo stretcher, ReadOnlySpan<float> input, List<float> scratch, int channels)
    {
        if (stretcher.IsBypass) { Write(input); return; }
        scratch.Clear();
        stretcher.Process(input, scratch);
        if (scratch.Count > 0) WriteWaiting(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(scratch), channels);
    }

    private void WriteWaiting(ReadOnlySpan<float> samples, int channels)
    {
        var offset = 0;
        while (offset < samples.Length && !_stopThread)
        {
            var remainingFrames = (samples.Length - offset) / channels;
            int free;
            lock (_ringLock) free = Math.Max(0, AheadFrames - (int)(_written - _read));
            if (free == 0) { _wake.WaitOne(20); continue; }
            var take = Math.Min(remainingFrames, free) * channels;
            Write(samples.Slice(offset, take));
            offset += take;
        }
    }

    private void AddSegment(Voice voice, double speed) => AddSegment(voice, voice.FramesRead, speed);

    private void AddSegment(Voice voice, long itemFrame, double speed)
    {
        lock (_ringLock)
            _segments.Add(new Segment(_written, itemFrame, voice.Item, voice.Decoder.Info, voice.Length, speed));
    }

    private bool HasRoom(int frames)
    {
        lock (_ringLock) return _written - _read + frames <= AheadFrames;
    }

    /// <summary>How far decoding may run ahead of what is heard. The voice takes about a second of future to tell apart.</summary>
    private int AheadFrames => _output!.SampleRate * (_sing.Wanted && CanSing ? 3 : 1);

    private RingState RingNow() => new(_epoch, _read, _written, _drained);

    /// <summary>For the voice separation, under _ringLock. Silence where there is nothing, or nothing any more.</summary>
    private void CopyMix(long from, Span<float> stereo)
    {
        var capacity = _ring.Length / 2;
        long start = Math.Max(from, Math.Max(0, _written - capacity)), end = Math.Min(from + stereo.Length / 2, _written);
        stereo.Clear();
        if (end <= start) return;
        var to = stereo[(int)((start - from) * 2)..];
        var at = (int)(start % capacity) * 2;
        var count = (int)(end - start) * 2;
        var head = Math.Min(count, _ring.Length - at);
        _ring.AsSpan(at, head).CopyTo(to);
        _ring.AsSpan(0, count - head).CopyTo(to[head..]);
    }

    private void Write(ReadOnlySpan<float> samples)
    {
        lock (_ringLock)
        {
            var channels = _output!.Channels;
            var at = (int)(_written * channels % _ring.Length);
            var head = Math.Min(samples.Length, _ring.Length - at);
            samples[..head].CopyTo(_ring.AsSpan(at));
            samples[head..].CopyTo(_ring);
            _written += samples.Length / channels;
        }
        if (_sing.Wanted) _sing.Wake();
    }

    // ---- device callback -----------------------------------------------------------------------

    /// <summary>Always fills the whole buffer; silence when starved so the device keeps running.</summary>
    private void FillDevice(Span<float> buffer)
    {
        int frames, voiceFrom = 0, voiceTo = 0;
        var channels = _output?.Channels ?? 2;
        var sing = !_dspBypass && channels == 2;
        lock (_ringLock)
        {
            var now = RingNow();
            var held = _fadeTarget == 0 && _fade == 0; // faded out: the music waits here
            frames = held || sing && _sing.Hold(now) ? 0 : (int)Math.Min(buffer.Length / channels, _written - _read);
            if (sing && frames > 0) (voiceFrom, voiceTo) = _sing.Take(now, frames);
            if (frames > 0)
            {
                var at = (int)(_read * channels % _ring.Length);
                var count = frames * channels;
                var head = Math.Min(count, _ring.Length - at);
                _ring.AsSpan(at, head).CopyTo(buffer);
                _ring.AsSpan(0, count - head).CopyTo(buffer[head..]);
                _read += frames;
            }
        }
        buffer[(frames * channels)..].Clear();
        _wake.Set();

        var audio = buffer[..(frames * channels)];
        if (sing && frames > 0) _sing.Mix(audio, voiceFrom, voiceTo);
        if (!_dspBypass) _chain?.Process(audio);
        // Ahead of the volume, so the visuals look the same however quietly you listen.
        if (frames > 0 && !(_output is { IsDop: true } && _toDsd is null)) Tap.Write(audio);
        if (!_dspBypass && frames > 0)
        {
            // Ramp volume across the block so slider moves do not click.
            var target = Loudness();
            if (target != 1f || _appliedVolume != 1f)
            {
                var step = (target - _appliedVolume) / frames;
                if (step == 0f)
                {
                    for (var i = 0; i < audio.Length; i++) audio[i] *= target;
                }
                else if (channels == 2)
                {
                    var vol = _appliedVolume;
                    for (var f = 0; f < frames; f++)
                    {
                        vol += step;
                        var k = f << 1;
                        audio[k] *= vol;
                        audio[k + 1] *= vol;
                    }
                }
                else
                {
                    var vol = _appliedVolume;
                    for (var f = 0; f < frames; f++)
                    {
                        vol += step;
                        var k = f * channels;
                        for (var c = 0; c < channels; c++) audio[k + c] *= vol;
                    }
                }
            }
            _appliedVolume = target;
            _limiter?.Process(audio);
            if (_fadeTarget < 1 || _fade < 1) Fade(audio, frames, channels);
        }
        _toDsd?.Process(buffer);
        if (_fadeTarget == 0 && (_fade == 0 || frames == 0)) { _fade = 0; _silent.Set(); }
        CheckProgress();
    }

    private void Fade(Span<float> audio, int frames, int channels)
    {
        var (target, step) = (_fadeTarget, _settings.FadeMs > 0 ? 1000f / (_settings.FadeMs * (long)_output!.SampleRate) : 1);
        for (var f = 0; f < frames; f++)
        {
            _fade = _fade < target ? Math.Min(target, _fade + step) : Math.Max(target, _fade - step);
            var gain = _fade * _fade * (3 - 2 * _fade);
            for (var c = 0; c < channels; c++) audio[f * channels + c] *= gain;
        }
    }

    private void CheckProgress()
    {
        Segment? started = null;
        var finished = false;
        PlayItem? reopen = null;
        lock (_ringLock)
        {
            if (_output is not { } o) return;
            var heard = HeardFrame(o);
            while (_segments.Count > 0 && _segments[0].AtFrame <= heard)
            {
                var nextSeg = _segments[0];
                _segments.RemoveAt(0);
                var prevItem = _audible?.Item;
                _audible = nextSeg;
                if (!ReferenceEquals(prevItem, nextSeg.Item)) started = nextSeg;
            }
            if (_drained && !_endRaised && _read >= _written)
            {
                _endRaised = finished = true;
                reopen = _reopenWith;
            }
        }
        if (started != null)
        {
            var s = started;
            ThreadPool.QueueUserWorkItem(_ => ItemStarted?.Invoke(s.Item, s.Info));
        }
        if (!finished) return;
        var latency = _output is { } output ? output.LatencyFrames * 1000 / output.SampleRate : 0;
        _ = Task.Run(async () =>
        {
            await Task.Delay((int)latency + 20); // let the device play out what it holds
            if (reopen != null) Play(reopen, reopen.From);
            else
            {
                Stop();
                Finished?.Invoke();
            }
        });
    }

    /// <summary>For recording: what has been heard since <paramref name="from"/>. See <see cref="AudioTap.Heard"/>.</summary>
    public int Heard(ref long from, Span<float> stereo) => _output is { } o ? Tap.Heard(ref from, o.LatencyFrames, stereo) : 0;

    /// <summary>Copies the audio being heard right now for the visualiser.</summary>
    public bool SnapshotAudible(Span<float> left, Span<float> right)
    {
        var o = _output;
        return o != null && State == PlaybackState.Playing && Tap.Snapshot(o.LatencyFrames, left, right);
    }

    // ---- lifecycle -----------------------------------------------------------------------------

    private void OnOutputBroken(Exception e)
    {
        // Typically the device was unplugged. Report it off the audio thread.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            var item = _audible?.Item;
            Stop();
            Failed?.Invoke(item, e);
        });
    }

    private void Teardown()
    {
        _output?.Pause();
        _stopThread = true;
        _wake.Set();
        if (_thread is { } t && t != Thread.CurrentThread) t.Join();
        _thread = null;
        _output?.Flush();
    }

    private void CloseOutput()
    {
        if (_output is null) return;
        _output.Broken -= OnOutputBroken;
        _output.Dispose();
        _output = null;
        OutputDescription = "";
    }

    private void SetState(PlaybackState state)
    {
        if (State == state) return;
        State = state;
        ThreadPool.QueueUserWorkItem(_ => StateChanged?.Invoke(state));
    }

    public void Dispose()
    {
        _sing.Set(false, 1);
        Stop();
        _wake.Dispose();
    }
}

/// <summary>Remembers the last couple of seconds sent to the device so visuals can look back by its latency.</summary>
public sealed class AudioTap
{
    private readonly Lock _lock = new();
    private float[] _data = new float[2];
    private int _channels = 1;
    private long _frames;
    private long _lastWrite;

    public int SampleRate { get; private set; } = 44100;

    public void Reset(int sampleRate, int channels)
    {
        lock (_lock)
        {
            SampleRate = sampleRate;
            _channels = channels;
            _data = new float[sampleRate * 2 * channels];
            _frames = 0;
        }
    }

    public void Write(ReadOnlySpan<float> samples)
    {
        lock (_lock)
        {
            if (samples.Length > _data.Length) samples = samples[^_data.Length..];
            var at = (int)(_frames * _channels % _data.Length);
            var head = Math.Min(samples.Length, _data.Length - at);
            samples[..head].CopyTo(_data.AsSpan(at));
            samples[head..].CopyTo(_data);
            _frames += samples.Length / _channels;
            _lastWrite = Stopwatch.GetTimestamp();
        }
    }

    /// <summary>What has been heard since <paramref name="from"/>, which moves on; pass -1 to begin now. Stereo. Returns frames.</summary>
    public int Heard(ref long from, long latencyFrames, Span<float> stereo)
    {
        lock (_lock)
        {
            var end = Math.Max(0, _frames - latencyFrames);
            if (from < 0 || from > _frames || from < _frames - _data.Length / _channels) { from = end; return 0; }
            var count = (int)Math.Min(end - from, stereo.Length / 2);
            if (count <= 0) return 0;
            var r = _channels > 1 ? 1 : 0;
            for (var i = 0; i < count; i++)
            {
                var at = (int)((from + i) % (_data.Length / _channels)) * _channels;
                (stereo[2 * i], stereo[2 * i + 1]) = (_data[at], _data[at + r]);
            }
            from += count;
            return count;
        }
    }

    public bool Snapshot(long latencyFrames, Span<float> left, Span<float> right)
    {
        lock (_lock)
        {
            // The device pulls in blocks; the clock fills in between them so motion stays smooth.
            var since = (long)(Stopwatch.GetElapsedTime(_lastWrite).TotalSeconds * SampleRate);
            var end = _frames - Math.Max(0, latencyFrames - since);
            var start = end - left.Length;
            var capacity = _data.Length / _channels;
            if (start < Math.Max(0, _frames - capacity)) return false;
            var r = _channels > 1 ? 1 : 0;
            for (var i = 0; i < left.Length; i++)
            {
                var at = (int)((start + i) % capacity) * _channels;
                left[i] = _data[at];
                right[i] = _data[at + r];
            }
            return true;
        }
    }
}
