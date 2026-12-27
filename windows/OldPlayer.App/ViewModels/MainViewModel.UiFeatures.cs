using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using OldPlayer.App.Views;
using OldPlayer.Core;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;
using OldPlayer.Core.Visuals;

namespace OldPlayer.App.ViewModels;

/// <summary>Stage 5 UI state: meters, waveform seek bar, WMP panel layout, optional appearance and taskbar player.</summary>
public sealed partial class MainViewModel
{
    private readonly LinkedList<(string Key, float[] Peaks)> _waveformOrder = [];
    private readonly Dictionary<string, LinkedListNode<(string Key, float[] Peaks)>> _waveformCache = [];
    private CancellationTokenSource? _waveformCancel;
    private float[]? _currentWaveform;
    private AccentPalette? _coverPalette;

    public MeterMode MeterMode => Enum.TryParse<MeterMode>(Settings.MeterMode, true, out var m) ? m : MeterMode.Off;
    public bool MetersVisible => MeterMode != MeterMode.Off;
    public bool WaveformSeek => Settings.WaveformSeek;
    public float[]? CurrentWaveform => _currentWaveform;
    public WmpLayout WmpLayout => WmpLayout.Parse(Settings.WmpLayout);
    public LookPrefs Look => Settings.Look;
    public AccentPalette? CoverPalette => _coverPalette;
    public bool ImmersiveMode => Settings.Look.ImmersiveMode;
    public bool TaskbarPlayerEnabled => Settings.TaskbarPlayer;

    public event Action? AppearanceChanged;
    public event Action? LayoutChanged;

    public void SetMeterMode(MeterMode mode)
    {
        Settings.MeterMode = mode.ToString();
        Settings.Save();
        OnPropertyChanged(nameof(MeterMode));
        OnPropertyChanged(nameof(MetersVisible));
        LayoutChanged?.Invoke();
    }

    public void SetWaveformSeek(bool on)
    {
        Settings.WaveformSeek = on;
        Settings.Save();
        OnPropertyChanged(nameof(WaveformSeek));
        if (on) RefreshWaveformForCurrent();
        else { _waveformCancel?.Cancel(); _currentWaveform = null; OnPropertyChanged(nameof(CurrentWaveform)); }
    }

    public void UpdateWmpLayout(WmpLayout layout)
    {
        Settings.WmpLayout = layout.IsDefault ? "" : layout.Write();
        Settings.Save();
        OnPropertyChanged(nameof(WmpLayout));
        LayoutChanged?.Invoke();
    }

    public void UpdateLook(LookPrefs look)
    {
        var hadLowSpec = Settings.Look.LowSpecMode;
        Settings.Look = look;
        Settings.Save();
        if (look.LowSpecMode && !hadLowSpec)
        {
            VizLowRes = true;
            SetLyricLook(LyricLook with { Blur = false, Glow = false });
        }
        OnPropertyChanged(nameof(Look));
        OnPropertyChanged(nameof(ImmersiveMode));
        if (look.CoverColor) RefreshCoverPaletteForCurrent();
        else { _coverPalette = null; OnPropertyChanged(nameof(CoverPalette)); }
        AppearanceChanged?.Invoke();
    }

    [RelayCommand]
    private void ToggleImmersiveMode() => UpdateLook(Look with { ImmersiveMode = !Look.ImmersiveMode });

    public void SetTaskbarPlayer(bool on, bool? right = null)
    {
        Settings.TaskbarPlayer = on;
        if (right is { } r) Settings.TaskbarPlayerRight = r;
        Settings.Save();
        OnPropertyChanged(nameof(TaskbarPlayerEnabled));
        TaskbarPlayer.Update(this);
    }

    /// <summary>Called when the current track changes to compute waveform or cover accent only if enabled.</summary>
    internal void OnTrackStage5(Track? track)
    {
        if (Settings.WaveformSeek) RefreshWaveformForCurrent(track);
        else { _currentWaveform = null; OnPropertyChanged(nameof(CurrentWaveform)); }

        if (Settings.Look.CoverColor) RefreshCoverPaletteForCurrent(track);
        else if (_coverPalette != null) { _coverPalette = null; OnPropertyChanged(nameof(CoverPalette)); AppearanceChanged?.Invoke(); }
    }

    private void RefreshWaveformForCurrent(Track? target = null)
    {
        _waveformCancel?.Cancel();
        var track = target ?? Current;
        if (track is null || track.IsNetwork || CdDrive.IsCd(track.Uri))
        {
            _currentWaveform = null;
            OnPropertyChanged(nameof(CurrentWaveform));
            return;
        }
        var key = $"{track.Uri}|{track.CueStartMs}|{track.CueEndMs}";
        if (_waveformCache.TryGetValue(key, out var node))
        {
            _waveformOrder.Remove(node);
            _waveformOrder.AddFirst(node);
            _currentWaveform = node.Value.Peaks;
            OnPropertyChanged(nameof(CurrentWaveform));
            return;
        }

        var cts = new CancellationTokenSource();
        _waveformCancel = cts;
        var token = cts.Token;
        _ = Task.Run(() =>
        {
            try
            {
                using var dec = Player.OpenApart(track);
                var ch = Math.Max(1, dec.Info.Channels);
                var rate = Math.Max(8000, dec.Info.SampleRate);
                dec.ConfigureOutput(rate, ch);
                var startSec = track.CueStartMs > 0 ? track.CueStartMs / 1000.0 : 0.0;
                var endSec = track.CueEndMs is > 0 ? track.CueEndMs.Value / 1000.0 : dec.Info.Duration.TotalSeconds;
                var spanSec = Math.Max(0.5, endSec - startSec);
                var totalFrames = Math.Max(1, (long)(spanSec * rate));
                var builder = new WaveformBuilder(totalFrames, WaveformPeaks.DefaultBuckets);
                var buf = new float[8192 * ch];
                if (startSec > 0) dec.Seek(TimeSpan.FromSeconds(startSec));
                long doneFrames = 0;
                while (!token.IsCancellationRequested && doneFrames < totalFrames)
                {
                    var n = dec.Read(buf);
                    if (n <= 0) break;
                    var frames = n / ch;
                    builder.Add(buf.AsSpan(0, n), ch);
                    doneFrames += frames;
                }
                if (token.IsCancellationRequested) return;
                var peaks = builder.Build();
                _ui.BeginInvoke(() =>
                {
                    if (token.IsCancellationRequested) return;
                    if (_waveformCache.Count >= 24 && _waveformOrder.Last is { } last)
                    {
                        _waveformCache.Remove(last.Value.Key);
                        _waveformOrder.RemoveLast();
                    }
                    var fresh = _waveformOrder.AddFirst((key, peaks));
                    _waveformCache[key] = fresh;
                    _currentWaveform = peaks;
                    OnPropertyChanged(nameof(CurrentWaveform));
                });
            }
            catch (Exception e) when (e is DecoderException or IOException or OperationCanceledException or UnauthorizedAccessException) { }
        }, token);
    }

    private void RefreshCoverPaletteForCurrent(Track? target = null)
    {
        var track = target ?? Current;
        if (track is null) { _coverPalette = null; OnPropertyChanged(nameof(CoverPalette)); AppearanceChanged?.Invoke(); return; }
        _ = Task.Run(async () =>
        {
            try
            {
                var bytes = await Player.CoverAsync(track);
                if (bytes is null || bytes.Length == 0)
                {
                    _ = _ui.BeginInvoke(() => { _coverPalette = null; OnPropertyChanged(nameof(CoverPalette)); AppearanceChanged?.Invoke(); });
                    return;
                }
                using var ms = new MemoryStream(bytes);
                var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var frame = dec.Frames[0];
                var scale = 64.0 / Math.Max(1, Math.Max(frame.PixelWidth, frame.PixelHeight));
                BitmapSource src = scale < 1 ? new TransformedBitmap(frame, new System.Windows.Media.ScaleTransform(scale, scale)) : frame;
                var conv = new FormatConvertedBitmap(src, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                int w = conv.PixelWidth, h = conv.PixelHeight;
                var bgra = new byte[w * h * 4];
                conv.CopyPixels(bgra, w * 4, 0);
                var rgba = new byte[bgra.Length];
                for (var i = 0; i < bgra.Length; i += 4)
                    (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = (bgra[i + 2], bgra[i + 1], bgra[i], bgra[i + 3]);
                var palette = CoverAccent.Extract(rgba, w, h);
                _ = _ui.BeginInvoke(() => { _coverPalette = palette; OnPropertyChanged(nameof(CoverPalette)); AppearanceChanged?.Invoke(); });
            }
            catch (Exception e) when (e is IOException or NotSupportedException or InvalidOperationException) { }
        });
    }
}
