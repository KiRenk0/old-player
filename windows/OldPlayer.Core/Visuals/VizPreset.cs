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
    public required string Kind { get; init; }
    public string[] Morph { get; init; } = [];
    public float[] WarpA { get; init; } = [1, 0, 0, 0];
    public float[] WarpB { get; init; } = [0, 1, 0, 1];
    public float[] Fade { get; init; } = [0.95f, 0, 0, 0.002f];
    public float[] Drift { get; init; } = [0, 0];
    public float[] Look { get; init; } = [1.5f, 0.3f, 0.5f, 0];
    public float[] Bars { get; init; } = [64, 0.25f, 0, 0];
    /// <summary>Lines replace darker pixels instead of adding, which keeps trails from burning out to white.</summary>
    public bool Max { get; init; }
    public string[] Palette { get; init; } = ["#ffffff", "#ffffff", "#ffffff", "#ffffff"];
    public VizLine[] Lines { get; init; } = [];

    [JsonIgnore] public string FullName => $"{Group}：{Name}";
    [JsonIgnore] public int BarCount => (int)Bars[0];

    public (float R, float G, float B) Color(int i)
    {
        var v = int.Parse(Palette[i].AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return ((v >> 16 & 255) / 255f, (v >> 8 & 255) / 255f, (v & 255) / 255f);
    }

    private sealed record FileShape(VizPreset[] Presets);

    public static IReadOnlyList<VizPreset> Load(string json) =>
        JsonSerializer.Deserialize<FileShape>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.Presets;
}
