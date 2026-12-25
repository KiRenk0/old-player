using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OldPlayer.Core.Visuals;

public sealed record VizLine(float[] A, float[] B, float[] Ink);

/// <summary>One entry of shared/viz-presets.json.</summary>
public sealed record VizPreset
{
    public required string Id { get; init; }
    public required string Group { get; init; }
    public required string Name { get; init; }
    public string? GroupEn { get; init; }
    public string? NameEn { get; init; }
    public required string Kind { get; init; }
    public float[] WarpA { get; init; } = [1, 0, 0, 0];
    public float[] WarpB { get; init; } = [0, 1, 0, 1];
    public float[] WarpC { get; init; } = [0, 0, 1, 0];
    public float[] Fade { get; init; } = [0.95f, 0, 0, 0.002f];
    public float[] Place { get; init; } = [0, 0, 0, 0];
    public string Back { get; init; } = "#000000";
    public float Sink { get; init; }
    public float[] Look { get; init; } = [1.5f, 0.3f, 0.5f, 0];
    public float[] Bars { get; init; } = [64, 0.25f, 0, 0];
    /// <summary>Lines replace darker pixels instead of adding, which keeps trails from burning out to white.</summary>
    public bool Max { get; init; }
    public string[] Palette { get; init; } = ["#ffffff", "#ffffff", "#ffffff", "#ffffff"];
    public VizLine[] Lines { get; init; } = [];
    public string? Shader { get; init; }

    [JsonIgnore] public string FullName => $"{Group}{Tr("：", ": ")}{Name}";
    [JsonIgnore] public int BarCount => (int)Bars[0];

    public Rgb Color(int i) => Rgb.Parse(Palette[i]);
}

public readonly record struct Rgb(float R, float G, float B)
{
    public static Rgb Parse(string hex)
    {
        var v = int.Parse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new Rgb((v >> 16 & 255) / 255f, (v >> 8 & 255) / 255f, (v & 255) / 255f);
    }

    public static Rgb Hsv(double h, double s, double v)
    {
        float F(double n)
        {
            var k = (n + (h - Math.Floor(h)) * 6) % 6;
            return (float)(v - v * s * Math.Clamp(Math.Min(k, 4 - k), 0, 1));
        }
        return new Rgb(F(5), F(3), F(1));
    }
}

public sealed record AlchemyWarp(string Name, float[] A, float[] B, float[] C, float[] Fade, float[] Place, float Sink);
public sealed record AlchemyBook(double[] SceneSeconds, double BlendSeconds, AlchemyWarp[] Warps, VizLine[][] Casts);

public sealed record VizBook(AlchemyBook Alchemy, VizPreset[] Presets)
{
    public static VizBook Load(string json)
    {
        var book = JsonSerializer.Deserialize<VizBook>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        return book with { Presets = [.. book.Presets.Select(p => p with { Group = Tr(p.Group, p.GroupEn ?? p.Group), Name = Tr(p.Name, p.NameEn ?? p.Name) })] };
    }
}

/// <summary>What one frame needs, whether it came from a fixed preset or from the Alchemy director.</summary>
public sealed class VizFrame
{
    public float[] WarpA = [1, 0, 0, 0], WarpB = [0, 1, 0, 1], WarpC = [0, 0, 1, 0], Fade = [1, 0, 0, 0], Place = [0, 0, 0, 0];
    public float[] Look = [0, 0, 0, 0], Anchor = [0, 0, 0, 0];
    public Rgb Back;
    public float Sink;
    public Rgb[] Palette = new Rgb[4];
    public VizLine[] Lines = [];
    public bool Max;

    public static VizFrame From(VizPreset p) => new()
    {
        WarpA = p.WarpA, WarpB = p.WarpB, WarpC = p.WarpC, Fade = p.Fade, Place = p.Place, Look = p.Look, Lines = p.Lines,
        Max = p.Max, Back = Rgb.Parse(p.Back), Sink = p.Sink, Palette = [.. Enumerable.Range(0, 4).Select(p.Color)],
    };
}

/// <summary>
/// Runs Alchemy: every few seconds, preferably on a beat, a new combination of motion, curves and colours.
/// Numbers glide from one scene to the next; folds and curves switch at once and the trails hide the cut.
/// </summary>
public sealed class AlchemyDirector(AlchemyBook book, int seed)
{
    private readonly Random _random = new(seed);
    private AlchemyWarp? _from, _to;
    private VizLine[] _cast = [];
    private double _age, _length, _time;
    private readonly double[] _hueFrom = new double[4], _hueTo = new double[4];
    private double _backFrom, _backTo;
    private float _anchorSeed;

    public VizFrame Next(double dt, float beat)
    {
        _time += dt;
        _age += dt;
        if (_to is null || _age > _length || (_age > book.SceneSeconds[0] && beat > 0.98f)) NewScene();

        var k = Math.Clamp(_age / book.BlendSeconds, 0, 1);
        k = k * k * (3 - 2 * k);
        float[] Mix(Func<AlchemyWarp, float[]> f) => f(_from!).Zip(f(_to!), (a, b) => (float)(a + (b - a) * k)).ToArray();
        var fold = _to!.C;
        double Hue(int i) => _hueFrom[i] + (_hueTo[i] - _hueFrom[i]) * k + _time * 0.012;
        var back = _backFrom + (_backTo - _backFrom) * k;
        var background = Rgb.Hsv(Hue(0), 0.55, back);
        var wander = _time * 0.23 + _anchorSeed;
        return new VizFrame
        {
            WarpA = Mix(w => w.A), WarpB = Mix(w => w.B), WarpC = fold, Fade = Mix(w => w.Fade), Place = Mix(w => w.Place),
            Look = [0, 0, 0.15f, 0], Sink = (float)(_from!.Sink + (_to.Sink - _from.Sink) * k), Back = background, Lines = _cast,
            Anchor = [(float)(0.10 * Math.Sin(wander * 1.7)), (float)(0.07 * Math.Cos(wander * 1.3)), 0, 0],
            Palette = [background, Rgb.Hsv(Hue(1), 0.72, 0.95), Rgb.Hsv(Hue(2), 0.80, 0.85), Rgb.Hsv(Hue(3), 0.60, 1.0)],
        };
    }

    private void NewScene()
    {
        var next = Pick(book.Warps, _to);
        _from = _to ?? next;
        _to = next;
        _cast = Pick(book.Casts, _cast);
        _length = book.SceneSeconds[0] + _random.NextDouble() * (book.SceneSeconds[1] - book.SceneSeconds[0]);
        _anchorSeed = (float)(_random.NextDouble() * 6.28);
        _hueTo.CopyTo(_hueFrom, 0);
        var hue = _random.NextDouble();
        _hueTo[0] = hue;
        for (var i = 1; i < 4; i++) _hueTo[i] = hue + 0.18 + 0.20 * i + _random.NextDouble() * 0.12; // spread round the wheel
        if (_time <= _age) _hueTo.CopyTo(_hueFrom, 0);
        _backFrom = _backTo;
        _backTo = _random.NextDouble() < 0.35 ? 0 : 0.18 + _random.NextDouble() * 0.30;
        _age = 0;
    }

    private T Pick<T>(T[] options, T? not) where T : class
    {
        T choice;
        do choice = options[_random.Next(options.Length)];
        while (options.Length > 1 && ReferenceEquals(choice, not));
        return choice;
    }
}

public static class VizQuality
{
    public static (int Width, int Height) RenderSize(int width, int height, bool lowRes)
    {
        if (!lowRes || width < 2 || height < 2) return (width, height);
        var shortEdge = Math.Min(width, height);
        var scale = Math.Min(0.45f, 200f / shortEdge);
        var rw = Math.Clamp((int)Math.Round(width * scale), Math.Min(64, width), width);
        var rh = Math.Clamp((int)Math.Round(height * scale), Math.Min(64, height), height);
        return (rw, rh);
    }
}
