using System.Text.Json;
using System.Text.Json.Nodes;
using OldPlayer.Core.Library;
using OldPlayer.Core.Visuals;

namespace OldPlayer.Core.Plugins;

/// <summary>What the player does for plugins. Called on the plugins' threads.</summary>
public interface IPluginHost
{
    Track? Current { get; }
    bool Playing { get; }
    long PositionMs { get; }
    /// <param name="action">play, pause, toggle, stop, next, previous or seek.</param>
    void Control(string action, long ms);
    void Message(string text);
    void Open(Uri page);
    /// <summary>For settings of the kind "secret", which are not written to disk as they are.</summary>
    string Hide(string secret);
    string Reveal(string hidden);
    IReadOnlyList<Track> FindTracks(PluginLibraryQuery query) => [];
    long CreatePlaylist(string name, IReadOnlyList<long> trackIds) => throw new PluginException("Library write is not supported here");
}

public sealed record PluginCommand(Plugin Plugin, string Name, int Index);

/// <summary>An installed plugin. Changed only through <see cref="PluginBook"/>.</summary>
public sealed class Plugin
{
    private readonly Queue<string> _log = new();
    internal Plugin(PluginManifest manifest, string? code) => (Manifest, Code) = (manifest, code);

    public PluginManifest Manifest { get; }
    internal string? Code { get; }
    internal PluginScript? Script { get; set; }
    internal JsonObject State { get; set; } = [];

    public bool HasScript => Code != null;
    public bool Enabled { get; internal set; }
    /// <summary>Why the script is not running although the plugin is on; empty when all is well.</summary>
    public string Trouble { get; internal set; } = "";
    public bool GivesLyrics { get; internal set; }
    public bool GivesCovers { get; internal set; }
    public IReadOnlyList<double> TimerMinutes { get; internal set; } = [];
    internal CancellationTokenSource? TimerStop { get; set; }
    public IReadOnlyList<PluginCommand> Commands { get; internal set; } = [];
    public string Log { get { lock (_log) return string.Join('\n', _log); } }

    internal void Write(string text)
    {
        if (text.Length > 4000) text = text[..4000] + "…";
        lock (_log) { _log.Enqueue($"{DateTime.Now:HH:mm:ss} {text}"); if (_log.Count > 200) _log.Dequeue(); }
    }
}

/// <summary>
/// The installed plugins: a folder with plugin.json and main.js for each, and beside it {id}.json with its switch, settings
/// and storage. plugins/PluginBook.kt is the same for Android.
/// </summary>
public sealed class PluginBook : IDisposable
{
    private const int LargestStorage = 2_000_000;
    private static readonly TimeSpan LongestLyrics = TimeSpan.FromSeconds(30);

    private readonly string _folder, _prelude, _version;
    private readonly IPluginHost _host;
    private readonly Lock _lock = new();
    private List<Plugin> _all = [];
    private bool _playing;

    public PluginBook(string folder, string prelude, string version, IPluginHost host)
    {
        (_folder, _prelude, _version, _host) = (folder, prelude, version, host);
        Reload();
    }

    public IReadOnlyList<Plugin> All { get { lock (_lock) return [.. _all]; } }
    /// <summary>Folders that hold no usable plugin, and why.</summary>
    public IReadOnlyList<string> Troubles { get; private set; } = [];
    /// <summary>Plugins came, went, started or failed. Any thread.</summary>
    public event Action? Changed;

    private IEnumerable<Plugin> Active => All.Where(p => p.Enabled);
    public IReadOnlyList<VizPreset> Effects => [.. Active.SelectMany(p => p.Manifest.Effects)];
    public IReadOnlyList<EqPreset> EqPresets => [.. Active.SelectMany(p => p.Manifest.EqPresets)];
    public IReadOnlyList<SkinTheme> Themes => [.. Active.SelectMany(p => p.Manifest.Themes)];
    public IReadOnlyList<PluginCommand> Commands => [.. Active.SelectMany(p => p.Commands)];

    // ---- installing ----------------------------------------------------------------------------

    /// <summary>Reads every folder anew and starts what is switched on.</summary>
    public void Reload()
    {
        List<Plugin> found = [], old;
        var troubles = new List<string>();
        Directory.CreateDirectory(_folder);
        foreach (var folder in Directory.EnumerateDirectories(_folder).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(folder);
            if (name.StartsWith('.')) continue;
            try
            {
                var plugin = new Plugin(PluginManifest.Parse(File.ReadAllText(Path.Combine(folder, "plugin.json"))), File.Exists(Path.Combine(folder, "main.js")) ? File.ReadAllText(Path.Combine(folder, "main.js")) : null);
                if (plugin.Manifest.Id != name) throw new PluginException(Tr($"文件夹名要和 id 相同：{plugin.Manifest.Id}", $"The folder must be named like the id: {plugin.Manifest.Id}"));
                ReadState(plugin);
                found.Add(plugin);
            }
            catch (Exception e) when (e is PluginException or IOException or UnauthorizedAccessException) { troubles.Add($"{name}: {e.Message}"); }
        }
        lock (_lock) { (old, _all) = (_all, found); Troubles = troubles; }
        foreach (var p in old) Stop(p);
        foreach (var p in found) if (p.Enabled) Start(p);
        Changed?.Invoke();
    }

    /// <summary>What the user should see before agreeing to install.</summary>
    public static (PluginManifest Manifest, bool HasScript) Inspect(string zip)
    {
        using var file = File.OpenRead(zip);
        var (json, script) = PluginManifest.Unzip(file);
        return (PluginManifest.Parse(json), script != null);
    }

    /// <summary>Installs or replaces; settings and storage of an earlier version stay. The plugin is switched on.</summary>
    public Plugin Install(string zip)
    {
        using var file = File.OpenRead(zip);
        var (json, script) = PluginManifest.Unzip(file);
        var plugin = new Plugin(PluginManifest.Parse(json), script);
        var folder = Path.Combine(_folder, plugin.Manifest.Id);
        lock (_lock) if (_all.Find(p => p.Manifest.Id == plugin.Manifest.Id) is { } before) { Stop(before); _all.Remove(before); }
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "plugin.json"), json);
        if (script != null) File.WriteAllText(Path.Combine(folder, "main.js"), script); else File.Delete(Path.Combine(folder, "main.js"));
        ReadState(plugin);
        plugin.Enabled = true;
        WriteState(plugin);
        lock (_lock) _all = [.. _all.Append(plugin).OrderBy(p => p.Manifest.Id, StringComparer.Ordinal)];
        Start(plugin);
        Changed?.Invoke();
        return plugin;
    }

    /// <summary>Removes the plugin with everything it has stored.</summary>
    public void Remove(Plugin plugin)
    {
        lock (_lock) _all.Remove(plugin);
        Stop(plugin);
        lock (plugin) { Directory.Delete(Path.Combine(_folder, plugin.Manifest.Id), true); File.Delete(StatePath(plugin)); }
        Changed?.Invoke();
    }

    public void Enable(Plugin plugin, bool on)
    {
        if (plugin.Enabled == on && plugin.Trouble.Length == 0) return;
        Stop(plugin);
        plugin.Enabled = on;
        WriteState(plugin);
        if (on) Start(plugin);
        Changed?.Invoke();
    }

    // ---- settings and storage ------------------------------------------------------------------

    private string StatePath(Plugin p) => Path.Combine(_folder, p.Manifest.Id + ".json");

    private void ReadState(Plugin p)
    {
        try { p.State = JsonNode.Parse(File.ReadAllText(StatePath(p))) as JsonObject ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { p.State = []; }
        p.Enabled = p.State["enabled"] is JsonValue v && v.TryGetValue<bool>(out var on) && on;
    }

    private void WriteState(Plugin p)
    {
        lock (p)
        {
            p.State["enabled"] = p.Enabled;
            var path = StatePath(p);
            File.WriteAllText(path + ".tmp", p.State.ToJsonString());
            File.Move(path + ".tmp", path, true);
        }
    }

    private static JsonObject Part(Plugin p, string name) { if (p.State[name] is JsonObject o) return o; p.State[name] = o = []; return o; }

    /// <summary>A string, or true and false for a switch.</summary>
    public JsonNode Setting(Plugin p, PluginSetting s)
    {
        lock (p)
        {
            if (Part(p, "settings")[s.Id] is not JsonValue v || v.GetValueKind() == JsonValueKind.String == (s.Kind == "switch")) return s.Default.DeepClone();
            return s.Kind == "secret" ? _host.Reveal(v.GetValue<string>()) : v.DeepClone();
        }
    }

    public void SetSetting(Plugin p, PluginSetting s, JsonNode value)
    {
        lock (p) { Part(p, "settings")[s.Id] = s.Kind == "secret" ? _host.Hide(value.GetValue<string>()) : value; }
        WriteState(p);
    }

    // ---- scripts -------------------------------------------------------------------------------

    private void Start(Plugin p)
    {
        p.Trouble = "";
        if (p.Code is null) return;
        p.Script = new PluginScript(p.Manifest.Id, _prelude, p.Code, (name, data, closing) => Serve(p, name, data, closing),
            about =>
            {
                p.GivesLyrics = about["lyrics"]!.GetValue<bool>();
                p.GivesCovers = about["covers"]?.GetValue<bool>() ?? false;
                p.Commands = [.. about["commands"]!.AsArray().Select((c, i) => new PluginCommand(p, Tr(c!["name"]!.GetValue<string>(), c["nameEn"]!.GetValue<string>()), i))];
                p.TimerMinutes = about["timers"] is JsonArray ta ? [.. ta.Select(x => Math.Max(1.0, x!.GetValue<double>()))] : [];
                StartTimers(p);
                Changed?.Invoke();
            },
            (why, ended) =>
            {
                p.Write(why);
                if (!ended) return;
                p.TimerStop?.Cancel();
                (p.Trouble, p.GivesLyrics, p.GivesCovers, p.Commands, p.TimerMinutes) = (why, false, false, [], []);
                Changed?.Invoke();
            });
    }

    private static void StartTimers(Plugin p)
    {
        p.TimerStop?.Cancel();
        if (p.TimerMinutes.Count == 0 || p.Script is null) return;
        var cts = new CancellationTokenSource();
        p.TimerStop = cts;
        for (var i = 0; i < p.TimerMinutes.Count; i++)
        {
            var idx = i;
            var interval = TimeSpan.FromMinutes(p.TimerMinutes[i]);
            _ = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    try { await Task.Delay(interval, cts.Token); }
                    catch (OperationCanceledException) { return; }
                    p.Script?.Tell("timer", new JsonObject { ["index"] = idx });
                }
            }, cts.Token);
        }
    }

    private static void Stop(Plugin p)
    {
        p.TimerStop?.Cancel();
        p.TimerStop?.Dispose();
        p.TimerStop = null;
        p.Script?.Dispose();
        (p.Script, p.Trouble, p.GivesLyrics, p.GivesCovers, p.Commands, p.TimerMinutes) = (null, "", false, false, [], []);
    }

    private JsonNode? Serve(Plugin p, string name, JsonNode? data, CancellationToken closing)
    {
        switch (name)
        {
            case "log":
                var level = data!["level"]!.GetValue<string>();
                p.Write((level == "info" ? "" : level + ": ") + data["text"]!.GetValue<string>());
                return null;
            case "about": return new JsonObject { ["language"] = Lang.English ? "en" : "zh", ["platform"] = "windows", ["version"] = _version };
            case "state": return new JsonObject { ["track"] = _host.Current is { } t ? Describe(t) : null, ["playing"] = _host.Playing, ["positionMs"] = _host.PositionMs };
            case "control": _host.Control(data!["action"]!.GetValue<string>(), data["ms"]!.GetValue<long>()); return null;
            case "message": _host.Message(data!.GetValue<string>() is { Length: > 300 } text ? text[..300] : data.GetValue<string>()); return null;
            case "open":
                // A page may only open because the user has just chosen something in a menu.
                if (p.Script?.Now != "command") throw new PluginException("player.open works only inside a command");
                if (!Uri.TryCreate(data!.GetValue<string>(), UriKind.Absolute, out var page) || page.Scheme is not ("https" or "http")) throw new PluginException("player.open takes web addresses only");
                _host.Open(page);
                return null;
            case "http": return PluginWeb.Send(data!, p.Manifest.Hosts, closing);
            case "library.find":
                if (!p.Manifest.Permissions.Contains("library")) throw new PluginException("Plugin needs \"library\" permission in plugin.json");
                var q = data as JsonObject ?? [];
                var query = new PluginLibraryQuery(
                    Artist: q["artist"]?.GetValue<string>() ?? "",
                    Album: q["album"]?.GetValue<string>() ?? "",
                    Genre: q["genre"]?.GetValue<string>() ?? "",
                    Title: q["title"]?.GetValue<string>() ?? "",
                    MinRating: q["minRating"]?.GetValue<int>() ?? 0,
                    MinYear: q["minYear"]?.GetValue<int>() ?? 0,
                    MaxYear: q["maxYear"]?.GetValue<int>() ?? 0,
                    Limit: Math.Clamp(q["limit"]?.GetValue<int>() ?? 200, 1, 1000));
                return new JsonArray([.. _host.FindTracks(query).Select(Describe)]);
            case "library.createPlaylist":
                if (!p.Manifest.Permissions.Contains("library")) throw new PluginException("Plugin needs \"library\" permission in plugin.json");
                var pl = data as JsonObject ?? throw new PluginException("Invalid playlist request");
                var plName = pl["name"]?.GetValue<string>()?.Trim() ?? "";
                if (plName.Length == 0) throw new PluginException("Playlist name is required");
                var ids = pl["trackIds"] is JsonArray arr ? [.. arr.Select(x => x!.GetValue<long>())] : Array.Empty<long>();
                return _host.CreatePlaylist(plName, ids);
            case "settings":
                return new JsonObject(p.Manifest.Settings.Select(s => KeyValuePair.Create<string, JsonNode?>(s.Id, Setting(p, s))));
            case "load": lock (p) return Part(p, "storage")[data!.GetValue<string>()]?.DeepClone();
            case "save":
                lock (p)
                {
                    if (closing.IsCancellationRequested) return null; // removed or replaced meanwhile
                    var storage = Part(p, "storage");
                    var (key, value) = (data!["key"]!.GetValue<string>(), data["value"]?.GetValue<string>());
                    if (value is null) storage.Remove(key);
                    else if (storage.Where(s => s.Key != key).Sum(s => s.Key.Length + s.Value!.GetValue<string>().Length) + key.Length + value.Length > LargestStorage) throw new PluginException("The storage of a plugin is limited to 2 MB");
                    else storage[key] = value;
                    try { WriteState(p); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new PluginException(e.Message); }
                }
                return null;
            default: throw new PluginException("unknown call " + name);
        }
    }

    /// <summary>What plugins learn about a song. Not where the file is: that is nobody's business.</summary>
    internal static JsonObject Describe(Track t) => new()
    {
        ["id"] = t.Id, ["title"] = t.DisplayTitle, ["artist"] = t.Artist, ["album"] = t.Album, ["albumArtist"] = t.AlbumArtist, ["genre"] = t.Genre, ["composer"] = t.Composer,
        ["year"] = t.Year, ["trackNo"] = t.TrackNo, ["discNo"] = t.DiscNo, ["durationMs"] = t.DurationMs, ["codec"] = t.Codec, ["sampleRate"] = t.SampleRate, ["bitDepth"] = t.BitDepth,
        ["bitRate"] = t.BitRate, ["playCount"] = t.PlayCount, ["network"] = t.IsNetwork,
    };

    private void Raise(string name, Func<JsonNode> data)
    {
        foreach (var p in Active) p.Script?.Tell("event", new JsonObject { ["name"] = name, ["data"] = data() });
    }

    public void TrackStarted(Track t) => Raise("track", () => Describe(t));
    /// <summary>May be called more often than the state really changes.</summary>
    public void StateChanged(bool playing)
    {
        lock (_lock) { if (_playing == playing) return; _playing = playing; }
        Raise("state", () => new JsonObject { ["playing"] = playing });
    }
    public void Played(Track t, DateTimeOffset startedAt, long listenedMs) =>
        Raise("played", () => new JsonObject { ["track"] = Describe(t), ["startedAt"] = startedAt.ToUnixTimeMilliseconds(), ["listenedMs"] = listenedMs });

    /// <summary>Asks one plugin after the other. The text may have any format the player reads.</summary>
    public async Task<string?> LyricsAsync(Track t, CancellationToken cancel)
    {
        foreach (var p in Active.Where(p => p.GivesLyrics || p.Script is { Ready: false })) // one that is still starting may yet offer some
        {
            if (p.Script is not { } script) continue;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(LongestLyrics);
            try { if (await script.AskAsync("lyrics", Describe(t), limit.Token) is { } text) return text.GetValue<string>(); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { p.Write(Tr("查找歌词超时", "Looking for lyrics took too long")); }
        }
        return null;
    }

    /// <summary>Asks cover-source plugins for a track cover (data:image/...;base64,... or allowed https:// URL).</summary>
    public async Task<byte[]?> CoverAsync(Track t, CancellationToken cancel)
    {
        foreach (var p in Active.Where(p => p.GivesCovers || p.Script is { Ready: false }))
        {
            if (p.Script is not { } script) continue;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(LongestLyrics);
            try
            {
                if (await script.AskAsync("cover", Describe(t), limit.Token) is not { } ans) continue;
                var value = ans.GetValue<string>().Trim();
                if (DecodeCoverAnswer(value, p.Manifest.Hosts, limit.Token) is { Length: > 0 } bytes) return bytes;
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { p.Write(Tr("查找封面超时", "Looking for cover took too long")); }
            catch (PluginException e) { p.Write(e.Message); }
        }
        return null;
    }

    internal static byte[]? DecodeCoverAnswer(string value, IReadOnlyList<string> hosts, CancellationToken cancel)
    {
        if (value.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
        {
            var comma = value.IndexOf(";base64,", StringComparison.OrdinalIgnoreCase);
            if (comma < 0) return null;
            try
            {
                var bytes = Convert.FromBase64String(value[(comma + ";base64,".Length)..]);
                return bytes.Length is > 0 and <= 2_000_000 ? bytes : null;
            }
            catch (FormatException) { return null; }
        }
        if (value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return PluginWeb.FetchBytes(value, hosts, cancel);
        return null;
    }

    public async Task TriggerTimerAsync(Plugin p, int index, CancellationToken cancel = default)
    {
        if (p.Script is not { } script) return;
        await script.AskAsync("timer", new JsonObject { ["index"] = index }, cancel);
    }

    public async Task RunAsync(PluginCommand command, IReadOnlyList<Track> tracks)
    {
        if (command.Plugin.Script is not { } script) return;
        await script.AskAsync("command", new JsonObject { ["index"] = command.Index, ["tracks"] = new JsonArray([.. tracks.Select(Describe)]) }, default);
    }

    public void Dispose() { foreach (var p in All) Stop(p); }
}
