using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.App.Controls;

/// <summary>
/// Scrolling lyrics with selectable karaoke styles:
/// - Apple Music Sing (word-by-word glowing gradient sweep, per-word lift, distance dimming, interlude dots)
/// - Retro KTV (classic dark outline, white -> cyan/gold wipe, 3-2-1 countdown cues)
/// - Standard (clean classic highlight)
/// </summary>
public sealed class LyricsView : FrameworkElement
{
    public static readonly DependencyProperty ActiveBrushProperty = Brush(nameof(ActiveBrush), Brushes.White);
    public static readonly DependencyProperty IdleBrushProperty = Brush(nameof(IdleBrush), Brushes.Gray);
    public static readonly DependencyProperty FontSizeProperty = DependencyProperty.Register(nameof(FontSize), typeof(double), typeof(LyricsView),
        new FrameworkPropertyMetadata(20.0, (d, _) => ((LyricsView)d).Invalidate()));
    public static readonly DependencyProperty FontFamilyProperty = DependencyProperty.Register(nameof(FontFamily), typeof(FontFamily),
        typeof(LyricsView), new FrameworkPropertyMetadata(new FontFamily("Segoe UI, Microsoft YaHei UI"), (d, _) => ((LyricsView)d).Invalidate()));
    public static readonly DependencyProperty StyleOverrideProperty = DependencyProperty.Register(nameof(StyleOverride), typeof(string),
        typeof(LyricsView), new FrameworkPropertyMetadata(null, (d, _) => ((LyricsView)d).Invalidate()));

    private static DependencyProperty Brush(string name, Brush value) => DependencyProperty.Register(name, typeof(Brush), typeof(LyricsView),
        new FrameworkPropertyMetadata(value, (d, _) => ((LyricsView)d).Invalidate()));

    public Brush ActiveBrush { get => (Brush)GetValue(ActiveBrushProperty); set => SetValue(ActiveBrushProperty, value); }
    public Brush IdleBrush { get => (Brush)GetValue(IdleBrushProperty); set => SetValue(IdleBrushProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontFamily FontFamily { get => (FontFamily)GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }
    public string? StyleOverride { get => (string?)GetValue(StyleOverrideProperty); set => SetValue(StyleOverrideProperty, value); }

    private static readonly Brush RetroUnsung = Freeze(new SolidColorBrush(Color.FromRgb(0xF4, 0xFA, 0xFF)));
    private static readonly Brush RetroSung = Freeze(new LinearGradientBrush(
        new GradientStopCollection
        {
            new(Color.FromRgb(0x00, 0xE5, 0xFF), 0.0),
            new(Color.FromRgb(0x7F, 0xF5, 0xC8), 0.52),
            new(Color.FromRgb(0xFF, 0xE0, 0x66), 1.0),
        }, 0));
    private static readonly Pen RetroOutline = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(0xE0, 0x0A, 0x14, 0x24)), 3.6) { LineJoin = PenLineJoin.Round });
    private static readonly Pen RetroOutlineSoft = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(0x88, 0x06, 0x0C, 0x16)), 2.2) { LineJoin = PenLineJoin.Round });
    private static readonly Brush AppleGlow = Freeze(new RadialGradientBrush(
        new GradientStopCollection
        {
            new(Color.FromArgb(0x52, 0xFF, 0xF2, 0xC6), 0.0),
            new(Color.FromArgb(0x1E, 0xFF, 0xF2, 0xC6), 0.55),
            new(Color.FromArgb(0x00, 0xFF, 0xF2, 0xC6), 1.0),
        }));
    private static readonly Brush AppleLit = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)));
    private static readonly Brush AppleDotDim = Freeze(new SolidColorBrush(Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush AppleDotLit = Freeze(new SolidColorBrush(Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush RetroDotLit = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xE0, 0x66)));

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    private sealed record Row(
        LyricLine Line,
        FormattedText Idle,
        FormattedText Active,
        FormattedText? Translation,
        IReadOnlyList<KaraokeToken> Tokens,
        Geometry? ActiveGeo,
        double Top,
        double Height);

    private readonly List<Row> _rows = [];
    private LyricDocument? _document;
    private string _arrangedStyle = "";
    private double _laidOutWidth, _scroll, _browse;
    private DateTime _browsingUntil;
    private TimeSpan _lastFrame;
    private int _current = -1;
    private bool _wasCountdown;

    private MainViewModel? Model => DataContext as MainViewModel;
    private LyricStyle EffectiveStyle => LyricStyles.Parse(StyleOverride ?? Model?.LyricStyle);

    public LyricsView()
    {
        ClipToBounds = true;
        Loaded += (_, _) => { CompositionTarget.Rendering -= OnFrame; CompositionTarget.Rendering += OnFrame; };
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnFrame;
    }

    private void Invalidate() { _laidOutWidth = 0; InvalidateVisual(); }

    private int NowMs => Model is { } m ? (int)m.Player.Position.TotalMilliseconds + m.LyricOffsetMs : 0;

    private void OnFrame(object? sender, EventArgs e)
    {
        if (!IsVisible || Model is not { } model) return;
        var time = ((RenderingEventArgs)e).RenderingTime;
        if (time == _lastFrame) return; // WPF can raise this twice per frame
        var dt = Math.Min(0.1, (time - _lastFrame).TotalSeconds);
        _lastFrame = time;

        var styleKey = StyleOverride ?? model.LyricStyle;
        if (!ReferenceEquals(model.Lyrics, _document) || Math.Abs(ActualWidth - _laidOutWidth) > 0.5 || _arrangedStyle != styleKey)
        {
            if (!ReferenceEquals(model.Lyrics, _document)) _scroll = _browse = 0;
            Arrange(model.Lyrics, styleKey);
            InvalidateVisual();
        }
        if (_document is not { Synced: true } doc || _rows.Count == 0) return;

        var now = NowMs;
        var index = doc.IndexAt(now);
        var cd = doc.CountdownState(now);
        var target = index < 0 ? 0 : _rows[index].Top + _rows[index].Height / 2;
        if (cd.Active && cd.NextLineIndex >= 0 && cd.NextLineIndex < _rows.Count && index < 0)
            target = Math.Max(0, _rows[0].Top);
        if (DateTime.UtcNow < _browsingUntil) target = _browse;
        var moved = Math.Abs(target - _scroll) > 0.2;
        if (moved) _scroll += (target - _scroll) * (1 - Math.Exp(-dt * (EffectiveStyle == LyricStyle.AppleMusic ? 6.5 : 8.5)));

        var playing = model.Player.Engine.State == PlaybackState.Playing;
        var style = EffectiveStyle;
        var karaokeActive = playing && index >= 0 && (style != LyricStyle.Standard || doc.Lines[index].HasWords);
        var cdChanged = cd.Active != _wasCountdown || (playing && cd.Active);
        _wasCountdown = cd.Active;
        if (moved || karaokeActive || cdChanged || index != _current) { _current = index; InvalidateVisual(); }
    }

    private void Arrange(LyricDocument document, string styleKey)
    {
        _document = document;
        _arrangedStyle = styleKey;
        _laidOutWidth = ActualWidth;
        _rows.Clear();
        if (ActualWidth < 40) return;
        var style = LyricStyles.Parse(styleKey);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var weight = style == LyricStyle.RetroKaraoke ? FontWeights.Bold : FontWeights.SemiBold;
        var face = new Typeface(FontFamily, FontStyles.Normal, weight, FontStretches.Normal);
        var activeBrush = style == LyricStyle.AppleMusic ? AppleLit : ActiveBrush;
        FormattedText Text(string s, double size, Brush b) => new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, b, dpi)
        {
            MaxTextWidth = Math.Max(40, ActualWidth - 28), TextAlignment = TextAlignment.Center,
        };
        double y = 0;
        var padFactor = style == LyricStyle.AppleMusic ? 0.95 : 0.78;
        foreach (var line in document.Lines)
        {
            var idle = Text(line.Text, FontSize, IdleBrush);
            var active = Text(line.Text, FontSize, activeBrush);
            var translation = line.Translation is { Length: > 0 } t ? Text(t, FontSize * 0.72, IdleBrush) : null;
            var height = idle.Height + (translation?.Height + 2 ?? 0) + FontSize * padFactor;
            Geometry? geo = null;
            if (style == LyricStyle.RetroKaraoke)
            {
                geo = active.BuildGeometry(new Point(0, 0));
                if (geo.CanFreeze) geo.Freeze();
            }
            _rows.Add(new Row(line, idle, active, translation, line.KaraokeWords(), geo, y, height));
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
        var style = EffectiveStyle;
        var origin = synced ? ActualHeight / 2 - _scroll : 12 - _browse;
        var now = NowMs;
        var countdown = synced ? _document.CountdownState(now) : new CountdownState(false, -1, 0, 0);

        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            var y = origin + row.Top;
            if (y > ActualHeight + 40 || y + row.Height < -40) continue;

            // Edge dissolve
            var edge = Math.Min(y + row.Height / 2, ActualHeight - y - row.Height / 2) / (ActualHeight * 0.22);
            var dist = synced && _current >= 0 ? Math.Abs(i - _current) : 0;
            var distOpacity = style == LyricStyle.AppleMusic && synced
                ? Math.Clamp(1.0 - dist * 0.14, 0.28, 1.0)
                : 1.0;
            dc.PushOpacity(Math.Clamp(edge, 0.05, 1) * distOpacity);

            var at = new Point(14, y + FontSize * (style == LyricStyle.AppleMusic ? 0.44 : 0.35));
            var isActive = synced && i == _current;

            if (isActive)
            {
                switch (style)
                {
                    case LyricStyle.AppleMusic:
                        DrawAppleMusicActive(dc, row, at, now);
                        break;
                    case LyricStyle.RetroKaraoke:
                        DrawRetroKaraokeActive(dc, row, at, now);
                        break;
                    default:
                        DrawStandardActive(dc, row, at, now);
                        break;
                }
            }
            else if (style == LyricStyle.AppleMusic && synced)
            {
                var scale = Math.Clamp(0.95 - Math.Max(0, dist - 1) * 0.015, 0.90, 0.95);
                var cx = ActualWidth / 2;
                var cy = at.Y + row.Idle.Height / 2;
                dc.PushTransform(new ScaleTransform(scale, scale, cx, cy));
                dc.DrawText(row.Idle, at);
                dc.Pop();
            }
            else if (style == LyricStyle.RetroKaraoke && synced)
            {
                dc.PushTransform(new TranslateTransform(at.X, at.Y));
                if (row.ActiveGeo != null)
                {
                    dc.DrawGeometry(null, RetroOutlineSoft, row.ActiveGeo);
                    dc.DrawGeometry(IdleBrush, null, row.ActiveGeo);
                }
                dc.Pop();
            }
            else
            {
                dc.DrawText(row.Idle, at);
            }

            if (row.Translation != null)
                dc.DrawText(row.Translation, new Point(at.X, at.Y + row.Idle.Height + (isActive && style == LyricStyle.AppleMusic ? 4 : 2)));
            dc.Pop();
        }

        // Countdown cue dots (intro / interlude)
        if (countdown.Active && style != LyricStyle.Standard)
        {
            var nextRow = countdown.NextLineIndex >= 0 && countdown.NextLineIndex < _rows.Count ? _rows[countdown.NextLineIndex] : null;
            var cy = nextRow != null
                ? Math.Clamp(origin + nextRow.Top - FontSize * 0.35, 22, ActualHeight - 28)
                : ActualHeight * 0.35;
            DrawCountdown(dc, style, countdown, ActualWidth / 2, cy);
        }
    }

    private void DrawStandardActive(DrawingContext dc, Row row, Point at, int now)
    {
        if (row.Line.HasWords)
        {
            dc.DrawText(row.Idle, at);
            if (SungGeometry(row, at, row.Line.Progress(now)) is { } sung)
            {
                dc.PushClip(sung);
                dc.DrawText(row.Active, at);
                dc.Pop();
            }
        }
        else dc.DrawText(row.Active, at);
    }

    private void DrawAppleMusicActive(DrawingContext dc, Row row, Point at, int now)
    {
        var cx = ActualWidth / 2;
        var cy = at.Y + row.Idle.Height / 2;
        dc.PushTransform(new ScaleTransform(1.045, 1.045, cx, cy));

        // Base dim line
        dc.DrawText(row.Idle, at);

        var tokens = row.Tokens;
        var length = row.Line.Text.Length;
        var active = row.Line.ActiveWordState(now);
        var progress = row.Line.KaraokeProgress(now);

        // Soft luminous glow over sung portion
        if (progress > 0 && SungGeometry(row, at, progress) is { } glowGeo)
        {
            dc.PushClip(glowGeo);
            dc.PushOpacity(0.32);
            dc.DrawText(row.Active, new Point(at.X, at.Y - 0.8));
            dc.DrawText(row.Active, new Point(at.X, at.Y + 0.8));
            dc.Pop();
            dc.DrawText(row.Active, at);
            dc.Pop();
        }

        // Lift & glow currently active token
        if (active != null && active.TokenIndex >= 0 && active.TokenIndex < tokens.Count)
        {
            var tok = tokens[active.TokenIndex];
            if (tok.CharStart >= 0 && tok.CharStart < length)
            {
                var safeLen = Math.Min(tok.CharLength, length - tok.CharStart);
                if (safeLen > 0 && row.Idle.BuildHighlightGeometry(at, tok.CharStart, safeLen) is { } tokGeo)
                {
                    var b = tokGeo.Bounds;
                    var lift = -3.0 * Math.Sin(active.Progress * Math.PI);
                    var wordCenter = new Point(b.X + b.Width / 2, b.Y + b.Height / 2);

                    // Subtle halo behind active word
                    dc.DrawEllipse(AppleGlow, null, new Point(wordCenter.X, wordCenter.Y + lift), Math.Max(8, b.Width * 0.62), Math.Max(8, b.Height * 0.52));

                    // Smooth feathered gradient sweep across the word
                    var edge = Math.Clamp(active.Progress, 0, 1);
                    var sweep = new LinearGradientBrush
                    {
                        StartPoint = new Point(0, 0),
                        EndPoint = new Point(1, 0),
                        GradientStops =
                        {
                            new(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), Math.Max(0, edge - 0.14)),
                            new(Color.FromArgb(0xE8, 0xFF, 0xF5, 0xD2), Math.Min(1, edge + 0.04)),
                            new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), Math.Min(1, edge + 0.18)),
                        }
                    };
                    dc.PushClip(tokGeo);
                    dc.PushTransform(new TranslateTransform(0, lift));
                    dc.PushOpacityMask(sweep);
                    dc.DrawText(row.Active, at);
                    dc.Pop();
                    dc.Pop();
                    dc.Pop();
                }
            }
        }

        dc.Pop();
    }

    private void DrawRetroKaraokeActive(DrawingContext dc, Row row, Point at, int now)
    {
        var geo = row.ActiveGeo;
        if (geo is null) { DrawStandardActive(dc, row, at, now); return; }

        var cx = ActualWidth / 2;
        var cy = at.Y + row.Idle.Height / 2;
        dc.PushTransform(new ScaleTransform(1.035, 1.035, cx, cy));
        dc.PushTransform(new TranslateTransform(at.X, at.Y));

        // 1. Thick dark KTV outline
        dc.DrawGeometry(null, RetroOutline, geo);
        // 2. Crisp white unsung fill
        dc.DrawGeometry(RetroUnsung, null, geo);

        // 3. Vibrant cyan-to-gold karaoke wipe clipped at exact progress
        var progress = row.Line.KaraokeProgress(now);
        if (progress > 0 && SungGeometry(row, new Point(0, 0), progress) is { } sung)
        {
            dc.PushClip(sung);
            dc.DrawGeometry(RetroSung, null, geo);
            dc.Pop();
        }

        dc.Pop();
        dc.Pop();
    }

    private void DrawCountdown(DrawingContext dc, LyricStyle style, CountdownState cd, double centerX, double centerY)
    {
        if (style == LyricStyle.AppleMusic)
        {
            var r = Math.Max(4.0, FontSize * 0.22);
            var spacing = r * 3.1;
            var total = 3;
            for (var i = 0; i < total; i++)
            {
                var segStart = i / 3.0;
                var segFill = Math.Clamp((cd.Progress - segStart) * 3.0, 0, 1);
                var x = centerX + (i - 1) * spacing;
                var scale = 0.8 + 0.35 * Math.Sin(segFill * Math.PI * 0.5);
                dc.DrawEllipse(AppleDotDim, null, new Point(x, centerY), r, r);
                if (segFill > 0.02)
                {
                    dc.PushOpacity(Math.Clamp(segFill, 0.2, 1.0));
                    dc.DrawEllipse(AppleDotLit, null, new Point(x, centerY), r * scale, r * scale);
                    dc.Pop();
                }
            }
        }
        else
        {
            // Classic KTV 3 · 2 · 1 cue dots / countdown
            var secs = (int)Math.Ceiling(cd.RemainingMs / 1000.0);
            if (secs > 4 || secs < 1) return;
            var label = secs <= 3 ? $"{secs}" : "●";
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var face = new Typeface(FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var ft = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, FontSize * 0.85, RetroDotLit, dpi);
            var p = new Point(centerX - ft.Width / 2, centerY - ft.Height / 2);
            var g = ft.BuildGeometry(p);
            dc.DrawGeometry(null, RetroOutline, g);
            dc.DrawGeometry(RetroDotLit, null, g);

            // Companion progress dots
            var r = Math.Max(3.5, FontSize * 0.16);
            var filledCount = 4 - Math.Min(3, secs);
            for (var i = 0; i < 3; i++)
            {
                var x = centerX + 26 + i * (r * 2.8);
                dc.DrawEllipse(i < filledCount ? RetroDotLit : AppleDotDim, RetroOutlineSoft, new Point(x, centerY), r, r);
            }
        }
    }

    /// <summary>The part of a (possibly wrapped) line already sung, with the current character partly covered.</summary>
    private static Geometry? SungGeometry(Row row, Point at, double progress)
    {
        var length = row.Line.Text.Length;
        if (length == 0 || progress <= 0) return null;
        var done = Math.Clamp(progress, 0, 1) * length;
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
        model.Player.Seek(TimeSpan.FromMilliseconds(Math.Max(0, row.Line.StartMs - model.LyricOffsetMs)));
        _browsingUntil = default;
    }
}
