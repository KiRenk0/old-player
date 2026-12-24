using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace OldPlayer.App.Controls;

/// <summary>Rounded button with a point on its left. Takes whatever size its neighbours give it.</summary>
public sealed class BackShape : FrameworkElement
{
    public static readonly DependencyProperty FillProperty = Shape.FillProperty.AddOwner(typeof(BackShape));
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    private static readonly Pen Edge = new(new SolidColorBrush(Color.FromArgb(0x70, 0x10, 0x1C, 0x30)), 1);

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 20 || ActualHeight < 10) return;
        double w = ActualWidth - 0.5, h = ActualHeight - 0.5, p = h * 0.4;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(0.5, h / 2), true, true);
            c.LineTo(new Point(p - 2, 2.2), true, true);
            c.QuadraticBezierTo(new Point(p, 0.5), new Point(p + 3, 0.5), true, true);
            c.LineTo(new Point(w - 5, 0.5), true, true);
            c.ArcTo(new Point(w, 5.5), new Size(5, 5), 0, false, SweepDirection.Clockwise, true, true);
            c.LineTo(new Point(w, h - 5), true, true);
            c.ArcTo(new Point(w - 5, h), new Size(5, 5), 0, false, SweepDirection.Clockwise, true, true);
            c.LineTo(new Point(p + 3, h), true, true);
            c.QuadraticBezierTo(new Point(p, h), new Point(p - 2, h - 1.7), true, true);
        }
        dc.DrawGeometry(Fill, Edge, g);
    }
}
