using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OldPlayer.App.Controls;
using OldPlayer.App.Services;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Audio;

namespace OldPlayer.App.Views;

/// <summary>Selfie Sing: the camera with the lyrics on it, the volume of the vocals, and a button that records a clip.</summary>
public partial class SelfieSingWindow
{
    private static SelfieSingWindow? _open;
    /// <summary>For tests: neither camera nor microphone.</summary>
    internal static bool StageOnly;
    internal static void ToggleTake() => _open?.OnRecord(_open, new RoutedEventArgs());
    private readonly MainViewModel _model;
    private readonly SelfieCamera _camera;
    private readonly DispatcherTimer _frames;
    private List<CameraChoice> _cameras = [];
    private int _cameraIndex, _effect;
    private bool _fullScreen, _echoCancel = true;

    // Recording: the lyrics are drawn here, on the window's thread, and laid over the picture on the recorder's.
    private const int WordsHeight = 360;
    private readonly LyricsView _takeWords = new() { FontSize = 44, Plain = true, ActiveBrush = Brushes.White, Width = TakeRecorder.Width - 80, Height = WordsHeight };
    private readonly RenderTargetBitmap _wordsPicture = new(TakeRecorder.Width - 80, WordsHeight, 96, 96, PixelFormats.Pbgra32);
    private readonly Lock _wordsLock = new();
    private readonly byte[] _words = new byte[(TakeRecorder.Width - 80) * WordsHeight * 4];
    private byte[]? _backdrop;
    private TakeRecorder? _take;
    private bool _busy;
    private TimeSpan _lastFrame;

    public static void Open(MainViewModel model, Window? owner)
    {
        if (_open != null)
        {
            if (_open.WindowState == WindowState.Minimized) _open.WindowState = WindowState.Normal;
            _open.Activate();
            return;
        }
        _open = new SelfieSingWindow(model) { Owner = owner };
        _open.Show();
    }

    private SelfieSingWindow(MainViewModel model)
    {
        DataContext = _model = model;
        InitializeComponent();
        _takeWords.DataContext = model;
        _camera = new SelfieCamera(Dispatcher);
        _camera.FrameReady += picture =>
        {
            CameraImage.Source = picture;
            CameraImage.Visibility = Visibility.Visible;
        };
        _camera.StatusChanged += text => Dispatcher.BeginInvoke(() =>
        {
            CameraStatus.Text = text;
            if (text.Length > 0) CameraImage.Visibility = Visibility.Collapsed;
        });
        _frames = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => DrawWords(), Dispatcher) { IsEnabled = false };
        ShowEffect();
        ShowEcho();
        Loaded += async (_, _) =>
        {
            if (StageOnly) return;
            _cameras = await SelfieCamera.ListCamerasAsync();
            CameraButton.Visibility = _cameras.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            await _camera.StartAsync(_cameras.FirstOrDefault()?.Id);
        };
        Closing += async (_, e) =>
        {
            if (_take == null) return;
            e.Cancel = true; // the file has to be finished first
            await EndTake();
            Close();
        };
        Closed += (_, _) =>
        {
            _frames.Stop();
            _camera.Dispose();
            _open = null;
        };
    }

    private async void OnNextCamera(object sender, RoutedEventArgs e)
    {
        _cameraIndex = (_cameraIndex + 1) % _cameras.Count;
        await _camera.StartAsync(_cameras[_cameraIndex].Id);
    }

    private void OnEffect(object sender, RoutedEventArgs e)
    {
        _effect = (_effect + 1) % SelfieEffect.All.Length;
        ShowEffect();
        ShowEcho();
    }

    private void ShowEffect()
    {
        var effect = SelfieEffect.All[_effect];
        _camera.Effect = effect;
        EffectButton.Content = Tr($"效果：{effect.Chinese}", $"Effect: {effect.English}");
    }

    private void OnToggleEcho(object sender, RoutedEventArgs e)
    {
        _echoCancel = !_echoCancel;
        ShowEcho();
    }

    private void ShowEcho() =>
        EchoButton.Content = _echoCancel ? Tr("回声消除：开", "Echo cancel: On") : Tr("回声消除：关", "Echo cancel: Off");

    // ---- recording -----------------------------------------------------------------------------

    private async void OnRecord(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (_take != null) await EndTake();
            else await BeginTake();
        }
        finally { _busy = false; }
    }

    private async Task BeginTake()
    {
        Done.Visibility = Visibility.Collapsed;
        var title = string.Concat((_model.Current?.DisplayTitle ?? "Selfie Sing").Split(Path.GetInvalidFileNameChars())).Trim();
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Old Player", $"{title} {DateTime.Now:yyyy-MM-dd HH.mm.ss}.mp4");
        _backdrop = StagePicture();
        var take = new TakeRecorder(_model.Player.Engine, path, Compose);
        try
        {
            _takeWords.Measure(new Size(_takeWords.Width, _takeWords.Height));
            _takeWords.Arrange(new Rect(0, 0, _takeWords.Width, _takeWords.Height));
            _lastFrame = TimeSpan.Zero;
            DrawWords();
            await take.StartAsync(!StageOnly, _echoCancel);
        }
        catch (Exception x)
        {
            ErrorLog.Write("take", x.Message, x);
            take.Dispose();
            CameraStatus.Text = Tr($"无法录制：{x.Message}", $"Cannot record: {x.Message}");
            return;
        }
        _take = take;
        CameraStatus.Text = take.HasMicrophone ? "" : Tr("没有可用的麦克风，只录歌曲和画面", "No microphone: only the song and the picture are recorded");
        _frames.Start();
        TimeBadge.Visibility = Visibility.Visible;
        (RecordDot.Width, RecordDot.Height, RecordDot.CornerRadius) = (26, 26, new CornerRadius(6));
        if (_model is { IsPlaying: false, HasTrack: true }) _model.PlayPauseCommand.Execute(null);
    }

    private async Task EndTake()
    {
        if (_take is not { } take) return;
        _frames.Stop();
        TimeBadge.Visibility = Visibility.Collapsed;
        (RecordDot.Width, RecordDot.Height, RecordDot.CornerRadius) = (46, 46, new CornerRadius(23));
        try
        {
            await take.StopAsync();
            DoneText.Text = Tr($"已保存到 视频\\Old Player\\{Path.GetFileName(take.Path)}", $"Saved to Videos\\Old Player\\{Path.GetFileName(take.Path)}");
            Done.Tag = take.Path;
            Done.Visibility = Visibility.Visible;
        }
        catch (Exception x)
        {
            ErrorLog.Write("take", x.Message, x);
            CameraStatus.Text = Tr($"录制失败：{x.Message}", $"Recording failed: {x.Message}");
        }
        _take = null;
    }

    private void DrawWords()
    {
        if (_take is { } take)
        {
            TimeText.Text = take.Elapsed.ToString(@"m\:ss");
            var dt = _lastFrame == TimeSpan.Zero ? 0.033 : (take.Elapsed - _lastFrame).TotalSeconds;
            _lastFrame = take.Elapsed;
            _takeWords.Advance(_model, Math.Clamp(dt, 0, 0.1));
        }
        else _takeWords.Advance(_model, 0);
        _wordsPicture.Clear();
        _wordsPicture.Render(_takeWords);
        lock (_wordsLock) _wordsPicture.CopyPixels(_words, _wordsPicture.PixelWidth * 4, 0);
    }

    /// <summary>One picture of the recording, on its thread.</summary>
    private bool Compose(byte[] bgra)
    {
        const int width = TakeRecorder.Width, height = TakeRecorder.Height, left = 40, top = height - WordsHeight - 10;
        if (!_camera.CopyTo(bgra, width, height))
        {
            if (_backdrop is { } b) b.CopyTo(bgra, 0); else Array.Clear(bgra);
        }
        lock (_wordsLock)
            for (var y = height / 3; y < height; y++)
            {
                // Darker towards the bottom, so that the letters can be read.
                var shade = 256 - 150 * (y - height / 3) / (height - height / 3);
                var line = bgra.AsSpan(y * width * 4, width * 4);
                for (var i = 0; i < line.Length; i++) line[i] = (byte)(line[i] * shade >> 8);
                if (y < top || y >= top + WordsHeight) continue;
                var from = _words.AsSpan((y - top) * (width - 80) * 4, (width - 80) * 4);
                var to = line[(left * 4)..];
                for (var i = 0; i < from.Length; i += 4)
                {
                    var rest = 255 - from[i + 3];
                    if (rest == 255) continue;
                    for (var c = 0; c < 3; c++) to[i + c] = (byte)Math.Min(255, from[i + c] + to[i + c] * rest / 255);
                }
            }
        return true;
    }

    /// <summary>The blurred cover, for a recording without a camera.</summary>
    private byte[]? StagePicture()
    {
        if (_model.Backdrop is not { } cover) return null;
        var picture = new RenderTargetBitmap(TakeRecorder.Width, TakeRecorder.Height, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var scale = Math.Max(TakeRecorder.Width / cover.Width, TakeRecorder.Height / cover.Height);
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, TakeRecorder.Width, TakeRecorder.Height));
            dc.PushOpacity(0.7);
            dc.DrawImage(cover, new Rect((TakeRecorder.Width - cover.Width * scale) / 2, (TakeRecorder.Height - cover.Height * scale) / 2, cover.Width * scale, cover.Height * scale));
        }
        picture.Render(visual);
        var pixels = new byte[TakeRecorder.Width * TakeRecorder.Height * 4];
        picture.CopyPixels(pixels, TakeRecorder.Width * 4, 0);
        return pixels;
    }

    private void OnPlayTake(object sender, RoutedEventArgs e)
    {
        if (_model.IsPlaying) _model.PlayPauseCommand.Execute(null);
        Process.Start(new ProcessStartInfo((string)Done.Tag) { UseShellExecute = true })?.Dispose();
    }
    private void OnShowTake(object sender, RoutedEventArgs e) => Process.Start("explorer.exe", $"/select,\"{Done.Tag}\"")?.Dispose();
    private void OnDone(object sender, RoutedEventArgs e) => Done.Visibility = Visibility.Collapsed;

    // ---- window --------------------------------------------------------------------------------

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape when _fullScreen: case Key.F11:
                _fullScreen = !_fullScreen;
                (WindowStyle, ResizeMode) = _fullScreen ? (WindowStyle.None, ResizeMode.NoResize) : (WindowStyle.SingleBorderWindow, ResizeMode.CanResize);
                WindowState = _fullScreen ? WindowState.Maximized : WindowState.Normal;
                break;
            case Key.Escape: Close(); break;
            case Key.Space: _model.PlayPauseCommand.Execute(null); break;
            case Key.R: OnRecord(this, e); break;
            default: return;
        }
        e.Handled = true;
    }
}
