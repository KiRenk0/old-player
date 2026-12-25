using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using OldPlayer.Core.Library;
using OldPlayer.Core.Plugins;

namespace OldPlayer.Tests;

/// <summary>PluginTest.kt makes the same checks with the same plugin, shared/testdata/plugin.</summary>
public sealed class PluginTests : IDisposable, IPluginHost
{
    private static readonly string Root = Path.GetFullPath(Path.Combine(Here(), "..", "..", ".."));
    private static string Here([CallerFilePath] string path = "") => path;
    private static readonly string Shared = Path.Combine(Root, "shared");
    private static readonly string Prelude = File.ReadAllText(Path.Combine(Shared, "plugin-api.js"));

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"op-plugins-{Guid.NewGuid():N}");
    private readonly BlockingCollection<string> _heard = [];
    private readonly PluginBook _book;

    public PluginTests() => _book = new PluginBook(Path.Combine(_folder, "plugins"), Prelude, "9.9", this);
    public void Dispose() { _book.Dispose(); Directory.Delete(_folder, true); }

    private Track? Current { get; set; }
    Track? IPluginHost.Current => Current;
    bool IPluginHost.Playing => true;
    long IPluginHost.PositionMs => 4321;
    void IPluginHost.Control(string action, long ms) => _heard.Add($"{action} {ms}");
    void IPluginHost.Message(string text) => _heard.Add(text);
    void IPluginHost.Open(Uri page) => _heard.Add("open " + page.AbsoluteUri);
    string IPluginHost.Hide(string secret) => "hidden:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(secret));
    string IPluginHost.Reveal(string hidden) => Encoding.UTF8.GetString(Convert.FromBase64String(hidden["hidden:".Length..]));

    private string Heard() => _heard.TryTake(out var text, TimeSpan.FromSeconds(10)) ? text : "nothing heard";

    private string Zip(string json, string? script, string folder = "")
    {
        var path = Path.Combine(_folder, $"{Guid.NewGuid():N}.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, string text) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(text); }
        Add(folder + "plugin.json", json);
        if (script != null) Add(folder + "main.js", script);
        Add("../../evil.txt", "must never be written");
        return path;
    }

    private static string TestFile(string name) => File.ReadAllText(Path.Combine(Shared, "testdata", "plugin", name));
    private static string Simple(string more = "") => $$"""{ "api": 1, "id": "simple", "name": "Simple", "version": "1"{{more}} }""";

    private Plugin InstallTest()
    {
        var plugin = _book.Install(Zip(TestFile("plugin.json"), TestFile("main.js"), "test-plugin/"));
        Until(() => plugin.Commands.Count == 2 || plugin.Trouble.Length > 0);
        Assert.Equal("", plugin.Trouble);
        return plugin;
    }

    private static void Until(Func<bool> done) => Assert.True(SpinWait.SpinUntil(done, TimeSpan.FromSeconds(15)));

    private static readonly Track Song = new() { Id = 5, Uri = @"C:\private\song.mp3", Title = "Song", Artist = "Singer", DurationMs = 61000 };

    [Fact]
    public void Events_reach_the_script_and_one_failing_handler_does_not_stop_the_next()
    {
        var plugin = InstallTest();
        Assert.Contains("ready undefined undefined {\"api\":1}", plugin.Log);
        _book.TrackStarted(Song);
        Assert.Equal("track 1: Song / Singer / 61000 / undefined", Heard());
        _book.StateChanged(true);
        _book.StateChanged(true); // no change, no event
        Assert.Equal("state true", Heard());
        Assert.Contains("broken on purpose", plugin.Log);
        _book.Played(Song, DateTimeOffset.FromUnixTimeMilliseconds(1700000000123), 40000);
        _book.Played(Song, DateTimeOffset.FromUnixTimeMilliseconds(1700000000123), 40000);
        Assert.Equal("played Song 1700000000123 40000 total 1", Heard());
        Assert.Equal("played Song 1700000000123 40000 total 2", Heard());
        Assert.Equal("", plugin.Trouble);
    }

    [Fact]
    public async Task Commands_see_their_songs_settings_and_the_player()
    {
        var plugin = InstallTest();
        Current = Song;
        var server = plugin.Manifest.Settings.Single(s => s.Id == "server");
        _book.SetSetting(plugin, server, "here");
        _book.SetSetting(plugin, plugin.Manifest.Settings.Single(s => s.Id == "loud"), false);
        await _book.RunAsync(plugin.Commands[0], [Song, Song with { Title = "二" }]);
        Assert.Equal(["command Song+二 here false", "now Song true 4321", "seek 1234", "next 0", "open https://example.org/?q=Song"], Enumerable.Range(0, 5).Select(_ => Heard()));
        await _book.RunAsync(plugin.Commands[1], [Song]);
        Assert.Contains("missing", plugin.Log);
        Assert.Equal("", plugin.Trouble);
    }

    [Fact]
    public async Task Lyrics_come_from_the_web_with_the_secret_setting()
    {
        var plugin = InstallTest();
        using var web = new Web(r => r.Url == "/lyrics" ? (302, "", "/moved") : (200, "{\"lyrics\": \"[00:01.00]词 " + r.Token + "\"}", null));
        _book.SetSetting(plugin, plugin.Manifest.Settings.Single(s => s.Id == "server"), web.Address);
        _book.SetSetting(plugin, plugin.Manifest.Settings.Single(s => s.Id == "token"), "s3cret");
        Assert.Equal("[00:01.00]词 s3cret", await _book.LyricsAsync(Song, default));
        Assert.Equal(["POST /lyrics {\"title\":\"Song\"}", "GET /moved "], web.Requests);
        Assert.DoesNotContain("s3cret", File.ReadAllText(Path.Combine(_folder, "plugins", "test-plugin.json")));

        Assert.Null(await _book.LyricsAsync(Song with { Title = "file" }, default));
        Assert.Contains("is not allowed", plugin.Log);
        Assert.Null(await _book.LyricsAsync(Song with { Title = "never" }, default));
        Assert.Equal("", plugin.Trouble);
    }

    [Fact]
    public async Task An_endless_loop_ends_the_script_but_not_the_player()
    {
        var plugin = InstallTest();
        Assert.Null(await _book.LyricsAsync(Song with { Title = "loop" }, default));
        Until(() => plugin.Trouble.Length > 0);
        Assert.Empty(plugin.Commands);
        Assert.Null(await _book.LyricsAsync(Song, default));
        _book.Enable(plugin, true); // starts it again
        Until(() => plugin.Commands.Count == 2);
    }

    [Theory]
    [InlineData("function f() { return f(); } f();")]
    [InlineData("const all = []; for (;;) all.push('x'.repeat(1000000) + all.length);")]
    [InlineData("syntax error here")]
    [InlineData("player.on('nonsense', () => {});")]
    [InlineData("player.open('https://example.org');")]
    [InlineData("http.get('https://example.org');")]
    [InlineData("/(a+)+$/.test('a'.repeat(40) + 'b'); for (;;);")]
    public void Bad_scripts_end_with_a_reason(string code)
    {
        var plugin = _book.Install(Zip(Simple(), code));
        Assert.True(SpinWait.SpinUntil(() => plugin.Trouble.Length > 0, TimeSpan.FromSeconds(40)));
        Assert.Empty(_heard);
    }

    [Fact]
    public void Only_named_hosts_and_only_encrypted()
    {
        var plugin = _book.Install(Zip(Simple(""", "hosts": ["api.example.org"]"""), """
            for (const url of ["http://api.example.org/", "https://example.org/", "https://api.example.org.evil.test/", "https://api.example.org@evil.test/", "ftp://api.example.org/", "nonsense"])
              try { http.get(url); player.message("reached " + url); } catch (e) { player.message(e.message.includes("not allowed") || e.message.includes("Not an address") ? "refused" : e.message); }
            """));
        for (var i = 0; i < 6; i++) Assert.Equal("refused", Heard());
        Assert.Equal("", plugin.Trouble);
    }

    [Fact]
    public void State_survives_a_restart_and_an_update_but_not_removal()
    {
        const string code = "storage.set('n', storage.get('n', 0) + 1); player.message('n=' + storage.get('n'));";
        var plugin = _book.Install(Zip(Simple(), code));
        Assert.Equal("n=1", Heard());
        _book.Reload();
        Assert.Equal("n=2", Heard());
        _book.Enable(_book.All[0], false);
        _book.Reload();
        Assert.False(_book.All[0].Enabled);
        plugin = _book.Install(Zip(Simple(), code)); // an update switches it on
        Assert.Equal("n=3", Heard());
        _book.Remove(plugin);
        Assert.Empty(_book.All);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_folder, "plugins")));
        Assert.Empty(Directory.EnumerateFiles(_folder, "evil.txt", SearchOption.AllDirectories));
        _book.Install(Zip(Simple(), code));
        Assert.Equal("n=1", Heard());
    }

    [Fact]
    public void A_folder_put_there_by_hand_waits_to_be_switched_on()
    {
        var folder = Path.Combine(_folder, "plugins", "simple");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "plugin.json"), Simple());
        File.WriteAllText(Path.Combine(folder, "main.js"), "player.message('on');");
        Directory.CreateDirectory(Path.Combine(_folder, "plugins", "wrong-name"));
        File.WriteAllText(Path.Combine(_folder, "plugins", "wrong-name", "plugin.json"), Simple());
        _book.Reload();
        Assert.False(Assert.Single(_book.All).Enabled);
        Assert.Contains("wrong-name", Assert.Single(_book.Troubles));
        _book.Enable(_book.All[0], true);
        Assert.Equal("on", Heard());
    }

    [Fact]
    public void Effects_and_equaliser_presets_come_and_go_with_the_switch()
    {
        var plugin = InstallTest();
        var effect = Assert.Single(_book.Effects);
        Assert.Equal(("test-plugin/bars", 16), (effect.Id, effect.BarCount));
        Assert.Equal(-12, Assert.Single(_book.EqPresets).Gains[9]);
        _book.Enable(plugin, false);
        Assert.Empty(_book.Effects);
        Assert.Empty(_book.EqPresets);
        Assert.Empty(_book.Commands);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{ broken")]
    [InlineData("""{ "id": "simple", "name": "x", "version": "1" }""")]
    [InlineData("""{ "api": 2, "id": "simple", "name": "x", "version": "1" }""")]
    [InlineData("""{ "api": 1, "id": "../up", "name": "x", "version": "1" }""")]
    [InlineData("""{ "api": 1, "id": "simple", "name": "", "version": "1" }""")]
    [InlineData("""{ "api": 1, "id": "simple", "name": 5, "version": "1" }""")]
    [InlineData("""{ "api": 1, "id": "simple", "name": "x", "version": "1", "hosts": ["https://a.b/"] }""")]
    [InlineData("""{ "api": 1, "id": "simple", "name": "x", "version": "1", "hosts": "a.b" }""")]
    [InlineData("""{ "api": 1, "id": "simple", "name": "x", "version": "1", "settings": [{ "id": "aa", "name": "x", "kind": "colour" }] }""")]
    [InlineData("""{ "api": 1, "id": "simple", "name": "x", "version": "1", "settings": [{ "id": "aa", "name": "x" }, { "id": "aa", "name": "y" }] }""")]
    [InlineData("""{ "api": 1, "id": "simple", "name": "x", "version": "1", "eqPresets": [{ "id": "aa", "name": "x", "gains": [1, 2] }] }""")]
    [InlineData("""{ "api": 1, "id": "simple", "name": "x", "version": "1", "eqPresets": [{ "id": "aa", "name": "x", "gains": [1, 2, 3, 4, 5, 6, 7, 8, 9, 99] }] }""")]
    [InlineData("""{ "api": 1, "id": "simple", "name": "x", "version": "1", "effects": [{ "id": "aa", "name": "x", "kind": "alchemy" }] }""")]
    [InlineData("""{ "api": 1, "id": "simple", "name": "x", "version": "1", "effects": [{ "id": "aa", "name": "x", "kind": "feedback" }] }""")]
    [InlineData("""{ "api": 1, "id": "simple", "name": "x", "version": "1", "effects": [{ "id": "aa", "name": "x", "kind": "bars", "bars": [100000, 0, 0, 0] }] }""")]
    [InlineData("""{ "api": 1, "id": "simple", "name": "x", "version": "1", "effects": [{ "id": "aa", "name": "x", "kind": "bars", "palette": ["red", "#ffffff", "#ffffff", "#ffffff"] }] }""")]
    [InlineData("""{ "api": 1, "id": "simple", "name": "x", "version": "1", "effects": [{ "id": "aa", "name": "x", "kind": "feedback", "lines": [{ "a": [1, 9999, 0, 0], "b": [0, 0, 0, 0], "ink": [0, 0, 0, 0] }] }] }""")]
    public void Wrong_manifests_are_refused(string json) => Assert.Throws<PluginException>(() => PluginManifest.Parse(json));

    [Fact]
    public void The_examples_are_valid_and_start()
    {
        foreach (var folder in Directory.EnumerateDirectories(Path.Combine(Root, "plugins")))
        {
            var script = Path.Combine(folder, "main.js");
            var plugin = _book.Install(Zip(File.ReadAllText(Path.Combine(folder, "plugin.json")), File.Exists(script) ? File.ReadAllText(script) : null));
            Assert.Equal(Path.GetFileName(folder), plugin.Manifest.Id);
            if (plugin.HasScript) Until(() => plugin.Log.Length > 0 || plugin.Trouble.Length > 0 || plugin.Script!.Ready);
            Assert.Equal("", plugin.Trouble);
        }
    }

    /// <summary>Answers on this computer only.</summary>
    private sealed class Web : IDisposable
    {
        private readonly HttpListener _http = new();
        public string Address { get; }
        public ConcurrentQueue<string> Requests { get; } = new();

        public Web(Func<(string Url, string? Token), (int Status, string Text, string? Location)> answer)
        {
            using (var free = new TcpListener(IPAddress.Loopback, 0)) { free.Start(); Address = $"http://localhost:{((IPEndPoint)free.LocalEndpoint).Port}"; }
            _http.Prefixes.Add(Address + "/");
            _http.Start();
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    HttpListenerContext c;
                    try { c = await _http.GetContextAsync(); } catch (Exception) { return; }
                    using var body = new StreamReader(c.Request.InputStream);
                    Requests.Enqueue($"{c.Request.HttpMethod} {c.Request.RawUrl} {await body.ReadToEndAsync()}");
                    var (status, text, location) = answer((c.Request.RawUrl!, c.Request.Headers["X-Token"]));
                    c.Response.StatusCode = status;
                    if (location != null) c.Response.Headers["Location"] = location;
                    c.Response.Close(Encoding.UTF8.GetBytes(text), true);
                }
            });
        }

        public void Dispose() => _http.Close();
    }
}
