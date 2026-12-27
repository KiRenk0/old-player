using System.Text.Json;

namespace OldPlayer.Core;

public enum MeterMode { Off, VuPeak, Spectrum, Spectrogram, All }

public static class WmpPanelId
{
    public const string Nav = "nav";
    public const string Main = "main";
    public const string Queue = "queue";
    public const string Meters = "meters";
    public static readonly string[] All = [Nav, Main, Queue, Meters];
}

public sealed record WmpPanelSpec(string Id, bool Visible, string Dock, int Order);

/// <summary>Editable layout for WMP-family skins. Defaults match the untouched classic layout.</summary>
public sealed class WmpLayout
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
    private static readonly HashSet<string> AllowedDocks = ["left", "right", "top", "bottom", "center"];

    public List<WmpPanelSpec> Panels { get; }

    public WmpLayout(IEnumerable<WmpPanelSpec> panels) => Panels = Normalise(panels);

    public static WmpLayout Default => new([
        new WmpPanelSpec(WmpPanelId.Nav, true, "left", 0),
        new WmpPanelSpec(WmpPanelId.Main, true, "center", 1),
        new WmpPanelSpec(WmpPanelId.Queue, true, "right", 2),
        new WmpPanelSpec(WmpPanelId.Meters, false, "bottom", 3),
    ]);

    public bool IsDefault
    {
        get
        {
            var d = Default.Panels;
            return Panels.Count == d.Count && Panels.Zip(d).All(p => p.First == p.Second);
        }
    }

    public WmpPanelSpec Get(string id) => Panels.FirstOrDefault(p => p.Id == id) ?? Default.Panels.First(p => p.Id == id);

    public WmpLayout Toggle(string id, bool visible)
    {
        var next = Panels.Select(p => p.Id == id ? p with { Visible = id == WmpPanelId.Main || visible } : p).ToList();
        return new WmpLayout(next);
    }

    public WmpLayout SetDock(string id, string dock)
    {
        if (id == WmpPanelId.Main) return this;
        var d = AllowedDocks.Contains(dock) ? dock : "bottom";
        var next = Panels.Select(p => p.Id == id ? p with { Dock = d } : p).ToList();
        return new WmpLayout(next);
    }

    public WmpLayout Move(string id, int delta)
    {
        var list = Panels.OrderBy(p => p.Order).ToList();
        var i = list.FindIndex(p => p.Id == id);
        if (i < 0) return this;
        var j = Math.Clamp(i + delta, 0, list.Count - 1);
        if (i == j) return this;
        var item = list[i];
        list.RemoveAt(i);
        list.Insert(j, item);
        return new WmpLayout(list.Select((p, idx) => p with { Order = idx }));
    }

    public string Write() => JsonSerializer.Serialize(Panels, Json);

    public static WmpLayout Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Default;
        try
        {
            var parsed = JsonSerializer.Deserialize<List<WmpPanelSpec>>(json, Json);
            return parsed is { Count: > 0 } ? new WmpLayout(parsed) : Default;
        }
        catch (JsonException) { return Default; }
    }

    private static List<WmpPanelSpec> Normalise(IEnumerable<WmpPanelSpec> source)
    {
        var defaults = new Dictionary<string, WmpPanelSpec>
        {
            [WmpPanelId.Nav] = new(WmpPanelId.Nav, true, "left", 0),
            [WmpPanelId.Main] = new(WmpPanelId.Main, true, "center", 1),
            [WmpPanelId.Queue] = new(WmpPanelId.Queue, true, "right", 2),
            [WmpPanelId.Meters] = new(WmpPanelId.Meters, false, "bottom", 3),
        };
        var kept = new List<WmpPanelSpec>();
        var seen = new HashSet<string>();
        foreach (var p in source.OrderBy(x => x.Order))
        {
            if (!defaults.ContainsKey(p.Id) || !seen.Add(p.Id)) continue;
            var isMain = p.Id == WmpPanelId.Main;
            var dock = isMain ? "center" : AllowedDocks.Contains(p.Dock) ? p.Dock : defaults[p.Id].Dock;
            kept.Add(new WmpPanelSpec(p.Id, isMain || p.Visible, dock, kept.Count));
        }
        foreach (var id in WmpPanelId.All)
            if (seen.Add(id))
                kept.Add(defaults[id] with { Order = kept.Count });
        return kept;
    }
}

/// <summary>Optional appearance tweaks. Everything defaults to off so all 8 skins look untouched.</summary>
public sealed record LookPrefs(
    bool CoverColor = false,
    string BackgroundPath = "",
    double BackgroundOpacity = 0.28,
    double BackgroundBlur = 12,
    string CustomFont = "",
    bool DarkMode = false,
    bool ImmersiveMode = false,
    bool LowSpecMode = false)
{
    public bool IsDefault => !CoverColor && string.IsNullOrEmpty(BackgroundPath) && string.IsNullOrEmpty(CustomFont) && !DarkMode && !ImmersiveMode && !LowSpecMode;
}

/// <summary>User-defined ordering and visibility of song context-menu actions.</summary>
public sealed record SongMenuConfig(List<string> Order, List<string> Hidden)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
    public static SongMenuConfig Default => new([], []);

    public List<string> Resolve(IReadOnlyList<string> all)
    {
        var known = new HashSet<string>(all);
        var hidden = new HashSet<string>(Hidden);
        var seen = new HashSet<string>();
        var result = new List<string>();
        foreach (var id in Order)
            if (known.Contains(id) && !hidden.Contains(id) && seen.Add(id))
                result.Add(id);
        foreach (var id in all)
            if (!hidden.Contains(id) && seen.Add(id))
                result.Add(id);
        return result;
    }

    public string Write() => JsonSerializer.Serialize(this, Json);

    public static SongMenuConfig Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Default;
        try
        {
            var cfg = JsonSerializer.Deserialize<SongMenuConfig>(json, Json);
            return cfg is null ? Default : new SongMenuConfig(cfg.Order ?? [], cfg.Hidden ?? []);
        }
        catch (JsonException) { return Default; }
    }
}

public enum HeadsetAction { PlayPause, Next, Previous, ToggleFavorite, SeekForward10, SeekBack10, VolumeUp, VolumeDown, AddBookmark, ToggleSing, None }

public enum HeadsetTap { Single, Double, Triple, LongPress }

public sealed record HeadsetButtons(
    HeadsetAction Single = HeadsetAction.PlayPause,
    HeadsetAction Double = HeadsetAction.Next,
    HeadsetAction Triple = HeadsetAction.Previous,
    HeadsetAction LongPress = HeadsetAction.None)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
    public static HeadsetButtons Default => new();
    public bool IsDefault => Single == HeadsetAction.PlayPause && Double == HeadsetAction.Next && Triple == HeadsetAction.Previous && LongPress == HeadsetAction.None;
    public HeadsetAction ActionFor(HeadsetTap tap) => tap switch { HeadsetTap.Single => Single, HeadsetTap.Double => Double, HeadsetTap.Triple => Triple, HeadsetTap.LongPress => LongPress, _ => HeadsetAction.None };
    public string Write() => JsonSerializer.Serialize(this, Json);
    public static HeadsetButtons Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Default;
        try { return JsonSerializer.Deserialize<HeadsetButtons>(json, Json) ?? Default; }
        catch (JsonException) { return Default; }
    }
}

/// <summary>Turns timed press/release/tick events into single, double, triple taps or long press.</summary>
public sealed class HeadsetTapDetector
{
    public const long MultiTapWindowMs = 380;
    public const long LongPressMs = 600;

    private bool _down;
    private bool _longFired;
    private long _downAt;
    private long _lastUpAt;
    private int _pendingTaps;

    public HeadsetTap? Down(long atMs)
    {
        _down = true;
        _longFired = false;
        _downAt = atMs;
        return null;
    }

    public HeadsetTap? Up(long atMs)
    {
        if (!_down) return null;
        _down = false;
        if (_longFired) return null;
        if (atMs - _downAt >= LongPressMs)
        {
            _pendingTaps = 0;
            return HeadsetTap.LongPress;
        }
        _pendingTaps++;
        _lastUpAt = atMs;
        if (_pendingTaps >= 3)
        {
            _pendingTaps = 0;
            return HeadsetTap.Triple;
        }
        return null;
    }

    public HeadsetTap? Tick(long atMs)
    {
        if (_down && !_longFired && atMs - _downAt >= LongPressMs)
        {
            _longFired = true;
            _pendingTaps = 0;
            return HeadsetTap.LongPress;
        }
        if (!_down && _pendingTaps > 0 && atMs - _lastUpAt >= MultiTapWindowMs)
        {
            var taps = _pendingTaps;
            _pendingTaps = 0;
            return taps >= 3 ? HeadsetTap.Triple : taps == 2 ? HeadsetTap.Double : HeadsetTap.Single;
        }
        return null;
    }
}

public sealed record CommandEntry(string Id, string TitleZh, string TitleEn, string CategoryZh, string CategoryEn, string Keywords = "", string Shortcut = "");

public static class CommandSearch
{
    public static List<CommandEntry> Rank(IReadOnlyList<CommandEntry> entries, string? query)
    {
        var q = (query ?? "").Trim().ToLowerInvariant();
        if (q.Length == 0) return [.. entries];
        var tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var scored = new List<(int Score, int Index, CommandEntry Entry)>();
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            var total = 0;
            var allMatch = true;
            foreach (var tok in tokens)
            {
                var s = ScoreToken(e, tok);
                if (s <= 0) { allMatch = false; break; }
                total += s;
            }
            if (allMatch) scored.Add((total, i, e));
        }
        return [.. scored.OrderByDescending(x => x.Score).ThenBy(x => x.Index).Select(x => x.Entry)];
    }

    private static int ScoreToken(CommandEntry e, string tok)
    {
        string zh = e.TitleZh.ToLowerInvariant(), en = e.TitleEn.ToLowerInvariant();
        if (en == tok || zh == tok) return 100;
        if (en.StartsWith(tok, StringComparison.Ordinal) || zh.StartsWith(tok, StringComparison.Ordinal)) return 80;
        if (en.Contains(tok, StringComparison.Ordinal) || zh.Contains(tok, StringComparison.Ordinal)) return 60;
        var initials = string.Concat(en.Split([' ', '-', '_', '&', '/'], StringSplitOptions.RemoveEmptyEntries).Select(w => w[0]));
        if (initials.Contains(tok, StringComparison.Ordinal)) return 50;
        if (e.Keywords.ToLowerInvariant().Contains(tok, StringComparison.Ordinal)) return 40;
        if (e.CategoryZh.ToLowerInvariant().Contains(tok, StringComparison.Ordinal) || e.CategoryEn.ToLowerInvariant().Contains(tok, StringComparison.Ordinal)) return 25;
        return 0;
    }
}
