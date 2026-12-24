using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Controls;

/// <summary>A square sleeve standing on a shiny floor.</summary>
public sealed class ReflectedCover : FrameworkElement
{
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Track), typeof(ReflectedCover),
        new PropertyMetadata(null, (d, e) => ((ReflectedCover)d)._cover.Track = (Track?)e.NewValue));
    public Track? Track { get => (Track?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    /// <summary>Height of the reflection as a share of the sleeve.</summary>
    public double Floor { get; set; } = 0.22;

    private readonly CoverImage _cover = new() { Pixels = 700 };
    private readonly Border _mirror;

    public ReflectedCover()
    {
        _mirror = new Border
        {
            Background = new VisualBrush(_cover)
            {
                Stretch = Stretch.Fill, RelativeTransform = new ScaleTransform(1, -1, 0.5, 0.5),
                ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
            },
            OpacityMask = new LinearGradientBrush(Color.FromArgb(0x60, 0, 0, 0), Colors.Transparent, 90),
        };
        AddVisualChild(_cover);
        AddVisualChild(_mirror);
    }

    protected override int VisualChildrenCount => 2;
    protected override Visual GetVisualChild(int index) => index == 0 ? _cover : _mirror;

    protected override Size MeasureOverride(Size available)
    {
        var side = Math.Min(available.Width, available.Height / (1 + Floor));
        if (double.IsInfinity(side)) side = 240;
        _cover.Measure(new Size(side, side));
        _mirror.Measure(new Size(side, side * Floor));
        return new Size(side, side * (1 + Floor));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var side = Math.Min(final.Width, final.Height / (1 + Floor));
        var x = (final.Width - side) / 2;
        _cover.Arrange(new Rect(x, 0, side, side));
        ((VisualBrush)_mirror.Background).Viewbox = new Rect(0, 1 - Floor, 1, Floor);
        _mirror.Arrange(new Rect(x, side + 1, side, side * Floor));
        return final;
    }
}
