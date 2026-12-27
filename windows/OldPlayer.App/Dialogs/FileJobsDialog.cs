using System.IO;
using System.Windows.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Dialogs;

/// <summary>Moves or copies songs into folders named after their tags. Shows every step first, and can take the last batch back.</summary>
public sealed class FileJobsDialog : ToolDialog
{
    private sealed record Line(string From, string To, string? Problem);
    private static List<FileDone> _undo = [];

    private readonly ListView _table = Table((Tr("现在", "Now"), nameof(Line.From), 340), (Tr("之后", "Then"), nameof(Line.To), 340), (Tr("问题", "Problem"), nameof(Line.Problem), 150));
    private readonly TextBox _pattern, _folder;
    private readonly CheckBox _copy;
    private List<Track> _songs;
    private IReadOnlyList<FileStep> _plan = [];

    public FileJobsDialog(MainViewModel model, IReadOnlyList<Track> songs) : base(model, Tr("移动或复制文件", "Move or copy files"), 900, 560)
    {
        _songs = [.. songs];
        _folder = Box(model.Settings.MoveFolder.Length > 0 ? model.Settings.MoveFolder : model.Settings.Folders.FirstOrDefault() ?? "", changed: Preview);
        _pattern = Box(model.Settings.MovePattern, changed: Preview);
        _copy = Tick(Tr("复制，保留原文件", "Copy and keep the originals"), false, Preview);
        Compose(Stack(
            Wide(Text(Tr("目标文件夹", "Into folder"), 80), _folder, Button(Tr("浏览…", "Browse…"), () => { if (AskFolder(this, _folder.Text) is { } to) _folder.Text = to; })),
            Wide(Text(Tr("路径格式", "Path pattern"), 80), _pattern),
            Hint(Tr("标题格式，“/”分出文件夹。同名歌词和文件夹里的封面会一起走。跨磁盘移动时，先核对副本再删除原文件。", "Title formatting; “/” makes folders. Lyrics of the same name and the folder's pictures come along. Between drives the copy is checked before the original goes.")),
            Row(_copy)), _table, Button(Tr("撤销上次", "Undo last"), () => _ = Undo()), Button(Tr("执行", "Go"), () => _ = Apply()));
        Preview();
    }

    private void Preview()
    {
        if (!Path.IsPathFullyQualified(_folder.Text.Trim())) { (_plan, _table.ItemsSource, Status) = ([], null, Tr("请选择目标文件夹", "Choose a folder")); return; }
        try { _plan = FileJobs.Plan(_songs, _pattern.Text, _folder.Text.Trim()); }
        catch (FormatException e) { (_plan, _table.ItemsSource, Status) = ([], null, e.Message); return; }
        _table.ItemsSource = _plan.Select(s => new Line(Short(s.From), Short(s.To), s.Problem)).ToList();
        var ready = _plan.Count(s => s.Problem is null);
        Status = _plan.Count == 0 ? Tr("文件已经在该在的位置", "The files are where they should be") : Tr($"{ready} 个文件", Lang.Many(ready, "file")) + (ready < _plan.Count ? Tr($"，跳过 {_plan.Count - ready} 个", $", {_plan.Count - ready} skipped") : "");
    }

    /// <summary>Paths below the target folder without it: the part that differs is at the end.</summary>
    private string Short(string path) => Path.GetRelativePath(_folder.Text.Trim(), path) is var inside && !inside.StartsWith("..", StringComparison.Ordinal) ? inside : path;

    private async Task Apply()
    {
        var (steps, copy) = (_plan.Where(s => s.Problem is null).ToList(), _copy.IsChecked == true);
        if (steps.Count == 0) return;
        Model.Settings.MovePattern = _pattern.Text;
        Model.Settings.MoveFolder = _folder.Text.Trim();
        Model.Settings.Save();
        var done = new List<FileDone>();
        string? problem = null;
        await Work((progress, cancel) =>
        {
            for (var i = 0; i < steps.Count && !cancel.IsCancellationRequested; i++)
            {
                try { done.InsertRange(0, FileJobs.Apply(steps[i], copy, cancel)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problem = $"{Path.GetFileName(steps[i].From)}: {Why(e)}"; }
                progress.Report((i + 1.0) / steps.Count);
            }
            if (!copy) FileJobs.RemoveEmpty(done.Select(d => Path.GetDirectoryName(d.From)!), Model.Settings.Folders);
            return Task.CompletedTask;
        });
        _undo = done;
        var songs = done.Count(d => AudioFiles.IsAudio(d.To));
        Finish(done, false);
        Status = (copy ? Tr($"已复制 {songs} 首", $"Copied {Lang.Many(songs, "song")}") : Tr($"已移动 {songs} 首", $"Moved {Lang.Many(songs, "song")}")) + (problem is null ? "" : Tr($"；失败：{problem}", $"; failed: {problem}"));
    }

    private async Task Undo()
    {
        if (_undo.Count == 0) { Status = Tr("没有可以撤销的操作", "There is nothing to undo"); return; }
        var back = new List<FileDone>();
        string? problem = null;
        await Work((progress, cancel) =>
        {
            for (var i = 0; i < _undo.Count && !cancel.IsCancellationRequested; i++)
            {
                try { FileJobs.Undo(_undo[i], FileJobs.Recycle); back.Add(_undo[i]); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { problem = $"{Path.GetFileName(_undo[i].To)}: {Why(e)}"; }
                progress.Report((i + 1.0) / _undo.Count);
            }
            FileJobs.RemoveEmpty(back.Select(d => Path.GetDirectoryName(d.To)!), Model.Settings.Folders);
            return Task.CompletedTask;
        });
        _undo = [.. _undo.Except(back)];
        Finish(back, true);
        Status = Tr($"已撤销 {back.Count} 项", $"Took back {Lang.Many(back.Count, "step")}") + (problem is null ? "" : Tr($"；失败：{problem}", $"; failed: {problem}"));
    }

    private void Finish(List<FileDone> done, bool undone)
    {
        Model.AfterMoving(done, undone);
        var fresh = Model.EveryTrack.ToDictionary(t => t.Id);
        _songs = [.. _songs.Select(t => fresh.GetValueOrDefault(t.Id, t))];
        Preview();
    }
}
