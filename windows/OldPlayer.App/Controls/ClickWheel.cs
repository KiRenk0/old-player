using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace OldPlayer.App.Controls;

/// <summary>Touch ring with four labels and a centre button. Dragging round it, or the mouse wheel, gives steps.</summary>
public sealed class ClickWheel : FrameworkElement
{
    public enum Key { Menu, Previous, Next, PlayPause, Centre }

    /// <summary>Steps clockwise (positive) or back; fast spins report several at once.</summary>
    public event Action<int>? Turned;
    public event Action<Key>? Pressed;
    public event Action<Key>? Held;
    public bool Clicks { get; set; } = true;

    private const double StepDegrees = 15, HoleShare = 0.36;
    private double? _angle;
    private double _rest, _travel, _speed;
    private long _lastTime;
    private Key? _down;
    private readonly System.Windows.Threading.DispatcherTimer _hold, _glide;
    private bool _held;

    public ClickWheel()
    {
        _hold = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _hold.Tick += (_, _) => { _hold.Stop(); if (_down is { } k && _travel < 6) { _held = true; Held?.Invoke(k); } };
        _glide = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        _glide.Tick += (_, _) =>
        {
            _speed *= 0.93;
            if (Math.Abs(_speed) < 60) { _glide.Stop(); return; }
            Turn(_speed * 0.016);
        };
    }

    private double Radius => Math.Min(ActualWidth, ActualHeight) / 2;
    private Vector FromCentre(MouseEventArgs e) => e.GetPosition(this) - new Point(ActualWidth / 2, ActualHeight / 2);
    private static double Degrees(Vector v) => Math.Atan2(v.Y, v.X) * 180 / Math.PI;

    protected override HitTestResult? HitTestCore(PointHitTestParameters p) =>
        (p.HitPoint - new Point(ActualWidth / 2, ActualHeight / 2)).Length <= Radius ? new PointHitTestResult(this, p.HitPoint) : null;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var v = FromCentre(e);
        _glide.Stop();
        _held = false;
        (_travel, _speed) = (0, 0);
        _down = v.Length < Radius * HoleShare ? Key.Centre
            : Math.Abs(v.X) > Math.Abs(v.Y) ? v.X > 0 ? Key.Next : Key.Previous : v.Y < 0 ? Key.Menu : Key.PlayPause;
        _angle = _down == Key.Centre ? null : Degrees(v);
        _lastTime = Environment.TickCount64;
        CaptureMouse();
        _hold.Start();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_angle is not { } old || !IsMouseCaptured) return;
        var now = Degrees(FromCentre(e));
        var delta = Math.IEEERemainder(now - old, 360);
        if (delta == 0) return;
        _angle = now;
        _travel += Math.Abs(delta);
        var time = Environment.TickCount64;
        _speed = _speed * 0.6 + 0.4 * delta / Math.Max(0.008, (time - _lastTime) / 1000.0);
        _lastTime = time;
        if (_travel > 6) { if (_down != null) { _down = null; InvalidateVisual(); } Turn(delta); }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        _hold.Stop();
        var key = _down;
        (_down, _angle) = (null, null);
        InvalidateVisual();
        e.Handled = true;
        if (key is { } k) { if (!_held) { Tick(); Pressed?.Invoke(k); } }
        else if (Environment.TickCount64 - _lastTime < 60 && Math.Abs(_speed) > 200) { _speed = Math.Clamp(_speed, -1400, 1400); _glide.Start(); }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e) { Step(e.Delta > 0 ? -1 : 1); e.Handled = true; }

    private void Turn(double degrees)
    {
        _rest += degrees;
        var steps = (int)(_rest / StepDegrees);
        if (steps == 0) return;
        _rest -= steps * StepDegrees;
        // The faster the finger, the more rows each step covers.
        var boost = Math.Abs(_speed) switch { > 1100 => 6, > 800 => 3, > 550 => 2, _ => 1 };
        Step(steps * boost);
    }

    private void Step(int steps) { Tick(); Turned?.Invoke(steps); }

    // ---- sound ---------------------------------------------------------------------------------

    private static readonly SoundPlayer Click = new(ClickSound());
    private static long _lastClick;

    private void Tick()
    {
        var now = Environment.TickCount64;
        if (!Clicks || now - _lastClick < 28) return;
        _lastClick = now;
        try { Click.Play(); } catch (InvalidOperationException) { } // device held exclusively: stay quiet
    }

    /// <summary>A 4 ms damped knock as a WAV in memory.</summary>
    private static MemoryStream ClickSound()
    {
        const int rate = 44100, count = 700;
        var wav = new MemoryStream();
        var w = new BinaryWriter(wav);
        w.Write("RIFF"u8); w.Write(36 + count * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(count * 2);
        for (var i = 0; i < count; i++)
        {
            var t = i / (double)rate;
            w.Write((short)(5200 * Math.Exp(-t * 900) * (Math.Sin(2 * Math.PI * 2300 * t) + 0.5 * Math.Sin(2 * Math.PI * 4100 * t))));
        }
        wav.Position = 0;
        return wav;
    }

    // ---- drawing -------------------------------------------------------------------------------

    private static readonly Typeface Face = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x8F, 0x96, 0xA0));

    protected override void OnRender(DrawingContext dc)
    {
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double r = Radius, hole = r * HoleShare;
        dc.DrawEllipse(new LinearGradientBrush(Color.FromArgb(0x90, 0, 0, 0), Color.FromArgb(0xA0, 255, 255, 255), 90), null, c, r, r); // groove in the case
        dc.DrawEllipse(new LinearGradientBrush(Color.FromRgb(0xFD, 0xFD, 0xFE), Color.FromRgb(0xE4, 0xE7, 0xEB), 90), null, c, r - 1.5, r - 1.5);
        if (_down is { } k && k != Key.Centre)
        {
            var at = k switch { Key.Menu => new Vector(0, -1), Key.PlayPause => new Vector(0, 1), Key.Next => new Vector(1, 0), _ => new Vector(-1, 0) };
            var glow = new RadialGradientBrush(Color.FromArgb(0x50, 0x40, 0x60, 0x90), Color.FromArgb(0, 0x40, 0x60, 0x90));
            var spot = c + at * r * 0.68;
            dc.PushClip(new EllipseGeometry(c, r - 2, r - 2));
            dc.DrawEllipse(glow, null, spot, r * 0.5, r * 0.5);
            dc.Pop();
        }
        var pressed = _down == Key.Centre;
        dc.DrawEllipse(new LinearGradientBrush(Color.FromArgb(0x70, 0x30, 0x38, 0x44), Color.FromArgb(0xC0, 255, 255, 255), 90), null, c, hole + 1.5, hole + 1.5);
        dc.DrawEllipse(new LinearGradientBrush(pressed ? Color.FromRgb(0xB4, 0xBA, 0xC2) : Color.FromRgb(0xCF, 0xD3, 0xD9), pressed ? Color.FromRgb(0xD0, 0xD4, 0xDA) : Color.FromRgb(0xF2, 0xF4, 0xF6), 90), null, c, hole, hole);

        var menu = new FormattedText("MENU", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, r * 0.125, Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(menu, new Point(c.X - menu.Width / 2, c.Y - r * 0.8 - menu.Height / 2));
        Glyph(dc, "I.Next", c + new Vector(r * 0.78, 0), r * 0.0095);
        Glyph(dc, "I.Previous", c - new Vector(r * 0.78, 0), r * 0.0095);
        Glyph(dc, "I.Play", c + new Vector(-r * 0.075, r * 0.79), r * 0.0082);
        Glyph(dc, "I.Pause", c + new Vector(r * 0.085, r * 0.79), r * 0.0082);
    }

    private void Glyph(DrawingContext dc, string key, Point at, double scale)
    {
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, at.X - 12 * scale, at.Y - 12 * scale));
        dc.DrawGeometry(Ink, null, (Geometry)FindResource(key));
        dc.Pop();
    }
}
