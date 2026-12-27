using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OldPlayer.App.ViewModels;
using OldPlayer.Core;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Visuals;

namespace OldPlayer.App.Controls;

/// <summary>Studio-style VU/Peak, 48-band spectrum and spectrogram panel tinted with the active skin.</summary>
public sealed class MeterPanel : FrameworkElement
{
    private readonly MeterAnalyser _analyser = new();
    private readonly float[] _left = new float[1024], _right = new float[1024];
    private readonly DispatcherTimer _timer;
    private MeterFrame _frame;
    private DateTime _lastTick = DateTime.UtcNow;
    private MainViewModel? _model;

    public MeterPanel()
    {
        _frame = _analyser.Snapshot();
        MinHeight = 68;
        Height = 88;
        ClipToBounds = true;
        System.Windows.Automation.AutomationProperties.SetName(this, Tr("音频仪表", "Audio meters"));
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) => OnTick();
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => { _timer.Stop(); _model = null; };
        IsVisibleChanged += (_, _) => UpdateTimer();
        DataContextChanged += (_, _) => Attach();
        MouseRightButtonUp += (_, e) =>
        {
            if (_model is not { } m) return;
            var menu = new ContextMenu();
            foreach (var (mode, label) in new[]
            {
                (MeterMode.VuPeak, Tr("VU 与峰值表", "VU & Peak")),
                (MeterMode.Spectrum, Tr("频谱", "Spectrum")),
                (MeterMode.Spectrogram, Tr("声谱图", "Spectrogram")),
                (MeterMode.All, Tr("全部显示", "All meters")),
                (MeterMode.Off, Tr("关闭仪表", "Hide meters")),
            })
            {
                var mi = new MenuItem { Header = label, IsChecked = m.MeterMode == mode };
                mi.Click += (_, _) => m.SetMeterMode(mode);
                menu.Items.Add(mi);
            }
            menu.IsOpen = true;
            e.Handled = true;
        };
    }

    private void Attach()
    {
        _model = DataContext as MainViewModel;
        UpdateTimer();
    }

    private void UpdateTimer()
    {
        if (IsVisible && _model != null)
        {
            _timer.Interval = TimeSpan.FromMilliseconds(_model.Look.LowSpecMode ? 66 : 33);
            _lastTick = DateTime.UtcNow;
            if (!_timer.IsEnabled) _timer.Start();
        }
        else _timer.Stop();
    }

    private void OnTick()
    {
        if (_model is not { } m) return;
        _timer.Interval = TimeSpan.FromMilliseconds(m.Look.LowSpecMode ? 66 : 33);
        var now = DateTime.UtcNow;
        var dt = (now - _lastTick).TotalSeconds;
        _lastTick = now;
        var engine = m.Player.Engine;
        if (engine.State == PlaybackState.Paused)
        {
            _frame = _analyser.Step(_left, _right, engine.Tap.SampleRate, dt, freeze: true);
            return;
        }
        if (!engine.SnapshotAudible(_left, _right))
        {
            Array.Clear(_left);
            Array.Clear(_right);
        }
        _frame = _analyser.Step(_left, _right, engine.Tap.SampleRate, dt);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 40 || h < 24 || _model is not { } m) return;

        var mode = m.MeterMode == MeterMode.Off ? MeterMode.All : m.MeterMode;
        var bg = TryFindResource("Bar.Back") as Brush ?? new SolidColorBrush(Color.FromRgb(0x14, 0x17, 0x1C));
        var accent = (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Color.FromRgb(0x2E, 0x9D, 0xBE);
        var dim = TryFindResource("Chrome.Dim") as Brush ?? new SolidColorBrush(Color.FromRgb(0x98, 0xA4, 0xB3));
        var line = TryFindResource("Pane.Line") as Brush ?? new SolidColorBrush(Color.FromArgb(0x45, 0x80, 0x90, 0xA0));
        var accentBrush = new SolidColorBrush(accent);
        dc.DrawRectangle(bg, new Pen(line, 1), new Rect(0.5, 0.5, Math.Max(0, w - 1), Math.Max(0, h - 1)));

        switch (mode)
        {
            case MeterMode.VuPeak:
                DrawVuPeak(dc, new Rect(10, 6, w - 20, h - 12), accent, dim);
                break;
            case MeterMode.Spectrum:
                DrawSpectrum(dc, new Rect(8, 6, w - 16, h - 12), accentBrush, dim);
                break;
            case MeterMode.Spectrogram:
                DrawSpectrogram(dc, new Rect(8, 6, w - 16, h - 12), accent);
                break;
            default:
                var third = (w - 32) / 3.0;
                DrawVuPeak(dc, new Rect(8, 6, third, h - 12), accent, dim);
                DrawSpectrum(dc, new Rect(16 + third, 6, third, h - 12), accentBrush, dim);
                DrawSpectrogram(dc, new Rect(24 + third * 2, 6, third, h - 12), accent);
                break;
        }
    }

    private void DrawVuPeak(DrawingContext dc, Rect r, Color accent, Brush dim)
    {
        if (r.Width < 30 || r.Height < 20) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var tf = new Typeface("Segoe UI, Microsoft YaHei UI");
        var barH = Math.Clamp((r.Height - 28) / 2.0, 6, 16);
        var labelW = 16.0;
        var meterW = Math.Max(10, r.Width - labelW - 58);

        void Channel(string tag, double y, float vu, float peak, float hold, bool clip)
        {
            dc.DrawText(new FormattedText(tag, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 10, dim, dpi), new Point(r.Left, y + (barH - 12) * 0.5));
            var bx = r.Left + labelW;
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x90, 0xA0)), null, new Rect(bx, y, meterW, barH));

            var segs = Math.Max(8, (int)(meterW / 6));
            var segW = meterW / segs;
            for (var i = 0; i < segs; i++)
            {
                var frac = (i + 1) / (double)segs;
                if (frac > peak && frac > vu) continue;
                var col = frac > 0.9 ? Color.FromRgb(0xE8, 0x43, 0x43) : frac > 0.72 ? Color.FromRgb(0xF0, 0xB4, 0x29) : accent;
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(frac <= vu ? (byte)0xF0 : (byte)0xA0, col.R, col.G, col.B)), null, new Rect(bx + i * segW + 0.5, y + 1, Math.Max(1, segW - 1.5), barH - 2));
            }
            var hx = bx + Math.Clamp(hold, 0f, 1f) * meterW;
            dc.DrawRectangle(Brushes.White, null, new Rect(Math.Clamp(hx - 1, bx, bx + meterW - 2), y, 2, barH));
            var db = 20.0 * Math.Log10(Math.Max(vu, 1e-4));
            var dbText = vu < 1e-3 ? "-∞" : $"{db:+0;-0;0}dB";
            dc.DrawText(new FormattedText(dbText, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 9.5, dim, dpi), new Point(bx + meterW + 4, y + (barH - 12) * 0.5));
            var lamp = new SolidColorBrush(clip ? Color.FromRgb(0xFF, 0x3B, 0x3B) : Color.FromArgb(0x38, 0x80, 0x88, 0x90));
            dc.DrawEllipse(lamp, null, new Point(r.Right - 6, y + barH * 0.5), 3.5, 3.5);
        }

        dc.DrawText(new FormattedText("VU / PEAK", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 9, dim, dpi), new Point(r.Left, r.Top));
        Channel("L", r.Top + 14, _frame.VuLeft, _frame.PeakLeft, _frame.HoldLeft, _frame.ClipLeft);
        Channel("R", r.Top + 18 + barH, _frame.VuRight, _frame.PeakRight, _frame.HoldRight, _frame.ClipRight);
    }

    private void DrawSpectrum(DrawingContext dc, Rect r, Brush accent, Brush dim)
    {
        if (r.Width < 30 || r.Height < 20) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawText(new FormattedText(Tr("频谱", "SPECTRUM"), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI, Microsoft YaHei UI"), 9, dim, dpi), new Point(r.Left, r.Top));
        var top = r.Top + 13;
        var hh = Math.Max(4, r.Height - 13);
        var bands = _frame.Spectrum.Length;
        var step = r.Width / bands;
        var bw = Math.Max(1.0, step * 0.72);
        for (var i = 0; i < bands; i++)
        {
            var x = r.Left + i * step;
            var bh = Math.Clamp(_frame.Spectrum[i], 0f, 1f) * hh;
            dc.DrawRectangle(accent, null, new Rect(x, top + hh - bh, bw, bh));
            var py = top + hh - Math.Clamp(_frame.SpectrumPeaks[i], 0f, 1f) * hh;
            dc.DrawRectangle(Brushes.White, null, new Rect(x, Math.Clamp(py - 1.5, top, top + hh - 1.5), bw, 1.5));
        }
    }

    private void DrawSpectrogram(DrawingContext dc, Rect r, Color accent)
    {
        if (r.Width < 30 || r.Height < 20) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var dim = TryFindResource("Pane.Dim") as Brush ?? Brushes.Gray;
        dc.DrawText(new FormattedText(Tr("声谱图", "SPECTROGRAM"), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI, Microsoft YaHei UI"), 9, dim, dpi), new Point(r.Left, r.Top));
        var top = r.Top + 13;
        var hh = Math.Max(4, r.Height - 13);
        const int cols = MeterAnalyser.SpectrogramColumns;
        const int bands = MeterAnalyser.SpectrumBands;
        var cw = r.Width / cols;
        var ch = hh / (double)bands;
        var head = _frame.SpectrogramHead;
        var data = _frame.Spectrogram;
        var stepY = _model?.Look.LowSpecMode == true ? 2 : 1;
        for (var c = 0; c < cols; c++)
        {
            var colIdx = (head + c) % cols;
            var offset = colIdx * bands;
            var x = r.Left + c * cw;
            for (var b = 0; b < bands; b += stepY)
            {
                var v = data[offset + b];
                if (v < 0.08f) continue;
                var col = v > 0.78f
                    ? Color.FromArgb((byte)(v * 255), 0xFF, 0xF0, 0xB8)
                    : Color.FromArgb((byte)(Math.Clamp(v, 0f, 1f) * 235), accent.R, accent.G, accent.B);
                var y = top + hh - (b + stepY) * ch;
                dc.DrawRectangle(new SolidColorBrush(col), null, new Rect(x, y, cw + 0.5, ch * stepY + 0.5));
            }
        }
    }
}
