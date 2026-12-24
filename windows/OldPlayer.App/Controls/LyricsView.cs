using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.App.Controls;

/// <summary>Scrolling lyrics with word-by-word colouring. Click a line to jump there; the wheel browses freely for a while.</summary>
public sealed class LyricsView : FrameworkElement
{
    public static readonly DependencyProperty ActiveBrushProperty = Brush(nameof(ActiveBrush), Brushes.White);
    public static readonly DependencyProperty IdleBrushProperty = Brush(nameof(IdleBrush), Brushes.Gray);
    public static readonly DependencyProperty FontSizeProperty = DependencyProperty.Register(nameof(FontSize), typeof(double), typeof(LyricsView),
        new FrameworkPropertyMetadata(20.0, (d, _) => ((LyricsView)d).Invalidate()));
    public static readonly DependencyProperty FontFamilyProperty = DependencyProperty.Register(nameof(FontFamily), typeof(FontFamily),
        typeof(LyricsView), new FrameworkPropertyMetadata(new FontFamily("Segoe UI, Microsoft YaHei UI"), (d, _) => ((LyricsView)d).Invalidate()));

    private static DependencyProperty Brush(string name, Brush value) => DependencyProperty.Register(name, typeof(Brush), typeof(LyricsView),
        new FrameworkPropertyMetadata(value, (d, _) => ((LyricsView)d).Invalidate()));

    public Brush ActiveBrush { get => (Brush)GetValue(ActiveBrushProperty); set => SetValue(ActiveBrushProperty, value); }
    public Brush IdleBrush { get => (Brush)GetValue(IdleBrushProperty); set => SetValue(IdleBrushProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontFamily FontFamily { get => (FontFamily)GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    private sealed record Row(LyricLine Line, FormattedText Idle, FormattedText Active, FormattedText? Translation, double Top, double Height);

    private readonly List<Row> _rows = [];
    private LyricDocument? _document;
    private double _laidOutWidth, _scroll, _browse;
    private DateTime _browsingUntil;
    private TimeSpan _lastFrame;
    private int _current = -1;

    private MainViewModel? Model => DataContext as MainViewModel;

    public LyricsView()
    {
        ClipToBounds = true;
        Loaded += (_, _) => { CompositionTarget.Rendering -= OnFrame; CompositionTarget.Rendering += OnFrame; };
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnFrame;
    }

    private void Invalidate() { _laidOutWidth = 0; InvalidateVisual(); }

    private int NowMs => Model is { } m ? (int)m.Player.Engine.Position.TotalMilliseconds + m.Settings.LyricOffsetMs : 0;

    private void OnFrame(object? sender, EventArgs e)
    {
        if (!IsVisible || Model is not { } model) return;
        var time = ((RenderingEventArgs)e).RenderingTime;
        if (time == _lastFrame) return; // WPF can raise this twice per frame
        var dt = Math.Min(0.1, (time - _lastFrame).TotalSeconds);
        _lastFrame = time;

        if (!ReferenceEquals(model.Lyrics, _document) || Math.Abs(ActualWidth - _laidOutWidth) > 0.5)
        {
            if (!ReferenceEquals(model.Lyrics, _document)) _scroll = _browse = 0;
            Arrange(model.Lyrics);
            InvalidateVisual();
        }
        if (_document is not { Synced: true } doc || _rows.Count == 0) return;

        var index = doc.IndexAt(NowMs);
        var target = index < 0 ? 0 : _rows[index].Top + _rows[index].Height / 2;
        if (DateTime.UtcNow < _browsingUntil) target = _browse;
        var moved = Math.Abs(target - _scroll) > 0.2;
        if (moved) _scroll += (target - _scroll) * (1 - Math.Exp(-dt * 7));
        var singing = index >= 0 && doc.Lines[index].HasWords && model.Player.Engine.State == PlaybackState.Playing;
        if (moved || singing || index != _current) { _current = index; InvalidateVisual(); }
    }

    private void Arrange(LyricDocument document)
    {
        _document = document;
        _laidOutWidth = ActualWidth;
        _rows.Clear();
        if (ActualWidth < 40) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var face = new Typeface(FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        FormattedText Text(string s, double size, Brush b) => new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, b, dpi)
        {
            MaxTextWidth = ActualWidth - 24, TextAlignment = TextAlignment.Center,
        };
        double y = 0;
        foreach (var line in document.Lines)
        {
            var idle = Text(line.Text, FontSize, IdleBrush);
            var translation = line.Translation is { Length: > 0 } t ? Text(t, FontSize * 0.72, IdleBrush) : null;
            var height = idle.Height + (translation?.Height + 2 ?? 0) + FontSize * 0.75;
            _rows.Add(new Row(line, idle, Text(line.Text, FontSize, ActiveBrush), translation, y, height));
            y += height;
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // so clicks land between lines too
        if (_rows.Count == 0)
        {
            if (Model?.HasTrack != true) return;
            var none = new FormattedText(Tr("没有找到歌词", "No lyrics found"), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), FontSize * 0.8, IdleBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(none, new Point((ActualWidth - none.Width) / 2, (ActualHeight - none.Height) / 2));
            return;
        }

        var synced = _document!.Synced;
        var origin = synced ? ActualHeight / 2 - _scroll : 12 - _browse;
        var now = NowMs;
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            var y = origin + row.Top;
            if (y > ActualHeight || y + row.Height < 0) continue;
            // Lines dissolve toward the top and bottom edges.
            var edge = Math.Min(y + row.Height / 2, ActualHeight - y - row.Height / 2) / (ActualHeight * 0.22);
            dc.PushOpacity(Math.Clamp(edge, 0.05, 1));
            var at = new Point(12, y + FontSize * 0.35);
            if (synced && i == _current)
            {
                if (row.Line.HasWords)
                {
                    dc.DrawText(row.Idle, at);
                    if (Sung(row, at, now) is { } sung)
                    {
                        dc.PushClip(sung);
                        dc.DrawText(row.Active, at);
                        dc.Pop();
                    }
                }
                else dc.DrawText(row.Active, at);
            }
            else dc.DrawText(row.Idle, at);
            if (row.Translation != null) dc.DrawText(row.Translation, new Point(12, at.Y + row.Idle.Height + 2));
            dc.Pop();
        }
    }

    /// <summary>The part of a (possibly wrapped) line already sung, with the current character partly covered.</summary>
    private static Geometry? Sung(Row row, Point at, int now)
    {
        var length = row.Line.Text.Length;
        var done = row.Line.Progress(now) * length;
        var whole = Math.Min(length, (int)done);
        var area = new GeometryGroup { FillRule = FillRule.Nonzero };
        if (whole > 0 && row.Idle.BuildHighlightGeometry(at, 0, whole) is { } full) area.Children.Add(full);
        if (whole < length && row.Idle.BuildHighlightGeometry(at, whole, 1) is { } next)
        {
            var b = next.Bounds;
            area.Children.Add(new RectangleGeometry(new Rect(b.X, b.Y, b.Width * (done - whole), b.Height)));
        }
        return area.Children.Count > 0 ? area : null;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_rows.Count == 0) return;
        var total = _rows[^1].Top + _rows[^1].Height;
        if (_document!.Synced && DateTime.UtcNow >= _browsingUntil) _browse = _scroll;
        _browse = Math.Clamp(_browse - e.Delta * 0.6, 0, _document.Synced ? total : Math.Max(0, total - ActualHeight + 24));
        _browsingUntil = DateTime.UtcNow.AddSeconds(4);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_document is not { Synced: true } || Model is not { } model) return;
        var y = e.GetPosition(this).Y - ActualHeight / 2 + _scroll;
        if (_rows.FirstOrDefault(r => y >= r.Top && y < r.Top + r.Height) is not { } row) return;
        model.Player.Seek(TimeSpan.FromMilliseconds(Math.Max(0, row.Line.StartMs - model.Settings.LyricOffsetMs)));
        _browsingUntil = default;
    }
}
