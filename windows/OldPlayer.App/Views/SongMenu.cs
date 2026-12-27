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
        var files = tracks.Where(t => !t.IsNetwork && !t.IsCue && !Core.Audio.CdDrive.IsCd(t.Uri)).DistinctBy(t => t.Uri, StringComparer.OrdinalIgnoreCase).ToList();
        var menu = new ContextMenu();
        MenuItem Item(string text, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = text, IsEnabled = enabled };
            item.Click += (_, _) => action();
            return item;
        }

        menu.Items.Add(Item(Tr("播放", "Play"), () => { if (tracks.Count > 1) model.Player.PlayAll(tracks); else model.PlaySongCommand.Execute(tracks[0]); }));
        menu.Items.Add(Item(Tr("下一首播放", "Play next"), () => model.Player.Enqueue(tracks, true)));
        menu.Items.Add(Item(Tr("加入播放队列", "Add to queue"), () => model.Player.Enqueue(tracks, false)));
        var liked = tracks.All(t => t.Rating >= 4);
        menu.Items.Add(Item(liked ? Tr("取消喜欢", "Unfavorite") : Tr("喜欢", "Favorite"), () => model.SetRating(tracks, liked ? 0 : 5)));
        var stars = new MenuItem { Header = Tr("星级", "Rating") };
        stars.Items.Add(Item(Tr("清除评分", "Clear rating"), () => model.SetRating(tracks, 0)));
        for (var r = 1; r <= 5; r++)
        {
            var level = r;
            stars.Items.Add(Item(new string('★', level), () => model.SetRating(tracks, level)));
        }
        menu.Items.Add(stars);
        var add = new MenuItem { Header = Tr("添加到播放列表", "Add to playlist") };
        foreach (var p in model.Playlists.Where(p => !p.IsSmart)) add.Items.Add(Item(p.Title.Replace("_", "__"), () => model.AddToPlaylist(p.PlaylistId, tracks)));
        add.Items.Add(Item(Tr("新建播放列表…", "New playlist…"), () => { if (Prompt.Ask(owner, Tr("新建播放列表", "New playlist"), "") is { } name) model.AddToPlaylist(model.Library.CreatePlaylist(name), tracks); }));
        menu.Items.Add(add);
        if (model.OpenGroup is { PlaylistId: > 0 } list)
            menu.Items.Add(Item(Tr("从此播放列表移除", "Remove from this playlist"), () =>
            {
                var gone = tracks.Select(t => t.Id).ToHashSet();
                model.Library.SetPlaylist(list.PlaylistId, list.Tracks.Select(t => t.Id).Where(id => !gone.Contains(id)));
                model.ReopenPlaylist(list.PlaylistId);
            }));
        if (model.Plugins.Commands is { Count: > 0 } commands)
        {
            menu.Items.Add(new Separator());
            foreach (var c in commands) menu.Items.Add(Item(c.Name.Replace("_", "__"), () => _ = model.Plugins.RunAsync(c, tracks)));
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Tr("歌曲信息…", "Song info…"), () => new SongInfoDialog(tracks[0]) { Owner = owner }.ShowDialog(), tracks.Count == 1));
        // Network songs and CUE parts have no file of their own to write to.
        menu.Items.Add(Item(Tr("编辑标签…", "Edit tags…"), () => new TagDialog(model, files) { Owner = owner }.ShowDialog(), files.Count > 0));
        menu.Items.Add(Item(Tr("批量重命名…", "Rename files…"), () => new RenameDialog(model, files) { Owner = owner }.ShowDialog(), files.Count > 0));
        menu.Items.Add(Item(Tr("批量处理标签…", "Batch tag tools…"), () => new TagToolsDialog(model, files) { Owner = owner }.ShowDialog(), files.Count > 0));
        menu.Items.Add(Item(Tr("联网查找标签…", "Look up tags…"), () => { if (LookupDialog.Allowed(owner ?? Application.Current.MainWindow, model)) new LookupDialog(model, files) { Owner = owner }.ShowDialog(); }, files.Count > 0));
        menu.Items.Add(Item(Tr("转换格式…", "Convert…"), () => new ConvertDialog(model, tracks) { Owner = owner }.ShowDialog()));
        var tools = new MenuItem { Header = Tr("文件", "Files") };
        tools.Items.Add(Item(Tr("移动或复制…", "Move or copy…"), () => new FileJobsDialog(model, files) { Owner = owner }.ShowDialog(), files.Count > 0));
        tools.Items.Add(Item(Tr("检查完整性…", "Check for damage…"), () => new CheckDialog(model, tracks) { Owner = owner }.ShowDialog(), tracks.Any(t => !t.IsNetwork)));
        tools.Items.Add(Item(Tr("比较这两首…", "Compare these two…"), () => new CompareDialog(model, tracks[0], tracks[1]) { Owner = owner }.ShowDialog(), tracks.Count == 2));
        tools.Items.Add(Item(Tr("删除文件…", "Delete files…"), () => model.DeleteFiles(owner, files), files.Count > 0));
        menu.Items.Add(tools);
        menu.Items.Add(Item(Tr("计算响度 (ReplayGain)", "Measure loudness (ReplayGain)"), () => _ = model.MeasureGainAsync(tracks)));
        menu.Items.Add(Item(Tr("打开所在文件夹", "Show in folder"), () => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{tracks[0].Uri}\"")),
            tracks is [{ IsNetwork: false }] && File.Exists(tracks[0].Uri)));
        return menu;
    }

    /// <summary>Queues that were set aside. The one in use is kept under its name when another is opened.</summary>
    public static ContextMenu Queues(Window? owner, MainViewModel model)
    {
        var menu = new ContextMenu();
        MenuItem Item(string text, Action action, bool on = false)
        {
            var item = new MenuItem { Header = text.Replace("_", "__"), IsChecked = on };
            item.Click += (_, _) => action();
            return item;
        }
        var all = model.SavedQueues;
        var slot = model.Settings.QueueSlot;
        foreach (var q in all) menu.Items.Add(Item(Tr($"{q.Name}（{q.TrackIds.Count} 首）", $"{q.Name} ({q.TrackIds.Count})"), () => model.OpenQueue(q.Id), q.Id == slot));
        if (all.Count > 0) menu.Items.Add(new Separator());
        menu.Items.Add(Item(Tr("新建空队列…", "New empty queue…"), () => { if (Prompt.Ask(owner, Tr("新建队列", "New queue"), "") is { } name) model.NewQueue(name, false); }));
        menu.Items.Add(Item(Tr("把当前队列另存为…", "Keep this queue as…"), () => { if (Prompt.Ask(owner, Tr("队列名称", "Name of the queue"), "") is { } name) model.NewQueue(name, true); }));
        if (all.FirstOrDefault(q => q.Id == slot) is { } now)
            menu.Items.Add(Item(Tr($"重命名“{now.Name}”…", $"Rename “{now.Name}”…"), () => { if (Prompt.Ask(owner, Tr("队列名称", "Name of the queue"), now.Name) is { } name) model.Library.RenameQueue(slot, name); }));
        if (all.Count == 0) return menu;
        var delete = new MenuItem { Header = Tr("删除队列", "Delete a queue") };
        foreach (var q in all) delete.Items.Add(Item(q.Name, () => model.DeleteQueue(q.Id)));
        menu.Items.Add(delete);
        return menu;
    }
}
