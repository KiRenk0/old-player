using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OldPlayer.Core.Visuals;

namespace OldPlayer.Core.Plugins;

/// <summary>Something is wrong with a plugin; the message is for the user.</summary>
public sealed class PluginException(string message) : Exception(message);

/// <param name="Kind">text, secret or switch.</param>
public sealed record PluginSetting(string Id, string Name, string Kind, JsonNode Default);
public sealed record EqPreset(string Id, string Name, double[] Gains);
public sealed record SkinTheme(string Id, string Name, string Base, string Accent, string Frame, string PaneBack, string PaneText, string PaneDim, string BarBack);
public sealed record PluginLibraryQuery(string Artist = "", string Album = "", string Genre = "", string Title = "", int MinRating = 0, int MinYear = 0, int MaxYear = 0, int Limit = 200);

/// <summary>A checked plugin.json. docs/plugins.md describes the format; PluginManifest.kt reads the same.</summary>
public sealed partial record PluginManifest
{
    /// <summary>The version of the interface, raised only when old plugins would stop working.</summary>
    public const int Api = 1;
    /// <summary>In <see cref="Hosts"/>: any address, without encryption too.</summary>
    public const string Anywhere = "*";
    private const int LargestFile = 2_000_000;

    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Version { get; init; }
    public string Author { get; init; } = "";
    public string About { get; init; } = "";
    public IReadOnlyList<string> Hosts { get; init; } = [];
    public IReadOnlyList<string> Permissions { get; init; } = [];
    public IReadOnlyList<PluginSetting> Settings { get; init; } = [];
    public IReadOnlyList<EqPreset> EqPresets { get; init; } = [];
    public IReadOnlyList<VizPreset> Effects { get; init; } = [];
    public IReadOnlyList<SkinTheme> Themes { get; init; } = [];

    [GeneratedRegex("^[a-z][a-z0-9-]{1,39}$")] private static partial Regex IdShape();
    [GeneratedRegex("^[a-z0-9]([a-z0-9.-]*[a-z0-9])?$")] private static partial Regex HostShape();
    [GeneratedRegex("^#[0-9a-fA-F]{6}$")] private static partial Regex ColourShape();

    public static PluginManifest Parse(string json)
    {
        JsonObject root;
        try { root = JsonNode.Parse(json.TrimStart('\uFEFF')) as JsonObject ?? throw Bad(Tr("最外层必须是一个对象", "the outermost value must be an object")); }
        catch (JsonException e) { throw Bad(e.Message); }
        try
        {
            if (root["api"] is not { } api || api.GetValueKind() != JsonValueKind.Number) throw Bad(Tr("缺少 api", "api is missing"));
            if (api.GetValue<double>() is var wanted && wanted != Api)
                throw new PluginException(wanted > Api ? Tr("这个插件需要更新版本的播放器", "This plugin needs a newer version of the player") : Tr("这个插件的接口版本已不受支持", "The plugin's interface version is no longer supported"));
            var id = Id_(root, "plugin.json");
            var name = Name_(root, "plugin.json");
            return new PluginManifest
            {
                Id = id, Name = name, Version = Text(root, "version", 40) is { Length: > 0 } v ? v : throw Bad(Tr("缺少 version", "version is missing")),
                Author = Text(root, "author", 100), About = Tr(Text(root, "about", 1000), Text(root, "aboutEn", 1000) is { Length: > 0 } en ? en : Text(root, "about", 1000)),
                Hosts = [.. Items(root, "hosts", 20).Select(h => Host(h))],
                Permissions = [.. Items(root, "permissions", 10).Select(Permission).Distinct()],
                Settings = Distinct(Items(root, "settings", 30).Select(s => Setting(Object(s, "settings"))), s => s.Id, "settings"),
                EqPresets = Distinct(Items(root, "eqPresets", 100).Select(p => Preset(Object(p, "eqPresets"), id)), p => p.Id, "eqPresets"),
                Effects = Distinct(Items(root, "effects", 100).Select(p => Effect(Object(p, "effects"), id, name)), p => p.Id, "effects"),
                Themes = Distinct(Items(root, "themes", 20).Select(t => Theme(Object(t, "themes"), id)), t => t.Id, "themes"),
            };
        }
        // A value of another kind than expected, or the same key twice.
        catch (Exception e) when (e is InvalidOperationException or FormatException or JsonException or ArgumentException) { throw Bad(e.Message); }
    }

    private static PluginException Bad(string what) => new(Tr($"plugin.json 有误：{what}", $"plugin.json is not right: {what}"));

    // ---- parts ---------------------------------------------------------------------------------

    private static string Text(JsonObject o, string key, int longest)
    {
        var text = o[key]?.GetValue<string>().Trim() ?? "";
        return text.Length <= longest ? text : throw Bad(Tr($"{key} 太长", $"{key} is too long"));
    }

    private static string Id_(JsonObject o, string where) =>
        Text(o, "id", 40) is var id && IdShape().IsMatch(id) ? id : throw Bad(Tr($"{where} 的 id 要用小写字母开头，只含小写字母、数字和连字符，2 到 40 个字符", $"the id in {where} must start with a lower-case letter and have 2 to 40 lower-case letters, digits and hyphens"));

    private static string Name_(JsonObject o, string where)
    {
        var name = Text(o, "name", 80);
        if (name.Length == 0) throw Bad(Tr($"{where} 缺少 name", $"name is missing in {where}"));
        return Tr(name, Text(o, "nameEn", 80) is { Length: > 0 } en ? en : name);
    }

    private static IEnumerable<JsonNode?> Items(JsonObject o, string key, int most)
    {
        if (o[key] is not { } value) return [];
        var list = value.AsArray();
        return list.Count <= most ? list : throw Bad(Tr($"{key} 最多 {most} 项", $"{key} may have {most} entries at most"));
    }

    private static JsonObject Object(JsonNode? n, string where) => n as JsonObject ?? throw Bad(Tr($"{where} 的每一项都要是对象", $"every entry of {where} must be an object"));

    private static IReadOnlyList<T> Distinct<T>(IEnumerable<T> items, Func<T, string> id, string where)
    {
        var list = items.ToList();
        return list.Select(id).Distinct().Count() == list.Count ? list : throw Bad(Tr($"{where} 里有重复的 id", $"an id appears twice in {where}"));
    }

    private static string Host(JsonNode? n)
    {
        var host = n?.GetValue<string>().Trim().ToLower(CultureInfo.InvariantCulture) ?? "";
        return host == Anywhere || HostShape().IsMatch(host) ? host : throw Bad(Tr($"hosts 里只写域名，例如 api.example.org：{host}", $"hosts takes plain host names such as api.example.org: {host}"));
    }

    private static PluginSetting Setting(JsonObject o)
    {
        var id = Id_(o, "settings");
        var kind = Text(o, "kind", 10) is { Length: > 0 } k ? k : "text";
        var start = o["default"];
        return kind switch
        {
            "switch" => new PluginSetting(id, Name_(o, "settings"), kind, start?.GetValue<bool>() ?? false),
            "text" or "secret" => new PluginSetting(id, Name_(o, "settings"), kind, start?.GetValue<string>() ?? ""),
            _ => throw Bad(Tr($"不认识的设置类型 {kind}", $"unknown kind of setting {kind}")),
        };
    }

    private static EqPreset Preset(JsonObject o, string plugin)
    {
        var gains = o["gains"]?.AsArray().Select(g => g!.GetValue<double>()).ToArray();
        if (gains is not { Length: 10 } || gains.Any(g => !(Math.Abs(g) <= 12))) throw Bad(Tr("gains 要有 10 个数，每个在 -12 到 12 之间", "gains needs 10 numbers from -12 to 12"));
        return new EqPreset($"{plugin}/{Id_(o, "eqPresets")}", Name_(o, "eqPresets"), gains);
    }

    private static string Permission(JsonNode? n)
    {
        var perm = n?.GetValue<string>().Trim().ToLower(CultureInfo.InvariantCulture) ?? "";
        return perm == "library" ? perm : throw Bad(Tr($"不认识的权限 {perm}", $"unknown permission {perm}"));
    }

    private static SkinTheme Theme(JsonObject o, string plugin)
    {
        var id = Id_(o, "themes");
        var name = Name_(o, "themes");
        var baseSkin = Text(o, "base", 20).ToLowerInvariant() is { Length: > 0 } b ? b : "wmp11";
        if (baseSkin is not ("wmp9" or "wmp10" or "wmp11" or "wmp12" or "winamp" or "zune"))
            throw Bad($"themes/{id}: " + Tr("base 只能是 wmp9、wmp10、wmp11、wmp12、winamp 或 zune", "base must be wmp9, wmp10, wmp11, wmp12, winamp or zune"));
        string Colour(string key, string fallback)
        {
            var c = Text(o, key, 10) is { Length: > 0 } raw ? raw : fallback;
            return ColourShape().IsMatch(c) ? c : throw Bad($"themes/{id}: " + Tr($"{key} 要是 #rrggbb 颜色", $"{key} must be a #rrggbb colour"));
        }
        return new SkinTheme($"{plugin}/{id}", name, baseSkin, Colour("accent", "#1583a8"), Colour("frame", "#0b0c0e"),
            Colour("paneBack", "#121417"), Colour("paneText", "#e9eef2"), Colour("paneDim", "#8e99a4"), Colour("barBack", "#16181d"));
    }

    /// <summary>The shaders trust their numbers, so everything they get is checked here.</summary>
    private static VizPreset Effect(JsonObject o, string plugin, string pluginName)
    {
        var id = Id_(o, "effects");
        var name = Name_(o, "effects");
        PluginException Wrong(string what) => Bad($"effects/{id}: {what}");
        var effect = JsonSerializer.Deserialize<VizPreset>(new JsonObject(o.Where(p => p.Key is not ("id" or "name" or "nameEn" or "group" or "groupEn")).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())))
        {
            ["id"] = $"{plugin}/{id}", ["name"] = name, ["group"] = pluginName,
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        if (effect.Kind == "shader")
        {
            if (string.IsNullOrWhiteSpace(effect.Shader) || effect.Shader.Length > CustomShader.MaxLength)
                throw Wrong(Tr("shader 效果需要非空的 shader 代码（不超过 32768 字符）", "a shader effect needs non-empty shader code (up to 32768 characters)"));
            return effect;
        }
        if (effect.Kind is not ("feedback" or "bars" or "mist")) throw Wrong(Tr("kind 只能是 feedback、bars、mist 或 shader", "kind must be feedback, bars, mist or shader"));
        foreach (var (key, v) in new[] { ("warpA", effect.WarpA), ("warpB", effect.WarpB), ("warpC", effect.WarpC), ("fade", effect.Fade), ("place", effect.Place), ("look", effect.Look), ("bars", effect.Bars) })
            if (!Four(v)) throw Wrong(Tr($"{key} 要有 4 个数", $"{key} needs 4 numbers"));
        if (effect.Bars[0] is < 8 or > 256) throw Wrong(Tr("条数要在 8 到 256 之间", "the number of bars must be from 8 to 256"));
        if (effect.Palette is not { Length: 4 } || effect.Palette.Append(effect.Back).Any(c => c is null || !ColourShape().IsMatch(c))) throw Wrong(Tr("palette 要有 4 个 #rrggbb 颜色，back 要有 1 个", "palette needs 4 colours as #rrggbb, back needs one"));
        if (effect.Lines is not { Length: <= 8 }) throw Wrong(Tr("lines 最多 8 条", "lines may have 8 entries at most"));
        if (effect.Kind == "feedback" && effect.Lines.Length == 0) throw Wrong(Tr("feedback 效果至少要有一条 lines", "a feedback effect needs at least one entry in lines"));
        foreach (var line in effect.Lines)
            if (line is null || !Four(line.A) || !Four(line.B) || !Four(line.Ink) || line.A[0] is < 0 or > 10 || line.A[1] is < 1 or > 64)
                throw Wrong(Tr("lines 的 a、b、ink 各要 4 个数，形状在 0 到 10 之间，份数在 1 到 64 之间", "a, b and ink of a line need 4 numbers each, the shape from 0 to 10, the copies from 1 to 64"));
        return effect;
    }

    private static bool Four(float[]? v) => v is { Length: 4 } && v.All(x => Math.Abs(x) <= 10_000);

    // ---- files ---------------------------------------------------------------------------------

    /// <summary>
    /// Takes plugin.json and main.js out of a zip, from its top or from its only folder. Nothing else in it is ever
    /// written to disk, so names inside the zip can do no harm.
    /// </summary>
    public static (string Json, string? Script) Unzip(Stream file)
    {
        try
        {
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            var json = zip.Entries.Where(e => e.FullName.Replace('\\', '/') is var n && (n == "plugin.json" || n.EndsWith("/plugin.json") && n.Count(c => c == '/') == 1)).MinBy(e => e.FullName.Length)
                ?? throw new PluginException(Tr("这个文件里没有 plugin.json", "There is no plugin.json in this file"));
            var folder = json.FullName[..^"plugin.json".Length];
            return (Read(json)!, Read(zip.GetEntry(folder + "main.js")));
        }
        catch (InvalidDataException) { throw new PluginException(Tr("这不是有效的 zip 文件", "This is not a valid zip file")); }
    }

    private static string? Read(ZipArchiveEntry? entry)
    {
        if (entry is null) return null;
        using var from = entry.Open();
        var buffer = new byte[LargestFile + 1]; // the size written in a zip may be a lie
        var n = from.ReadAtLeast(buffer, buffer.Length, false);
        if (n > LargestFile) throw new PluginException(Tr($"{entry.Name} 太大", $"{entry.Name} is too large"));
        return System.Text.Encoding.UTF8.GetString(buffer, 0, n);
    }
}
