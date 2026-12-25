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

    private void OnSortMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var by in Enum.GetValues<SongSort>())
        {
            var label = MainViewModel.SortName(by) + (by == Model.Sort && by != SongSort.Default ? (Model.SortDescending ? " ↓" : " ↑") : "");
            var item = new MenuItem { Header = label, IsChecked = by == Model.Sort };
            item.Click += (_, _) => Model.SetSort(by);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void OnColumnClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Column: { } col }) return;
        var index = ((GridView)SongList.View).Columns.IndexOf(col);
        SongSort? sort = index switch
        {
            1 => SongSort.Title,
            3 => SongSort.Artist,
            5 => SongSort.Year,
            8 => SongSort.Plays,
            _ => null,
        };
        if (sort is { } s) Model.SetSort(s);
    }

    /// <summary>Title, artist and album share whatever width the fixed columns leave.</summary>
    private void OnSongListSize(object sender, SizeChangedEventArgs e)
    {
        var columns = ((GridView)SongList.View).Columns;
        var free = e.NewSize.Width - 22 - columns[0].Width - columns[2].Width - columns[5].Width - columns[6].Width - columns[7].Width - columns[8].Width;
        if (free < 180) return;
        (columns[1].Width, columns[3].Width, columns[4].Width) = (free * 0.42, free * 0.27, free * 0.31);
    }

    private async void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Tr("选择音乐文件夹", "Choose a music folder"), Multiselect = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        foreach (var f in dialog.FolderNames)
            if (!Model.Settings.Folders.Contains(f, StringComparer.OrdinalIgnoreCase)) Model.Settings.Folders.Add(f);
        Model.Settings.Save();
        Model.WatchFolders();
        await Model.RescanCommand.ExecuteAsync(null);
    }

    private void OnSongMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        if (Selected is { Count: > 0 } tracks) SongMenu.Build(Window.GetWindow(this), Model, tracks).IsOpen = true;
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
        if (Prompt.Ask(Window.GetWindow(this), Tr("新建播放列表", "New playlist"), "") is not { } name) return;
        Model.Library.CreatePlaylist(name);
        Model.Reload();
    }

    private void OnNewSmartPlaylist(object sender, RoutedEventArgs e) =>
        new SmartPlaylistDialog(Model) { Owner = Window.GetWindow(this) }.ShowDialog();

    private void OnEditSmartPlaylist(object sender, RoutedEventArgs e)
    {
        var list = ListOf(sender);
        var existing = Model.Library.SmartPlaylists().FirstOrDefault(s => s.Id == list.SmartPlaylistId);
        if (existing is null) return;
        new SmartPlaylistDialog(Model, existing) { Owner = Window.GetWindow(this) }.ShowDialog();
        if (Model.OpenGroup?.SmartPlaylistId == existing.Id)
            Model.OpenGroup = Model.Playlists.FirstOrDefault(p => p.SmartPlaylistId == existing.Id);
    }

    private void OnPlaylistMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        var list = ListOf(menu.PlacementTarget);
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            if (item.Tag is "smart") item.Visibility = list.IsSmart ? Visibility.Visible : Visibility.Collapsed;
            else if (item.Tag is "plain") item.Visibility = list.IsSmart ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void OnImportM3u(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = Tr("导入 M3U 播放列表", "Import M3U playlist"), Filter = "M3U (*.m3u;*.m3u8)|*.m3u;*.m3u8" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Model.ImportM3u(dialog.FileName);
    }

    private void OnExportM3u(object sender, RoutedEventArgs e)
    {
        var list = ListOf(sender);
        var dialog = new SaveFileDialog { Title = Tr("导出播放列表", "Export playlist"), Filter = "M3U8 (*.m3u8)|*.m3u8|M3U (*.m3u)|*.m3u", FileName = $"{list.Title}.m3u8" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Model.ExportM3u(list, dialog.FileName);
    }

    private void OnRenamePlaylist(object sender, RoutedEventArgs e)
    {
        var list = ListOf(sender);
        if (list.IsSmart) return;
        if (Prompt.Ask(Window.GetWindow(this), Tr("重命名播放列表", "Rename playlist"), list.Title) is not { } name) return;
        Model.Library.RenamePlaylist(list.PlaylistId, name);
        Model.Reload();
    }

    private void OnDeletePlaylist(object sender, RoutedEventArgs e)
    {
        var list = ListOf(sender);
        if (MessageBox.Show(Window.GetWindow(this)!, Tr($"删除播放列表“{list.Title}”？歌曲文件不会被删除。", $"Delete the playlist “{list.Title}”? The song files stay."), "Old Player", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        Model.OpenGroup = null;
        if (list.IsSmart) Model.Library.DeleteSmartPlaylist(list.SmartPlaylistId);
        else Model.Library.DeletePlaylist(list.PlaylistId);
        Model.Reload();
    }

    // ---- statistics ----------------------------------------------------------------------------

    private void OnStatsLocal(object sender, RoutedEventArgs e) => Model.SetStatsMode("local");
    private void OnStatsLastFm(object sender, RoutedEventArgs e) => Model.SetStatsMode("lastfm");
    private void OnYearReport(object sender, RoutedEventArgs e) => new YearReportDialog(Model) { Owner = Window.GetWindow(this) }.ShowDialog();
    private void OnLastFmSettings(object sender, RoutedEventArgs e) => new SettingsDialog { Owner = Window.GetWindow(this), StartPage = 8 }.ShowDialog();

    private void OnLocalRange(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse<StatsRange>(tag, out var range))
            Model.SetLocalStatsRange(range);
    }

    private void OnLastFmPeriod(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string period }) Model.SetLastFmPeriod(period);
    }

    private async void OnLastFmRefresh(object sender, RoutedEventArgs e) => await Model.RefreshLastFmStatsAsync();
    private async void OnLastFmFlushFromStats(object sender, RoutedEventArgs e) => await Model.FlushLastFmAsync();
}
