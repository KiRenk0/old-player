using System.IO;
using System.Windows;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;

namespace OldPlayer.App.ViewModels;

/// <summary>What the tools for files need from the library and the player.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Opens a song wherever it is, for something other than playing it.</summary>
    public FFmpegDecoder OpenSong(Track t) => Player.OpenApart(t);

    /// <param name="rip">Set to read CDs with care, and filled with how that went.</param>
    public ConvertScene SceneForConverting(RipReport? rip) => new(t => rip is null || !CdDrive.IsCd(t.Uri) ? OpenSong(t) : CdDrive.Open(t.Uri, rip, Settings.CdOffset),
        t => CdDrive.IsCd(t.Uri) ? null : Player.CoverAsync(t).GetAwaiter().GetResult(),
        t => CdDrive.IsCd(t.Uri) ? null : t.Id > 0 && Library.OwnLyrics(t.Id) is { } own ? own : t.IsNetwork || t.IsCue ? null : TagService.ReadLyrics(t.Uri), Sound());

    private bool InLibrary(string path) => Settings.Folders.Any(f => path.StartsWith(Path.TrimEndingDirectorySeparator(f) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

    /// <summary>New files show up at once when they lie in the library's folders.</summary>
    public void AfterNewFiles(IEnumerable<string> paths)
    {
        var fresh = new List<Track>();
        foreach (var path in paths.Where(InLibrary))
            try { fresh.Add(TagService.Read(path)); } catch (Exception e) when (e is DecoderException or IOException or UnauthorizedAccessException) { }
        if (fresh.Count == 0) return;
        Library.Upsert(fresh);
        Reload();
    }

    /// <summary>Songs that moved keep their ratings, counts and places in lists.</summary>
    public void AfterMoving(IReadOnlyList<FileDone> done, bool undone)
    {
        var songs = done.Where(d => AudioFiles.IsAudio(d.To)).ToList();
        foreach (var d in songs.Where(d => !d.Copied)) Library.Rename(undone ? d.To : d.From, undone ? d.From : d.To);
        if (undone) Library.Remove(songs.Where(d => d.Copied).Select(d => d.To)); else AfterNewFiles(songs.Where(d => d.Copied).Select(d => d.To));
        _covers.Clear();
        Reload();
        Player.RefreshTracks(_all.ToDictionary(t => t.Id));
    }

    /// <summary>Asks, then puts the files into the recycle bin and the songs out of the library.</summary>
    public void DeleteFiles(Window? owner, IReadOnlyList<Track> songs)
    {
        var files = songs.Where(t => !t.IsNetwork && !t.IsCue).DistinctBy(t => t.Uri, StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0) return;
        var lost = files.Count(t => !FileJobs.HasRecycleBin(t.Uri));
        var list = string.Join('\n', files.Take(8).Select(t => t.Uri)) + (files.Count > 8 ? "\n…" : "");
        var text = lost > 0 ? Tr($"其中 {lost} 个文件所在的磁盘没有回收站，会被永久删除，无法恢复。\n\n{list}", $"{lost} of these are on a drive without a recycle bin and will be gone for good.\n\n{list}")
            : Tr($"把 {files.Count} 个文件移到回收站？\n\n{list}", $"Move {Lang.Many(files.Count, "file")} to the recycle bin?\n\n{list}");
        var answer = owner is null ? MessageBox.Show(text, "Old Player", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) : MessageBox.Show(owner, text, "Old Player", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (answer != MessageBoxResult.OK) return;
        var gone = new List<string>();
        string? problem = null;
        foreach (var t in files)
            try { FileJobs.Recycle(t.Uri); gone.Add(t.Uri); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { problem = $"{Path.GetFileName(t.Uri)}: {e.Message}"; }
        Library.Remove(gone);
        Reload();
        ShowMessage(Tr($"已删除 {gone.Count} 个文件", $"Deleted {Lang.Many(gone.Count, "file")}") + (problem is null ? "" : Tr($"；失败：{problem}", $"; failed: {problem}")));
    }

    /// <summary>Puts what was measured into the files, where other players find it. Returns how many could not be written.</summary>
    private int WriteGains(IEnumerable<Track> songs, CancellationToken cancel)
    {
        var failed = 0;
        foreach (var t in songs.Where(t => !t.IsNetwork && !t.IsCue && t.TrackGain != null))
        {
            cancel.ThrowIfCancellationRequested();
            try { TagService.Write(t.Uri, new TagEdit { Fields = TagEdit.GainTags(t.Gain) }); }
            catch (Exception e) when (e is not OperationCanceledException) { failed++; }
        }
        return failed;
    }
}
