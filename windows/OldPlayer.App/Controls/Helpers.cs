using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Controls;

/// <summary>Album art that loads itself. Shows a drawn record sleeve until the real cover arrives, or if there is none.</summary>
public sealed class CoverImage : FrameworkElement
{
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Track), typeof(CoverImage),
        new FrameworkPropertyMetadata(null, (d, _) => ((CoverImage)d).Load()));
    public static readonly DependencyProperty PixelsProperty = DependencyProperty.Register(nameof(Pixels), typeof(int), typeof(CoverImage),
        new PropertyMetadata(160));
    public static readonly DependencyProperty CornerProperty = DependencyProperty.Register(nameof(Corner), typeof(double), typeof(CoverImage),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public Track? Track { get => (Track?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public int Pixels { get => (int)GetValue(PixelsProperty); set => SetValue(PixelsProperty, value); }
    public double Corner { get => (double)GetValue(CornerProperty); set => SetValue(CornerProperty, value); }

    private ImageSource? _image;

    public CoverImage()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Loaded += (_, _) => { if (_image is null) Load(); };
    }

    private async void Load()
    {
        var track = Track;
        _image = null;
        InvalidateVisual();
        if (track is null || App.Model is not { } model) return;
        var image = await model.CoverOf(track, Pixels);
        if (!ReferenceEquals(track, Track)) return; // the row was recycled for another album meanwhile
        _image = image;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var area = new Rect(RenderSize);
        if (area.Width < 1 || area.Height < 1) return;
        if (Corner > 0) dc.PushClip(new RectangleGeometry(area, Corner, Corner));
        if (_image is null) DrawBlank(dc, area);
        else
        {
            // Fill the square, cropping whichever side is too long.
            var scale = Math.Max(area.Width / _image.Width, area.Height / _image.Height);
            double w = _image.Width * scale, h = _image.Height * scale;
            dc.PushClip(new RectangleGeometry(area));
            dc.DrawImage(_image, new Rect((area.Width - w) / 2, (area.Height - h) / 2, w, h));
            dc.Pop();
        }
        if (Corner > 0) dc.Pop();
    }

    private static readonly Brush Sleeve = Frozen(new LinearGradientBrush(Color.FromRgb(0xF4, 0xF5, 0xF7), Color.FromRgb(0xB9, 0xBE, 0xC6), 60));
    private static readonly Brush Ink = Frozen(new SolidColorBrush(Color.FromRgb(0x8D, 0x94, 0x9E)));
    private static readonly Geometry Note = Frozen(Geometry.Parse("M9,3 L21,0.5 V15.5 A3.6,2.9 0 1 1 18.6,12.8 V5.2 L11.4,6.7 V18 A3.6,2.9 0 1 1 9,15.3 Z"));

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    /// <summary>The empty sleeve as a picture, for places that need a bitmap.</summary>
    public static ImageSource Blank { get; } = MakeBlank();

    private static ImageSource MakeBlank()
    {
        var picture = new DrawingVisual();
        using (var dc = picture.RenderOpen()) DrawBlank(dc, new Rect(0, 0, 256, 256));
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(picture);
        bitmap.Freeze();
        return bitmap;
    }

    private static void DrawBlank(DrawingContext dc, Rect area)
    {
        dc.DrawRectangle(Sleeve, null, area);
        var s = Math.Min(area.Width, area.Height) * 0.5 / 21;
        dc.PushTransform(new MatrixTransform(s, 0, 0, s, area.Width / 2 - 13 * s, area.Height / 2 - 11 * s));
        dc.DrawGeometry(Ink, null, Note);
        dc.Pop();
    }
}

/// <summary>Slider that jumps to the click, reports drags to the view model and can be dragged from anywhere on the track.</summary>
public sealed class SeekSlider : Slider
{
    public SeekSlider()
    {
        (Minimum, Maximum, IsMoveToPointEnabled, Focusable) = (0, 1, true, false);
        AddHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler(Down), true);
    }

    private MainViewModel? Model => DataContext as MainViewModel;

    private void Down(object sender, MouseButtonEventArgs e)
    {
        Model?.BeginSeek();
        Follow(e);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e) { Down(this, e); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured) Follow(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        Model?.EndSeek();
        e.Handled = true;
    }

    private void Follow(MouseEventArgs e) => SetCurrentValue(ValueProperty, Math.Clamp(e.GetPosition(this).X / Math.Max(1, ActualWidth), 0, 1));
}

/// <summary>Same drag behaviour for volume, without seek semantics.</summary>
public sealed class DragSlider : Slider
{
    public DragSlider() => (Minimum, Maximum, IsMoveToPointEnabled, Focusable) = (0, 1, true, false);

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e) { CaptureMouse(); Follow(e); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (IsMouseCaptured) Follow(e); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (IsMouseCaptured) ReleaseMouseCapture(); }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        SetCurrentValue(ValueProperty, Math.Clamp(Value + (e.Delta > 0 ? 0.05 : -0.05), 0, 1));
        e.Handled = true;
    }

    private void Follow(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        SetCurrentValue(ValueProperty, Orientation == Orientation.Horizontal
            ? Math.Clamp(p.X / Math.Max(1, ActualWidth), 0, 1) : Math.Clamp(1 - p.Y / Math.Max(1, ActualHeight), 0, 1));
    }
}

/// <summary>True/non-null/non-empty -> Visible. Parameter "not" inverts.</summary>
public sealed class ShowIf : IValueConverter
{
    public object Convert(object? value, Type type, object? parameter, CultureInfo culture)
    {
        var on = value switch { bool b => b, string s => s.Length > 0, int i => i > 0, null => false, _ => true };
        return on != (parameter as string == "not") ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type type, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Compares an enum or string with the parameter; lets radio buttons drive a property.</summary>
public sealed class Is : IValueConverter
{
    public object Convert(object? value, Type type, object? parameter, CultureInfo culture)
    {
        var same = value?.ToString() == parameter?.ToString();
        return type == typeof(Visibility) ? same ? Visibility.Visible : Visibility.Collapsed : same;
    }

    public object ConvertBack(object value, Type type, object? parameter, CultureInfo culture) =>
        value is true ? type.IsEnum ? Enum.Parse(type, parameter!.ToString()!) : parameter! : Binding.DoNothing;
}

/// <summary>Fraction times the available width, for progress fills and bars.</summary>
public sealed class Share : IMultiValueConverter
{
    public object Convert(object[] values, Type type, object? parameter, CultureInfo culture) =>
        values is [double share, double width] ? Math.Max(0, share * width) : 0.0;
    public object[] ConvertBack(object value, Type[] types, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>True when both values are the same object; marks the playing row in a queue.</summary>
public sealed class Same : IMultiValueConverter
{
    public object Convert(object[] values, Type type, object? parameter, CultureInfo culture) =>
        values.Length == 2 && values[0] != null && ReferenceEquals(values[0], values[1]);
    public object[] ConvertBack(object value, Type[] types, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Compares two database ids; rows are re-created on reload, so object identity will not do.</summary>
public sealed class SameId : IMultiValueConverter
{
    public object Convert(object[] values, Type type, object? parameter, CultureInfo culture) => values is [long a, long b] && a == b && a > 0;
    public object[] ConvertBack(object value, Type[] types, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Most buttons show only a drawing. This gives each one a name that screen readers can say.</summary>
public static class SpokenNames
{
    public static void Register()
    {
        // WPF does not deliver Loaded to class handlers; the first layout of a control reaches them.
        foreach (var type in new[] { typeof(ButtonBase), typeof(Slider) })
            EventManager.RegisterClassHandler(type, FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((sender, _) => Name((FrameworkElement)sender)));
    }

    private static void Name(FrameworkElement e)
    {
        if (e.TemplatedParent is ScrollBar or Slider || AutomationProperties.GetName(e).Length > 0) return;
        if (e is Slider s)
            AutomationProperties.SetName(e, BindingOperations.GetBinding(s, RangeBase.ValueProperty)?.Path.Path switch { "Volume" => Tr("音量", "Volume"), "Progress" => Tr("播放进度", "Position"), _ => "" });
        else if (e is ButtonBase { Content: not string } b)
        {
            if (b.ToolTip is string) BindingOperations.SetBinding(e, AutomationProperties.NameProperty, new Binding("ToolTip") { Source = e });
            else if (App.Model is { } m) AutomationProperties.SetName(e, NameOf(b.Command, m));
        }
    }

    private static string NameOf(ICommand? c, MainViewModel m) =>
        c == m.PlayPauseCommand ? Tr("播放或暂停", "Play or pause") : c == m.NextCommand ? Tr("下一首", "Next") : c == m.PreviousCommand ? Tr("上一首", "Previous") : c == m.StopCommand ? Tr("停止", "Stop")
        : c == m.CycleRepeatCommand ? Tr("循环方式", "Repeat") : c == m.ToggleShuffleCommand ? Tr("随机播放", "Shuffle") : c == m.BackCommand ? Tr("返回", "Back") : "";
}
