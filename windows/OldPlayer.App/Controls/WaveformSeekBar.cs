using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OldPlayer.App.ViewModels;

namespace OldPlayer.App.Controls;

/// <summary>
/// A seek bar that shows the song's waveform when enabled. Off by default: skins keep their original SeekSlider untouched.
/// </summary>
public sealed class WaveformSeekBar : FrameworkElement
{
    public static readonly DependencyProperty ProgressProperty =
        DependencyProperty.Register(nameof(Progress), typeof(double), typeof(WaveformSeekBar),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PeaksProperty =
        DependencyProperty.Register(nameof(Peaks), typeof(float[]), typeof(WaveformSeekBar),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowBarProperty =
        DependencyProperty.Register(nameof(ShowBar), typeof(bool), typeof(WaveformSeekBar),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, Math.Clamp(value, 0, 1)); }
    public float[]? Peaks { get => (float[]?)GetValue(PeaksProperty); set => SetValue(PeaksProperty, value); }
    public bool ShowBar { get => (bool)GetValue(ShowBarProperty); set => SetValue(ShowBarProperty, value); }

    private bool _dragging;
    private double _hover = -1;

    public WaveformSeekBar()
    {
        Cursor = Cursors.Hand;
        ToolTip = Tr("点击或拖动以调整进度", "Click or drag to seek");
        System.Windows.Automation.AutomationProperties.SetName(this, Tr("波形进度条", "Waveform seek bar"));
        MouseLeftButtonDown += (_, e) =>
        {
            if (ActualWidth <= 0) return;
            _dragging = true;
            CaptureMouse();
            (DataContext as MainViewModel)?.BeginSeek();
            Progress = Math.Clamp(e.GetPosition(this).X / ActualWidth, 0, 1);
            e.Handled = true;
        };
        MouseMove += (_, e) =>
        {
            if (ActualWidth <= 0) return;
            var x = Math.Clamp(e.GetPosition(this).X / ActualWidth, 0, 1);
            _hover = x;
            if (_dragging) Progress = x;
            InvalidateVisual();
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();
            (DataContext as MainViewModel)?.EndSeek();
            e.Handled = true;
        };
        MouseLeave += (_, _) => { _hover = -1; InvalidateVisual(); };
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 4 || h < 4) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

        var fillBrush = TryFindResource("Accent") as Brush ?? new SolidColorBrush(Color.FromRgb(0x2E, 0x9D, 0xBE));
        var backBrush = TryFindResource("Seek.Track") as Brush ?? new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x90, 0xA0));
        var dimBrush = new SolidColorBrush(Color.FromArgb(0x90, 0x88, 0x96, 0xA6));
        if (backBrush is SolidColorBrush sc)
            dimBrush = new SolidColorBrush(Color.FromArgb(0xB8, (byte)(sc.Color.R + 40 > 255 ? 255 : sc.Color.R + 40), (byte)(sc.Color.G + 40 > 255 ? 255 : sc.Color.G + 40), (byte)(sc.Color.B + 40 > 255 ? 255 : sc.Color.B + 40)));

        var peaks = Peaks;
        var count = peaks is { Length: > 8 } ? peaks.Length : 120;
        var step = w / count;
        var barW = Math.Max(1.0, step * 0.68);
        var midY = h * 0.5;
        var maxHalf = Math.Max(2.0, h * 0.44);
        var cut = Progress * w;

        for (var i = 0; i < count; i++)
        {
            var mag = peaks is { Length: > 8 } ? Math.Clamp(peaks[i], 0.08f, 1f) : 0.28f + 0.36f * MathF.Abs(MathF.Sin(i * 0.37f));
            var half = mag * maxHalf;
            var x = i * step + (step - barW) * 0.5;
            var played = x + barW * 0.5 <= cut;
            dc.DrawRectangle(played ? fillBrush : dimBrush, null, new Rect(x, midY - half, barW, half * 2));
        }

        if (_hover >= 0 && _hover <= 1)
        {
            var hx = _hover * w;
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)), null, new Rect(hx - 0.5, 0, 1, h));
        }
        dc.DrawRectangle(Brushes.White, null, new Rect(Math.Clamp(cut - 1, 0, Math.Max(0, w - 2)), 0, 2, h));
    }
}
