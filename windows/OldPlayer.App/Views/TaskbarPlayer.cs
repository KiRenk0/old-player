using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using OldPlayer.App.Controls;
using OldPlayer.App.ViewModels;

namespace OldPlayer.App.Views;

/// <summary>
/// Compact interactive player bar resting on the Windows taskbar (no focus steal, steps aside when TaskbarLyrics is on).
/// </summary>
public sealed class TaskbarPlayer : Window
{
    private static TaskbarPlayer? _open;
    private readonly MainViewModel _model;
    private readonly DispatcherTimer _watch;
    private readonly TextBlock _title, _artist;
    private readonly Border _progressFill;
    private readonly System.Windows.Shapes.Path _playGlyph;
    private readonly Border _shell;
    private bool _shown = true;

    public static void Update(MainViewModel model)
    {
        if (!model.Settings.TaskbarPlayer) { _open?.Close(); _open = null; return; }
        if (_open is null) { _open = new TaskbarPlayer(model); _open.Show(); }
        _open.Place();
        _open.Sync();
    }

    private TaskbarPlayer(MainViewModel model)
    {
        _model = model;
        (WindowStyle, AllowsTransparency, Background, Topmost, ShowInTaskbar, ShowActivated, ResizeMode, Focusable) =
            (WindowStyle.None, true, Brushes.Transparent, true, false, false, ResizeMode.NoResize, false);
        (Width, Height) = (260, 40);
        Title = Tr("任务栏播放器", "Taskbar player");

        _title = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        _artist = new TextBlock { FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.78 };
        _progressFill = new Border { Height = 2, HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Color.FromRgb(0x36, 0xA8, 0xE0)) };
        _playGlyph = new System.Windows.Shapes.Path { Data = (Geometry)Application.Current.FindResource("I.Play"), Fill = Brushes.White, Stretch = Stretch.Uniform, Width = 10, Height = 10 };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
        buttons.Children.Add(Btn("I.Previous", Tr("上一首", "Previous"), () => _model.PreviousCommand.Execute(null)));
        var playBtn = new Button { Width = 24, Height = 24, Focusable = false, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand, Content = _playGlyph, ToolTip = Tr("播放 / 暂停", "Play / Pause") };
        playBtn.Click += (_, _) => _model.PlayPauseCommand.Execute(null);
        buttons.Children.Add(playBtn);
        buttons.Children.Add(Btn("I.Next", Tr("下一首", "Next"), () => _model.NextCommand.Execute(null)));

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 2, 0), Cursor = Cursors.Hand };
        text.Children.Add(_title);
        text.Children.Add(_artist);
        text.MouseLeftButtonUp += (_, _) => App.ShowShell();

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2) });
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(text);
        grid.Children.Add(row);
        Grid.SetRow(_progressFill, 1);
        grid.Children.Add(_progressFill);

        _shell = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 2, 4, 2), Child = grid };
        Content = _shell;

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            const int exStyle = -20, toolWindow = 0x80, noActivate = 0x08000000;
            SetWindowLongPtr(h, exStyle, GetWindowLongPtr(h, exStyle) | toolWindow | noActivate);
        };
        _model.PropertyChanged += OnModelChanged;
        _watch = new DispatcherTimer(TimeSpan.FromMilliseconds(450), DispatcherPriority.Background, (_, _) => Place(), Dispatcher);
        _watch.Start();
        Closed += (_, _) => { _watch.Stop(); _model.PropertyChanged -= OnModelChanged; };
    }

    private Button Btn(string iconKey, string tip, Action action)
    {
        var p = new System.Windows.Shapes.Path { Data = (Geometry)Application.Current.FindResource(iconKey), Fill = Brushes.White, Stretch = Stretch.Uniform, Width = 9, Height = 9 };
        var b = new Button { Width = 22, Height = 24, Focusable = false, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand, Content = p, ToolTip = tip };
        b.Click += (_, _) => action();
        return b;
    }

    private void OnModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(MainViewModel.Current) or nameof(MainViewModel.IsPlaying) or nameof(MainViewModel.Progress))
            Sync();
    }

    private void Sync()
    {
        var light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1;
        var ink = light ? new SolidColorBrush(Color.FromRgb(0x18, 0x1C, 0x22)) : Brushes.White;
        _shell.Background = new SolidColorBrush(light ? Color.FromArgb(0xC8, 0xF2, 0xF5, 0xFA) : Color.FromArgb(0xC8, 0x1C, 0x22, 0x2A));
        _title.Foreground = _artist.Foreground = ink;
        _playGlyph.Fill = ink;
        _playGlyph.Data = (Geometry)Application.Current.FindResource(_model.IsPlaying ? "I.Pause" : "I.Play");
        _title.Text = _model.Current?.DisplayTitle ?? "Old Player";
        _artist.Text = _model.Current?.DisplayArtist ?? Tr("未播放", "Idle");
        _progressFill.Width = Math.Max(0, (_shell.ActualWidth - 10) * Math.Clamp(_model.Progress, 0, 1));
    }

    private void Place()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == 0) return;
        var bar = FindWindow("Shell_TrayWnd", null);
        var ok = bar != 0 && IsWindowVisible(bar) && !FullScreen();
        var area = ok && GetWindowRect(bar, out var r) ? r : default;
        ok = ok && area.Right - area.Left > area.Bottom - area.Top && area.Bottom - area.Top > 20;
        if (ok != _shown) { _shown = ok; _shell.Visibility = ok ? Visibility.Visible : Visibility.Collapsed; }
        if (!ok || !GetWindowRect(bar, out var b)) return;
        var scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var tray = FindWindowEx(bar, 0, "TrayNotifyWnd", null);
        var end = tray != 0 && GetWindowRect(tray, out var t) && t.Left > b.Left ? t.Left : b.Right;
        var width = (int)Math.Min(268 * scale, (end - b.Left) * 0.35);
        var height = Math.Max(28, b.Bottom - b.Top - (int)(6 * scale));
        var offsetLyrics = _model.Settings.TaskbarLyrics && _model.Settings.TaskbarLyricsRight == _model.Settings.TaskbarPlayerRight ? (int)(300 * scale) : 0;
        var left = _model.Settings.TaskbarPlayerRight ? end - width - (int)(8 * scale) - offsetLyrics : b.Left + (int)(12 * scale) + offsetLyrics;
        SetWindowPos(h, -1, left, b.Top + (b.Bottom - b.Top - height) / 2, width, height, 0x0010 | 0x0200);
    }

    private static bool FullScreen() => SHQueryUserNotificationState(out var s) == 0 && s is 2 or 3 or 4;

    [StructLayout(LayoutKind.Sequential)] private struct Rect32 { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowW")] private static extern nint FindWindow(string kind, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")] private static extern nint FindWindowEx(nint parent, nint after, string kind, string? title);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect32 rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
