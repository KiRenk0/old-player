using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OldPlayer.App.Services;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.App.Views;

public partial class SelfieSingWindow : Window
{
    private static SelfieSingWindow? _open;
    private readonly MainViewModel _model;
    private readonly SelfieCamera _camera;
    private readonly DispatcherTimer _beatTimer;
    private readonly float[] _left = new float[256];
    private readonly float[] _right = new float[256];
    private bool _mirror = true;
    private bool _fullScreen;
    private bool _hudHidden;
    private WindowStyle _savedStyle;
    private WindowState _savedState;
    private ResizeMode _savedResize;
    private double _smoothEnergy;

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
        _model = model;
        DataContext = model;
        InitializeComponent();

        _camera = new SelfieCamera(Dispatcher);
        _camera.FrameReady += src =>
        {
            CameraImage.Source = src;
            if (CameraImage.Visibility != Visibility.Visible)
            {
                CameraImage.Visibility = Visibility.Visible;
                FallbackStage.Visibility = Visibility.Collapsed;
            }
        };
        _camera.StatusChanged += msg => Dispatcher.BeginInvoke(() =>
        {
            CameraStatus.Text = msg;
            if (!string.IsNullOrEmpty(msg))
            {
                CameraImage.Visibility = Visibility.Collapsed;
                FallbackStage.Visibility = Visibility.Visible;
            }
        });

        _beatTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Render, (_, _) => UpdateBeatGlow(), Dispatcher);
        ApplyFilter(_model.SelfieFilter);

        Loaded += async (_, _) =>
        {
            _beatTimer.Start();
            await InitCamerasAsync();
        };
        Closed += (_, _) =>
        {
            _beatTimer.Stop();
            _camera.Dispose();
            if (ReferenceEquals(_open, this)) _open = null;
        };
    }

    private async Task InitCamerasAsync()
    {
        var cameras = await SelfieCamera.ListCamerasAsync();
        if (cameras.Count > 1)
        {
            CameraPicker.ItemsSource = cameras;
            CameraPicker.SelectedIndex = 0;
            CameraPicker.Visibility = Visibility.Visible;
        }
        var ok = await _camera.StartAsync(cameras.FirstOrDefault()?.Id);
        if (!ok)
        {
            CameraImage.Visibility = Visibility.Collapsed;
            FallbackStage.Visibility = Visibility.Visible;
        }
    }

    private async void OnCameraPicked(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || CameraPicker.SelectedItem is not CameraChoice c) return;
        await _camera.StartAsync(c.Id);
    }

    private void OnToggleMirror(object sender, RoutedEventArgs e)
    {
        _mirror = !_mirror;
        _camera.Mirror = _mirror;
        CameraScale.ScaleX = _mirror ? -1 : 1;
    }

    private void OnPickFilter(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id }) return;
        _model.SelfieFilter = id;
        ApplyFilter(id);
    }

    private void ApplyFilter(string rawId)
    {
        var id = SelfieFilters.Normalize(rawId);
        _camera.Monochrome = id == SelfieFilters.Noir;
        ScanlinesOverlay.Visibility = id == SelfieFilters.RetroKtv ? Visibility.Visible : Visibility.Collapsed;
        FilterOverlay.Fill = id switch
        {
            SelfieFilters.StageNeon => new LinearGradientBrush(
                Color.FromArgb(0x52, 0x7A, 0x00, 0xFF),
                Color.FromArgb(0x48, 0x00, 0xD4, 0xFF),
                45),
            SelfieFilters.RetroKtv => new LinearGradientBrush(
                Color.FromArgb(0x38, 0xFF, 0x33, 0x99),
                Color.FromArgb(0x38, 0x00, 0xCC, 0xFF),
                90),
            SelfieFilters.Noir => new SolidColorBrush(Color.FromArgb(0x22, 0x00, 0x00, 0x00)),
            SelfieFilters.WarmConcert => new RadialGradientBrush(
                Color.FromArgb(0x18, 0xFF, 0xC6, 0x5C),
                Color.FromArgb(0x68, 0x3A, 0x16, 0x04)),
            _ => Brushes.Transparent,
        };

        foreach (var btn in new[] { FilterNatural, FilterStage, FilterRetro, FilterNoir, FilterWarm })
        {
            var active = (string)btn.Tag == id;
            btn.Background = new SolidColorBrush(active ? Color.FromArgb(0xCC, 0xFF, 0x3B, 0x6B) : Color.FromArgb(0x4D, 0x1A, 0x20, 0x2E));
            btn.BorderBrush = new SolidColorBrush(active ? Color.FromRgb(0xFF, 0x8E, 0xA8) : Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        }
    }

    private void UpdateBeatGlow()
    {
        if (_model.Player.Engine.State != PlaybackState.Playing)
        {
            _smoothEnergy *= 0.85;
            if (_smoothEnergy < 0.01) BeatBorder.BorderBrush = Brushes.Transparent;
            return;
        }
        if (!_model.Player.Engine.SnapshotAudible(_left, _right)) return;
        double sum = 0;
        for (var i = 0; i < _left.Length; i++)
        {
            var s = 0.5 * (_left[i] + _right[i]);
            sum += s * s;
        }
        var rms = Math.Sqrt(sum / _left.Length);
        var target = Math.Clamp(rms * 3.0, 0, 1);
        _smoothEnergy += (target - _smoothEnergy) * (target > _smoothEnergy ? 0.5 : 0.14);

        var alpha = (byte)(Math.Clamp(_smoothEnergy, 0, 1) * 190);
        var color = _model.SelfieFilter switch
        {
            SelfieFilters.StageNeon => Color.FromArgb(alpha, 0x00, 0xE5, 0xFF),
            SelfieFilters.RetroKtv => Color.FromArgb(alpha, 0xFF, 0xE0, 0x66),
            SelfieFilters.Noir => Color.FromArgb(alpha, 0xEE, 0xEE, 0xEE),
            SelfieFilters.WarmConcert => Color.FromArgb(alpha, 0xFF, 0xA8, 0x3C),
            _ => Color.FromArgb(alpha, 0xFF, 0x4D, 0x88),
        };
        BeatBorder.BorderBrush = new SolidColorBrush(color);
    }

    private void OnToggleHud(object sender, RoutedEventArgs e)
    {
        _hudHidden = !_hudHidden;
        TopHud.Visibility = _hudHidden ? Visibility.Collapsed : Visibility.Visible;
        BottomHud.Visibility = _hudHidden ? Visibility.Collapsed : Visibility.Visible;
        ShowHudBtn.Visibility = _hudHidden ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnToggleFullScreen(object sender, RoutedEventArgs e) => SetFullScreen(!_fullScreen);

    private void SetFullScreen(bool on)
    {
        if (on == _fullScreen) return;
        _fullScreen = on;
        if (on)
        {
            _savedStyle = WindowStyle;
            _savedState = WindowState;
            _savedResize = ResizeMode;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = _savedStyle;
            ResizeMode = _savedResize;
            WindowState = _savedState;
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_fullScreen) SetFullScreen(false);
            else Close();
            e.Handled = true;
        }
        else if (e.Key == Key.F11)
        {
            SetFullScreen(!_fullScreen);
            e.Handled = true;
        }
        else if (e.Key == Key.Space)
        {
            _model.PlayPauseCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnSeekStart(object sender, MouseButtonEventArgs e) => _model.BeginSeek();
    private void OnSeekEnd(object sender, MouseButtonEventArgs e) => _model.EndSeek();
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
