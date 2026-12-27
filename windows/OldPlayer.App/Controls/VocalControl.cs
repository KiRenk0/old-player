using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OldPlayer.App.ViewModels;

namespace OldPlayer.App.Controls;

/// <summary>
/// The microphone of Sing. A click turns singing on and off; while it is on the button grows into a tall slider for the volume
/// of the voice: drag anywhere on it, or turn the wheel.
/// </summary>
public sealed class VocalControl : FrameworkElement
{
    private const double Round = 44, Tall = 172;
    private static readonly DependencyProperty OpenProperty = DependencyProperty.Register("Open", typeof(double), typeof(VocalControl), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty PulseProperty = DependencyProperty.Register("Pulse", typeof(double), typeof(VocalControl), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly Geometry Mic = Shape("M12,2 A3.4,3.4 0 0 1 15.4,5.4 V11 A3.4,3.4 0 0 1 8.6,11 V5.4 A3.4,3.4 0 0 1 12,2 Z M5.4,10.4 H7.2 A4.8,4.8 0 0 0 16.8,10.4 H18.6 A6.6,6.6 0 0 1 12.9,17.2 V20 H16 V21.8 H8 V20 H11.1 V17.2 A6.6,6.6 0 0 1 5.4,10.4 Z");
    private static readonly Brush Glass = Fill(0x38), Light = Fill(0xF2), Dark = new SolidColorBrush(Color.FromRgb(0x20, 0x22, 0x2A));

    private MainViewModel? _model;
    private double? _pressed;
    private bool _dragged;

    public VocalControl()
    {
        (Width, Height, Cursor) = (Round, Tall, Cursors.Hand);
        ToolTip = Tr("唱歌：点一下开关，向上或向下拖动调节人声音量", "Sing: click to turn on or off, drag up or down for the volume of the vocals");
        AutomationProperties.SetName(this, Tr("唱歌", "Sing"));
        DataContextChanged += (_, _) =>
        {
            if (_model != null) _model.PropertyChanged -= OnModel;
            _model = DataContext as MainViewModel;
            if (_model != null) _model.PropertyChanged += OnModel;
            Follow(false);
        };
    }

    private static Geometry Shape(string path) { var g = Geometry.Parse(path); g.Freeze(); return g; }
    private static Brush Fill(byte alpha) { var b = new SolidColorBrush(Color.FromArgb(alpha, 255, 255, 255)); b.Freeze(); return b; }

    private void OnModel(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.SingEnabled) or nameof(MainViewModel.SingPreparing)) Follow(true);
        else if (e.PropertyName == nameof(MainViewModel.VocalLevel)) InvalidateVisual();
    }

    private void Follow(bool animate)
    {
        var open = _model?.SingEnabled == true ? 1.0 : 0;
        BeginAnimation(OpenProperty, new DoubleAnimation(open, TimeSpan.FromMilliseconds(animate ? 320 : 0)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        BeginAnimation(PulseProperty, _model is { SingEnabled: true, SingPreparing: true }
            ? new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(500)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever } : null);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var open = (double)GetValue(OpenProperty);
        var height = Round + (Tall - Round) * open;
        var body = new Rect(0, Tall - height, Round, height);
        var level = _model?.VocalLevel ?? 1;
        dc.DrawRoundedRectangle(Glass, null, body, Round / 2, Round / 2);
        var fill = Round * 0.0 + height * level;
        if (open > 0.02)
        {
            dc.PushClip(new RectangleGeometry(body, Round / 2, Round / 2));
            dc.PushOpacity(open);
            dc.DrawRectangle(Light, null, new Rect(0, Tall - fill, Round, fill));
            dc.Pop();
            dc.Pop();
        }
        // The microphone is dark where the light stands behind it.
        dc.PushOpacity((double)GetValue(PulseProperty));
        dc.PushTransform(new TranslateTransform(10, Tall - 34));
        dc.DrawGeometry(Light, null, Mic);
        if (open > 0.5)
        {
            dc.PushClip(new RectangleGeometry(new Rect(-10, 34 - fill, Round, fill)));
            dc.DrawGeometry(Dark, null, Mic);
            dc.Pop();
        }
        dc.Pop();
        dc.Pop();
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters p) =>
        p.HitPoint.Y >= Tall - Round || _model?.SingEnabled == true ? new PointHitTestResult(this, p.HitPoint) : null;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        (_pressed, _dragged) = (e.GetPosition(this).Y, false);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_pressed is not { } from || _model is not { } model) return;
        var y = e.GetPosition(this).Y;
        if (!_dragged && Math.Abs(y - from) < 4) return;
        _dragged = true;
        if (!model.SingEnabled) model.SingEnabled = true;
        model.VocalLevel = (float)Math.Clamp((Tall - y) / Tall, 0, 1);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_pressed == null) return;
        ReleaseMouseCapture();
        _pressed = null;
        e.Handled = true;
        if (!_dragged && _model is { } model) model.SingEnabled = !model.SingEnabled;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_model is not { SingEnabled: true } model) return;
        model.VocalLevel = Math.Clamp(model.VocalLevel + Math.Sign(e.Delta) * 0.05f, 0, 1);
        e.Handled = true;
    }
}
