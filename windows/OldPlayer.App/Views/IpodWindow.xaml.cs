using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using OldPlayer.App.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core;
using Pressed = OldPlayer.App.Controls.ClickWheel.Key;

namespace OldPlayer.App.Views;

/// <summary>The whole player inside a pocket device, run by its wheel. Doubles as the mini mode.</summary>
public partial class IpodWindow
{
    private enum Layer { Menu, Now, Flow, Words, Viz }

    private sealed class Page(string title, IReadOnlyList<IpodEntry> entries, bool wide)
    {
        public string Title => title;
        public IReadOnlyList<IpodEntry> Entries => entries;
        public bool Wide => wide;
        public int Index;
    }

    private readonly Stack<Page> _pages = new();
    private readonly DispatcherTimer _volumeShown;
    private readonly DispatcherTimer _clock;
    private Layer _layer;
    private bool _scrubbing;

    protected override string PlaceName => "ipod";

    public IpodWindow()
    {
        InitializeComponent();
        SetScale(Model.Settings.IpodScale);
        Wheel.Clicks = Model.Settings.WheelClicks;
        Wheel.Turned += OnTurned;
        Wheel.Pressed += OnPressed;
        Wheel.Held += k =>
        {
            if (k == Pressed.Menu) { while (_pages.Count > 1) _pages.Pop(); Show(Layer.Menu, -1); }
            else if (k == Pressed.PlayPause) Model.StopCommand.Execute(null);
        };
        Flow.Items = Model.GroupsOf(Section.Albums, Model.AllTracks);
        Flow.IndexChanged += CaptionFlow;
        Flow.Opened += OpenAlbum;
        Flow.FlipProgressChanged += p => FlowCaption.Opacity = Math.Clamp(1 - p * 2.2, 0, 1);
        _volumeShown = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
        _volumeShown.Tick += (_, _) => { _volumeShown.Stop(); UpdateBar(); };
        _clock = new DispatcherTimer(TimeSpan.FromSeconds(20), DispatcherPriority.Background, (_, _) => UpdateBattery(), Dispatcher);
        UpdateBattery();
        Model.PropertyChanged += OnModel;
        Closed += (_, _) => { Model.PropertyChanged -= OnModel; _clock.Stop(); };
        Push(MainPage());
        StartDrift();
        if (Model.Page == "now" && Model.HasTrack) Show(Layer.Now, 0);
    }

    // ---- menus ---------------------------------------------------------------------------------

    private Page MainPage() => new("Old Player",
    [
        new("Cover Flow", () => Show(Layer.Flow, 1), true),
        new(Tr("音乐", "Music"), () => Push(MusicPage()), true),
        new(Tr("随机播放歌曲", "Shuffle Songs"), () => { Model.ShuffleAllCommand.Execute(null); Show(Layer.Now, 1); }),
        new(Tr("效果", "Effects"), () => Push(new Page(Tr("效果", "Effects"), [
            new(Model.VizLowRes ? Tr("画质：低清（切换高清）", "Quality: Low-res (switch to HD)") : Tr("画质：高清（切换低清）", "Quality: HD (switch to Low-res)"), () => { Model.ToggleVizLowResCommand.Execute(null); Show(Layer.Viz, 1); }),
            .. Model.AllViz.Select(v => new IpodEntry(v.FullName, () => { Model.CurrentViz = v; Show(Layer.Viz, 1); })),
        ], true)), true),
        new(Tr("歌词", "Lyrics"), () => Show(Layer.Words, 1), true),
        new(Tr("设置", "Settings"), () => Push(SettingsPage()), true),
        new(Tr("正在播放", "Now Playing"), () => Show(Layer.Now, 1), true),
    ], false);

    private Page MusicPage() => new(Tr("音乐", "Music"),
    [
        .. new[] { Section.Playlists, Section.Artists, Section.Albums, Section.Genres }.Select(s => new IpodEntry(MainViewModel.SectionName(s), () => Push(GroupPage(s)), true)),
        new(Tr("歌曲", "Songs"), () => Push(SongPage(Tr("歌曲", "Songs"), [.. Model.AllTracks.OrderBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)])), true),
        new(Tr("最近播放", "Recently played"), () => Push(SongPage(Tr("最近播放", "Recently played"), [.. Model.Library.RecentHistory(100).Select(h => h.Track).DistinctBy(t => t.Id)])), true),
        new(Tr("最近添加", "Recently added"), () => Push(SongPage(Tr("最近添加", "Recently added"), [.. Model.AllTracks.OrderByDescending(t => t.AddedAt)])), true),
        new(Tr("我喜欢的", "Favorites"), () => Push(SongPage(Tr("我喜欢的", "Favorites"), [.. Model.AllTracks.Where(t => t.Rating >= 4).OrderByDescending(t => t.Rating).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)])), true),
        new(Tr("更多视图", "More Views"), () => Push(new Page(Tr("更多视图", "More Views"), [.. MainViewModel.MoreViews.Select(s => new IpodEntry(MainViewModel.SectionName(s), () => Push(s == Section.Folders ? FolderPage(null) : GroupPage(s)), true))], false)), true),
    ], false);

    private Page FolderPage(GroupItem? open) => new(open?.Title ?? MainViewModel.SectionName(Section.Folders),
        [.. Model.FolderGroups(open).Select(g => new IpodEntry(g.Title, () => Push(g is { Folder.Folders.Count: > 0 } ? FolderPage(g) : SongPage(g.Folder is null ? open!.Title : g.Title, g.Tracks)), true, g.Cover))], true);

    private Page GroupPage(Section section) => new(MainViewModel.SectionName(section),
        [.. Model.GroupsOf(section, Model.AllTracks).Select(g => new IpodEntry(g.Title, () => OpenGroup(section, g), true, g.Cover))], section != Section.Albums);

    private void OpenGroup(Section section, GroupItem g)
    {
        var albums = section is Section.Artists or Section.Genres or Section.AlbumArtists or Section.Composers or Section.Years or Section.Decades ? Model.GroupsOf(Section.Albums, g.Tracks) : [];
        if (albums.Count < 2) { Push(SongPage(g.Title, g.Tracks)); return; }
        Push(new Page(g.Title, [new IpodEntry(Tr("全部歌曲", "All Songs"), () => Push(SongPage(g.Title, g.Tracks)), true, g.Cover),
            .. albums.Select(a => new IpodEntry(a.Title, () => Push(SongPage(a.Title, a.Tracks)), true, a.Cover))], false));
    }

    private Page SongPage(string title, IReadOnlyList<Track> songs) =>
        new(title, [.. songs.Select((t, i) => new IpodEntry(t.DisplayTitle, () => { Model.Player.PlayAll(songs, i); Show(Layer.Now, 1); }, Cover: t))], true);

    private Page SettingsPage() => new(Tr("设置", "Settings"),
    [
        new(Tr("随机播放", "Shuffle"), () => { Model.Shuffle = !Model.Shuffle; List.InvalidateVisual(); }, Value: () => Model.Shuffle ? Tr("开", "On") : Tr("关", "Off")),
        new(Tr("重复", "Repeat"), () => { Model.CycleRepeatCommand.Execute(null); List.InvalidateVisual(); }, Value: () => Model.Repeat switch { RepeatMode.All => Tr("全部", "All"), RepeatMode.One => Tr("一首", "One"), _ => Tr("关", "Off") }),
        new(Tr("滴答声", "Clicker"), () => { Wheel.Clicks = Model.Settings.WheelClicks = !Wheel.Clicks; List.InvalidateVisual(); }, Value: () => Wheel.Clicks ? Tr("开", "On") : Tr("关", "Off")),
        new(Tr("歌词读音", "Pronunciation"), () => { Model.ShowReading = !Model.ShowReading; List.InvalidateVisual(); }, Value: () => Model.ShowReading ? Tr("开", "On") : Tr("关", "Off")),
        new(Tr("歌词翻译", "Translation"), () => { Model.ShowTranslation = !Model.ShowTranslation; List.InvalidateVisual(); }, Value: () => Model.ShowTranslation ? Tr("开", "On") : Tr("关", "Off")),
        new(Tr("唱歌", "Sing"), () => { Model.SingEnabled = !Model.SingEnabled; List.InvalidateVisual(); }, Value: () => Model.SingEnabled ? Tr("开", "On") : Tr("关", "Off")),
        new(Tr("人声音量", "Vocals"), () => { Model.VocalLevel = Model.VocalLevel > 0.95f ? 0 : (MathF.Round(Model.VocalLevel * 5) + 1) / 5; List.InvalidateVisual(); }, Value: () => Model.VocalLevelText),
        new("Selfie Sing", () => SelfieSingWindow.Open(Model, this)),
        new(Tr("片段循环 (A-B)", "Repeat A-B"), () => LoopMenu().IsOpen = true, Value: () => Model.LoopText),
        new(Tr("书签", "Bookmarks"), () => new Dialogs.BookmarksDialog(Model) { Owner = this }.ShowDialog(), true),
        new(Tr("大小", "Size"), () => { SetScale(Model.Settings.IpodScale >= 1.4 ? 0.8 : Model.Settings.IpodScale + 0.2); List.InvalidateVisual(); }, Value: () => $"{Model.Settings.IpodScale:0%}"),
        new(Tr("皮肤", "Skin"), () => Push(new Page(Tr("皮肤", "Skin"), [.. Model.AllSkins.Select(s => new IpodEntry(s.Name, () => Dispatcher.BeginInvoke(() => Model.Skin = s.Id)))], true)), true),
        new(Tr("声音与更多…", "Sound and More…"), ShowSettings),
        new(Tr("关闭播放器", "Close Player"), Close),
    ], true);

    private void Push(Page page) { _pages.Push(page); Show(Layer.Menu, 1); }

    private void OpenAlbum(GroupItem g)
    {
        FlowBackTitle.Text = g.Title;
        FlowBackArtist.Text = g.Subtitle;
        FlowBackList.Show([.. g.Tracks.Select((t, i) => new IpodEntry(t.DisplayTitle, () => { Model.Player.PlayAll(g.Tracks, i); Flow.ResetFlipImmediate(); Show(Layer.Now, 1); }, Cover: t, Value: () => t.DurationText))], 0);
        Dispatcher.BeginInvoke(() => Flow.FlipOpen(), DispatcherPriority.Loaded);
    }

    private void OnFlowBackListClick(object sender, MouseButtonEventArgs e)
    {
        var row = FlowBackList.RowAt(e.GetPosition(FlowBackList).Y);
        if (row < 0 || row >= FlowBackList.Entries.Count) return;
        FlowBackList.MoveTo(row);
        FlowBackList.Entries[row].Go();
        e.Handled = true;
    }

    // ---- screen --------------------------------------------------------------------------------

    /// <param name="from">1 slides in from the right (deeper), -1 from the left (back), 0 appears at once.</param>
    private void Show(Layer layer, int from)
    {
        (_layer, _scrubbing) = (layer, false);
        MenuLayer.Visibility = layer == Layer.Menu ? Visibility.Visible : Visibility.Collapsed;
        NowLayer.Visibility = layer == Layer.Now ? Visibility.Visible : Visibility.Collapsed;
        FlowLayer.Visibility = layer == Layer.Flow ? Visibility.Visible : Visibility.Collapsed;
        WordsLayer.Visibility = layer == Layer.Words ? Visibility.Visible : Visibility.Collapsed;
        VizLayer.Visibility = layer == Layer.Viz ? Visibility.Visible : Visibility.Collapsed;
        Status.Visibility = layer is Layer.Flow or Layer.Viz ? Visibility.Collapsed : Visibility.Visible;
        if (layer == Layer.Viz && VizLayer.Content is null) VizLayer.Content = new VizView();
        if (layer == Layer.Menu)
        {
            var page = _pages.Peek();
            SideColumn.Width = new GridLength(page.Wide ? 0 : 142);
            Edge.Visibility = page.Wide ? Visibility.Collapsed : Visibility.Visible;
            List.Show(page.Entries, page.Index);
            Caption.Text = page.Title;
            ShowSide();
        }
        else Caption.Text = layer == Layer.Now ? Tr("正在播放", "Now Playing") : Model.Current?.DisplayTitle ?? Tr("歌词", "Lyrics");
        if (layer == Layer.Flow)
        {
            var albums = Flow.Items;
            var idx = Model.Current is { } now ? albums.ToList().FindIndex(a => a.Tracks.Any(t => t.Id == now.Id)) : -1;
            if (idx >= 0) Flow.JumpTo(idx);
            Flow.ResetFlipImmediate();
            FlowCaption.Opacity = 1;
            CaptionFlow();
        }
        UpdateBar();
        if (from == 0) return;
        var target = layer switch { Layer.Menu => (FrameworkElement)List, Layer.Now => NowLayer, Layer.Flow => FlowLayer, Layer.Words => WordsLayer, _ => VizLayer };
        var slide = new TranslateTransform();
        target.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from * Screen.Width, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase() });
    }

    private void ShowSide() => Drift.Track = (List.Index < List.Entries.Count ? List.Entries[List.Index].Cover : null) ?? Model.Current ?? Model.AllTracks.FirstOrDefault();

    /// <summary>The picture beside the menu wanders slowly.</summary>
    private void StartDrift()
    {
        var zoom = new ScaleTransform();
        var move = new TranslateTransform();
        Drift.RenderTransform = new TransformGroup { Children = { zoom, move } };
        Timeline Wander(double a, double b, double seconds) => new DoubleAnimation(a, b, TimeSpan.FromSeconds(seconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, (AnimationTimeline)Wander(1.05, 1.4, 17));
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, (AnimationTimeline)Wander(1.05, 1.4, 17));
        move.BeginAnimation(TranslateTransform.XProperty, (AnimationTimeline)Wander(-22, 22, 13));
    }

    private void CaptionFlow() => (FlowTitle.Text, FlowArtist.Text) = (Flow.Selected?.Title ?? "", Flow.Selected?.Subtitle ?? "");

    private void OnModel(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Progress) when _layer == Layer.Now: UpdateBar(); break;
            case nameof(MainViewModel.IsPlaying): UpdateBar(); break;
            case nameof(MainViewModel.Current): if (_layer == Layer.Menu) ShowSide(); if (_layer == Layer.Words) Caption.Text = Model.Current?.DisplayTitle; UpdateBar(); break;
            case nameof(MainViewModel.AllTracks): Flow.Items = Model.GroupsOf(Section.Albums, Model.AllTracks); break;
        }
    }

    private void UpdateBar()
    {
        PlayMark.Data = (Geometry)FindResource(Model.IsPlaying ? "I.Play" : "I.Pause");
        PlayMark.Visibility = Model.HasTrack ? Visibility.Visible : Visibility.Collapsed;
        if (_layer != Layer.Now) return;
        var queue = Model.Queue;
        var at = Model.CurrentEntry is { } c ? queue.IndexOf(c) + 1 : 0;
        Counter.Text = queue.Count > 0 ? Tr($"第 {at} 首，共 {queue.Count} 首", $"{at} of {queue.Count}") : "";
        var volume = _volumeShown.IsEnabled;
        var share = volume ? Model.Volume : Model.Progress;
        var width = Screen.Width - 26;
        Fill.Width = Math.Max(0, width * share);
        Fill.Visibility = _scrubbing ? Visibility.Collapsed : Visibility.Visible;
        Diamond.Visibility = _scrubbing ? Visibility.Visible : Visibility.Collapsed;
        Diamond.Margin = new Thickness(Math.Max(0, width * share - 6), 0, 0, 0);
        (LeftText.Text, RightText.Text) = volume ? (Tr("音量", "Volume"), $"{Model.Volume:0%}") : (Model.PositionText, Model.RemainingText);
    }

    private void UpdateBattery()
    {
        // Desktop PCs report no battery and always show a full one.
        var power = System.Windows.Forms.SystemInformation.PowerStatus;
        Charge.Width = 16 * Math.Clamp(power.BatteryLifePercent, 0.08, 1);
    }

    // ---- wheel ---------------------------------------------------------------------------------

    private void OnTurned(int steps)
    {
        switch (_layer)
        {
            case Layer.Menu:
                List.MoveTo(List.Index + steps);
                _pages.Peek().Index = List.Index;
                if (!_pages.Peek().Wide) ShowSide();
                if (List.Index < List.Entries.Count && List.Entries[List.Index] is { Leads: false, Cover: { } song }) Model.Player.SetCursor(song);
                break;
            case Layer.Flow:
                if (Flow.IsFlipped) FlowBackList.MoveTo(FlowBackList.Index + steps);
                else Flow.Index += steps;
                break;
            case Layer.Now when _scrubbing:
                Model.BeginSeek();
                Model.Progress += steps * 0.01;
                Model.EndSeek();
                break;
            default:
                Model.Volume = Math.Clamp(Model.Volume + steps * 0.02, 0, 1);
                _volumeShown.Stop();
                _volumeShown.Start();
                UpdateBar();
                break;
        }
    }

    private void OnPressed(Pressed key)
    {
        switch (key)
        {
            case Pressed.PlayPause: Model.PlayPauseCommand.Execute(null); break;
            case Pressed.Next when _layer == Layer.Viz: Model.NextVizCommand.Execute(null); break;
            case Pressed.Previous when _layer == Layer.Viz: Model.PreviousVizCommand.Execute(null); break;
            case Pressed.Next: Model.NextCommand.Execute(null); break;
            case Pressed.Previous: Model.PreviousCommand.Execute(null); break;
            case Pressed.Menu:
                if (_layer == Layer.Flow && Flow.IsFlipped) { Flow.FlipClose(); break; }
                if (_layer == Layer.Menu && _pages.Count > 1) _pages.Pop();
                else if (_layer == Layer.Menu) break;
                Show(Layer.Menu, -1);
                break;
            case Pressed.Centre: OnCentre(); break;
        }
    }

    private void OnCentre()
    {
        switch (_layer)
        {
            case Layer.Menu when List.Entries.Count > 0: List.Entries[List.Index].Go(); break;
            case Layer.Flow when Flow.IsFlipped && FlowBackList.Entries.Count > 0: FlowBackList.Entries[FlowBackList.Index].Go(); break;
            case Layer.Flow when !Flow.IsFlippingOrFlipped && Flow.Selected is { } album: OpenAlbum(album); break;
            // Like the original: each press shows the next side of what is playing.
            case Layer.Now when !_scrubbing: _scrubbing = true; UpdateBar(); break;
            case Layer.Now: Show(Layer.Words, 0); break;
            case Layer.Words: Show(Layer.Viz, 0); break;
            case Layer.Viz: Show(Layer.Now, 0); break;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Up: OnTurned(-1); break;
            case Key.Down: OnTurned(1); break;
            case Key.PageUp: OnTurned(-8); break;
            case Key.PageDown: OnTurned(8); break;
            case Key.Enter: OnCentre(); break;
            case Key.Escape or Key.Back: OnPressed(Pressed.Menu); break;
            default: e.Handled = false; base.OnPreviewKeyDown(e); break;
        }
    }

    // ---- window --------------------------------------------------------------------------------

    private void OnListClick(object sender, MouseButtonEventArgs e)
    {
        var row = List.RowAt(e.GetPosition(List).Y);
        if (row < 0) return;
        List.MoveTo(row);
        _pages.Peek().Index = row;
        OnCentre();
        e.Handled = true;
    }

    private void OnDrag(object sender, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (Keyboard.Modifiers == ModifierKeys.Control) SetScale(Model.Settings.IpodScale + (e.Delta > 0 ? 0.1 : -0.1));
        else OnTurned(e.Delta > 0 ? -1 : 1);
        e.Handled = true;
    }

    private void SetScale(double scale)
    {
        Model.Settings.IpodScale = Math.Clamp(Math.Round(scale, 1), 0.6, 2);
        Device.LayoutTransform = new ScaleTransform(Model.Settings.IpodScale, Model.Settings.IpodScale);
    }

#if DEBUG
    /// <summary>For taking pictures: comma-separated wheel actions, for example "+2,c,menu".</summary>
    public void Pose(string actions)
    {
        foreach (var a in actions.Split(','))
            if (a == "c") OnCentre();
            else if (a == "menu") OnPressed(Pressed.Menu);
            else OnTurned(int.Parse(a));
    }
#endif
}
