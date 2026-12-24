using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using OldPlayer.Core;

namespace OldPlayer.Tests;

public sealed class UpdateTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("op-update").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private sealed class Answers(HttpStatusCode code, byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c) => Task.FromResult(new HttpResponseMessage(code) { Content = new ByteArrayContent(body) });
    }

    private const string Base = "https://github.com/KiRenk0/old-player/releases/download/v1.10/";
    private static string Json(string url = Base + "OldPlayer-1.10-win-x64.zip", string digest = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa") => $$"""
        {"tag_name":"v1.10","html_url":"https://github.com/KiRenk0/old-player/releases/tag/v1.10","assets":[
        {"name":"OldPlayer-1.10.apk","size":5,"digest":"sha256:x","browser_download_url":"{{Base}}OldPlayer-1.10.apk"},
        {"name":"OldPlayer-1.10-win-x64.zip","size":1234,"digest":"{{digest}}","browser_download_url":"{{url}}"}]}
        """;

    [Fact]
    public void ReadsTheReleaseAndComparesVersions()
    {
        var r = Updates.Read(Json(), "-win-x64.zip");
        Assert.Equal(("1.10", 1234L, "OldPlayer-1.10-win-x64.zip"), (r.Name, r.Size, r.FileName));
        Assert.True(r.Version > Updates.ParseVersion("1.9.3"));
        Assert.Equal(r.Version, Updates.ParseVersion("v1.10.0"));
        Assert.Null(Updates.ParseVersion("nightly"));
        Assert.Throws<IOException>(() => Updates.Read(Json("https://example.com/OldPlayer-1.10-win-x64.zip"), "-win-x64.zip"));
        Assert.Throws<IOException>(() => Updates.Read(Json(digest: ""), "-win-x64.zip"));
        Assert.Throws<IOException>(() => Updates.Read("<html>", "-win-x64.zip"));
        Assert.Throws<IOException>(() => Updates.Read("{}", "-win-x64.zip"));
    }

    [Fact]
    public async Task KeepsOnlyADownloadWithTheRightSum()
    {
        var body = RandomNumberGenerator.GetBytes(300_000);
        var path = Path.Combine(_folder, "d", "x.zip");
        var good = new Release(new Version(2, 0, 0), "", Base + "x.zip", "x.zip", body.Length, Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant());
        using var http = Updates.Client(new Answers(HttpStatusCode.OK, body));
        await Updates.DownloadAsync(http, good, path, null);
        Assert.Equal(body, File.ReadAllBytes(path));
        File.Delete(path);
        foreach (var bad in new[] { good with { Sha256 = new string('0', 64) }, good with { Size = body.Length + 1 }, good with { Size = 1000 } })
            await Assert.ThrowsAsync<IOException>(() => Updates.DownloadAsync(http, bad, path, null));
        Assert.Empty(Directory.GetFiles(Path.Combine(_folder, "d")));
        using var none = Updates.Client(new Answers(HttpStatusCode.NotFound, []));
        await Assert.ThrowsAsync<IOException>(() => Updates.FindAsync(none, ".zip"));
    }

    private string Write(string name, string text) { var p = Path.Combine(_folder, name); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text); return p; }

    [Fact]
    public void ReplacesTheProgramAndLeavesTheData()
    {
        Write("pack/OldPlayer-2/OldPlayer.exe", "new"); Write("pack/OldPlayer-2/ffmpeg/a.dll", "new a"); Write("pack/OldPlayer-2/fresh/b.dll", "new b");
        var zip = Path.Combine(_folder, "p.zip");
        ZipFile.CreateFromDirectory(Path.Combine(_folder, "pack"), zip);
        var exe = Write("app/OldPlayer.exe", "old"); var dll = Write("app/ffmpeg/a.dll", "old a"); var data = Write("app/data/library.db", "mine");
        var app = Path.Combine(_folder, "app");
        var from = Updates.Unpack(zip, Path.Combine(app, "update", "new"));

        using (File.Open(dll, FileMode.Open, FileAccess.Read, FileShare.None)) // one file is stuck: all must stay as it was
            Assert.ThrowsAny<IOException>(() => Updates.Replace(from, app, Path.Combine(app, "update", "old")));
        Assert.Equal(("old", "old a", false), (File.ReadAllText(exe), File.ReadAllText(dll), File.Exists(Path.Combine(app, "fresh", "b.dll"))));

        Updates.Replace(from, app, Path.Combine(app, "update", "old"));
        Assert.Equal(("new", "new a", "new b", "mine"), (File.ReadAllText(exe), File.ReadAllText(dll), File.ReadAllText(Path.Combine(app, "fresh", "b.dll")), File.ReadAllText(data)));
    }
}
