using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using OldPlayer.App.Controls;
using OldPlayer.App.Dialogs;
using OldPlayer.App.Services;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Views;

/// <summary>Columns, groups, folders and playlist tabs around the song list.</summary>
public partial class LibraryPane
{
    private readonly List<(GridViewColumn Column, SongColumn Choice, ColumnKind Kind)> _columns = [];
    private readonly HashSet<string> _openFolders = new(StringComparer.OrdinalIgnoreCase);
    private MainViewModel? _model;
    private bool _building;

    private GridView Table => (GridView)SongList.View;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_model != null) return;
        _model = Model;
        BuildColumns();
        _model.PropertyChanged += OnModel;
        _model.SongTable = this;
        ShowGroups();
        ShowTabs();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_model is null) return;
        KeepWidths();
        _model.PropertyChanged -= OnModel;
        if (_model.SongTable == this) _model.SongTable = null; // the pane of the next skin may be there already
        _model = null;
    }

    private void OnModel(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Songs): ShowGroups(); break;
            case nameof(MainViewModel.PlaylistRows) or nameof(MainViewModel.OpenGroup) or nameof(MainViewModel.ShowsPlaylistTabs): ShowTabs(); break;
        }
    }

    // ---- columns -------------------------------------------------------------------------------

    private void BuildColumns()
    {
        _building = true;
        Table.Columns.CollectionChanged -= OnColumnsMoved;
        Table.Columns.Clear();
        _columns.Clear();
        SongList.SelectionMode = Model.Settings.SongCheckBoxes ? SelectionMode.Multiple : SelectionMode.Extended;
        if (Model.Settings.SongCheckBoxes) Table.Columns.Add(SongColumns.CheckColumn());
        foreach (var choice in SongColumns.Chosen(Model.Settings))
        {
            var kind = SongColumns.KindOf(choice)!;
            var column = SongColumns.Make(kind, choice.Width, this);
            _columns.Add((column, choice, kind));
            Table.Columns.Add(column);
        }
        Table.Columns.CollectionChanged += OnColumnsMoved;
        _building = false;
        FitColumns(SongList.ActualWidth);
    }

    private void SetColumns(List<SongColumn> columns)
    {
        // The usual set is not stored, so that it follows what later versions show.
        Model.Settings.SongColumns = columns.SequenceEqual(SongColumns.Usual.Select(k => new SongColumn(k.Id))) ? [] : columns;
        Model.Settings.Save();
        BuildColumns();
    }

    private void OnColumnsMoved(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_building || e.Action != NotifyCollectionChangedAction.Move) return;
        var order = Table.Columns.Select(c => _columns.FirstOrDefault(x => x.Column == c)).Where(x => x.Column != null).ToList();
        _columns.Clear();
        _columns.AddRange(order);
        KeepWidths(true);
    }

    /// <summary>Remembers the widths of fixed columns that were dragged.</summary>
    private void KeepWidths(bool moved = false)
    {
        var now = _columns.Select(c => c.Kind.Share > 0 || c.Column.ActualWidth <= 0 ? c.Choice
            : c.Choice with { Width = Math.Abs(c.Column.ActualWidth - c.Kind.Width) < 1 ? 0 : Math.Round(c.Column.ActualWidth) }).ToList();
        if (!moved && now.SequenceEqual(_columns.Select(c => c.Choice))) return;
        Model.Settings.SongColumns = now;
        Model.Settings.Save();
    }

    private void OnSongListSize(object sender, SizeChangedEventArgs e) => FitColumns(e.NewSize.Width);

    /// <summary>Title, artist and album share whatever width the fixed columns leave.</summary>
    private void FitColumns(double width)
    {
        var shares = _columns.Sum(c => c.Kind.Share);
        if (shares <= 0) return;
        var free = width - 22 - Table.Columns.Where(c => _columns.All(x => x.Column != c || x.Kind.Share <= 0)).Sum(c => double.IsNaN(c.Width) ? c.ActualWidth : c.Width);
        if (free < 180) return;
        foreach (var c in _columns) if (c.Kind.Share > 0) c.Column.Width = free * c.Kind.Share / shares;
    }

    private void OnColumnClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Column: { } column }) return;
        if (_columns.FirstOrDefault(c => c.Column == column).Kind is { } kind)
        {
            if (kind.Sort != SongSort.Default) Model.SetSort(kind.Sort); else Model.SetSort(kind.Heading, kind.Pattern);
        }
        else if (SongList.SelectedItems.Count == SongList.Items.Count) SongList.UnselectAll();
        else SongList.SelectAll();
    }

    private static MenuItem Item(string text, Action act, bool on = false)
    {
        var item = new MenuItem { Header = text.Replace("_", "__"), IsChecked = on };
        item.Click += (_, _) => act();
        return item;
    }

    private ContextMenu ColumnMenu()
    {
        var menu = new ContextMenu();
        var chosen = _columns.Select(c => c.Choice).ToList();
        void Toggle(SongColumn c)
        {
            KeepWidths();
            var own = SongColumns.Chosen(Model.Settings);
            if (own.RemoveAll(x => x.Id == c.Id) == 0) own.Add(c);
            if (own.Count > 0) SetColumns(own);
        }
        foreach (var k in SongColumns.Usual) menu.Items.Add(Item(k.Heading, () => Toggle(new SongColumn(k.Id)), chosen.Any(c => c.Id == k.Id)));
        var more = new MenuItem { Header = Tr("更多列", "More columns") };
        foreach (var k in SongColumns.More) more.Items.Add(Item(k.Heading, () => Toggle(new SongColumn(k.Id)), chosen.Any(c => c.Id == k.Id)));
        menu.Items.Add(more);
        foreach (var c in chosen.Where(c => c.Pattern.Length > 0)) menu.Items.Add(Item(c.Title, () => Toggle(c), true));
        menu.Items.Add(Item(Tr("自定义列…", "Custom column…"), AddColumn));
        menu.Items.Add(Item(Tr("恢复默认列", "Usual columns"), () => SetColumns([])));
        menu.Items.Add(new Separator());
        menu.Items.Add(GroupingMenu());
        menu.Items.Add(Item(Tr("勾选框", "Tick boxes"), () =>
        {
            KeepWidths();
            Model.Settings.SongCheckBoxes = !Model.Settings.SongCheckBoxes;
            Model.Settings.Save();
            BuildColumns();
        }, Model.Settings.SongCheckBoxes));
        return menu;
    }

    private void AddColumn()
    {
        var owner = Window.GetWindow(this);
        if (AskPattern(Tr("自定义列：标题格式，例如 %samplerate% Hz", "Custom column: title formatting, such as %samplerate% Hz"), "") is not { } pattern) return;
        if (Prompt.Ask(owner, Tr("列标题", "Heading"), pattern) is not { } title) return;
        KeepWidths();
        SetColumns([.. SongColumns.Chosen(Model.Settings), new SongColumn("own:" + Guid.NewGuid().ToString("N")[..8], pattern, title)]);
    }

    /// <summary>Asks until the pattern can be read.</summary>
    private string? AskPattern(string title, string text)
    {
        while (Prompt.Ask(Window.GetWindow(this), title, text) is { } answer)
            try { TitleFormat.Parse(answer); return answer; }
            catch (FormatException e) { MessageBox.Show(Window.GetWindow(this)!, e.Message, "Old Player"); text = answer; }
        return null;
    }

    // ---- groups --------------------------------------------------------------------------------

    private static IReadOnlyList<(string Name, string Pattern)> Groupings =>
    [
        (Tr("不分组", "None"), ""), (Tr("专辑", "Album"), "%album artist% - %album%[ '('%date%')']"), (Tr("艺术家", "Artist"), "%artist%"), (Tr("流派", "Genre"), "%genre%"),
        (Tr("年份", "Year"), "$left(%date%,4)"), (Tr("文件夹", "Folder"), "%directoryname%"), (Tr("星级", "Rating"), "$repeat(★,%rating%)"),
    ];

    private MenuItem GroupingMenu()
    {
        var menu = new MenuItem { Header = Tr("分组", "Group by") };
        var now = Model.SongGrouping;
        foreach (var (name, pattern) in Groupings) menu.Items.Add(Item(name, () => Model.SongGrouping = pattern, now == pattern));
        menu.Items.Add(Item(Tr("自定义…", "Custom…"), () => { if (AskPattern(Tr("分组：标题格式", "Group by: title formatting"), now) is { } p) Model.SongGrouping = p; }, Groupings.All(g => g.Pattern != now)));
        return menu;
    }

    private sealed class GroupName(MainViewModel model) : IValueConverter
    {
        public object Convert(object? value, Type type, object? parameter, CultureInfo culture) => value is Track t ? model.SongGroupOf(t) : "";
        public object ConvertBack(object value, Type type, object? parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    private void ShowGroups()
    {
        if (!Model.GroupsSongs) { SongList.GroupStyle.Clear(); return; } // every list has a view of its own, so there is nothing to undo
        if (CollectionViewSource.GetDefaultView(Model.Songs) is not { CanGroup: true } view) return;
        if (SongList.GroupStyle.Count == 0) SongList.GroupStyle.Add((GroupStyle)FindResource("SongGroup"));
        if (view.GroupDescriptions.Count == 0) view.GroupDescriptions.Add(new PropertyGroupDescription(null, new GroupName(Model)));
    }

    // ---- further views, filter, folders --------------------------------------------------------

    private void OnMoreViews(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var s in MainViewModel.MoreViews) menu.Items.Add(Item(MainViewModel.SectionName(s), () => Model.Section = s, Model.Section == s));
        menu.IsOpen = true;
    }

    private void OnFilter(object sender, RoutedEventArgs e) => Model.FiltersOpen = !Model.FiltersOpen;

    private void OnFolderChosen(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is FolderNode node && Model.ShowsTree) Model.OpenGroup = Model.FolderGroup(node);
    }

    // The tree is made anew after each scan; folders that were open open again. A single top folder is open from the start.
    private void OnFolderLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TreeViewItem { DataContext: FolderNode n } item) return;
        if (!_treeSeen && Model.FolderRoot.Folders is [var only] && only == n) _openFolders.Add(n.Path);
        _treeSeen = true;
        if (_openFolders.Contains(n.Path)) item.IsExpanded = true;
    }
    private bool _treeSeen;
    private void OnFolderExpanded(object sender, RoutedEventArgs e) { if (e.OriginalSource is TreeViewItem { DataContext: FolderNode n }) _openFolders.Add(n.Path); }
    private void OnFolderCollapsed(object sender, RoutedEventArgs e) { if (e.OriginalSource is TreeViewItem { DataContext: FolderNode n }) _openFolders.Remove(n.Path); }

    private void OnFolderMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not FolderNode node) return;
        var tracks = node.AllTracks.ToList();
        var menu = new ContextMenu();
        menu.Items.Add(Item(Tr("播放", "Play"), () => Model.Player.PlayAll(tracks)));
        menu.Items.Add(Item(Tr("加入播放队列", "Add to queue"), () => Model.Player.Enqueue(tracks, false)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Tr("不显示这个文件夹", "Hide this folder"), () => Model.ApplyRules(Model.Settings.Library with { ExcludedFolders = [.. Model.Settings.Library.ExcludedFolders, node.Path] })));
        menu.IsOpen = true;
    }

    // ---- playlist tabs and folders -------------------------------------------------------------

    private void ShowTabs()
    {
        Tabs.Children.Clear();
        if (!Model.ShowsPlaylistTabs) return;
        foreach (var list in Model.Playlists)
        {
            var on = Model.OpenGroup is { } open && open.PlaylistId == list.PlaylistId && open.SmartPlaylistId == list.SmartPlaylistId;
            var tab = new Button { Content = list.Title.Replace("_", "__"), Tag = list, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 0, 14, 4) };
            tab.SetResourceReference(StyleProperty, "LinkButton");
            if (!on) tab.SetResourceReference(ForegroundProperty, "Pane.Text");
            tab.Click += (_, _) => Model.OpenGroup = list;
            Tabs.Children.Add(tab);
        }
    }

    private void OnToggleFolder(object sender, RoutedEventArgs e) => Model.ToggleFolder((PlaylistFolderRow)((FrameworkElement)sender).DataContext);

    private void OnRenameFolder(object sender, RoutedEventArgs e)
    {
        var row = (PlaylistFolderRow)((FrameworkElement)sender).DataContext;
        if (Prompt.Ask(Window.GetWindow(this), Tr("重命名文件夹", "Rename folder"), row.Name) is not { } name) return;
        Model.Library.RenamePlaylistFolder(row.Id, name);
        Model.Reload();
    }

    private void OnDeleteFolder(object sender, RoutedEventArgs e) // its playlists stay
    {
        Model.Library.DeletePlaylistFolder(((PlaylistFolderRow)((FrameworkElement)sender).DataContext).Id);
        Model.Reload();
    }

    private void FillMoveMenu(MenuItem menu, GroupItem list)
    {
        menu.Items.Clear();
        menu.Items.Add(Item(Tr("不放进文件夹", "No folder"), () => Model.MovePlaylist(list, null), list.FolderId is null));
        foreach (var f in Model.Library.PlaylistFolders()) menu.Items.Add(Item(f.Name, () => Model.MovePlaylist(list, f.Id), list.FolderId == f.Id));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Tr("新建文件夹…", "New folder…"), () =>
        {
            if (Prompt.Ask(Window.GetWindow(this), Tr("新建文件夹", "New folder"), "") is { } name) Model.MovePlaylist(list, Model.Library.CreatePlaylistFolder(name));
        }));
    }

    private void OnPlaylistsHeadingMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        var menu = new ContextMenu();
        menu.Items.Add(Item(Tr("显示播放列表标签页", "Show playlist tabs"), () =>
        {
            Model.Settings.PlaylistTabs = !Model.Settings.PlaylistTabs;
            Model.Settings.Save();
            Model.Reload();
        }, Model.Settings.PlaylistTabs));
        menu.IsOpen = true;
    }
}
