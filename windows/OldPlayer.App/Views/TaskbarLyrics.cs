using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.App.Views;

/// <summary>
/// The line being sung, in a free part of the taskbar. Windows 11 lets nobody into the taskbar itself, so this is a window that lies
/// on top of it. The mouse goes straight through.
/// </summary>
public sealed class TaskbarLyrics : Window
{
    private static TaskbarLyrics? _open;
    private readonly Face _face;
    private readonly MainViewModel _model;
    private readonly DispatcherTimer _watch;
    private bool _shown = true;

    /// <summary>Opens, closes or restyles the window to match the settings.</summary>
    public static void Update(MainViewModel model)
    {
        if (!model.Settings.TaskbarLyrics) { _open?.Close(); _open = null; return; }
        if (_open is null) { _open = new TaskbarLyrics(model); _open.Show(); }
        _open.Place();
        _open._face.Restyle();
    }

    private TaskbarLyrics(MainViewModel model)
    {
        _model = model;
        (WindowStyle, AllowsTransparency, Background, Topmost, ShowInTaskbar, ShowActivated, ResizeMode, Focusable) =
            (WindowStyle.None, true, Brushes.Transparent, true, false, false, ResizeMode.NoResize, false);
        (Width, Height) = (10, 10);
        Title = Tr("任务栏歌词", "Taskbar lyrics");
        Content = _face = new Face(model);
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            const int exStyle = -20, transparent = 0x20, toolWindow = 0x80, noActivate = 0x08000000;
            SetWindowLongPtr(handle, exStyle, GetWindowLongPtr(handle, exStyle) | transparent | toolWindow | noActivate);
        };
        // The taskbar comes to the front whenever it is clicked, moves with settings, and gives way to full-screen programs.
        _watch = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => Place(), Dispatcher);
        Closed += (_, _) => { _watch.Stop(); _face.Stop(); };
    }

    private void Place()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0) return;
        var bar = FindWindow("Shell_TrayWnd", null);
        var good = bar != 0 && IsWindowVisible(bar) && GetWindowRect(bar, out var r) && !FullScreen();
        var area = good && GetWindowRect(bar, out var b) ? b : default;
        // Standing upright or slid away there is no room.
        good = good && area.Right - area.Left > area.Bottom - area.Top && area.Bottom - area.Top > 20 && Shows(area);
        if (good != _shown) { _shown = good; _face.Visibility = good ? Visibility.Visible : Visibility.Collapsed; }
        if (!good) return;
        var scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var tray = FindWindowEx(bar, 0, "TrayNotifyWnd", null);
        var end = tray != 0 && GetWindowRect(tray, out var t) && t.Left > area.Left ? t.Left : area.Right;
        var width = (int)Math.Min(420 * scale, (end - area.Left) * 0.45);
        var left = _model.Settings.TaskbarLyricsRight ? end - width - (int)(8 * scale) : area.Left + (int)(12 * scale);
        const uint noActivate = 0x10, noOwnerOrder = 0x200;
        SetWindowPos(handle, -1, left, area.Top, width, area.Bottom - area.Top, noActivate | noOwnerOrder);
        _face.Side(_model.Settings.TaskbarLyricsRight, LightTaskbar());
    }

    /// <summary>A taskbar that hides itself leaves only a sliver on the screen.</summary>
    private static bool Shows(Rect32 r)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromRect(ref r, 2), ref info)) return true;
        return Math.Min(r.Bottom, info.Monitor.Bottom) - Math.Max(r.Top, info.Monitor.Top) > (r.Bottom - r.Top) * 0.8;
    }

    /// <summary>A game, a film or a presentation has the screen for itself.</summary>
    private static bool FullScreen() => SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4;

    private static bool LightTaskbar() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1;

    [StructLayout(LayoutKind.Sequential)] private struct Rect32 { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect32 Monitor, Work; public uint Flags; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowW")] private static extern nint FindWindow(string kind, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")] private static extern nint FindWindowEx(nint parent, nint after, string kind, string? title);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect32 rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromRect(ref Rect32 rect, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);

    private sealed class Face : FrameworkElement
    {
        private readonly MainViewModel _model;
        private (LyricDocument? Doc, int Index) _now = (null, -2);
        private string _first = "", _second = "";
        private bool _right, _light;

        public Face(MainViewModel model)
        {
            _model = model;
            CompositionTarget.Rendering += OnFrame;
        }

        public void Stop() => CompositionTarget.Rendering -= OnFrame;
        public void Restyle() { _now = (null, -2); InvalidateVisual(); }
        public void Side(bool right, bool light) { if ((right, light) != (_right, _light)) { (_right, _light) = (right, light); InvalidateVisual(); } }

        private void OnFrame(object? sender, EventArgs e)
        {
            if (!IsVisible) return;
            var doc = _model.Lyrics;
            var index = doc.Synced ? doc.IndexAt(_model.LyricMs) : -1;
            if (!ReferenceEquals(doc, _now.Doc) || index != _now.Index)
            {
                _now = (doc, index);
                var line = index >= 0 ? doc.Lines[index] : null;
                _first = line?.Text ?? (_model.Current is { } t ? $"{t.DisplayTitle} - {t.DisplayArtist}" : "");
                _second = line is null ? "" : _model.LyricLook.Under(line) ?? "";
                InvalidateVisual();
            }
            else if (_model.IsPlaying && index >= 0 && _model.LightsWords(doc.Lines[index])) InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_first.Length == 0 || ActualHeight < 10) return;
            var ink = _light ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Colors.White;
            var font = _model.LyricLook.Font is { Length: > 0 } own ? own + ", Segoe UI, Microsoft YaHei UI" : "Segoe UI, Microsoft YaHei UI";
            FormattedText Text(string s, double size, FontWeight weight, double alpha) => new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily(font), FontStyles.Normal, weight, FontStretches.Normal), size, new SolidColorBrush(ink) { Opacity = alpha }, VisualTreeHelper.GetDpi(this).PixelsPerDip)
            { MaxTextWidth = ActualWidth, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };

            var (doc, index) = _now;
            var line = index >= 0 ? doc!.Lines[index] : null;
            var progress = line is null || !_model.LightsWords(line) ? 1 : line.KaraokeProgress(_model.LyricMs);
            var size = Math.Min(15, ActualHeight * (_second.Length > 0 ? 0.33 : 0.38));
            FormattedText dim = Text(_first, size, FontWeights.SemiBold, 0.55), lit = Text(_first, size, FontWeights.SemiBold, 1);
            var under = _second.Length > 0 ? Text(_second, size * 0.8, FontWeights.Normal, 0.75) : null;
            var y = (ActualHeight - dim.Height - (under?.Height ?? 0)) / 2;
            double X(FormattedText t) => _right ? ActualWidth - t.Width : 0;
            if (progress < 1) dc.DrawText(dim, new Point(X(dim), y));
            dc.PushClip(new RectangleGeometry(new Rect(X(lit), 0, Math.Max(0, lit.Width * progress), ActualHeight)));
            dc.DrawText(lit, new Point(X(lit), y));
            dc.Pop();
            if (under != null) dc.DrawText(under, new Point(X(under), y + dim.Height));
        }
    }
}
