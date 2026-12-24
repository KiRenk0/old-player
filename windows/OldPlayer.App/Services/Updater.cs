using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using OldPlayer.Core;

namespace OldPlayer.App.Services;

/// <summary>
/// Updates the portable folder. A running program cannot replace itself, so the new version is unpacked beside it and started
/// with --install-to: it waits for this one to end, copies itself over it and starts the result.
/// </summary>
public static class Updater
{
    private const string InstallTo = "--install-to=", After = "--after=";
    private static readonly HttpClient Http = Updates.Client();
    private static string Home => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    private static string Work => Path.Combine(Home, "update");

    public static Version Current { get; } = Updates.ParseVersion(typeof(Updater).Assembly.GetName().Version!.ToString(3))!;

    public static Task<Release> FindAsync() => Updates.FindAsync(Http, "-win-x64.zip");

    /// <summary>Fetches and unpacks. The answer is what <see cref="Restart"/> needs.</summary>
    public static async Task<string> PrepareAsync(Release release, IProgress<double> progress, CancellationToken cancel)
    {
        var zip = Path.Combine(Work, release.FileName);
        try { Directory.CreateDirectory(Work); }
        catch (UnauthorizedAccessException) { throw new IOException(Tr("播放器所在的文件夹不能写入，请从发布页手动下载", "The player's folder cannot be written to. Please download from the release page")); }
        await Updates.DownloadAsync(Http, release, zip, progress, cancel);
        return await Task.Run(() => { var folder = Updates.Unpack(zip, Path.Combine(Work, "new")); File.Delete(zip); return folder; }, cancel);
    }

    /// <summary>Starts the new version as installer and ends this one.</summary>
    public static void Restart(string folder)
    {
        Process.Start(new ProcessStartInfo(Path.Combine(folder, "OldPlayer.exe"))
        {
            WorkingDirectory = folder, UseShellExecute = false, ArgumentList = { InstallTo + Home, After + Environment.ProcessId },
        })?.Dispose();
        App.Quit();
    }

    /// <summary>True when this start was only the installing half of an update.</summary>
    public static bool InstalledFrom(string[] args)
    {
        if (args.FirstOrDefault(a => a.StartsWith(InstallTo))?[InstallTo.Length..] is not { } target) return false;
        try
        {
            if (int.TryParse(args.FirstOrDefault(a => a.StartsWith(After))?[After.Length..], out var id))
            {
                try { using var old = Process.GetProcessById(id); if (!old.WaitForExit(30_000)) throw new IOException(Tr("旧版本没有退出", "The old version did not end")); }
                catch (ArgumentException) { } // gone already
            }
            for (var i = 0; ; i++)
            {
                // Virus scanners like to hold a program for a moment after it ended.
                try { Updates.Replace(Home, target, Path.Combine(target, "update", "old")); break; }
                catch (Exception e) when (i < 5 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(1000); }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Tr($"更新没有成功，仍是原来的版本。\n{e.Message}", $"The update failed; the old version is still in place.\n{e.Message}"), "Old Player", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        Process.Start(new ProcessStartInfo(Path.Combine(target, "OldPlayer.exe")) { WorkingDirectory = target, UseShellExecute = false })?.Dispose();
        return true;
    }

    /// <summary>Removes what an update left behind, once the installer has ended.</summary>
    public static async void CleanUp()
    {
        for (var i = 0; i < 10 && Directory.Exists(Work); i++)
        {
            try { await Task.Run(() => Directory.Delete(Work, true)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(2000); }
        }
    }
}
