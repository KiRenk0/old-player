namespace OldPlayer.Core.Audio;

/// <summary>
/// Speed and pitch, each without the other. The stretcher changes the length by speed / pitch, then reading that faster or
/// slower brings the pitch and the rest of the length. android/…/audio/Tempo.kt does the same.
/// </summary>
public sealed class Tempo(int sampleRate, int channels)
{
    private readonly TimeStretcher _stretcher = new(sampleRate, channels);
    private readonly PitchReader _reader = new(channels);
    private readonly List<float> _stretched = [];
    private double _pitch = 1;

    public bool IsBypass => _stretcher.IsBypass && _pitch == 1;

    public static double RatioOf(double semitones) => Math.Abs(semitones) < 0.005 ? 1 : Math.Pow(2, Math.Clamp(semitones, -12, 12) / 12);

    public void Set(double speed, double pitch)
    {
        _pitch = pitch;
        _stretcher.SetSpeed(speed / pitch);
        _reader.Set(pitch);
    }

    public void Process(ReadOnlySpan<float> samples, List<float> output)
    {
        if (_pitch == 1) { _stretcher.Process(samples, output); return; }
        _stretched.Clear();
        _stretcher.Process(samples, _stretched);
        _reader.Read(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_stretched), output);
    }

    /// <summary>What is still inside. Afterwards it is as new.</summary>
    public void Flush(List<float> output)
    {
        if (_pitch == 1) { _stretcher.Flush(output); return; }
        _stretched.Clear();
        _stretcher.Flush(_stretched);
        _reader.Read(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_stretched), output);
        _reader.Flush(output);
    }
}

/// <summary>Reads music faster or slower with a windowed sinc of 32 points, which keeps what lies above the new limit from folding back.</summary>
public sealed class PitchReader(int channels)
{
    private const int Points = 32, Steps = 256;
    private float[] _table = [];
    private float[] _held = new float[Points / 2 * channels]; // silence before the first frame, so that it comes out at once
    private int _frames = Points / 2;
    private double _at = Points / 2, _ratio = 1;

    public void Set(double ratio)
    {
        if (ratio == _ratio && _table.Length > 0) return;
        _ratio = ratio;
        _table = new float[(Steps + 1) * Points];
        var cut = Math.Min(1, 1 / ratio) * 0.96;
        for (var s = 0; s <= Steps; s++)
        {
            var sum = 0.0;
            for (var i = 0; i < Points; i++)
            {
                var x = i - (Points / 2 - 1) - s / (double)Steps;
                var w = Math.Abs(x) >= Points / 2 ? 0 : 0.42 + 0.5 * Math.Cos(2 * Math.PI * x / Points) + 0.08 * Math.Cos(4 * Math.PI * x / Points);
                var v = w * (x == 0 ? cut : Math.Sin(Math.PI * x * cut) / (Math.PI * x));
                _table[s * Points + i] = (float)v;
                sum += v;
            }
            for (var i = 0; i < Points; i++) _table[s * Points + i] = (float)(_table[s * Points + i] / sum);
        }
    }

    public void Read(ReadOnlySpan<float> samples, List<float> output)
    {
        var add = samples.Length / channels;
        if (_held.Length < (_frames + add) * channels) Array.Resize(ref _held, (_frames + add) * channels * 2);
        samples[..(add * channels)].CopyTo(_held.AsSpan(_frames * channels));
        _frames += add;
        while ((int)_at + Points / 2 < _frames)
        {
            var whole = (int)_at;
            var place = (_at - whole) * Steps;
            var step = (int)place;
            var part = (float)(place - step);
            for (var c = 0; c < channels; c++)
            {
                var sum = 0f;
                for (var i = 0; i < Points; i++)
                {
                    float a = _table[step * Points + i], b = _table[(step + 1) * Points + i];
                    sum += (a + (b - a) * part) * _held[(whole - (Points / 2 - 1) + i) * channels + c];
                }
                output.Add(sum);
            }
            _at += _ratio;
        }
        var drop = Math.Min((int)_at - Points / 2, _frames);
        if (drop <= 0) return;
        Array.Copy(_held, drop * channels, _held, 0, (_frames - drop) * channels);
        _frames -= drop;
        _at -= drop;
    }

    public void Flush(List<float> output)
    {
        Read(new float[Points / 2 * channels], output);
        Array.Clear(_held);
        (_frames, _at) = (Points / 2, Points / 2);
    }
}

/// <summary>Shortens long silences. What is quieter than -60 dB for more than half a second is left out until the music goes on.</summary>
public sealed class SilenceGate(int sampleRate, int channels)
{
    private const float Quiet = 0.001f;
    private const int Piece = 64;
    private readonly int _keep = sampleRate / 2;
    private long _run;

    /// <summary>True while a silence is being left out.</summary>
    public bool Skipping => _run > _keep;

    /// <summary>Of <paramref name="frames"/> frames, those from Keep up to Resume are to be dropped. A block is far shorter than half a second, so there is only one such stretch.</summary>
    public (int Keep, int Resume) Look(ReadOnlySpan<float> samples, int frames)
    {
        int keep = -1, resume = -1;
        for (var at = 0; at < frames; at += Piece)
        {
            var n = Math.Min(Piece, frames - at);
            var loud = false;
            foreach (var v in samples.Slice(at * channels, n * channels)) if (Math.Abs(v) > Quiet) { loud = true; break; }
            if (loud)
            {
                if (Skipping && keep >= 0) resume = at;
                _run = 0;
            }
            else
            {
                _run += n;
                if (Skipping && keep < 0) keep = at;
            }
        }
        return keep < 0 ? (frames, frames) : (keep, resume < 0 ? frames : resume);
    }

    public void Reset() => _run = 0;
}

public static class ImpulseFile
{
    /// <summary>The impulse response in a sound file, at the rate asked for, or null when it cannot be read. Ten seconds at the most.</summary>
    public static float[][]? Read(string path, int rate)
    {
        try
        {
            using var d = new FFmpegDecoder(path);
            var channels = Math.Min(2, d.Info.Channels);
            d.ConfigureOutput(rate, channels);
            var all = new float[rate * 10 * channels];
            var frames = d.Read(all);
            return frames == 0 ? null : [.. Enumerable.Range(0, channels).Select(c => Enumerable.Range(0, frames).Select(f => all[f * channels + c]).ToArray())];
        }
        catch (Exception e) when (e is DecoderException or IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write("impulse", $"{path}: {e.Message}", e);
            return null;
        }
    }
}
