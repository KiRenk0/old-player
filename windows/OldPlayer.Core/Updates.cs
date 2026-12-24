using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace OldPlayer.Core;

/// <summary>A published version and the file in it that fits this system.</summary>
public sealed record Release(Version Version, string Page, string Url, string FileName, long Size, string Sha256)
{
    public string Name => Updates.Show(Version);
}

/// <summary>Looks for a newer version among the releases on GitHub. Nothing is sent before the user asks for it. Updates.kt does the same.</summary>
public static class Updates
{
    public const string Repository = "KiRenk0/old-player";
    public const string Page = $"https://github.com/{Repository}/releases/latest";
    private const string Latest = $"https://api.github.com/repos/{Repository}/releases/latest";
    private const string Files = $"https://github.com/{Repository}/releases/download/";

    public static HttpClient Client(HttpMessageHandler? handler = null)
    {
        var http = new HttpClient(handler ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("OldPlayer");
        return http;
    }

    public static string Show(Version v) => v.ToString(v.Build > 0 ? 3 : 2);

    /// <summary>"v1.2" and "1.2.3"; always three parts, so that 1.2 equals 1.2.0.</summary>
    public static Version? ParseVersion(string tag) =>
        Version.TryParse(tag.TrimStart('v', 'V'), out var v) ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : null;

    /// <summary>The newest release. Its version may well be the one that is running.</summary>
    public static async Task<Release> FindAsync(HttpClient http, string ending, CancellationToken cancel = default)
    {
        using var answer = await http.GetAsync(Latest, cancel);
        if (answer.StatusCode == HttpStatusCode.NotFound) throw new IOException(Tr("还没有发布过版本", "No version has been published yet"));
        if (answer.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests) throw new IOException(Tr("GitHub 暂时限制了查询次数，请过一小时再试", "GitHub limits how often one may ask. Try again in an hour"));
        if (!answer.IsSuccessStatusCode) throw new IOException(Tr($"GitHub 返回错误 {(int)answer.StatusCode}", $"GitHub returned error {(int)answer.StatusCode}"));
        return Read(await answer.Content.ReadAsStringAsync(cancel), ending);
    }

    public static Release Read(string json, string ending)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var version = ParseVersion(root.GetProperty("tag_name").GetString()!) ?? throw new FormatException();
            foreach (var a in root.GetProperty("assets").EnumerateArray())
            {
                var name = a.GetProperty("name").GetString()!;
                var url = a.GetProperty("browser_download_url").GetString()!;
                if (!name.EndsWith(ending, StringComparison.OrdinalIgnoreCase) || !url.StartsWith(Files, StringComparison.OrdinalIgnoreCase)) continue;
                var digest = a.GetProperty("digest").GetString() ?? "";
                if (!digest.StartsWith("sha256:") || digest.Length != 71) throw new FormatException();
                return new Release(version, root.GetProperty("html_url").GetString()!, url, Path.GetFileName(name), a.GetProperty("size").GetInt64(), digest[7..]);
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new IOException(Tr("看不懂 GitHub 返回的内容", "Cannot make sense of GitHub's answer"), e);
        }
        throw new IOException(Tr("新版本里没有适合这个系统的文件", "The new version has no file for this system"));
    }

    /// <summary>Fetches the file into <paramref name="path"/>, which only exists afterwards if it is complete and has the published checksum.</summary>
    public static async Task DownloadAsync(HttpClient http, Release release, string path, IProgress<double>? progress, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        try
        {
            using var answer = await http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, cancel);
            if (!answer.IsSuccessStatusCode) throw new IOException(Tr($"GitHub 返回错误 {(int)answer.StatusCode}", $"GitHub returned error {(int)answer.StatusCode}"));
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var from = await answer.Content.ReadAsStreamAsync(cancel))
            await using (var to = File.Create(part))
            {
                var buffer = new byte[128 * 1024];
                long done = 0;
                while (true)
                {
                    // HttpClient's own limit ends with the headers; a silent line must not hang for ever.
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    limit.CancelAfter(TimeSpan.FromSeconds(30));
                    var n = await from.ReadAsync(buffer, limit.Token);
                    if (n == 0) break;
                    if ((done += n) > release.Size) break;
                    sha.AppendData(buffer, 0, n);
                    await to.WriteAsync(buffer.AsMemory(0, n), cancel);
                    progress?.Report((double)done / release.Size);
                }
                if (done != release.Size) throw new IOException(Tr("下载不完整，请重试", "The download is incomplete. Please try again"));
            }
            if (!Convert.ToHexString(sha.GetHashAndReset()).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException(Tr("下载的文件校验不符，没有使用", "The downloaded file has the wrong checksum and was not used"));
            File.Move(part, path, true);
        }
        catch { File.Delete(part); throw; }
    }

    /// <summary>Unpacks a downloaded version and returns the folder with the program in it.</summary>
    public static string Unpack(string zip, string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        ZipFile.ExtractToDirectory(zip, folder); // refuses names that lead out of the folder
        return Directory.EnumerateFiles(folder, "OldPlayer.exe", SearchOption.AllDirectories).Select(f => Path.GetDirectoryName(f)!).FirstOrDefault()
            ?? throw new IOException(Tr("下载的文件里没有播放器", "The downloaded file does not contain the player"));
    }

    /// <summary>
    /// Copies every file of <paramref name="from"/> over <paramref name="to"/> and keeps what was there in <paramref name="backup"/>.
    /// After any error all is as before. Files the package does not have, such as the user's data, are left alone.
    /// </summary>
    public static void Replace(string from, string to, string backup)
    {
        if (Directory.Exists(backup)) Directory.Delete(backup, true);
        var done = new List<(string Target, string? Old)>();
        try
        {
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetRelativePath(from, file);
                var target = Path.Combine(to, name);
                string? old = null;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (File.Exists(target))
                {
                    old = Path.Combine(backup, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(old)!);
                    File.Move(target, old);
                }
                done.Add((target, old));
                File.Copy(file, target);
            }
        }
        catch
        {
            foreach (var (target, old) in Enumerable.Reverse(done))
            {
                try { File.Delete(target); if (old != null) File.Move(old, target); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // still in the backup folder
            }
            throw;
        }
    }
}
