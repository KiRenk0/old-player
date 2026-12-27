using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.App.Views;

/// <summary>Current and next line floating above every window. Drag to move; when locked the mouse goes straight through.</summary>
public sealed class DesktopLyrics : Window
{
    private static DesktopLyrics? _open;
    private readonly Face _face;
    private readonly MainViewModel _model;

    /// <summary>Opens, closes or restyles the window to match the settings.</summary>
    public static void Update(MainViewModel model)
    {
        if (!model.Settings.DesktopLyrics) { _open?.Close(); _open = null; return; }
        if (_open is null) { _open = new DesktopLyrics(model); _open.Show(); }
        _open.Restyle();
    }

    private DesktopLyrics(MainViewModel model)
    {
        _model = model;
        (WindowStyle, AllowsTransparency, Background, Topmost, ShowInTaskbar, ShowActivated, ResizeMode) =
            (WindowStyle.None, true, Brushes.Transparent, true, false, false, ResizeMode.NoResize);
        Title = Tr("桌面歌词", "Desktop lyrics");
        Content = _face = new Face(model);
        Closed += (_, _) => _face.Stop();
        LocationChanged += (_, _) => { if (IsLoaded) model.Settings.DesktopLyricsPlace = [Left, Top]; };
        MouseLeftButtonDown += (_, _) => { if (!model.Settings.DesktopLyricsLocked) DragMove(); };
        MouseWheel += (_, e) =>
        {
            model.Settings.DesktopLyricsSize = Math.Clamp(model.Settings.DesktopLyricsSize + (e.Delta > 0 ? 2 : -2), 16, 80);
            Restyle();
        };
        SourceInitialized += (_, _) => Restyle();
    }

    private void Restyle()
    {
        var area = SystemParameters.WorkArea;
        var size = _model.Settings.DesktopLyricsSize;
        Width = Math.Min(area.Width * 0.9, 1100);
        Height = size * 3.2;
        if (_model.Settings.DesktopLyricsPlace is { Length: 2 } p && p[0] > SystemParameters.VirtualScreenLeft - Width / 2 && p[1] > SystemParameters.VirtualScreenTop - 20
            && p[0] < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 60 && p[1] < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 40)
            (Left, Top) = (p[0], p[1]);
        else (Left, Top) = (area.Left + (area.Width - Width) / 2, area.Bottom - Height - 30);
        _face.Restyle();
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0) return;
        const int exStyle = -20, transparent = 0x20, toolWindow = 0x80, noActivate = 0x08000000;
        var style = GetWindowLongPtr(handle, exStyle) | toolWindow | noActivate;
        style = _model.Settings.DesktopLyricsLocked ? style | transparent : style & ~(nint)transparent;
        SetWindowLongPtr(handle, exStyle, style);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);

    private sealed class Face : FrameworkElement
    {
        private static readonly Brush Fill = Gradient("#FFFFFF", "#BFD9F2"), Sung = Gradient("#FFF3B0", "#FF9A2E");
        private static readonly Pen Edge = Outline();
        private readonly MainViewModel _model;
        private (LyricDocument? Doc, int Index) _shown = (null, -2);
        private (bool, bool) _lines;
        private Geometry? _line, _next, _third;
        private FormattedText? _text;
        private Point _at;
        private bool _hover;

        public Face(MainViewModel model)
        {
            _model = model;
            Cursor = Cursors.SizeAll;
            CompositionTarget.Rendering += OnFrame;
            MouseEnter += (_, _) => { _hover = true; InvalidateVisual(); };
            MouseLeave += (_, _) => { _hover = false; InvalidateVisual(); };
        }

        public void Stop() => CompositionTarget.Rendering -= OnFrame;
        public void Restyle() { _shown = (null, -2); InvalidateVisual(); }

        private static Brush Gradient(string top, string bottom)
        {
            var b = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top), (Color)ColorConverter.ConvertFromString(bottom), 90);
            b.Freeze();
            return b;
        }

        private static Pen Outline()
        {
            var p = new Pen(new SolidColorBrush(Color.FromArgb(0xC0, 0x10, 0x18, 0x28)), 4) { LineJoin = PenLineJoin.Round };
            p.Freeze();
            return p;
        }

        private int NowMs => (int)_model.Player.Position.TotalMilliseconds + _model.LyricOffsetMs;

        private void OnFrame(object? sender, EventArgs e)
        {
            var doc = _model.Lyrics;
            var index = doc.Synced ? doc.IndexAt(NowMs) : -1;
            if (!ReferenceEquals(doc, _shown.Doc) || index != _shown.Index || _lines != (_model.ShowReading, _model.ShowTranslation))
            {
                _lines = (_model.ShowReading, _model.ShowTranslation);
                _shown = (doc, index);
                Lay(doc, index);
                InvalidateVisual();
            }
            else if (_model.IsPlaying && index >= 0 && ByWord(doc.Lines[index])) InvalidateVisual();
        }

        /// <summary>Words light up one by one when the lyrics time them, or while singing.</summary>
        private bool ByWord(LyricLine line) => line.HasWords || _model.SingEnabled;

        private void Lay(LyricDocument doc, int index)
        {
            _line = _next = _third = null;
            var size = _model.Settings.DesktopLyricsSize;
            string first, second = "", third = "";
            if (doc.Synced && doc.Lines.Count > 0)
            {
                first = index >= 0 ? doc.Lines[index].Text : _model.Current?.DisplayTitle ?? "";
                var under = index < 0 ? [] : new[] { _model.ShowReading ? doc.Lines[index].Reading?.Text : null, _model.ShowTranslation ? doc.Lines[index].Translation?.Split('\n')[0] : null }.Where(s => s is { Length: > 0 }).ToArray();
                second = under.Length > 0 ? under[0]! : index + 1 < doc.Lines.Count ? doc.Lines[index + 1].Text : "";
                if (under.Length > 1) third = under[1]!;
            }
            else first = _model.Current is { } track ? $"{track.DisplayTitle} - {track.DisplayArtist}" : "Old Player";

            FormattedText Text(string s, double wanted)
            {
                var text = Make(s, wanted);
                return text.Width > ActualWidth - 24 ? Make(s, wanted * (ActualWidth - 24) / text.Width) : text; // shrink rather than wrap
            }
            FormattedText Make(string s, double em) => new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily((_model.LyricLook.Font.Length > 0 ? _model.LyricLook.Font + ", " : "") + "Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), em, Fill, VisualTreeHelper.GetDpi(this).PixelsPerDip);

            _text = Text(first, size);
            _at = new Point((ActualWidth - _text.Width) / 2, size * 0.2);
            _line = _text.BuildGeometry(_at);
            if (second.Length == 0) return;
            var below = Text(second, size * 0.62);
            _next = below.BuildGeometry(new Point((ActualWidth - below.Width) / 2, size * (third.Length > 0 ? 1.6 : 1.85)));
            if (third.Length == 0) return;
            var last = Text(third, size * 0.5);
            _third = last.BuildGeometry(new Point((ActualWidth - last.Width) / 2, size * 2.4));
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info) { base.OnRenderSizeChanged(info); Restyle(); }

        protected override void OnRender(DrawingContext dc)
        {
            // Almost invisible, but enough for the pointer to catch between the letters.
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(_hover ? 0x60 : _model.Settings.DesktopLyricsLocked ? 0 : 1), 0, 0, 0)), null, new Rect(RenderSize), 8, 8);
            if (_line is null || _text is null) return;
            dc.DrawGeometry(null, Edge, _line);
            var (doc, index) = _shown;
            var progress = index < 0 ? 0 : ByWord(doc!.Lines[index]) ? doc.Lines[index].KaraokeProgress(NowMs) : 1;
            if (progress < 1) dc.DrawGeometry(Fill, null, _line);
            if (progress > 0)
            {
                var done = progress * doc!.Lines[index].Text.Length;
                var whole = Math.Min((int)done, _text.Text.Length);
                double RightEdge(int n) => n <= 0 ? _at.X : _text.BuildHighlightGeometry(_at, 0, n)?.Bounds.Right ?? _at.X;
                var x = whole >= _text.Text.Length ? ActualWidth : RightEdge(whole) + (RightEdge(whole + 1) - RightEdge(whole)) * (done - whole);
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, Math.Max(0, x), ActualHeight)));
                dc.DrawGeometry(Sung, null, _line);
                dc.Pop();
            }
            if (_next is null) return;
            dc.DrawGeometry(null, Edge, _next);
            dc.DrawGeometry(Fill, null, _next);
            if (_third is null) return;
            dc.DrawGeometry(null, Edge, _third);
            dc.DrawGeometry(Fill, null, _third);
        }
    }
}
