using NAudio.CoreAudioApi;
using NAudio.Wave;
using OldPlayer.Core.Audio;

namespace OldPlayer.App.Services;

/// <summary>Plays the same passage of two songs at once and lets one of them be heard, for comparing them by ear.</summary>
public sealed class TwoSongs : ISampleProvider, IDisposable
{
    private readonly float[] _a, _b;
    private readonly WasapiOut _out;
    private readonly Func<float> _volume;
    private int _at; // floats
    private float _mix; // 0 is A, 1 is B
    private volatile bool _b1;

    public WaveFormat WaveFormat { get; }
    public bool PlaysB { get => _b1; set => _b1 = value; }
    public double Seconds => Volatile.Read(ref _at) / 2.0 / WaveFormat.SampleRate;

    /// <summary>Reads both passages into memory; takes a moment.</summary>
    public TwoSongs(FFmpegDecoder a, FFmpegDecoder b, Track songA, Track songB, TimeSpan start, int seconds, bool even, Func<float> volume, CancellationToken cancel)
    {
        _volume = volume;
        var rate = Math.Clamp(a.OutputRate, 44100, 192000);
        (_a, _b) = (Passage(a, songA, rate, start, seconds, cancel), Passage(b, songB, rate, start, seconds, cancel));
        var length = Math.Min(_a.Length, _b.Length);
        if (length == 0) throw new DecoderException(Tr("这个位置没有声音", "There is no sound at this place"));
        Array.Resize(ref _a, length);
        Array.Resize(ref _b, length);
        // The louder one always seems the better one. Only ever turned down, so nothing clips.
        if (even && Loudness(_a, rate) is { } la && Loudness(_b, rate) is { } lb)
        {
            var (quieter, gain) = la > lb ? (_a, Math.Pow(10, (lb - la) / 20)) : (_b, Math.Pow(10, (la - lb) / 20));
            for (var i = 0; i < quieter.Length; i++) quieter[i] *= (float)gain;
        }
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);
        _out = new WasapiOut(AudioClientShareMode.Shared, 60);
        try { _out.Init(this); } catch { _out.Dispose(); throw; }
    }

    private static float[] Passage(FFmpegDecoder d, Track song, int rate, TimeSpan start, int seconds, CancellationToken cancel)
    {
        d.BestResampling = true;
        d.ConfigureOutput(rate, 2);
        var from = start + TimeSpan.FromMilliseconds(song.CueStartMs);
        if (from > TimeSpan.Zero) d.Seek(from);
        var length = song.CueEndMs is { } end ? Math.Clamp(end / 1000.0 - from.TotalSeconds, 0, seconds) : seconds;
        var all = new float[(int)Math.Floor(rate * length) * 2];
        var done = 0;
        while (done < all.Length && d.Read(all.AsSpan(done, Math.Min(16384, all.Length - done))) is > 0 and var n)
        {
            cancel.ThrowIfCancellationRequested();
            done += n * 2;
        }
        if (d.Damage > 0) throw new DecoderException(Tr("片段无法完整解码", "The passage could not be decoded completely"));
        return done == all.Length ? all : all[..done];
    }

    private static double? Loudness(float[] x, int rate)
    {
        var meter = new LoudnessMeter(rate, 2);
        meter.Add(x);
        return LoudnessMeter.Integrated(meter);
    }

    public void Play() { _mix = _b1 ? 1 : 0; _out.Play(); }
    public void Restart() => Volatile.Write(ref _at, 0);

    /// <summary>Goes round and round. Changing over takes a few milliseconds, so that there is no click to tell them apart by.</summary>
    public int Read(float[] buffer, int offset, int count)
    {
        var volume = _volume();
        var step = 1f / (0.005f * WaveFormat.SampleRate);
        var at = Volatile.Read(ref _at);
        for (var i = 0; i + 1 < count; i += 2)
        {
            _mix = _b1 ? Math.Min(1, _mix + step) : Math.Max(0, _mix - step);
            buffer[offset + i] = volume * (_a[at] * (1 - _mix) + _b[at] * _mix);
            buffer[offset + i + 1] = volume * (_a[at + 1] * (1 - _mix) + _b[at + 1] * _mix);
            at += 2;
            if (at + 1 >= _a.Length) at = 0;
        }
        Volatile.Write(ref _at, at);
        return count;
    }

    public void Dispose() => _out.Dispose();
}
