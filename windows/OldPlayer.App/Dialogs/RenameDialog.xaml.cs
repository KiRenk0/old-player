using System.IO;
using System.Windows;
using System.Windows.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Dialogs;

/// <summary>Shows every new name before anything happens, and can take the last batch back.</summary>
public partial class RenameDialog
{
    private static List<RenameStep> _undo = [];
    private readonly MainViewModel _model;
    private List<Track> _files;
    private IReadOnlyList<RenameStep> _plan = [];

    public RenameDialog(MainViewModel model, IReadOnlyList<Track> files)
    {
        (_model, _files) = (model, [.. files]);
        InitializeComponent();
        Preview();
    }

    private void OnPattern(object sender, TextChangedEventArgs e) => Preview();

    private void Preview()
    {
        if (Steps is null) return; // still loading the XAML
        try { _plan = BatchRename.Plan(_files, Pattern.Text); }
        catch (FormatException e) // a pattern that is still being typed
        {
            (_plan, Steps.ItemsSource, Status.Text, ApplyButton.IsEnabled) = ([], null, e.Message, false);
            return;
        }
        Steps.ItemsSource = _plan.Select(s => new { From = Path.GetFileName(s.From), To = Path.GetFileName(s.To), s.Problem });
        var ready = _plan.Count(s => s.Problem is null);
        Status.Text = _plan.Count == 0 ? Tr("文件名已经符合这个格式", "The names already look like this") : Tr($"{ready} 个可以重命名", $"{Lang.Many(ready, "file")} can be renamed") + (ready < _plan.Count ? Tr($"，{_plan.Count - ready} 个会跳过", $", {_plan.Count - ready} will be skipped") : "");
        ApplyButton.IsEnabled = ready > 0;
        UndoButton.IsEnabled = _undo.Count > 0;
    }

    private void OnApply(object sender, RoutedEventArgs e) => Run(_plan, true);
    private void OnUndo(object sender, RoutedEventArgs e) => Run(_undo, false);

    private void Run(IReadOnlyList<RenameStep> steps, bool canUndo)
    {
        var done = new List<RenameStep>();
        string? problem = null;
        foreach (var step in steps.Where(s => s.Problem is null))
            try { done.InsertRange(0, BatchRename.Apply([step])); }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { problem = $"{Path.GetFileName(step.From)}: {x.Message}"; }
        _undo = canUndo ? done : [];
        var moved = done.ToDictionary(s => s.To, s => s.From, StringComparer.OrdinalIgnoreCase); // each undo step points back
        foreach (var (from, to) in moved) _model.Library.Rename(from, to);
        _model.Reload();
        var fresh = _model.EveryTrack.ToDictionary(t => t.Id);
        _model.Player.RefreshTracks(fresh);
        _files = [.. _files.Select(t => fresh.GetValueOrDefault(t.Id, t))];
        Preview();
        Status.Text = Tr($"已重命名 {done.Count} 个文件", $"Renamed {Lang.Many(done.Count, "file")}") + (problem is null ? "" : Tr($"；失败：{problem}", $"; failed: {problem}"));
    }
}
