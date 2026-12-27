using System.Text.Json.Nodes;

namespace OldPlayer.Core.Audio;

/// <summary>Everything that shapes the sound, under a name: the chain and what both equalisers are set to.</summary>
public sealed record SoundPreset(string Name, IReadOnlyList<EffectSpec> Effects, bool EqOn, double EqPreamp, IReadOnlyList<double> EqGains,
    bool PeqOn, string PeqName, double PeqPreamp, IReadOnlyList<ParametricBand> PeqBands)
{
    public static SoundPreset Plain(string name) => new(name, EffectBook.Usual, false, 0, new double[10], false, "", 0, []);

    /// <summary>Whether both sound the same, whatever they are called.</summary>
    public bool Matches(SoundPreset other) => Write([this with { Name = "" }]) == Write([other with { Name = "" }]);

    /// <summary>The same text on all ports, so that a backup can move between them; shared/testdata/sound-presets.json checks it.</summary>
    public static string Write(IEnumerable<SoundPreset> presets) => new JsonArray([.. presets.Select(p => (JsonNode)new JsonObject
    {
        ["name"] = p.Name, ["effects"] = JsonNode.Parse(EffectBook.Write(p.Effects)),
        ["eqOn"] = p.EqOn, ["eqPreamp"] = p.EqPreamp, ["eqGains"] = new JsonArray([.. p.EqGains.Select(g => (JsonNode)g)]),
        ["peqOn"] = p.PeqOn, ["peqName"] = p.PeqName, ["peqPreamp"] = p.PeqPreamp,
        ["peqBands"] = new JsonArray([.. p.PeqBands.Select(b => (JsonNode)new JsonObject { ["kind"] = b.Kind.ToString(), ["freq"] = b.Frequency, ["gain"] = b.GainDb, ["q"] = b.Q, ["on"] = b.Enabled })]),
    })]).ToJsonString();

    /// <summary>What cannot be read has its usual value. A preset without a name is left out, and so is a second one of the same name.</summary>
    public static List<SoundPreset> Read(string json)
    {
        var list = new List<SoundPreset>();
        JsonArray? all;
        try { all = JsonNode.Parse(json) as JsonArray; } catch (System.Text.Json.JsonException) { return list; }
        foreach (var node in all ?? [])
        {
            if (node is not JsonObject o || Text(o["name"]).Trim() is not { Length: > 0 } name || list.Any(p => p.Name == name)) continue;
            var gains = new double[10];
            if (o["eqGains"] is JsonArray g) for (var i = 0; i < Math.Min(10, g.Count); i++) gains[i] = Number(g[i], 0, -12, 12);
            var bands = new List<ParametricBand>();
            foreach (var b in (o["peqBands"] as JsonArray ?? []).OfType<JsonObject>())
                if (Enum.GetValues<FilterKind>().Where(k => k.ToString() == Text(b["kind"])).ToArray() is [var kind])
                    bands.Add(new ParametricBand(kind, Number(b["freq"], 1000, 1, 200_000), Number(b["gain"], 0, -60, 60), Number(b["q"], 0.707, 0.01, 100), Switch(b["on"], true)));
            list.Add(new SoundPreset(name, EffectBook.Read(o["effects"]?.ToJsonString() ?? "[]"), Switch(o["eqOn"], false), Number(o["eqPreamp"], 0, -12, 12), gains,
                Switch(o["peqOn"], false), Text(o["peqName"]), Number(o["peqPreamp"], 0, -60, 60), bands));
        }
        return list;
    }

    private static string Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    private static bool Switch(JsonNode? n, bool usual) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : usual;
    private static double Number(JsonNode? n, double usual, double least, double most) => n is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? Math.Clamp(d, least, most) : usual;
}
