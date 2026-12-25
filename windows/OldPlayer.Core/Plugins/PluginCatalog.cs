using System.Text.Json;

namespace OldPlayer.Core.Plugins;

public enum CatalogStatus { NotInstalled, Installed, UpdateAvailable }

public sealed record PluginCatalogEntry(
    string Id, string Name, string NameEn, string Version, string Author,
    string About, string AboutEn, IReadOnlyList<string> Hosts,
    IReadOnlyList<string> Permissions, string DownloadUrl)
{
    public string DisplayName => Tr(Name, NameEn.Length > 0 ? NameEn : Name);
    public string DisplayAbout => Tr(About, AboutEn.Length > 0 ? AboutEn : About);
}

/// <summary>On-demand browser for the repository's plugins/catalog.json. Never runs automatically.</summary>
public static class PluginCatalog
{
    public const string DefaultUrl = "https://raw.githubusercontent.com/KiRenk0/old-player/main/plugins/catalog.json";
    private const int MaxZipBytes = 20_000_000;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public static async Task<List<PluginCatalogEntry>> FetchAsync(CancellationToken cancel, Func<CancellationToken, Task<string>>? fetchJson = null)
    {
        var json = fetchJson != null ? await fetchJson(cancel) : await Http.GetStringAsync(DefaultUrl, cancel);
        return Parse(json);
    }

    public static List<PluginCatalogEntry> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("plugins", out var arr) || arr.ValueKind != JsonValueKind.Array)
            throw new PluginException(Tr("插件列表格式无效", "Invalid plugin catalog format"));
        var list = new List<PluginCatalogEntry>();
        foreach (var e in arr.EnumerateArray())
        {
            var id = e.GetProperty("id").GetString() ?? "";
            var name = e.GetProperty("name").GetString() ?? id;
            var nameEn = e.TryGetProperty("nameEn", out var ne) ? ne.GetString() ?? name : name;
            var version = e.GetProperty("version").GetString() ?? "1.0";
            var author = e.TryGetProperty("author", out var au) ? au.GetString() ?? "" : "";
            var about = e.TryGetProperty("about", out var ab) ? ab.GetString() ?? "" : "";
            var aboutEn = e.TryGetProperty("aboutEn", out var ae) ? ae.GetString() ?? about : about;
            var hosts = e.TryGetProperty("hosts", out var h) && h.ValueKind == JsonValueKind.Array
                ? h.EnumerateArray().Select(x => x.GetString() ?? "").Where(s => s.Length > 0).ToList() : [];
            var perms = e.TryGetProperty("permissions", out var pr) && pr.ValueKind == JsonValueKind.Array
                ? pr.EnumerateArray().Select(x => x.GetString() ?? "").Where(s => s.Length > 0).ToList() : [];
            var url = e.GetProperty("downloadUrl").GetString() ?? "";
            if (id.Length > 0 && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                list.Add(new PluginCatalogEntry(id, name, nameEn, version, author, about, aboutEn, hosts, perms, url));
        }
        return list;
    }

    public static CatalogStatus StatusOf(PluginCatalogEntry entry, IReadOnlyList<Plugin> installed)
    {
        var hit = installed.FirstOrDefault(p => p.Manifest.Id == entry.Id);
        if (hit is null) return CatalogStatus.NotInstalled;
        return CompareVersions(entry.Version, hit.Manifest.Version) > 0 ? CatalogStatus.UpdateAvailable : CatalogStatus.Installed;
    }

    public static int CompareVersions(string a, string b)
    {
        var pa = a.Split('.').Select(s => int.TryParse(s, out var n) ? n : 0).ToArray();
        var pb = b.Split('.').Select(s => int.TryParse(s, out var n) ? n : 0).ToArray();
        var len = Math.Max(pa.Length, pb.Length);
        for (var i = 0; i < len; i++)
        {
            var va = i < pa.Length ? pa[i] : 0;
            var vb = i < pb.Length ? pb[i] : 0;
            if (va != vb) return va.CompareTo(vb);
        }
        return 0;
    }

    public static async Task<string> DownloadZipAsync(string url, CancellationToken cancel)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new PluginException(Tr("插件下载链接必须使用 https://", "Plugin download URL must use https://"));
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
        resp.EnsureSuccessStatusCode();
        using var src = await resp.Content.ReadAsStreamAsync(cancel);
        var path = Path.Combine(Path.GetTempPath(), $"op-plugin-{Guid.NewGuid():N}.zip");
        await using var dst = File.Create(path);
        var buf = new byte[16384];
        long total = 0;
        int n;
        while ((n = await src.ReadAsync(buf, cancel)) > 0)
        {
            total += n;
            if (total > MaxZipBytes) { dst.Close(); File.Delete(path); throw new PluginException(Tr("插件文件太大", "Plugin file is too large")); }
            await dst.WriteAsync(buf.AsMemory(0, n), cancel);
        }
        return path;
    }
}
