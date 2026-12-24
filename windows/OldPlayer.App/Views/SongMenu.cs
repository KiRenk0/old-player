using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using OldPlayer.App.Dialogs;
using OldPlayer.App.ViewModels;

namespace OldPlayer.App.Views;

/// <summary>What can be done with one or more songs, the same in every skin.</summary>
public static class SongMenu
{
    public static ContextMenu Build(Window? owner, MainViewModel model, IReadOnlyList<Track> tracks)
    {
        var files = tracks.Where(t => !t.IsNetwork && !t.IsCue).ToList();
        var menu = new ContextMenu();
        MenuItem Item(string text, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = text, IsEnabled = enabled };
            item.Click += (_, _) => action();
            return item;
        }

        menu.Items.Add(Item("播放", () => { if (tracks.Count > 1) model.Player.PlayAll(tracks); else model.PlaySongCommand.Execute(tracks[0]); }));
        menu.Items.Add(Item("下一首播放", () => model.Player.Enqueue(tracks, true)));
        menu.Items.Add(Item("加入播放队列", () => model.Player.Enqueue(tracks, false)));
        var add = new MenuItem { Header = "添加到播放列表" };
        foreach (var p in model.Playlists) add.Items.Add(Item(p.Title.Replace("_", "__"), () => model.AddToPlaylist(p.PlaylistId, tracks)));
        add.Items.Add(Item("新建播放列表…", () => { if (Prompt.Ask(owner, "新建播放列表", "") is { } name) model.AddToPlaylist(model.Library.CreatePlaylist(name), tracks); }));
        menu.Items.Add(add);
        if (model.OpenGroup is { PlaylistId: > 0 } list)
            menu.Items.Add(Item("从此播放列表移除", () =>
            {
                var gone = tracks.Select(t => t.Id).ToHashSet();
                model.Library.SetPlaylist(list.PlaylistId, list.Tracks.Select(t => t.Id).Where(id => !gone.Contains(id)));
                model.ReopenPlaylist(list.PlaylistId);
            }));
        menu.Items.Add(new Separator());
        // Network songs and CUE parts have no file of their own to write to.
        menu.Items.Add(Item("编辑标签…", () => new TagDialog(model, files) { Owner = owner }.ShowDialog(), files.Count > 0));
        menu.Items.Add(Item("批量重命名…", () => new RenameDialog(model, files) { Owner = owner }.ShowDialog(), files.Count > 0));
        menu.Items.Add(Item("计算响度 (ReplayGain)", () => _ = model.MeasureGainAsync(tracks)));
        menu.Items.Add(Item("打开所在文件夹", () => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{tracks[0].Uri}\"")),
            tracks is [{ IsNetwork: false }] && File.Exists(tracks[0].Uri)));
        return menu;
    }
}
