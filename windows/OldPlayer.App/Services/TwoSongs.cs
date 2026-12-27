using NAudio.CoreAudioApi;
using NAudio.Wave;
using OldPlayer.Core.Audio;

namespace OldPlayer.App.Services;

/// <summary>Plays the same passage of two songs at once and lets one of them be heard, for comparing them by ear.</summary>
public sealed class TwoSongs : ISampleProvider, IDisposable
{
    private readonly float[] _a, _b;
    private readonly WasapiOut _out;
    private int _at; // floats
    private float _mix; // 0 is A, 1 is B
    private volatile bool _b1;

    public WaveFormat WaveFormat { get; }
    public bool PlaysB { get => _b1; set => _b1 = value; }
    public double Seconds => Volatile.Read(ref _at) / 2.0 / WaveFormat.SampleRate;

    /// <summary>Reads both passages into memory; takes a moment.</summary>
    public TwoSongs(FFmpegDecoder a, FFmpegDecoder b, TimeSpan start, int seconds, bool even)
    {
        var rate = Math.Clamp(a.OutputRate, 44100, 192000);
        (_a, _b) = (Passage(a, rate, start, seconds), Passage(b, rate, start, seconds));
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
        _out.Init(this);
    }

    private static float[] Passage(FFmpegDecoder d, int rate, TimeSpan start, int seconds)
    {
        d.BestResampling = true;
        d.ConfigureOutput(rate, 2);
        if (start > TimeSpan.Zero) d.Seek(start);
        var all = new float[rate * 2 * seconds];
        var done = 0;
        while (done < all.Length && d.Read(all.AsSpan(done)) is > 0 and var n) done += n * 2;
        return all[..done];
    }

    private static double? Loudness(float[] x, int rate)
    {
        var meter = new LoudnessMeter(rate, 2);
        meter.Add(x);
        return LoudnessMeter.Integrated(meter);
    }

    public void Play() => _out.Play();
    public void Restart() => Volatile.Write(ref _at, 0);

    /// <summary>Goes round and round. Changing over takes a few milliseconds, so that there is no click to tell them apart by.</summary>
    public int Read(float[] buffer, int offset, int count)
    {
        var step = 1f / (0.005f * WaveFormat.SampleRate);
        var at = Volatile.Read(ref _at);
        for (var i = 0; i + 1 < count; i += 2)
        {
            _mix = _b1 ? Math.Min(1, _mix + step) : Math.Max(0, _mix - step);
            buffer[offset + i] = _a[at] * (1 - _mix) + _b[at] * _mix;
            buffer[offset + i + 1] = _a[at + 1] * (1 - _mix) + _b[at + 1] * _mix;
            at += 2;
            if (at + 1 >= _a.Length) at = 0;
        }
        Volatile.Write(ref _at, at);
        return count;
    }

    public void Dispose() => _out.Dispose();
}
