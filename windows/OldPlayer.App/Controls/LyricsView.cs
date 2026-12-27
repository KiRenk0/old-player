using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.App.Controls;

/// <summary>
/// Lyrics the way Apple Music shows them: large lines at the left (the second voice of a duet at the right), the one being sung
/// bright, the others dim and blurred. <see cref="LyricMotion"/> moves the lines and <see cref="LyricFlow"/> the words; this
/// class measures and draws. Words light up one by one when the lyrics time them, or while singing; otherwise the line does.
/// </summary>
public sealed class LyricsView : FrameworkElement
{
    public static readonly DependencyProperty ActiveBrushProperty = DependencyProperty.Register(nameof(ActiveBrush), typeof(Brush), typeof(LyricsView),
        new FrameworkPropertyMetadata(Brushes.White, (d, _) => { var v = (LyricsView)d; v._width = 0; v.Wake(); }));
    public static readonly DependencyProperty FontSizeProperty = DependencyProperty.Register(nameof(FontSize), typeof(double), typeof(LyricsView),
        new FrameworkPropertyMetadata(20.0, (d, _) => { var v = (LyricsView)d; v._width = 0; v.Wake(); }));
    public static readonly DependencyProperty FontFamilyProperty = DependencyProperty.Register(nameof(FontFamily), typeof(FontFamily),
        typeof(LyricsView), new FrameworkPropertyMetadata(new FontFamily("Segoe UI, Microsoft YaHei UI"), (d, _) => { var v = (LyricsView)d; v._width = 0; v.Wake(); }));

    /// <summary>A plain colour, or white is used.</summary>
    public Brush ActiveBrush { get => (Brush)GetValue(ActiveBrushProperty); set => SetValue(ActiveBrushProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontFamily FontFamily { get => (FontFamily)GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    /// <summary>Without blur and glow, which cost too much where no graphics card helps: for recordings.</summary>
    public bool Plain { get; init; }

    private const double Unsung = 0.36, Side = 14;

    private LyricLook _look = new();
    /// <summary>The letter size after the listener's wish. Recordings have a fixed room for the words.</summary>
    private double Em => Plain ? FontSize : FontSize * Math.Clamp(_look.Scale, 0.5, 2.5);
    private FontFamily Family => _look.Font.Length > 0 ? new FontFamily(_look.Font + ", " + FontFamily.Source) : FontFamily;
    private double Align(LyricLine line) => line.Right ? 1 : _look.Centered ? 0.5 : 0;
    private static TextAlignment Text(double align) => align switch { 1 => TextAlignment.Right, 0.5 => TextAlignment.Center, _ => TextAlignment.Left };

    private sealed record Word(Geometry Shape, Geometry[] Letters, double[] LetterX, double[] LetterWidth);

    /// <summary>One run of words: a line, or what the backing singers sing under it.</summary>
    private sealed record Run(IReadOnlyList<KaraokeToken> Tokens, Word[] Words, PlacedWord[] Placed, double Size, double RowHeight, double Height, bool Timed);

    private sealed class Row
    {
        public required LyricLine Line;
        public required Run Main;
        public Run? Backing, Reading;
        public FormattedText? Translation;
        public Geometry? Whole; // text that is not laid out word by word
        public double Height, WholeHeight;
        public bool Drawn;
        public readonly ContainerVisual Body = new();
        public readonly DrawingVisual Text = new(), Glow = new();
        public readonly TranslateTransform Place = new();
        public readonly ScaleTransform Size = new(1, 1);
        public readonly BlurEffect Haze = new() { Radius = 0, RenderingBias = RenderingBias.Performance };
    }

    private readonly VisualCollection _visuals;
    private readonly DrawingVisual _dots = new();
    private readonly LyricMotion _motion = new();
    private Row[] _rows = [];
    private LyricDocument? _document;
    private Color _color;
    private double _width;
    private DateTime _browsingUntil;
    private TimeSpan _lastFrame;
    private bool _rendering;
    private MainViewModel? _hookedModel;

    private MainViewModel? Model => DataContext as MainViewModel;

    public LyricsView()
    {
        ClipToBounds = true;
        _visuals = new VisualCollection(this);
        Loaded += (_, _) => { HookModel(); Wake(); };
        Unloaded += (_, _) => { StopLoop(); UnhookModel(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) Wake(); else StopLoop(); };
        DataContextChanged += (_, _) => { HookModel(); Wake(); };
        SizeChanged += (_, _) => { if (!Plain) Dissolve(); Wake(); };
    }

    private void HookModel()
    {
        if (ReferenceEquals(_hookedModel, Model)) return;
        UnhookModel();
        _hookedModel = Model;
        if (_hookedModel != null) _hookedModel.PropertyChanged += OnModelChanged;
    }

    private void UnhookModel()
    {
        if (_hookedModel != null) _hookedModel.PropertyChanged -= OnModelChanged;
        _hookedModel = null;
    }

    private void OnModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.IsPlaying) or nameof(MainViewModel.Lyrics) or nameof(MainViewModel.LyricLook)
            or nameof(MainViewModel.Current) or nameof(MainViewModel.LyricOffsetMs) or nameof(MainViewModel.Progress)
            or nameof(MainViewModel.SingEnabled) or null)
            Wake();
    }

    private void Wake()
    {
        if (!IsLoaded || !IsVisible || _rendering) return;
        _rendering = true;
        _lastFrame = default;
        CompositionTarget.Rendering += OnFrame;
    }

    private void StopLoop()
    {
        if (!_rendering) return;
        _rendering = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    protected override int VisualChildrenCount => _visuals.Count;
    protected override Visual GetVisualChild(int index) => _visuals[index];

    /// <summary>Lines come and go softly at the top and the bottom.</summary>
    private void Dissolve()
    {
        var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        mask.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 0.12));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 0.8));
        mask.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        mask.Freeze();
        OpacityMask = mask;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (!IsVisible || Model is not { } model) { StopLoop(); return; }
        var time = ((RenderingEventArgs)e).RenderingTime;
        if (time == _lastFrame) return; // WPF can raise this twice per frame
        var dt = _lastFrame == default ? 0 : Math.Clamp((time - _lastFrame).TotalSeconds, 0, 0.1);
        _lastFrame = time;
        var moving = Advance(model, dt);
        if (!moving && model.Player.Engine.State != PlaybackState.Playing && DateTime.UtcNow >= _browsingUntil)
            StopLoop();
    }

    /// <summary>One frame. Public so that a picture can be taken without a screen.</summary>
    public bool Advance(MainViewModel model, double dt)
    {
        if (!ReferenceEquals(model.Lyrics, _document) || Math.Abs(ActualWidth - _width) > 0.5 || model.LyricLook != _look) { _look = model.LyricLook; Arrange(model.Lyrics); }
        if (_rows.Length == 0) return false;
        var playing = model.Player.Engine.State == PlaybackState.Playing;
        var speed = playing ? model.Settings.Engine.PlaybackSpeed : 0;
        var moving = _motion.Step(dt, model.Player.Position.TotalMilliseconds + model.LyricOffsetMs, speed, ActualHeight, Em, DateTime.UtcNow < _browsingUntil);

        for (var i = 0; i < _rows.Length; i++)
        {
            var row = _rows[i];
            var y = _motion.Y(i);
            if (y > ActualHeight + 60 || y + row.Height < -60) { row.Body.Opacity = 0; continue; }
            var active = _motion.Active(i);
            (row.Place.X, row.Place.Y) = (Side, y);
            row.Size.ScaleX = row.Size.ScaleY = _motion.Scale(i);
            (row.Size.CenterX, row.Size.CenterY) = ((_width - 2 * Side) * Align(row.Line), row.Height / 2);
            var haze = Plain || !_look.Blur ? 0 : Math.Round(_motion.Blur(i) * Em * 2, 1) * 1.6;
            if (haze < 0.3) { if (row.Body.Effect != null) row.Body.Effect = null; }
            else
            {
                if (Math.Abs(row.Haze.Radius - haze) > 0.2) row.Haze.Radius = haze;
                row.Body.Effect ??= row.Haze;
            }
            if (active < 0.004)
            {
                row.Body.Opacity = _motion.Opacity(i);
                if (!row.Drawn) { Draw(row, 0, 1, 1); row.Drawn = true; }
            }
            else
            {
                row.Body.Opacity = 1;
                var dim = _motion.Opacity(i);
                Draw(row, active, dim + (Unsung - dim) * active, dim + (1 - dim) * active);
                row.Drawn = false;
            }
        }
        DrawDots();
        return moving;
    }

    private void Arrange(LyricDocument document)
    {
        _document = document;
        _width = ActualWidth;
        _color = (ActiveBrush as SolidColorBrush)?.Color ?? Colors.White;
        _visuals.Clear();
        _rows = [];
        InvalidateVisual();
        if (ActualWidth < 40) return;
        _rows = document.Lines.Select(Build).ToArray();
        foreach (var row in _rows)
        {
            if (!Plain && _look.Glow) row.Body.Children.Add(row.Glow);
            row.Body.Children.Add(row.Text);
            row.Glow.Effect = new BlurEffect { Radius = Em * 0.5, RenderingBias = RenderingBias.Performance };
            row.Body.Transform = new TransformGroup { Children = { row.Size, row.Place } };
            _visuals.Add(row.Body);
        }
        _visuals.Add(_dots);
        _motion.Lay(document, _rows.Select(r => r.Height).ToArray());
    }

    private FormattedText Format(string text, double size, FontWeight weight) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(Family, FontStyles.Normal, weight, FontStretches.Normal), size, new SolidColorBrush(_color), VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static bool RightToLeft(string text) => text.Any(c => c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFEFC');

    private Row Build(LyricLine line)
    {
        var room = Math.Max(40, _width - 2 * Side);
        var row = new Row { Line = line, Main = Words(line, Em, room) };
        var align = Align(line);
        var height = row.Main.Height;
        if (RightToLeft(line.Text) || !_document!.Synced)
        {
            // Letters that join, and texts without times, are left to WPF.
            var text = Format(line.Text, Em, FontWeights.Bold);
            (text.MaxTextWidth, text.LineHeight, text.TextAlignment) = (room, Em * 1.28, Text(align));
            row.Whole = Frozen(text.BuildGeometry(default));
            height = row.WholeHeight = Math.Max(text.Height, Em * 0.6);
        }
        if (_look.Roman && (row.Whole is null || line.Roman != null) && line.Reading is { } reading)
        {
            // Lights up with the words it stands for.
            row.Reading = Words(reading, Em * 0.56, room) with { Timed = line.HasWords };
            height += row.Reading.Height + Em * 0.06;
        }
        if (_look.Translation && line.Translation is { Length: > 0 } translation)
        {
            row.Translation = Format(translation, Em * 0.62, FontWeights.SemiBold);
            (row.Translation.MaxTextWidth, row.Translation.TextAlignment) = (room, Text(align));
            height += row.Translation.Height + Em * 0.12;
        }
        if (line.Background is { } backing && !RightToLeft(backing.Text))
        {
            row.Backing = Words(backing with { Right = line.Right }, Em * 0.62, room);
            height += row.Backing.Height + Em * 0.12;
        }
        row.Height = height + Em * (_document!.Synced ? 0.72 : 0.3) * Math.Clamp(_look.Spacing, 0.3, 4);
        return row;
    }

    private static Geometry Frozen(Geometry g) { g.Freeze(); return g; }

    private Run Words(LyricLine line, double size, double room)
    {
        var tokens = line.KaraokeWords();
        var words = new Word[tokens.Count];
        var (full, bare) = (new double[tokens.Count], new double[tokens.Count]);
        for (var i = 0; i < tokens.Count; i++)
        {
            var text = tokens[i].Text;
            var format = Format(text, size, FontWeights.Bold);
            (full[i], bare[i]) = (format.WidthIncludingTrailingWhitespace, format.Width);
            // The letters apart, for a word that is held for long.
            var letters = StringInfo.ParseCombiningCharacters(text.TrimEnd());
            var held = line.HasWords && tokens[i].EndMs - tokens[i].StartMs >= 1000 && letters.Length is > 0 and <= 7;
            var (shapes, xs, widths) = held ? (new Geometry[letters.Length], new double[letters.Length], new double[letters.Length]) : ([], [], []);
            for (var k = 0; k < shapes.Length; k++)
            {
                var end = k + 1 < letters.Length ? letters[k + 1] : text.TrimEnd().Length;
                var bounds = format.BuildHighlightGeometry(default, letters[k], end - letters[k])?.Bounds ?? default;
                (xs[k], widths[k]) = (bounds.X, bounds.Width);
                shapes[k] = Frozen(Format(text[letters[k]..end], size, FontWeights.Bold).BuildGeometry(default));
            }
            words[i] = new Word(Frozen(format.BuildGeometry(default)), shapes, xs, widths);
        }
        var placed = LyricFlow.Place(full, bare, room, Align(line));
        var rowHeight = size * 1.28;
        return new Run(tokens, words, placed, size, rowHeight, placed.Length == 0 ? size * 0.6 : (placed[^1].Row + 1) * rowHeight, line.HasWords);
    }

    private Brush Paint(double alpha) => new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), _color.R, _color.G, _color.B));

    private void Draw(Row row, double active, double unsung, double sung)
    {
        using var dc = row.Text.RenderOpen();
        using var glow = row.Glow.RenderOpen();
        double y;
        if (row.Whole is { } whole)
        {
            dc.DrawGeometry(Paint(sung), null, whole);
            y = row.WholeHeight;
        }
        else
        {
            Draw(dc, glow, row.Main, 0, active, unsung, sung);
            y = row.Main.Height;
        }
        if (row.Reading is { } reading)
        {
            y += Em * 0.06;
            Draw(dc, glow, reading, y, active, unsung * 0.9, sung * 0.86);
            y += reading.Height;
        }
        if (row.Translation is { } translation)
        {
            y += Em * 0.12;
            dc.PushOpacity(active > 0 ? unsung + (sung - unsung) * 0.45 : sung * 0.8);
            dc.DrawText(translation, new Point(0, y));
            dc.Pop();
            y += translation.Height;
        }
        if (row.Backing is { } backing) Draw(dc, glow, backing, y + Em * 0.12, active, unsung * 0.8, sung * 0.8);
    }

    private void Draw(DrawingContext dc, DrawingContext glow, Run run, double top, double active, double unsung, double sung)
    {
        var byWord = active > 0 && (run.Timed || Model?.SingEnabled == true);
        var now = _motion.Now;
        var soft = run.Size * 0.4;
        var edge = byWord ? LyricFlow.Edge(run.Tokens, run.Placed, now, soft) : default;
        Brush light = Paint(sung), dark = Paint(unsung);
        for (var i = 0; i < run.Words.Length; i++)
        {
            var at = run.Placed[i];
            var word = run.Words[i];
            var y = top + at.Row * run.RowHeight;
            if (!byWord)
            {
                At(dc, at.X, y, light, word.Shape);
                continue;
            }
            // Dark, light, or the edge of the light runs through it.
            Brush Light(double x, double width)
            {
                if (at.Row < edge.Row || at.Row == edge.Row && x + width <= edge.X - soft) return light;
                if (at.Row > edge.Row || x >= edge.X + soft) return dark;
                return new LinearGradientBrush(((SolidColorBrush)light).Color, ((SolidColorBrush)dark).Color, new Point(edge.X - soft - x, 0), new Point(edge.X + soft - x, 0)) { MappingMode = BrushMappingMode.Absolute };
            }
            var last = i + 1 == run.Words.Length;
            if (word.Letters.Length == 0)
            {
                var pose = LyricFlow.Pose(run.Tokens[i], last, 0, 99, now);
                At(dc, at.X, y - pose.Rise * run.Size * active, Light(at.X, at.Width), word.Shape);
                continue;
            }
            for (var k = 0; k < word.Letters.Length; k++)
            {
                var pose = LyricFlow.Pose(run.Tokens[i], last, k, word.Letters.Length, now);
                double x = at.X + word.LetterX[k], up = y - pose.Rise * run.Size * active, scale = 1 + (pose.Scale - 1) * active;
                var brush = Light(x, word.LetterWidth[k]);
                foreach (var to in pose.Glow > 0.01 ? new[] { glow, dc } : [dc])
                {
                    to.PushTransform(new TranslateTransform(x, up));
                    to.PushTransform(new ScaleTransform(scale, scale, word.LetterWidth[k] / 2, run.Size * 0.7));
                    if (to == glow) to.PushOpacity(pose.Glow * active);
                    to.DrawGeometry(to == glow ? light : brush, null, word.Letters[k]);
                    if (to == glow) to.Pop();
                    to.Pop();
                    to.Pop();
                }
            }
        }

        static void At(DrawingContext dc, double x, double y, Brush brush, Geometry shape)
        {
            dc.PushTransform(new TranslateTransform(x, y));
            dc.DrawGeometry(brush, null, shape);
            dc.Pop();
        }
    }

    private void DrawDots()
    {
        using var dc = _dots.RenderOpen();
        var (y, scale, progress) = _motion.Dots;
        if (scale <= 0) return;
        double r = Em * 0.17, gap = Em * 0.52, left = _look.Centered ? _width / 2 - gap - r : Side;
        dc.PushTransform(new ScaleTransform(scale, scale, left + gap + r, y));
        for (var i = 0; i < 3; i++)
            dc.DrawEllipse(Paint(0.25 + 0.75 * Math.Clamp(progress * 3 - i, 0, 1)), null, new Point(left + r + i * gap, y), r, r);
        dc.Pop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // so clicks land between lines too
        if (_rows.Length > 0 || Model?.HasTrack != true) return;
        _color = (ActiveBrush as SolidColorBrush)?.Color ?? Colors.White;
        var none = Format(Tr("没有找到歌词", "No lyrics found"), Em * 0.8, FontWeights.SemiBold);
        dc.PushOpacity(0.5);
        dc.DrawText(none, new Point(Side, ActualHeight * 0.3));
        dc.Pop();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_rows.Length == 0) return;
        _motion.Browse(-e.Delta * 0.6);
        _browsingUntil = DateTime.UtcNow.AddSeconds(4);
        Wake();
        e.Handled = true;
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        if (Plain || Model is not { } model) return;
        Views.LyricMenu.Build(Window.GetWindow(this), model).IsOpen = true;
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_document is not { Synced: true } || Model is not { } model) return;
        var y = e.GetPosition(this).Y;
        for (var i = 0; i < _rows.Length; i++)
        {
            if (y < _motion.Y(i) || y >= _motion.Y(i) + _rows[i].Height) continue;
            model.Player.Seek(TimeSpan.FromMilliseconds(Math.Max(0, _rows[i].Line.StartMs - model.LyricOffsetMs)));
            _browsingUntil = default;
            Wake();
            return;
        }
    }
}
