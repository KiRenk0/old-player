using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OldPlayer.App.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.App.Views;
using OldPlayer.Core;

namespace OldPlayer.App.Dialogs;

/// <summary>Keyboard-driven quick command palette (Ctrl+Shift+P).</summary>
public sealed class CommandPaletteDialog : DialogWindow
{
    private readonly MainViewModel _model;
    private readonly Window? _owner;
    private readonly TextBox _input;
    private readonly ListBox _list;
    private readonly List<(CommandEntry Entry, Action Run)> _commands;
    private List<(CommandEntry Entry, Action Run)> _shown = [];

    public CommandPaletteDialog(MainViewModel model, Window? owner)
    {
        _model = model;
        _owner = owner;
        Owner = owner;
        Title = Tr("命令面板", "Command Palette");
        Width = 520;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _commands = BuildCommands();

        var root = new DockPanel { Margin = new Thickness(12) };
        _input = new TextBox
        {
            FontSize = 14, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 8),
            Style = TryFindResource("FieldBox") as Style,
        };
        System.Windows.Automation.AutomationProperties.SetName(_input, Tr("搜索命令", "Search commands"));
        DockPanel.SetDock(_input, Dock.Top);
        root.Children.Add(_input);

        var hint = new TextBlock
        {
            Text = Tr("↑↓ 选择 · Enter 执行 · Esc 关闭", "↑↓ Select · Enter Run · Esc Close"),
            FontSize = 11, Margin = new Thickness(2, 6, 0, 0),
            Foreground = TryFindResource("Pane.Dim") as Brush,
        };
        DockPanel.SetDock(hint, Dock.Bottom);
        root.Children.Add(hint);

        _list = new ListBox
        {
            Style = TryFindResource("PlainList") as Style,
            ItemContainerStyle = TryFindResource("GlassRow") as Style,
        };
        _list.MouseDoubleClick += (_, _) => ExecuteSelected();
        root.Children.Add(_list);
        Content = root;

        _input.TextChanged += (_, _) => Refresh();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Enter) { ExecuteSelected(); e.Handled = true; }
            else if (e.Key == Key.Down && _list.Items.Count > 0)
            {
                _list.SelectedIndex = Math.Min(_list.Items.Count - 1, _list.SelectedIndex + 1);
                _list.ScrollIntoView(_list.SelectedItem);
                e.Handled = true;
            }
            else if (e.Key == Key.Up && _list.Items.Count > 0)
            {
                _list.SelectedIndex = Math.Max(0, _list.SelectedIndex - 1);
                _list.ScrollIntoView(_list.SelectedItem);
                e.Handled = true;
            }
        };
        Loaded += (_, _) => _input.Focus();
        Refresh();
    }

    private void Refresh()
    {
        var ranked = CommandSearch.Rank(_commands.Select(c => c.Entry).ToList(), _input.Text);
        var map = _commands.ToDictionary(c => c.Entry.Id, c => c);
        _shown = ranked.Select(e => map[e.Id]).ToList();
        _list.Items.Clear();
        foreach (var (e, _) in _shown)
        {
            var row = new DockPanel { Margin = new Thickness(4, 3, 4, 3) };
            if (!string.IsNullOrEmpty(e.Shortcut))
            {
                var sc = new TextBlock { Text = e.Shortcut, FontSize = 11, Foreground = TryFindResource("Pane.Dim") as Brush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                DockPanel.SetDock(sc, Dock.Right);
                row.Children.Add(sc);
            }
            var cat = new TextBlock { Text = Tr(e.CategoryZh, e.CategoryEn), FontSize = 11, Foreground = TryFindResource("Pane.Dim") as Brush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(cat, Dock.Right);
            row.Children.Add(cat);
            row.Children.Add(new TextBlock { Text = Tr(e.TitleZh, e.TitleEn), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            _list.Items.Add(row);
        }
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }

    private void ExecuteSelected()
    {
        var idx = _list.SelectedIndex;
        if (idx < 0 || idx >= _shown.Count) return;
        var run = _shown[idx].Run;
        Close();
        Dispatcher.BeginInvoke(run);
    }

    private List<(CommandEntry, Action)> BuildCommands()
    {
        var list = new List<(CommandEntry, Action)>();
        void Add(string id, string zh, string en, string cz, string ce, Action run, string kw = "", string sc = "") =>
            list.Add((new CommandEntry(id, zh, en, cz, ce, kw, sc), run));

        Add("play", "播放 / 暂停", "Play / Pause", "播放", "Playback", () => _model.PlayPauseCommand.Execute(null), "toggle resume", "Space");
        Add("next", "下一首", "Next Song", "播放", "Playback", () => _model.NextCommand.Execute(null), "skip", "Ctrl+Right");
        Add("prev", "上一首", "Previous Song", "播放", "Playback", () => _model.PreviousCommand.Execute(null), "back", "Ctrl+Left");
        Add("stop", "停止播放", "Stop Playback", "播放", "Playback", () => _model.StopCommand.Execute(null));
        Add("mute", "静音 / 取消静音", "Toggle Mute", "播放", "Playback", () => _model.ToggleMuteCommand.Execute(null));
        Add("sing", "切换唱歌（人声分离）", "Toggle Sing (Vocal Separation)", "歌词", "Lyrics", () => _model.ToggleSingCommand.Execute(null), "karaoke vocal", "Ctrl+K");
        Add("selfie", "打开 Selfie Sing", "Open Selfie Sing", "歌词", "Lyrics", () => SelfieSingWindow.Open(_model, _owner), "camera record", "Ctrl+Shift+K");
        Add("mini", "迷你模式", "Toggle Mini Mode", "窗口", "Window", App.ToggleMiniMode, "float", "Ctrl+M");
        Add("full", "全屏可视化", "Full-Screen Visualisation", "可视化", "Visuals", () => FullScreenViz.Show(_model), "viz", "F11");

        Add("page-now", "切换到：正在播放", "Go to Now Playing", "页面", "View", () => _model.Page = "now");
        Add("page-lib", "切换到：媒体库", "Go to Library", "页面", "View", () => _model.Page = "library");
        Add("page-lyr", "切换到：歌词", "Go to Lyrics", "页面", "View", () => _model.Page = "lyrics");

        Add("wf", "切换波形进度条", "Toggle Waveform Seek Bar", "外观", "Appearance", () => _model.SetWaveformSeek(!_model.WaveformSeek), "waveform progress");
        Add("meter-off", "关闭仪表", "Hide Meters", "仪表", "Meters", () => _model.SetMeterMode(MeterMode.Off), "meter");
        Add("meter-vu", "显示 VU 与峰值表", "Show VU & Peak Meters", "仪表", "Meters", () => _model.SetMeterMode(MeterMode.VuPeak), "vu peak db meter");
        Add("meter-spec", "显示频谱仪表", "Show Spectrum Meter", "仪表", "Meters", () => _model.SetMeterMode(MeterMode.Spectrum), "spectrum fft meter");
        Add("meter-gram", "显示声谱图", "Show Spectrogram", "仪表", "Meters", () => _model.SetMeterMode(MeterMode.Spectrogram), "spectrogram meter");
        Add("meter-all", "显示全部仪表", "Show All Meters", "仪表", "Meters", () => _model.SetMeterMode(MeterMode.All), "meter dashboard");

        Add("layout", "编辑 WMP 布局…", "Edit WMP Layout…", "外观", "Appearance", () => new WmpLayoutDialog(_model) { Owner = _owner }.ShowDialog(), "panel dock");
        Add("cover-col", "切换封面取色", "Toggle Cover Accent Colour", "外观", "Appearance", () => _model.UpdateLook(_model.Look with { CoverColor = !_model.Look.CoverColor }), "theme color");
        Add("dark", "切换深色模式", "Toggle Dark Mode", "外观", "Appearance", () => _model.UpdateLook(_model.Look with { DarkMode = !_model.Look.DarkMode }), "night theme");
        Add("immersive", "切换沉浸播放", "Toggle Immersive Mode", "外观", "Appearance", () => _model.ToggleImmersiveModeCommand.Execute(null), "zen focus", "Ctrl+Shift+I");
        Add("lowspec", "切换低配置模式", "Toggle Low-Spec Mode", "外观", "Appearance", () => _model.UpdateLook(_model.Look with { LowSpecMode = !_model.Look.LowSpecMode }), "performance light");
        Add("tb-player", "切换任务栏播放器", "Toggle Taskbar Player", "窗口", "Window", () => _model.SetTaskbarPlayer(!_model.TaskbarPlayerEnabled), "taskbar mini");
        Add("tb-lyrics", "切换任务栏歌词", "Toggle Taskbar Lyrics", "歌词", "Lyrics", () => _model.SetTaskbarLyrics(!_model.Settings.TaskbarLyrics), "taskbar");
        Add("dt-lyrics", "切换桌面歌词", "Toggle Desktop Lyrics", "歌词", "Lyrics", () => { _model.Settings.DesktopLyrics = !_model.Settings.DesktopLyrics; _model.Settings.Save(); DesktopLyrics.Update(_model); }, "floating");

        Add("loop-a", "片段循环：设为起点", "Loop A-B: Set Start", "播放", "Playback", _model.MarkLoopStart, "ab", "[");
        Add("loop-b", "片段循环：设为终点", "Loop A-B: Set End", "播放", "Playback", _model.MarkLoopEnd, "ab", "]");
        Add("loop-off", "片段循环：取消", "Loop A-B: Clear", "播放", "Playback", _model.ClearLoop, "ab", "\\");
        Add("bookmark", "添加书签", "Add Bookmark", "播放", "Playback", () => _model.AddBookmark(), "mark", "Ctrl+B");
        Add("bookmarks", "查看所有书签…", "All Bookmarks…", "播放", "Playback", () => new BookmarksDialog(_model) { Owner = _owner }.ShowDialog());

        Add("dup", "查找重复歌曲…", "Find Duplicate Songs…", "工具", "Tools", () => new DuplicatesDialog(_model) { Owner = _owner }.ShowDialog());
        Add("year", "听歌年报…", "Year in Music…", "工具", "Tools", () => new YearReportDialog(_model) { Owner = _owner }.ShowDialog());
        Add("cast", "投送到设备…", "Cast to Device…", "工具", "Tools", () => new CastDialog(_model) { Owner = _owner }.ShowDialog(), "dlna chromecast");
        Add("radio", "网络电台与播客…", "Radio & Podcasts…", "互联", "Connect", () => new RadioPodcastDialog(_model) { Owner = _owner }.ShowDialog(), "stream rss icy");
        Add("upnp", "浏览 UPnP 媒体库…", "Browse UPnP Servers…", "互联", "Connect", () => new UpnpBrowseDialog(_model) { Owner = _owner }.ShowDialog(), "dlna nas");
        Add("lan", "局域网遥控与共享…", "LAN Remote & Share…", "互联", "Connect", () => new LanRemoteDialog(_model) { Owner = _owner }.ShowDialog(), "remote web pair");
        Add("vst3", "VST3 插件管理…", "VST3 Plugins…", "音效", "Effects", () => new Vst3Dialog(_model) { Owner = _owner }.ShowDialog(), "vst plugin effect");
        Add("set-connect", "设置：互联与服务", "Settings: Connect", "设置", "Settings", () => new SettingsDialog { Owner = _owner, StartPage = 12 }.ShowDialog(), "listenbrainz discord upnp");
        Add("check", "检查全部文件…", "Check All Files…", "工具", "Tools", () => new CheckDialog(_model, _model.AllTracks) { Owner = _owner }.ShowDialog());
        Add("rules", "曲库显示规则…", "Library Rules…", "工具", "Tools", () => new LibraryRulesDialog(_model) { Owner = _owner }.ShowDialog());

        Add("set-sound", "设置：声音输出", "Settings: Sound Output", "设置", "Settings", () => new SettingsDialog { Owner = _owner, StartPage = 0 }.ShowDialog());
        Add("set-eq", "设置：均衡器", "Settings: Equaliser", "设置", "Settings", () => new SettingsDialog { Owner = _owner, StartPage = 1 }.ShowDialog());
        Add("set-fx", "设置：音效链", "Settings: Effects Chain", "设置", "Settings", () => new SettingsDialog { Owner = _owner, StartPage = 2 }.ShowDialog());
        Add("set-play", "设置：播放", "Settings: Playback", "设置", "Settings", () => new SettingsDialog { Owner = _owner, StartPage = 3 }.ShowDialog());
        Add("set-lyr", "设置：歌词", "Settings: Lyrics", "设置", "Settings", () => new SettingsDialog { Owner = _owner, StartPage = 4 }.ShowDialog());
        Add("set-app", "设置：外观与界面", "Settings: Appearance", "设置", "Settings", () => new SettingsDialog { Owner = _owner, StartPage = 11 }.ShowDialog(), "theme look meter layout");

        foreach (var s in _model.AllSkins)
        {
            var id = s.Id;
            Add($"skin-{id}", $"切换皮肤：{s.Name}", $"Switch Skin: {s.Name}", "皮肤", "Skins", () => Dispatcher.BeginInvoke(() => _model.Skin = id), "skin theme");
        }
        return list;
    }
}
