using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using Microsoft.Win32;
using OldPlayer.App.Controls;
using OldPlayer.App.Dialogs;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Audio;

namespace OldPlayer.App.Views;

/// <summary>What every skin's window does the same way: placement, keys, drops, menus, taskbar buttons, closing.</summary>
public class SkinWindow : Window
{
    private bool _closing;

    protected MainViewModel Model { get; } = App.Model!;
    /// <summary>Skins with the same name here share position and size.</summary>
    protected virtual string PlaceName => "wmp";

    public SkinWindow()
    {
        DataContext = Model;
        ShowActivated = App.TakesFocus;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        FontSize = 12.5;
        UseLayoutRounding = true;
        AllowDrop = true;
        Title = "Old Player";
        TaskbarItemInfo = TaskbarButtons();
        _ = new SkinOverlays(this, Model);
    }

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (!Model.Settings.WindowPlaces.TryGetValue(PlaceName, out var p) || p.Length != 5) return;
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (!screen.Contains(new Point(p[0] + 60, p[1] + 20))) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top) = (p[0], p[1]);
        if (SizeToContent != SizeToContent.Manual) return;
        (Width, Height) = (Math.Max(MinWidth, p[2]), Math.Max(MinHeight, p[3]));
        if (p[4] > 0) WindowState = WindowState.Maximized;
    }

    // ---- window buttons ------------------------------------------------------------------------

    protected void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    protected void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    protected void OnClose(object sender, RoutedEventArgs e) => Close();
    protected void OnFullScreen(object sender, RoutedEventArgs e) => FullScreenViz.Show(Model);
    protected void OnSettings(object sender, RoutedEventArgs e) => ShowSettings();

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        // A chromeless maximised window hangs over the screen edge by the width of its resize border.
        if (Content is FrameworkElement root && WindowChrome.GetWindowChrome(this) != null)
            root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : default;
    }

    private void SavePlace()
    {
        var r = RestoreBounds;
        if (r.IsEmpty) return;
        Model.Settings.WindowPlaces[PlaceName] = [r.Left, r.Top, r.Width, r.Height, WindowState == WindowState.Maximized ? 1 : 0];
    }

    /// <summary>Closes without treating it as the user quitting; used when another skin takes over.</summary>
    public void CloseForGood()
    {
        if (!_closing) SavePlace();
        _closing = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_closing) return;
        if (Model.Settings.CloseToTray) { e.Cancel = true; Hide(); return; }
        SavePlace();
        _closing = true;
        Dispatcher.BeginInvoke(App.Quit);
    }

    // ---- keys and drops ------------------------------------------------------------------------

    protected virtual void FocusSearch() { }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        if (e.Key == Key.F && ctrl) { FocusSearch(); e.Handled = true; return; }
        if (e.OriginalSource is TextBoxBase) return;
        var engine = Model.Player.Engine;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Space: Model.PlayPauseCommand.Execute(null); break;
            case Key.Right when ctrl: Model.NextCommand.Execute(null); break;
            case Key.Left when ctrl: Model.PreviousCommand.Execute(null); break;
            case Key.Right: if (engine.State != PlaybackState.Stopped) Model.Player.Seek(engine.Position + TimeSpan.FromSeconds(5)); break;
            case Key.Left: if (engine.State != PlaybackState.Stopped) Model.Player.Seek(TimeSpan.FromSeconds(Math.Max(0, engine.Position.TotalSeconds - 5))); break;
            case Key.OemPlus when ctrl: Model.Volume = Math.Min(1, Model.Volume + 0.05); break;
            case Key.OemMinus when ctrl: Model.Volume = Math.Max(0, Model.Volume - 0.05); break;
            case Key.O when ctrl: OpenFiles(); break;
            case Key.K when ctrl && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift): SelfieSingWindow.Open(Model, this); break;
            case Key.K when ctrl: Model.ToggleSingCommand.Execute(null); break;
            case Key.P when Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift): new CommandPaletteDialog(Model, this).ShowDialog(); break;
            case Key.I when Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift): Model.ToggleImmersiveModeCommand.Execute(null); break;
            case Key.M when ctrl: App.ToggleMiniMode(); break;
            case Key.B when ctrl: Model.AddBookmark(); break;
            case Key.OemOpenBrackets when Keyboard.Modifiers == ModifierKeys.None: Model.MarkLoopStart(); break;
            case Key.OemCloseBrackets when Keyboard.Modifiers == ModifierKeys.None: Model.MarkLoopEnd(); break;
            case Key.OemPipe when Keyboard.Modifiers == ModifierKeys.None: Model.ClearLoop(); break;
            case Key.F11: FullScreenViz.Show(Model); break;
            default: e.Handled = false; break;
        }
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override async void OnDrop(DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) await Model.OpenFilesAsync(files);
    }

    // ---- menus ---------------------------------------------------------------------------------

    private static void DropDown(ContextMenu menu, object sender)
    {
        menu.PlacementTarget = (UIElement)sender;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private static MenuItem Item(string text, Action action, bool on = false, string keys = "")
    {
        var item = new MenuItem { Header = text, IsChecked = on, InputGestureText = keys };
        item.Click += (_, _) => action();
        return item;
    }

    protected ContextMenu VizMenu()
    {
        var menu = new ContextMenu();
        foreach (var group in Model.AllViz.GroupBy(v => v.Group))
        {
            var items = group.ToList();
            if (items.Count == 1) { menu.Items.Add(Item(items[0].FullName, () => Choose(items[0]), items[0] == Model.CurrentViz)); continue; }
            var sub = new MenuItem { Header = group.Key, IsChecked = items.Contains(Model.CurrentViz) };
            foreach (var v in items) sub.Items.Add(Item(v.Name, () => Choose(v), v == Model.CurrentViz));
            menu.Items.Add(sub);
        }
        menu.Items.Add(new Separator());
        var quality = new MenuItem { Header = Tr("画质", "Quality") };
        quality.Items.Add(Item(Tr("高清", "High definition (HD)"), () => Model.VizLowRes = false, !Model.VizLowRes));
        quality.Items.Add(Item(Tr("低清（复古 / 省性能）", "Low definition (retro / light)"), () => Model.VizLowRes = true, Model.VizLowRes));
        menu.Items.Add(quality);
        menu.Items.Add(Item(Tr("全屏显示", "Full screen"), () => FullScreenViz.Show(Model), keys: "F11"));
        return menu;

        void Choose(Core.Visuals.VizPreset v) => (Model.CurrentViz, Model.Page) = (v, "now");
    }

    protected ContextMenu SkinMenu()
    {
        var menu = new ContextMenu();
        foreach (var s in Model.AllSkins) menu.Items.Add(Item(s.Name, () => Dispatcher.BeginInvoke(() => Model.Skin = s.Id), s.Id == Model.Skin));
        return menu;
    }

    protected ContextMenu SleepMenu()
    {
        var menu = new ContextMenu();
        var p = Model.Player;
        menu.Items.Add(Item(Tr("关闭", "Off"), () => Model.SetSleep(null, false), !p.HasSleepTimer));
        menu.Items.Add(Item(Tr("播完这首再停", "End of current song"), () => Model.SetSleep(null, true), p.SleepAfterTrack));
        menu.Items.Add(new Separator());
        foreach (var mins in new[] { 15, 30, 45, 60, 90 })
            menu.Items.Add(Item(Tr($"{mins} 分钟", $"{mins} min"), () => Model.SetSleep(TimeSpan.FromMinutes(mins))));
        return menu;
    }

    protected ContextMenu SpeedMenu()
    {
        var menu = new ContextMenu();
        var current = Model.Settings.Engine.PlaybackSpeed;
        foreach (var speed in new[] { 0.5, 0.75, 0.9, 1.0, 1.1, 1.25, 1.5, 1.75, 2.0 })
            menu.Items.Add(Item(speed == 1.0 ? Tr("1.0x（正常）", "1.0x (normal)") : $"{speed:0.##}x", () => Model.SetSpeed(speed), Math.Abs(current - speed) < 0.01));
        return menu;
    }

    protected ContextMenu PitchMenu()
    {
        var menu = new ContextMenu();
        var current = Model.Settings.Engine.PitchSemitones;
        for (var n = 6; n >= -6; n--)
        {
            var by = n;
            menu.Items.Add(Item(MainViewModel.PitchText(by), () => Model.SetPitch(by), Math.Abs(current - by) < 0.01));
        }
        return menu;
    }

    protected ContextMenu LoopMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item(Tr("从这里开始", "Start here"), Model.MarkLoopStart, keys: "["));
        menu.Items.Add(Item(Tr("到这里为止", "End here"), Model.MarkLoopEnd, keys: "]"));
        menu.Items.Add(Item(Tr("取消循环", "Stop repeating"), Model.ClearLoop, keys: "\\"));
        return menu;
    }

    protected ContextMenu BookmarkMenu()
    {
        var menu = new ContextMenu();
        var own = Model.Current is { Id: > 0 } t ? Model.Library.Bookmarks(t.Id) : null;
        var add = Item(Tr("在这里加书签", "Bookmark this place"), () => Model.AddBookmark(), keys: "Ctrl+B");
        add.IsEnabled = own != null;
        menu.Items.Add(add);
        if (own is { Count: > 0 }) menu.Items.Add(new Separator());
        foreach (var b in own?.OrderBy(b => b.PositionMs).Take(20) ?? [])
            menu.Items.Add(Item($"{Core.Library.Track.Format(TimeSpan.FromMilliseconds(b.PositionMs))}  {b.Name.Replace("_", "__")}".TrimEnd(), () => Model.OpenBookmark(b)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Tr("所有书签…", "All bookmarks…"), () => new BookmarksDialog(Model) { Owner = this }.ShowDialog()));
        return menu;
    }

    protected ContextMenu MainMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item(Tr("打开文件…", "Open files…"), OpenFiles, keys: "Ctrl+O"));
        menu.Items.Add(Item(Tr("打开文件夹…", "Open folder…"), OpenFolder));
        menu.Items.Add(Item(Tr("导入 M3U 播放列表…", "Import M3U playlist…"), ImportM3u));
        if (Core.Audio.CdDrive.Letters.Count > 0) menu.Items.Add(Item(Tr("音乐 CD…", "Music CD…"), () => new CdDialog(Model) { Owner = this }.ShowDialog()));
        menu.Items.Add(Item(Tr("检查全部文件…", "Check all files…"), () => new CheckDialog(Model, Model.AllTracks) { Owner = this }.ShowDialog()));
        menu.Items.Add(Item(Tr("查找重复歌曲…", "Find duplicate songs…"), () => new DuplicatesDialog(Model) { Owner = this }.ShowDialog()));
        menu.Items.Add(Item(Tr("听歌年报…", "Year in Music…"), () => new YearReportDialog(Model) { Owner = this }.ShowDialog()));
        menu.Items.Add(Item(Tr("投送到设备…", "Cast to device…"), () => new CastDialog(Model) { Owner = this }.ShowDialog()));
        menu.Items.Add(Item(Tr("网络电台与播客…", "Radio & Podcasts…"), () => new RadioPodcastDialog(Model) { Owner = this }.ShowDialog()));
        menu.Items.Add(Item(Tr("浏览 UPnP 媒体库…", "Browse UPnP servers…"), () => new UpnpBrowseDialog(Model) { Owner = this }.ShowDialog()));
        menu.Items.Add(Item(Tr("局域网遥控与共享…", "LAN Remote & Share…"), () => new LanRemoteDialog(Model) { Owner = this }.ShowDialog()));
        menu.Items.Add(Item(Model.SingEnabled ? Tr("关闭唱歌", "Turn Sing off") : Tr("唱歌（调低原唱人声）", "Sing (turn the vocals down)"), () => Model.ToggleSingCommand.Execute(null), keys: "Ctrl+K"));
        menu.Items.Add(Item("Selfie Sing…", () => SelfieSingWindow.Open(Model, this), keys: "Ctrl+Shift+K"));
        menu.Items.Add(Item(Tr("迷你模式", "Mini mode"), App.ToggleMiniMode, keys: "Ctrl+M"));
        menu.Items.Add(new Separator());
        var sleepLabel = Model.SleepText.Length > 0 ? Tr($"睡眠定时器（{Model.SleepText}）", $"Sleep timer ({Model.SleepText})") : Tr("睡眠定时器", "Sleep timer");
        var speedLabel = Math.Abs(Model.Settings.Engine.PlaybackSpeed - 1.0) < 0.01
            ? Tr("播放速度", "Playback speed")
            : Tr($"播放速度（{Model.Settings.Engine.PlaybackSpeed:0.##}x）", $"Playback speed ({Model.Settings.Engine.PlaybackSpeed:0.##}x)");
        var pitch = Model.Settings.Engine.PitchSemitones;
        var pitchLabel = pitch == 0 ? Tr("音高", "Pitch") : Tr($"音高（{pitch:+0.#;-0.#}）", $"Pitch ({pitch:+0.#;-0.#})");
        var loopLabel = Model.LoopText.Length == 0 ? Tr("片段循环 (A-B)", "Repeat a passage (A-B)") : Tr($"片段循环（{Model.LoopText}）", $"Repeat a passage ({Model.LoopText})");
        foreach (var (name, source) in new[] { (Tr("效果", "Effects"), VizMenu()), (Tr("皮肤", "Skin"), SkinMenu()), (speedLabel, SpeedMenu()), (pitchLabel, PitchMenu()), (loopLabel, LoopMenu()), (Tr("书签", "Bookmarks"), BookmarkMenu()), (sleepLabel, SleepMenu()), (Tr("歌词", "Lyrics"), LyricMenu.Build(this, Model)) })
        {
            var sub = new MenuItem { Header = name };
            foreach (var i in source.Items.Cast<object>().ToList()) { source.Items.Remove(i); sub.Items.Add(i); }
            menu.Items.Add(sub);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Tr("命令面板…", "Command Palette…"), () => new CommandPaletteDialog(Model, this).ShowDialog(), keys: "Ctrl+Shift+P"));
        var meters = new MenuItem { Header = Tr("仪表", "Meters") };
        foreach (var (mode, label) in new[]
        {
            (Core.MeterMode.Off, Tr("关闭", "Off")),
            (Core.MeterMode.VuPeak, Tr("VU 与峰值表", "VU & Peak")),
            (Core.MeterMode.Spectrum, Tr("频谱", "Spectrum")),
            (Core.MeterMode.Spectrogram, Tr("声谱图", "Spectrogram")),
            (Core.MeterMode.All, Tr("全部显示", "All meters")),
        }) meters.Items.Add(Item(label, () => Model.SetMeterMode(mode), Model.MeterMode == mode));
        meters.Items.Add(new Separator());
        meters.Items.Add(Item(Tr("波形进度条", "Waveform seek bar"), () => Model.SetWaveformSeek(!Model.WaveformSeek), Model.WaveformSeek));
        menu.Items.Add(meters);
        menu.Items.Add(Item(Tr("编辑 WMP 布局…", "Edit WMP layout…"), () => new WmpLayoutDialog(Model) { Owner = this }.ShowDialog()));
        menu.Items.Add(Item(Tr("沉浸播放", "Immersive mode"), () => Model.ToggleImmersiveModeCommand.Execute(null), Model.ImmersiveMode, "Ctrl+Shift+I"));
        menu.Items.Add(Item(Tr("任务栏播放器", "Taskbar player"), () => Model.SetTaskbarPlayer(!Model.TaskbarPlayerEnabled), Model.TaskbarPlayerEnabled));
        menu.Items.Add(Item(Tr("外观与界面…", "Appearance…"), () => new SettingsDialog { Owner = this, StartPage = 11 }.ShowDialog()));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Tr("设置…", "Settings…"), ShowSettings));
        menu.Items.Add(Item(Tr("退出", "Exit"), App.Quit));
        return menu;
    }

    private void ImportM3u()
    {
        var dialog = new OpenFileDialog { Title = Tr("导入 M3U 播放列表", "Import M3U playlist"), Filter = "M3U (*.m3u;*.m3u8)|*.m3u;*.m3u8" };
        if (dialog.ShowDialog(this) == true) Model.ImportM3u(dialog.FileName);
    }

    protected void OnVizMenu(object sender, RoutedEventArgs e) => DropDown(VizMenu(), sender);
    protected void OnSkinMenu(object sender, RoutedEventArgs e) => DropDown(SkinMenu(), sender);
    protected void OnMainMenu(object sender, RoutedEventArgs e) => DropDown(MainMenu(), sender);
    protected void OnBarMenu(object sender, MouseButtonEventArgs e) { MainMenu().IsOpen = true; e.Handled = true; }

    protected void ShowSettings() => new SettingsDialog { Owner = this }.ShowDialog();

    private async void OpenFiles()
    {
        var filter = string.Join(';', Core.Library.AudioFiles.Extensions.Select(x => "*" + x));
        var dialog = new OpenFileDialog { Multiselect = true, Filter = Tr($"音频文件|{filter}|所有文件|*.*", $"Audio files|{filter}|All files|*.*") };
        if (dialog.ShowDialog(this) == true) await Model.OpenFilesAsync(dialog.FileNames);
    }

    private async void OpenFolder()
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog(this) == true) await Model.OpenFilesAsync([dialog.FolderName]);
    }

    // ---- taskbar thumbnail buttons -------------------------------------------------------------

    private TaskbarItemInfo TaskbarButtons()
    {
        ImageSource Icon(string key)
        {
            var image = new DrawingImage(new DrawingGroup
            {
                Children =
                {
                    new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 24, 24))),
                    new GeometryDrawing(Brushes.White, null, (Geometry)FindResource(key)),
                },
            });
            image.Freeze();
            return image;
        }
        ThumbButtonInfo Button(string key, string text, ICommand command) => new() { ImageSource = Icon(key), Description = text, Command = command };
        ImageSource play = Icon("I.Play"), pause = Icon("I.Pause");
        var middle = Button("I.Play", Tr("播放 / 暂停", "Play / Pause"), Model.PlayPauseCommand);
        var info = new TaskbarItemInfo
        {
            ThumbButtonInfos = [Button("I.Previous", Tr("上一首", "Previous"), Model.PreviousCommand), middle, Button("I.Next", Tr("下一首", "Next"), Model.NextCommand)],
        };
        void Update(object? s, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is null or nameof(MainViewModel.IsPlaying) or nameof(MainViewModel.Progress) or nameof(MainViewModel.HasTrack))
            {
                middle.ImageSource = Model.IsPlaying ? pause : play;
                info.ProgressValue = Model.Progress;
                info.ProgressState = !Model.HasTrack || Model.Player.Engine.State == PlaybackState.Stopped
                    ? TaskbarItemProgressState.None
                    : Model.IsPlaying ? TaskbarItemProgressState.Normal : TaskbarItemProgressState.Paused;
            }
        }
        Update(null, new PropertyChangedEventArgs(null));
        Model.PropertyChanged += Update;
        Closed += (_, _) => Model.PropertyChanged -= Update;
        return info;
    }
}
