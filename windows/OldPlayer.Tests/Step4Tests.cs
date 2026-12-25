using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using OldPlayer.Core.Library;
using OldPlayer.Core.Plugins;
using OldPlayer.Core.Visuals;

namespace OldPlayer.Tests;

public sealed class Step4Tests : IDisposable, IPluginHost
{
    private static readonly string Root = Path.GetFullPath(Path.Combine(Here(), "..", "..", ".."));
    private static string Here([CallerFilePath] string path = "") => path;
    private static readonly string Prelude = File.ReadAllText(Path.Combine(Root, "shared", "plugin-api.js"));
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"op-s4-{Guid.NewGuid():N}");
    private readonly List<Track> _library = [new() { Id = 1, Uri = @"C:\secret\a.flac", Title = "Alpha", Artist = "Band", Rating = 5, Year = 2005 }];
    private readonly List<(string Name, IReadOnlyList<long> Ids)> _created = [];
    private readonly PluginBook _book;

    public Step4Tests() => _book = new PluginBook(Path.Combine(_folder, "plugins"), Prelude, "1.5", this);
    public void Dispose() { _book.Dispose(); Directory.Delete(_folder, true); }

    Track? IPluginHost.Current => _library[0];
    bool IPluginHost.Playing => false;
    long IPluginHost.PositionMs => 0;
    void IPluginHost.Control(string action, long ms) { }
    void IPluginHost.Message(string text) { }
    void IPluginHost.Open(Uri page) { }
    string IPluginHost.Hide(string secret) => secret;
    string IPluginHost.Reveal(string hidden) => hidden;
    IReadOnlyList<Track> IPluginHost.FindTracks(PluginLibraryQuery query) =>
        [.. _library.Where(t => t.Rating >= query.MinRating).Take(query.Limit)];
    long IPluginHost.CreatePlaylist(string name, IReadOnlyList<long> trackIds)
    {
        _created.Add((name, trackIds));
        return _created.Count;
    }

    private string Zip(string json, string? js = null)
    {
        var path = Path.Combine(_folder, $"{Guid.NewGuid():N}.zip");
        Directory.CreateDirectory(_folder);
        using var z = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var w = new StreamWriter(z.CreateEntry("plugin.json").Open())) w.Write(json);
        if (js != null) using (var w = new StreamWriter(z.CreateEntry("main.js").Open())) w.Write(js);
        return path;
    }

    [Fact]
    public void Manifest_ValidatesThemesShadersAndLibraryPermission()
    {
        var manifest = PluginManifest.Parse("""
            {
              "api": 1, "id": "ext-test", "name": "扩展", "version": "1.0",
              "permissions": ["library"],
              "themes": [{"id": "amber", "name": "琥珀", "base": "wmp11", "accent": "#ffaa00"}],
              "effects": [{"id": "glow", "name": "光", "kind": "shader", "shader": "void mainImage(out vec4 c, in vec2 u) { c = vec4(u, 0.5, 1.0); }"}]
            }
            """);
        Assert.Equal(["library"], manifest.Permissions);
        Assert.Equal("ext-test/amber", Assert.Single(manifest.Themes).Id);
        Assert.Equal("shader", Assert.Single(manifest.Effects).Kind);
        Assert.Contains("mainImage", CustomShader.WrapDesktop(manifest.Effects[0].Shader!));
        Assert.Contains("300 es", CustomShader.WrapEs(manifest.Effects[0].Shader!));

        Assert.Throws<PluginException>(() => PluginManifest.Parse("""{"api":1,"id":"bad-perm","name":"X","version":"1.0","permissions":["files"]}"""));
        Assert.Throws<PluginException>(() => PluginManifest.Parse("""{"api":1,"id":"bad-theme","name":"X","version":"1.0","themes":[{"id":"t","name":"T","base":"unknown"}]}"""));
        Assert.Throws<PluginException>(() => PluginManifest.Parse("""{"api":1,"id":"bad-sh","name":"X","version":"1.0","effects":[{"id":"s","name":"S","kind":"shader"}]}"""));
    }

    [Fact]
    public async Task CoverSource_LibraryPermission_AndTimersWork()
    {
        var fakeBytes = Encoding.UTF8.GetBytes("PNGDATA");
        var dataUrl = "data:image/png;base64," + Convert.ToBase64String(fakeBytes);
        var p = _book.Install(Zip(
            """{"api":1,"id":"full-ext","name":"Full","version":"1.0","permissions":["library"]}""",
            $$"""
              player.cover(() => "{{dataUrl}}");
              player.every(1, () => {
                const found = player.library.find({ minRating: 4 });
                if (found.length > 0 && found[0].uri === undefined) {
                  player.library.createPlaylist("AutoFav", found.map(t => t.id));
                }
              });
              """));
        var cover = await _book.CoverAsync(_library[0], CancellationToken.None);
        Assert.Equal(fakeBytes, cover);

        await _book.TriggerTimerAsync(p, 0);
        Assert.Single(_created);
        Assert.Equal("AutoFav", _created[0].Name);
        Assert.Equal([1L], _created[0].Ids);

        // Without permission, library call must fail.
        var denied = _book.Install(Zip(
            """{"api":1,"id":"no-perm","name":"No","version":"1.0"}""",
            """player.every(1, () => { player.library.find({}); });"""));
        await _book.TriggerTimerAsync(denied, 0);
        Assert.Single(_created); // unchanged
        Assert.Contains("permission", denied.Log, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PluginCatalog_ParsesRepoCatalogAndComparesVersions()
    {
        var json = File.ReadAllText(Path.Combine(Root, "plugins", "catalog.json"));
        var entries = PluginCatalog.Parse(json);
        Assert.Contains(entries, e => e.Id == "aurora");
        Assert.Contains(entries, e => e.Id == "web-search");
        Assert.Contains(entries, e => e.Id == "listenbrainz");
        Assert.True(PluginCatalog.CompareVersions("1.2", "1.1") > 0);
        Assert.True(PluginCatalog.CompareVersions("1.10", "1.2") > 0);
        Assert.Equal(0, PluginCatalog.CompareVersions("1.0", "1.0.0"));
        Assert.Equal(CatalogStatus.NotInstalled, PluginCatalog.StatusOf(entries[0], []));
    }
}
