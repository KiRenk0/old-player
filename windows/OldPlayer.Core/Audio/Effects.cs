using System.Text.Json.Nodes;

namespace OldPlayer.Core.Audio;

public enum EffectKind { Equalizer, Parametric, Channels, Crossfeed, Compressor, Echo, Reverb, Convolution, Limiter, Vst3 }

/// <summary>A setting of an effect. <paramref name="Step"/> 1 with a range of 0 to 1 is a switch.</summary>
public sealed record EffectValue(string Name, string Zh, string En, double Least, double Most, double Usual, double Step, string Unit = "")
{
    public string Label => Tr(Zh, En);
    public bool IsSwitch => Step == 1 && Least == 0 && Most == 1;
}

/// <summary>One link of the chain as it is stored. Values that are missing have their usual size.</summary>
public sealed record EffectSpec(EffectKind Kind, bool On = true, IReadOnlyDictionary<string, double>? Values = null, string File = "")
{
    public double this[string name]
    {
        get
        {
            var v = EffectBook.ValuesOf(Kind).First(x => x.Name == name);
            return Values != null && Values.TryGetValue(name, out var n) && double.IsFinite(n) ? Math.Clamp(n, v.Least, v.Most) : v.Usual;
        }
    }

    public EffectSpec With(string name, double value) => this with { Values = new Dictionary<string, double>(Values ?? new Dictionary<string, double>()) { [name] = value } };
}

/// <summary>What effects there are and how a chain is written down. The same names and ranges on all ports.</summary>
public static class EffectBook
{
    public static string NameOf(EffectKind kind) => kind switch
    {
        EffectKind.Equalizer => Tr("均衡器", "Equaliser"), EffectKind.Parametric => Tr("参数均衡器", "Parametric equaliser"), EffectKind.Channels => Tr("声道", "Channels"),
        EffectKind.Crossfeed => Tr("耳机串音", "Headphone crossfeed"), EffectKind.Compressor => Tr("压缩", "Compressor"), EffectKind.Echo => Tr("回声", "Echo"),
        EffectKind.Reverb => Tr("混响", "Reverb"), EffectKind.Convolution => Tr("卷积（房间校正）", "Convolution (room correction)"), EffectKind.Vst3 => Tr("VST3 插件", "VST3 plugin"), _ => Tr("预读限幅", "Look-ahead limiter"),
    };

    /// <summary>The two equalisers have pages of their own, and there is one of each.</summary>
    public static bool IsFixed(EffectKind kind) => kind is EffectKind.Equalizer or EffectKind.Parametric;

    private static readonly Dictionary<EffectKind, EffectValue[]> All = new()
    {
        [EffectKind.Equalizer] = [], [EffectKind.Parametric] = [],
        [EffectKind.Channels] =
        [
            new("balance", "左右平衡", "Balance", -100, 100, 0, 1, "%"), new("width", "声场宽度", "Stereo width", 0, 200, 100, 1, "%"),
            new("swap", "左右互换", "Swap left and right", 0, 1, 0, 1), new("fold", "环绕声合成立体声", "Fold surround into stereo", 0, 1, 0, 1),
        ],
        [EffectKind.Crossfeed] = [new("amount", "程度", "Amount", 0, 100, 60, 1, "%"), new("cutoff", "频率上限", "Up to", 300, 2000, 700, 10, "Hz")],
        [EffectKind.Compressor] =
        [
            new("threshold", "阈值", "Threshold", -60, 0, -20, 0.5, "dB"), new("ratio", "比例", "Ratio", 1, 20, 3, 0.1, ":1"), new("attack", "启动", "Attack", 0.1, 200, 10, 0.1, "ms"),
            new("release", "释放", "Release", 10, 2000, 200, 10, "ms"), new("makeup", "补偿增益", "Make-up gain", 0, 24, 0, 0.5, "dB"),
        ],
        [EffectKind.Echo] = [new("delay", "间隔", "Delay", 20, 1000, 300, 10, "ms"), new("feedback", "重复", "Feedback", 0, 90, 35, 1, "%"), new("mix", "音量", "Level", 0, 100, 30, 1, "%")],
        [EffectKind.Reverb] = [new("room", "房间大小", "Room size", 0, 100, 50, 1, "%"), new("damping", "高频衰减", "Damping", 0, 100, 50, 1, "%"), new("mix", "音量", "Level", 0, 100, 25, 1, "%")],
        [EffectKind.Convolution] = [new("gain", "增益", "Gain", -30, 12, 0, 0.5, "dB"), new("mix", "比例", "Mix", 0, 100, 100, 1, "%")],
        [EffectKind.Limiter] = [new("gain", "输入增益", "Input gain", 0, 24, 0, 0.5, "dB"), new("ceiling", "上限", "Ceiling", -12, 0, -1, 0.1, "dB"), new("release", "释放", "Release", 10, 1000, 150, 10, "ms")],
        [EffectKind.Vst3] = [new("gain", "增益", "Gain", -24, 24, 0, 0.5, "dB"), new("mix", "比例", "Mix", 0, 100, 100, 1, "%")],
    };

    public static IReadOnlyList<EffectValue> ValuesOf(EffectKind kind) => All[kind];

    public const int Most = 16;
    public static IReadOnlyList<EffectSpec> Usual { get; } = [new(EffectKind.Equalizer), new(EffectKind.Parametric)];

    /// <summary>Exactly one of each equaliser; one that is missing goes where it always was, at the beginning.</summary>
    public static IReadOnlyList<EffectSpec> Tidy(IEnumerable<EffectSpec> chain)
    {
        var list = new List<EffectSpec>();
        foreach (var e in chain)
            if (list.Count < Most && !(IsFixed(e.Kind) && list.Any(x => x.Kind == e.Kind))) list.Add(IsFixed(e.Kind) ? new(e.Kind) : e);
        if (list.All(e => e.Kind != EffectKind.Parametric)) list.Insert(list.FindIndex(e => e.Kind == EffectKind.Equalizer) + 1, new(EffectKind.Parametric));
        if (list.All(e => e.Kind != EffectKind.Equalizer)) list.Insert(0, new(EffectKind.Equalizer));
        return list;
    }

    public static string Write(IEnumerable<EffectSpec> chain) => new JsonArray([.. chain.Select(e =>
    {
        var o = new JsonObject { ["kind"] = e.Kind.ToString(), ["on"] = e.On };
        if (e.Values is { Count: > 0 }) o["values"] = new JsonObject(e.Values.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => KeyValuePair.Create(v.Key, (JsonNode?)v.Value)));
        if (e.File.Length > 0) o["file"] = e.File;
        return (JsonNode)o;
    })]).ToJsonString();

    /// <summary>Leaves out what it does not know, so a chain of a later version still opens.</summary>
    public static IReadOnlyList<EffectSpec> Read(string json)
    {
        var list = new List<EffectSpec>();
        try
        {
            foreach (var node in JsonNode.Parse(json) as JsonArray ?? [])
            {
                if (node is not JsonObject o || o["kind"] is not JsonValue k || !k.TryGetValue<string>(out var name)) continue;
                if (!Enum.GetValues<EffectKind>().Any(x => x.ToString() == name)) continue;
                var kind = Enum.Parse<EffectKind>(name);
                var values = new Dictionary<string, double>();
                if (o["values"] is JsonObject map)
                    foreach (var v in ValuesOf(kind))
                        if (map[v.Name] is JsonValue n && n.TryGetValue<double>(out var number)) values[v.Name] = Math.Clamp(number, v.Least, v.Most);
                list.Add(new EffectSpec(kind, o["on"] is not JsonValue on || !on.TryGetValue<bool>(out var b) || b, values, o["file"] is JsonValue f && f.TryGetValue<string>(out var file) ? file : ""));
            }
        }
        catch (System.Text.Json.JsonException) { }
        return Tidy(list);
    }
}

/// <summary>Works on interleaved samples in place, on the audio thread. <see cref="Set"/> may come from any thread meanwhile.</summary>
public interface IEffect
{
    void Set(EffectSpec spec);
    void Process(Span<float> samples);
    /// <summary>Forgets what is still ringing, before other music begins.</summary>
    void Reset();
}

/// <summary>
/// The effects in the listener's order. An effect that stays in the chain keeps its state when others move, come or go.
/// android/…/audio/Effects.kt and ios/…/Effects.swift do the same sums; shared/testdata/effects.json checks all three.
/// </summary>
public sealed class EffectChain(int sampleRate, int channels, Equalizer equalizer, ParametricEqualizer parametric, Func<string, int, float[][]?>? impulse = null)
{
    private sealed record Link(EffectKind Kind, IEffect? Effect, string File);

    private readonly Lock _setting = new();
    private volatile Link[] _links = [new(EffectKind.Equalizer, null, ""), new(EffectKind.Parametric, null, "")];
    private volatile bool _reset;

    /// <summary>May take a while when an impulse response has to be read, so not on the audio thread.</summary>
    public void Set(IEnumerable<EffectSpec> chain)
    {
        lock (_setting)
        {
            var old = _links.ToList();
            var links = new List<Link>();
            foreach (var spec in EffectBook.Tidy(chain).Where(e => e.On || EffectBook.IsFixed(e.Kind)))
            {
                if (EffectBook.IsFixed(spec.Kind)) { links.Add(new Link(spec.Kind, null, "")); continue; }
                var kept = old.FindIndex(l => l.Kind == spec.Kind && l.File == spec.File);
                IEffect? effect;
                if (kept >= 0) { effect = old[kept].Effect; old.RemoveAt(kept); }
                else effect = Create(spec);
                if (effect is null) continue;
                effect.Set(spec);
                links.Add(new Link(spec.Kind, effect, spec.File));
            }
            _links = [.. links];
        }
    }

    private IEffect? Create(EffectSpec spec) => spec.Kind switch
    {
        EffectKind.Channels => new ChannelEffect(channels), EffectKind.Crossfeed => new Crossfeed(sampleRate, channels), EffectKind.Compressor => new Compressor(sampleRate, channels),
        EffectKind.Echo => new Echo(sampleRate, channels), EffectKind.Reverb => new Reverb(sampleRate, channels), EffectKind.Limiter => new LookAheadLimiter(sampleRate, channels),
        EffectKind.Convolution => spec.File.Length > 0 && impulse?.Invoke(spec.File, sampleRate) is { Length: > 0 } sound && sound[0].Length > 0 ? new Convolver(channels, sound) : null,
        EffectKind.Vst3 => new Vst3Effect(sampleRate, channels, spec.File),
        _ => null,
    };

    public void Reset() => _reset = true;

    public void Process(Span<float> samples)
    {
        var links = _links;
        if (_reset)
        {
            _reset = false;
            foreach (var l in links) l.Effect?.Reset();
        }
        foreach (var l in links)
        {
            if (l.Effect is { } effect) effect.Process(samples);
            else if (l.Kind == EffectKind.Equalizer) equalizer.Process(samples);
            else parametric.Process(samples);
        }
    }
}

/// <summary>Balance, width and order of the two sides, and surround folded into them. Other channels pass unless they are folded.</summary>
public sealed class ChannelEffect(int channels) : IEffect
{
    private sealed record State(float Left, float Right, float Width, bool Swap, bool Fold);
    private volatile State _state = new(1, 1, 1, false, false);

    public void Set(EffectSpec s)
    {
        var balance = s["balance"] / 100;
        _state = new State((float)Math.Min(1, 1 - balance), (float)Math.Min(1, 1 + balance), (float)(s["width"] / 100), s["swap"] >= 0.5, s["fold"] >= 0.5);
    }

    public void Reset() { }

    public void Process(Span<float> x)
    {
        if (channels < 2) return;
        var s = _state;
        const float half = 0.70710678f;
        var fold = s.Fold && channels >= 6;
        for (var i = 0; i + channels <= x.Length; i += channels)
        {
            float l = x[i], r = x[i + 1];
            if (fold)
            {
                // Left, right, centre, bass, then pairs. The bass channel is left out, as is usual, and the sum is kept from getting louder.
                l += half * x[i + 2];
                r += half * x[i + 2];
                for (var c = 4; c + 1 < channels; c += 2) { l += half * x[i + c]; r += half * x[i + c + 1]; }
                var scale = 1 / (1 + half * (channels / 2 - 1));
                l *= scale;
                r *= scale;
                for (var c = 2; c < channels; c++) x[i + c] = 0;
            }
            if (s.Swap) (l, r) = (r, l);
            float mid = 0.5f * (l + r), side = 0.5f * (l - r) * s.Width;
            x[i] = (mid + side) * s.Left;
            x[i + 1] = (mid - side) * s.Right;
        }
    }
}

/// <summary>Lets each ear hear some bass of the other side, as with loudspeakers. What is in the middle stays exactly as it was.</summary>
public sealed class Crossfeed(int sampleRate, int channels) : IEffect
{
    private sealed record State(double Share, double Smooth);
    private volatile State _state = new(0, 1);
    private double _low;

    public void Set(EffectSpec s) => _state = new State(s["amount"] / 200, 1 - Math.Exp(-2 * Math.PI * s["cutoff"] / sampleRate));
    public void Reset() => _low = 0;

    public void Process(Span<float> x)
    {
        if (channels < 2) return;
        var s = _state;
        for (var i = 0; i + channels <= x.Length; i += channels)
        {
            _low += s.Smooth * ((double)x[i + 1] - x[i] - _low);
            if (Math.Abs(_low) < 1e-18) _low = 0;
            var add = s.Share * _low;
            x[i] = (float)(x[i] + add);
            x[i + 1] = (float)(x[i + 1] - add);
        }
    }
}

/// <summary>Turns down what is louder than the threshold. All channels move together, so the picture does not wander.</summary>
public sealed class Compressor(int sampleRate, int channels) : IEffect
{
    private sealed record State(double Threshold, double Slope, double Attack, double Release, double Makeup);
    private volatile State _state = new(0, 0, 1, 1, 0);
    private double _reduction; // in dB, 0 or below

    public void Set(EffectSpec s) => _state = new State(s["threshold"], 1 - 1 / s["ratio"], Speed(s["attack"]), Speed(s["release"]), s["makeup"]);
    private double Speed(double ms) => 1 - Math.Exp(-1000 / (ms * sampleRate));
    public void Reset() => _reduction = 0;

    public void Process(Span<float> x)
    {
        var s = _state;
        for (var i = 0; i + channels <= x.Length; i += channels)
        {
            var peak = 0f;
            for (var c = 0; c < channels; c++) peak = Math.Max(peak, Math.Abs(x[i + c]));
            var over = peak > 1e-6f ? 20 * Math.Log10(peak) - s.Threshold : 0;
            var target = over > 0 ? -over * s.Slope : 0;
            _reduction += (target < _reduction ? s.Attack : s.Release) * (target - _reduction);
            var gain = (float)Math.Pow(10, (_reduction + s.Makeup) / 20);
            for (var c = 0; c < channels; c++) x[i + c] *= gain;
        }
    }
}

public sealed class Echo : IEffect
{
    private sealed record State(int Frames, float Feedback, float Mix);
    private readonly int _rate, _channels;
    private readonly float[] _line;
    private int _at;
    private volatile State _state = new(1, 0, 0);

    public Echo(int sampleRate, int channels)
    {
        (_rate, _channels) = (sampleRate, channels);
        _line = new float[(sampleRate + 1) * channels]; // the longest delay is a second
    }

    public void Set(EffectSpec s) => _state = new State(Math.Max(1, (int)(s["delay"] * _rate / 1000)), (float)(s["feedback"] / 100), (float)(s["mix"] / 100));
    public void Reset() => Array.Clear(_line);

    public void Process(Span<float> x)
    {
        var s = _state;
        var frames = _line.Length / _channels;
        for (var i = 0; i + _channels <= x.Length; i += _channels)
        {
            var from = _at - s.Frames;
            if (from < 0) from += frames;
            for (var c = 0; c < _channels; c++)
            {
                var old = _line[from * _channels + c];
                var keep = x[i + c] + old * s.Feedback;
                _line[_at * _channels + c] = Math.Abs(keep) < 1e-15f ? 0 : keep;
                x[i + c] += old * s.Mix;
            }
            if (++_at == frames) _at = 0;
        }
    }
}

/// <summary>Eight damped combs and four all-passes a side, after Schroeder and Moorer, with the lengths of the public domain "Freeverb".</summary>
public sealed class Reverb : IEffect
{
    private static readonly int[] Combs = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617], Passes = [556, 441, 341, 225];
    private const int Spread = 23; // the right side is a little longer

    private sealed record State(float Feedback, float Damp, float Mix);
    private readonly int _channels;
    private readonly float[][] _combs, _passes;
    private readonly int[] _combAt, _passAt;
    private readonly float[] _low;
    private volatile State _state = new(0, 0, 0);

    public Reverb(int sampleRate, int channels)
    {
        _channels = channels;
        int Length(int at44100) => Math.Max(1, (int)((long)at44100 * sampleRate / 44100));
        _combs = [.. from side in new[] { 0, Spread } from n in Combs select new float[Length(n + side)]];
        _passes = [.. from side in new[] { 0, Spread } from n in Passes select new float[Length(n + side)]];
        (_combAt, _passAt, _low) = (new int[_combs.Length], new int[_passes.Length], new float[_combs.Length]);
    }

    public void Set(EffectSpec s) => _state = new State((float)(0.7 + 0.28 * s["room"] / 100), (float)(0.4 * s["damping"] / 100), (float)(s["mix"] / 100));

    public void Reset()
    {
        foreach (var line in _combs.Concat(_passes)) Array.Clear(line);
        Array.Clear(_low);
    }

    public void Process(Span<float> x)
    {
        var s = _state;
        var sides = Math.Min(2, _channels);
        for (var i = 0; i + _channels <= x.Length; i += _channels)
        {
            var input = (sides == 2 ? x[i] + x[i + 1] : 2 * x[i]) * 0.015f;
            for (var side = 0; side < sides; side++)
            {
                var sum = 0f;
                for (var n = side * 8; n < side * 8 + 8; n++)
                {
                    var line = _combs[n];
                    var old = line[_combAt[n]];
                    sum += old;
                    var low = old * (1 - s.Damp) + _low[n] * s.Damp;
                    _low[n] = Math.Abs(low) < 1e-15f ? 0 : low;
                    line[_combAt[n]] = input + _low[n] * s.Feedback;
                    if (++_combAt[n] == line.Length) _combAt[n] = 0;
                }
                for (var n = side * 4; n < side * 4 + 4; n++)
                {
                    var line = _passes[n];
                    var old = line[_passAt[n]];
                    var keep = sum + old * 0.5f;
                    line[_passAt[n]] = Math.Abs(keep) < 1e-15f ? 0 : keep;
                    sum = old - sum;
                    if (++_passAt[n] == line.Length) _passAt[n] = 0;
                }
                x[i + side] += sum * s.Mix * 3;
            }
        }
    }
}

/// <summary>
/// Never lets a sample above the ceiling: it sees peaks 5 ms ahead and turns the music down smoothly before they come.
/// The gain is the average over those 5 ms of the lowest gain any peak in reach needs, which can never be above what the peak itself needs.
/// </summary>
public sealed class LookAheadLimiter : IEffect
{
    private sealed record State(float Gain, double Ceiling, double Release);
    private readonly int _rate, _channels, _reach;
    private readonly float[] _line;
    private readonly double[] _held, _least;   // the last gains, and the lowest needed ones still in reach
    private readonly long[] _leastAt;
    private long _frame, _first, _last;        // _first..<_last is what _least holds
    private double _gain = 1, _sum;
    private volatile State _state = new(1, 1, 1);

    public LookAheadLimiter(int sampleRate, int channels)
    {
        (_rate, _channels, _reach) = (sampleRate, channels, Math.Max(1, sampleRate / 200) + 1);
        _line = new float[_reach * channels];
        (_held, _least, _leastAt) = (new double[_reach], new double[_reach + 1], new long[_reach + 1]);
        Reset();
    }

    public void Set(EffectSpec s) => _state = new State((float)Math.Pow(10, s["gain"] / 20), Math.Pow(10, s["ceiling"] / 20), 1 - Math.Exp(-1000 / (s["release"] * _rate)));

    public void Reset()
    {
        Array.Clear(_line);
        Array.Fill(_held, 1);
        (_frame, _first, _last, _gain, _sum) = (0, 0, 0, 1, _reach);
    }

    public void Process(Span<float> x)
    {
        var s = _state;
        var size = _least.Length;
        for (var i = 0; i + _channels <= x.Length; i += _channels)
        {
            var peak = 0f;
            for (var c = 0; c < _channels; c++) { x[i + c] *= s.Gain; peak = Math.Max(peak, Math.Abs(x[i + c])); }
            var need = peak > s.Ceiling ? s.Ceiling / peak : 1;
            while (_last > _first && _least[(_last - 1) % size] >= need) _last--;
            (_least[_last % size], _leastAt[_last % size]) = (need, _frame);
            _last++;
            if (_leastAt[_first % size] <= _frame - _reach) _first++;
            var low = _least[_first % size];
            _gain = Math.Min(low, _gain + s.Release * (1 - _gain));
            var at = (int)(_frame % _reach);
            _sum += _gain - _held[at];
            _held[at] = _gain;
            var gain = (float)(_sum / _reach);
            var next = (int)((_frame + 1) % _reach); // written `_reach - 1` frames ago
            for (var c = 0; c < _channels; c++)
            {
                _line[at * _channels + c] = x[i + c];
                x[i + c] = _line[next * _channels + c] * gain;
            }
            _frame++;
        }
    }
}

/// <summary>
/// Convolution with an impulse response, in blocks of 512 frames by FFT. The sound comes out one block (about 10 ms) later.
/// A response with one channel goes to all; otherwise each side has its own.
/// </summary>
public sealed class Convolver : IEffect
{
    public const int Block = 512;
    private const int Size = Block * 2, Bins = Block + 1;

    private readonly int _channels, _parts;
    private readonly float[][] _re, _im;       // spectra of the response: [channel][part * Bins + bin]
    private readonly float[][] _pastRe, _pastIm;
    private readonly float[] _in, _out;        // [channel * Size/Block + frame]
    private readonly double[] _workRe = new double[Size], _workIm = new double[Size], _sumRe = new double[Bins], _sumIm = new double[Bins];
    private readonly Fourier _fourier = new(Size);
    private int _at, _part;
    private volatile float[] _levels = [1, 1]; // wet, dry

    public Convolver(int channels, float[][] impulse)
    {
        _channels = channels;
        _parts = (impulse[0].Length + Block - 1) / Block;
        (_re, _im, _pastRe, _pastIm) = (new float[channels][], new float[channels][], new float[channels][], new float[channels][]);
        for (var c = 0; c < channels; c++)
        {
            var sound = impulse[Math.Min(c, impulse.Length - 1)];
            (_re[c], _im[c], _pastRe[c], _pastIm[c]) = (new float[_parts * Bins], new float[_parts * Bins], new float[_parts * Bins], new float[_parts * Bins]);
            for (var p = 0; p < _parts; p++)
            {
                Array.Clear(_workRe);
                Array.Clear(_workIm);
                for (var i = 0; i < Block && p * Block + i < sound.Length; i++) _workRe[i] = sound[p * Block + i];
                _fourier.Run(_workRe, _workIm, false);
                for (var b = 0; b < Bins; b++) (_re[c][p * Bins + b], _im[c][p * Bins + b]) = ((float)_workRe[b], (float)_workIm[b]);
            }
        }
        (_in, _out) = (new float[channels * Size], new float[channels * Block]);
    }

    public void Set(EffectSpec s) => _levels = [(float)(Math.Pow(10, s["gain"] / 20) * s["mix"] / 100), (float)(1 - s["mix"] / 100)];

    public void Reset()
    {
        foreach (var a in _pastRe.Concat(_pastIm)) Array.Clear(a);
        Array.Clear(_in);
        Array.Clear(_out);
        _at = 0;
    }

    public void Process(Span<float> x)
    {
        var levels = _levels;
        for (var i = 0; i + _channels <= x.Length; i += _channels)
        {
            for (var c = 0; c < _channels; c++)
            {
                var sample = x[i + c];
                x[i + c] = _out[c * Block + _at] * levels[0] + _in[c * Size + _at] * levels[1]; // the older half of _in is the music one block ago
                _in[c * Size + Block + _at] = sample;
            }
            if (++_at < Block) continue;
            _at = 0;
            Turn();
        }
    }

    private void Turn()
    {
        for (var c = 0; c < _channels; c++)
        {
            for (var i = 0; i < Size; i++) (_workRe[i], _workIm[i]) = (_in[c * Size + i], 0);
            _fourier.Run(_workRe, _workIm, false);
            for (var b = 0; b < Bins; b++) (_pastRe[c][_part * Bins + b], _pastIm[c][_part * Bins + b]) = ((float)_workRe[b], (float)_workIm[b]);
            Array.Clear(_sumRe);
            Array.Clear(_sumIm);
            for (var p = 0; p < _parts; p++)
            {
                int past = (_part - p + _parts) % _parts * Bins, own = p * Bins;
                float[] ar = _pastRe[c], ai = _pastIm[c], hr = _re[c], hi = _im[c];
                for (var b = 0; b < Bins; b++)
                {
                    _sumRe[b] += ar[past + b] * hr[own + b] - ai[past + b] * hi[own + b];
                    _sumIm[b] += ar[past + b] * hi[own + b] + ai[past + b] * hr[own + b];
                }
            }
            for (var b = 0; b < Bins; b++) (_workRe[b], _workIm[b]) = (_sumRe[b], _sumIm[b]);
            for (var b = Bins; b < Size; b++) (_workRe[b], _workIm[b]) = (_sumRe[Size - b], -_sumIm[Size - b]);
            _fourier.Run(_workRe, _workIm, true);
            for (var i = 0; i < Block; i++) _out[c * Block + i] = (float)_workRe[Block + i];
            Array.Copy(_in, c * Size + Block, _in, c * Size, Block);
        }
        _part = (_part + 1) % _parts;
    }
}

/// <summary>A plain radix-2 FFT that works in place without allocating.</summary>
public sealed class Fourier
{
    private readonly int _size;
    private readonly int[] _order;
    private readonly double[] _cos, _sin;

    public Fourier(int size)
    {
        _size = size;
        _order = new int[size];
        for (int i = 1, j = 0; i < size; i++)
        {
            var bit = size >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            _order[i] = j;
        }
        (_cos, _sin) = (new double[size / 2], new double[size / 2]);
        for (var i = 0; i < size / 2; i++) (_cos[i], _sin[i]) = (Math.Cos(2 * Math.PI * i / size), Math.Sin(2 * Math.PI * i / size));
    }

    public void Run(double[] re, double[] im, bool back)
    {
        for (var i = 1; i < _size; i++)
            if (_order[i] > i) (re[i], re[_order[i]], im[i], im[_order[i]]) = (re[_order[i]], re[i], im[_order[i]], im[i]);
        for (var half = 1; half < _size; half *= 2)
        {
            var step = _size / (2 * half);
            for (var start = 0; start < _size; start += 2 * half)
                for (var k = 0; k < half; k++)
                {
                    double wr = _cos[k * step], wi = back ? _sin[k * step] : -_sin[k * step];
                    int a = start + k, b = a + half;
                    double tr = re[b] * wr - im[b] * wi, ti = re[b] * wi + im[b] * wr;
                    (re[b], im[b]) = (re[a] - tr, im[a] - ti);
                    re[a] += tr;
                    im[a] += ti;
                }
        }
        if (!back) return;
        for (var i = 0; i < _size; i++) { re[i] /= _size; im[i] /= _size; }
    }
}
