using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using OldPlayer.App.Dialogs;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Views;

public partial class LibraryPane
{
    public LibraryPane() => InitializeComponent();

    private MainViewModel Model => (MainViewModel)DataContext;
    private List<Track> Selected => [.. SongList.SelectedItems.Cast<Track>().OrderBy(t => SongList.Items.IndexOf(t))];

    private static bool HitRow<T>(object source) where T : DependencyObject
    {
        for (var d = source as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is T) return true;
        return false;
    }

    private void OnTileDoubleClick(object sender, MouseButtonEventArgs e) => Model.OpenCommand.Execute(((ListBoxItem)sender).DataContext);
    private void OnTilesKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && Tiles.SelectedItem is GroupItem g) Model.OpenCommand.Execute(g); }
    private void OnSongDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (HitRow<ListViewItem>(e.OriginalSource) && SongList.SelectedItem is Track t) Model.PlaySongCommand.Execute(t);
    }
    private void OnSongKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && SongList.SelectedItem is Track t) Model.PlaySongCommand.Execute(t); }
    private void OnPlayAll(object sender, RoutedEventArgs e) { if (Model.Songs.Count > 0) Model.Player.PlayAll(Model.Songs); }

    /// <summary>Title, artist and album share whatever width the fixed columns leave.</summary>
    private void OnSongListSize(object sender, SizeChangedEventArgs e)
    {
        var columns = ((GridView)SongList.View).Columns;
        var free = e.NewSize.Width - 22 - columns[0].Width - columns[2].Width - columns[5].Width - columns[6].Width;
        if (free < 200) return;
        (columns[1].Width, columns[3].Width, columns[4].Width) = (free * 0.42, free * 0.27, free * 0.31);
    }

    private async void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "选择音乐文件夹", Multiselect = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        foreach (var f in dialog.FolderNames)
            if (!Model.Settings.Folders.Contains(f, StringComparer.OrdinalIgnoreCase)) Model.Settings.Folders.Add(f);
        Model.Settings.Save();
        await Model.RescanCommand.ExecuteAsync(null);
    }

    // ---- song menu -----------------------------------------------------------------------------

    private void OnMenuOpened(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)sender;
        var add = menu.Items.OfType<MenuItem>().First(m => (string)m.Header == "添加到播放列表");
        add.Items.Clear();
        foreach (var p in Model.Playlists)
        {
            var item = new MenuItem { Header = p.Title.Replace("_", "__") };
            item.Click += (_, _) => Model.AddToPlaylist(p.PlaylistId, Selected);
            add.Items.Add(item);
        }
        var create = new MenuItem { Header = "新建播放列表…" };
        create.Click += (_, _) =>
        {
            if (Prompt.Ask(Window.GetWindow(this), "新建播放列表", "") is { } name) Model.AddToPlaylist(Model.Library.CreatePlaylist(name), Selected);
        };
        add.Items.Add(create);
        foreach (var m in menu.Items.OfType<MenuItem>()) m.IsEnabled = SongList.SelectedItems.Count > 0;
    }

    private void OnPlay(object sender, RoutedEventArgs e) { if (Selected is { Count: > 1 } many) Model.Player.PlayAll(many); else Model.PlaySongCommand.Execute(SongList.SelectedItem); }
    private void OnPlayNext(object sender, RoutedEventArgs e) => Model.Player.Enqueue(Selected, true);
    private void OnEnqueue(object sender, RoutedEventArgs e) => Model.Player.Enqueue(Selected, false);

    private void OnEditTags(object sender, RoutedEventArgs e)
    {
        var files = Selected.Where(t => !t.IsNetwork && !t.IsCue).ToList();
        if (files.Count == 0) Model.ShowMessage("网络歌曲和 CUE 分轨不能在这里改标签");
        else new TagDialog(Model, files) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void OnRename(object sender, RoutedEventArgs e)
    {
        var files = Selected.Where(t => !t.IsNetwork && !t.IsCue).ToList();
        if (files.Count == 0) Model.ShowMessage("网络歌曲和 CUE 分轨不能重命名");
        else new RenameDialog(Model, files) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private async void OnMeasureGain(object sender, RoutedEventArgs e) => await Model.MeasureGainAsync(Selected);

    private void OnShowFile(object sender, RoutedEventArgs e)
    {
        if (SongList.SelectedItem is Track { IsNetwork: false } t && File.Exists(t.Uri))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{t.Uri}\""));
    }

    // ---- playlists -----------------------------------------------------------------------------

    private static GroupItem ListOf(object sender) => (GroupItem)((FrameworkElement)sender).DataContext;

    private void OnOpenPlaylist(object sender, RoutedEventArgs e)
    {
        Model.Section = Section.Playlists;
        Model.OpenGroup = ListOf(sender);
    }

    private void OnNewPlaylist(object sender, RoutedEventArgs e)
    {
        if (Prompt.Ask(Window.GetWindow(this), "新建播放列表", "") is not { } name) return;
        Model.Library.CreatePlaylist(name);
        Model.Reload();
    }

    private void OnRenamePlaylist(object sender, RoutedEventArgs e)
    {
        var list = ListOf(sender);
        if (Prompt.Ask(Window.GetWindow(this), "重命名播放列表", list.Title) is not { } name) return;
        Model.Library.RenamePlaylist(list.PlaylistId, name);
        Model.Reload();
    }

    private void OnDeletePlaylist(object sender, RoutedEventArgs e)
    {
        var list = ListOf(sender);
        if (MessageBox.Show(Window.GetWindow(this)!, $"删除播放列表“{list.Title}”？歌曲文件不会被删除。", "Old Player", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        Model.OpenGroup = null;
        Model.Library.DeletePlaylist(list.PlaylistId);
        Model.Reload();
    }
}
