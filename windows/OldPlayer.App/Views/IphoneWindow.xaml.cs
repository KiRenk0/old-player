using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OldPlayer.App.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core;

namespace OldPlayer.App.Views;

/// <summary>The old phone's music app. A wide window shows list and player side by side, a narrow one a single page.</summary>
public partial class IphoneWindow
{
    private sealed record MoreItem(string Text, Geometry Icon, Action Go)
    {
        public override string ToString() => Text;
    }

    private bool _wide = true, _more;
    protected override string PlaceName => "iphone";

    public IphoneWindow()
    {
        InitializeComponent();
        Geometry Icon(string key) => (Geometry)FindResource(key);
        MoreList.ItemsSource = new MoreItem[]
        {
            new("Cover Flow", Icon("I.Disc"), () => OnFlow(this, new RoutedEventArgs())),
            new(Tr("流派", "Genres"), Icon("I.Tag"), () => Go(Section.Genres)),
            new(MainViewModel.SectionName(Section.Folders), Icon("I.List"), () => Go(Section.Folders)),
            new(MainViewModel.SectionName(Section.AlbumArtists), Icon("I.Person"), () => Go(Section.AlbumArtists)),
            new(MainViewModel.SectionName(Section.Composers), Icon("I.Note"), () => Go(Section.Composers)),
            new(MainViewModel.SectionName(Section.Years), Icon("I.Clock"), () => Go(Section.Years)),
            new(MainViewModel.SectionName(Section.Decades), Icon("I.Clock"), () => Go(Section.Decades)),
            new(Tr("最近播放", "Recently played"), Icon("I.Clock"), () => Go(Section.Recent)),
            new(Tr("最近添加", "Recently added"), Icon("I.Plus"), () => Go(Section.Added)),
            new(Tr("我喜欢的", "Favorites"), Icon("I.Star"), () => Go(Section.Favorites)),
            new(Tr("听歌统计", "Statistics"), Icon("I.Chart"), () => Go(Section.Stats)),
            new(Tr("效果", "Effects"), Icon("I.Tune"), () => VizMenu().IsOpen = true),
            new(Tr("皮肤", "Skin"), Icon("I.Full"), () => SkinMenu().IsOpen = true),
            new(Tr("声音与设置", "Sound and settings"), Icon("I.Tune"), ShowSettings),
            new(Tr("重新扫描音乐", "Scan for music"), Icon("I.Repeat"), () => Model.RescanCommand.Execute(null)),
        };
        Flow.IndexChanged += () => (FlowTitle.Text, FlowArtist.Text) = (Flow.Selected?.Title ?? "", Flow.Selected?.Subtitle ?? "");
        Flow.Opened += TurnSleeve;
        Flow.FlipProgressChanged += p => FlowCaption.Opacity = Math.Clamp(1 - p * 2.2, 0, 1);
        Model.PropertyChanged += OnModel;
        Closed += (_, _) => Model.PropertyChanged -= OnModel;
        SizeChanged += (_, _) => Lay();
        if (Model.Section == Section.Queue) Model.Section = Section.Albums;
        if (Model.Page == "lyrics") { WordsFace.IsChecked = true; Model.Page = "now"; }
        Head();
        Lay();
    }

    // ---- layout --------------------------------------------------------------------------------

    private void Lay()
    {
        _wide = ActualWidth is 0 or >= 760;
        var player = _wide || Model.Page == "now";
        var list = _wide || Model.Page != "now";
        ListColumn.Width = _wide ? new GridLength(Math.Clamp(ActualWidth * 0.36, 330, 420)) : list ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        PlayerColumn.Width = player ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        ListSide.Visibility = list ? Visibility.Visible : Visibility.Collapsed;
        PlayerSide.Visibility = player ? Visibility.Visible : Visibility.Collapsed;
        Crease.Visibility = _wide ? Visibility.Visible : Visibility.Collapsed;
        ListButton.Visibility = _wide ? Visibility.Collapsed : Visibility.Visible;
        NowButton.Opacity = _wide ? 0 : 1;
        NowButton.IsHitTestVisible = !_wide;
        // On the phone the sleeve fills the screen from edge to edge.
        BigCover.Margin = _wide ? new Thickness(24, 22, 24, 4) : new Thickness(0);
    }

    private bool UnderMore => Model.IsMoreView || Model.Section is Section.Genres or Section.Recent or Section.Added or Section.Favorites or Section.Stats;

    private void Head()
    {
        Heading.Text = _more ? Tr("更多", "More") : Model.Title;
        BackButton.Visibility = _more || (Model.OpenGroup is null && !UnderMore) ? Visibility.Collapsed : Visibility.Visible;
        BackButton.Content = Model.OpenGroup is { Parent: not null } ? Tr("返回", "Back") : Model.OpenGroup != null ? MainViewModel.SectionName(Model.Section) : Tr("更多", "More");
        MoreList.Visibility = _more ? Visibility.Visible : Visibility.Collapsed;
        SearchRow.Visibility = _more || Model.ShowsStats ? Visibility.Collapsed : Visibility.Visible;
        if (_more || UnderMore) MoreTab.IsChecked = true;
    }

    protected override void FocusSearch()
    {
        if (!_wide) Model.Page = "library";
        if (_more || Model.ShowsStats) Go(Section.Songs);
        SearchRow.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(() => { SearchBox.Focus(); SearchBox.SelectAll(); });
    }

    private void Slide(double from)
    {
        var width = Math.Max(300, ListSide.ActualWidth);
        ((TranslateTransform)Sheet.RenderTransform).BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(from * width, 0, TimeSpan.FromMilliseconds(280)) { EasingFunction = new CubicEase() });
    }

    private void OnModel(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Title): Head(); break;
            case nameof(MainViewModel.OpenGroup): Slide(Model.OpenGroup is null ? -1 : 1); break;
            case nameof(MainViewModel.Page): Lay(); break;
            case nameof(MainViewModel.AllTracks) when FlowSheet.IsVisible: Flow.Items = Model.GroupsOf(Section.Albums, Model.AllTracks); break;
        }
    }

    // ---- list side -----------------------------------------------------------------------------

    private void Go(Section section) { _more = false; Model.Section = section; Head(); Slide(1); }

    private void OnTab(object sender, RoutedEventArgs e) { _more = false; Model.OpenGroup = null; Head(); }
    private void OnMore(object sender, RoutedEventArgs e) { _more = true; Head(); }
    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (Model.OpenGroup != null) Model.BackCommand.Execute(null);
        else { _more = true; Head(); Slide(-1); }
    }
    private void OnNow(object sender, RoutedEventArgs e) => Model.Page = "now";
    private void OnList(object sender, RoutedEventArgs e) => Model.Page = "library";

    private static T? Hit<T>(object source) where T : class
    {
        for (var d = source as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is ScrollBar) return null;
            if (d is ListBoxItem { DataContext: T item }) return item;
        }
        return null;
    }

    private void OnGroupClick(object sender, MouseButtonEventArgs e)
    {
        if (Hit<GroupItem>(e.OriginalSource) is not { } g) return;
        Dispatcher.BeginInvoke(() => { Model.OpenGroup = g; GroupList.SelectedItem = null; });
    }
    private void OnGroupKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && GroupList.SelectedItem is GroupItem g) Model.OpenGroup = g; }

    private void OnMoreClick(object sender, MouseButtonEventArgs e)
    {
        if (Hit<MoreItem>(e.OriginalSource) is not { } item) return;
        Dispatcher.BeginInvoke(() => { MoreList.SelectedItem = null; item.Go(); });
    }

    private void OnMarked(object sender, SelectionChangedEventArgs e) => Model.Marked(SongList.SelectedItems);
    private void PlaySelected() { if (SongList.SelectedItem is Track t) { Model.PlaySongCommand.Execute(t); if (!_wide) Model.Page = "now"; } }
    private void OnSongOpen(object sender, MouseButtonEventArgs e) { if (Hit<Track>(e.OriginalSource) != null) PlaySelected(); }
    private void OnSongKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) PlaySelected(); }
    private void OnSongMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        List<Track> chosen = [.. SongList.SelectedItems.Cast<Track>().OrderBy(t => SongList.Items.IndexOf(t))];
        if (chosen.Count > 0) SongMenu.Build(this, Model, chosen).IsOpen = true;
    }

    private void OnShuffle(object sender, RoutedEventArgs e)
    {
        if (Model.Songs.Count == 0) return;
        Model.Shuffle = true;
        Model.Player.PlayAll(Model.Songs, Random.Shared.Next(Model.Songs.Count));
        if (!_wide) Model.Page = "now";
    }

    // ---- player side ---------------------------------------------------------------------------

    private bool _queueDragAttached;

    private void OnFace(object sender, RoutedEventArgs e)
    {
        if (QueueSheet is null) return; // raised while the XAML is loading
        CoverSheet.Visibility = CoverFace.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        WordsSheet.Visibility = WordsFace.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        VizSheet.Visibility = VizFace.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        QueueSheet.Visibility = QueueFace.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (VizFace.IsChecked == true) VizSheet.Content ??= new VizView();
        if (QueueFace.IsChecked == true)
        {
            if (!_queueDragAttached) { QueueReorder.Attach(QueueList, Model); _queueDragAttached = true; }
            if (Model.CurrentEntry is { } now) QueueList.ScrollIntoView(now);
        }
    }

    private void OnQueueOpen(object sender, MouseButtonEventArgs e) { if (Hit<QueueEntry>(e.OriginalSource) is { } entry) Model.PlayQueueEntryCommand.Execute(entry); }
    private void OnQueueMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        if (QueueList.SelectedItem is not QueueEntry entry) return;
        var menu = new ContextMenu();
        MenuItem Item(string text, Action act) { var m = new MenuItem { Header = text }; m.Click += (_, _) => act(); return m; }
        menu.Items.Add(Item(Tr("播放", "Play"), () => Model.PlayQueueEntryCommand.Execute(entry)));
        menu.Items.Add(Item(Tr("上移", "Move up"), () => MoveQueue(entry, -1)));
        menu.Items.Add(Item(Tr("下移", "Move down"), () => MoveQueue(entry, 1)));
        menu.Items.Add(Item(Tr("从队列移除", "Remove from queue"), () => Model.RemoveQueueEntryCommand.Execute(entry)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Tr("清空队列", "Clear queue"), () => Model.ClearQueueCommand.Execute(null)));
        menu.IsOpen = true;
    }
    private void MoveQueue(QueueEntry entry, int delta)
    {
        var from = Model.Queue.IndexOf(entry);
        var to = Math.Clamp(from + delta, 0, Model.Queue.Count - 1);
        if (from < 0 || from == to) return;
        Model.Player.MoveInQueue(from, to);
        QueueList.SelectedItem = entry;
    }
    private void OnQueueSave(object sender, RoutedEventArgs e)
    {
        if (Dialogs.Prompt.Ask(this, Tr("存为播放列表", "Save as playlist"), "") is not { } name) return;
        Model.AddToPlaylist(Model.Library.CreatePlaylist(name), Model.Queue.Select(q => q.Track).Where(t => t.Id > 0));
    }

    // ---- Cover Flow ----------------------------------------------------------------------------

    private void OnFlow(object sender, RoutedEventArgs e)
    {
        var albums = Model.GroupsOf(Section.Albums, Model.AllTracks);
        Flow.Items = albums;
        var index = Model.Current is { } now ? albums.ToList().FindIndex(a => a.Tracks.Any(t => t.Id == now.Id)) : -1;
        if (index >= 0) Flow.JumpTo(index);
        Flow.ResetFlipImmediate();
        FlowCaption.Opacity = 1;
        FlowSheet.Visibility = Visibility.Visible;
    }

    private void OnFlowDone(object sender, RoutedEventArgs e)
    {
        Flow.ResetFlipImmediate();
        FlowSheet.Visibility = Visibility.Collapsed;
    }

    private void TurnSleeve(GroupItem album)
    {
        BackCover.Track = album.Cover;
        BackTitle.Text = album.Title;
        BackArtist.Text = album.Subtitle;
        BackSongs.ItemsSource = album.Tracks;
        BackSongs.SelectedItem = null;
        if (BackSongs.Items.Count > 0) BackSongs.ScrollIntoView(BackSongs.Items[0]);
        Dispatcher.BeginInvoke(() => Flow.FlipOpen(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnBackFlipClose(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d)
        {
            for (var p = d; p != null; p = p is Visual ? VisualTreeHelper.GetParent(p) : LogicalTreeHelper.GetParent(p))
                if (p is ButtonBase) return;
        }
        Flow.FlipClose();
        e.Handled = true;
    }

    private void OnBackFlipCloseClick(object sender, RoutedEventArgs e) => Flow.FlipClose();

    private void OnBackSongClick(object sender, MouseButtonEventArgs e)
    {
        if (Hit<Track>(e.OriginalSource) is not { } t || BackSongs.ItemsSource is not IReadOnlyList<Track> songs) return;
        var idx = songs.ToList().IndexOf(t);
        if (idx >= 0) Model.Player.PlayAll(songs, idx);
    }

    private void OnBackSongKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || BackSongs.SelectedItem is not Track t || BackSongs.ItemsSource is not IReadOnlyList<Track> songs) return;
        var idx = songs.ToList().IndexOf(t);
        if (idx >= 0) Model.Player.PlayAll(songs, idx);
    }

    private void OnBackSongMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        if (BackSongs.SelectedItem is Track t) SongMenu.Build(this, Model, [t]).IsOpen = true;
    }

    private void OnStatsLocal(object sender, RoutedEventArgs e) => Model.SetStatsMode("local");
    private void OnStatsLastFm(object sender, RoutedEventArgs e) => Model.SetStatsMode("lastfm");
    private void OnYearReport(object sender, RoutedEventArgs e) => new Dialogs.YearReportDialog(Model) { Owner = this }.ShowDialog();
    private void OnLastFmSettings(object sender, RoutedEventArgs e) => new Dialogs.SettingsDialog { Owner = this, StartPage = 10 }.ShowDialog();
    private void OnLocalRange(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse<Core.Library.StatsRange>(tag, out var range))
            Model.SetLocalStatsRange(range);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && FlowSheet.IsVisible)
        {
            if (Flow.IsFlipped) Flow.FlipClose(); else OnFlowDone(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (FlowSheet.IsVisible && !Flow.IsFlippingOrFlipped && e.Key is Key.Left or Key.Right) { Flow.Index += e.Key == Key.Left ? -1 : 1; e.Handled = true; }
        else if (FlowSheet.IsVisible && !Flow.IsFlippingOrFlipped && e.Key == Key.Enter && Flow.Selected is { } album) { TurnSleeve(album); e.Handled = true; }
        base.OnKeyDown(e);
    }

#if DEBUG
    /// <summary>For taking pictures of each side.</summary>
    public void Pose(string what)
    {
        switch (what)
        {
            case "flow": OnFlow(this, new RoutedEventArgs()); break;
            case "flow-back":
                OnFlow(this, new RoutedEventArgs());
                if (Flow.Selected is { } a)
                {
                    BackCover.Track = a.Cover;
                    BackTitle.Text = a.Title;
                    BackArtist.Text = a.Subtitle;
                    BackSongs.ItemsSource = a.Tracks;
                    Dispatcher.BeginInvoke(() => Flow.SnapFlipped(), System.Windows.Threading.DispatcherPriority.Loaded);
                }
                break;
            case "words": WordsFace.IsChecked = true; break;
            case "viz": VizFace.IsChecked = true; break;
            case "queue": QueueFace.IsChecked = true; break;
            case "more": MoreTab.IsChecked = true; OnMore(this, new RoutedEventArgs()); break;
            case "narrow": (Width, Height) = (375, 667); break;
        }
    }
#endif
}
