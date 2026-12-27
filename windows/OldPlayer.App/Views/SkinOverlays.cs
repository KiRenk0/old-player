using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using OldPlayer.App.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core;

namespace OldPlayer.App.Views;

/// <summary>
/// Attaches optional Stage 5 UI features (meters, waveform seek bar, WMP panel layout, background image,
/// cover accent, dark mode, custom font, immersive mode) to any SkinWindow without altering default skin XAML.
/// When every option is off / default, the window looks pixel-identical to before.
/// </summary>
internal sealed class SkinOverlays
{
    private readonly SkinWindow _window;
    private readonly MainViewModel _model;
    private readonly List<(SeekSlider Slider, WaveformSeekBar Wave, Panel Parent)> _seekPairs = [];
    private MeterPanel? _meter;
    private Grid? _meterHost;
    private RowDefinition? _meterRow;
    private Image? _bgImage;
    private Border? _immersivePill;
    private UIElement? _savedTabRow;
    private Visibility _savedTabVis;
    private FontFamily? _originalFont;
    private bool _attached;

    public SkinOverlays(SkinWindow window, MainViewModel model)
    {
        _window = window;
        _model = model;
        _window.Loaded += (_, _) => Attach();
        _window.Closed += (_, _) => Detach();
        _window.PreviewKeyDown += OnPreviewKey;
    }

    private void OnPreviewKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _model.Look.ImmersiveMode)
        {
            _model.ToggleImmersiveModeCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void Attach()
    {
        if (_attached) return;
        _attached = true;
        _originalFont = _window.FontFamily;
        _model.AppearanceChanged += ApplyAll;
        _model.LayoutChanged += ApplyAll;
        _model.PropertyChanged += OnModelProp;

        if (_model.WaveformSeek) EnsureSeekPairs();
        ApplyAll();
    }

    private void Detach()
    {
        _model.AppearanceChanged -= ApplyAll;
        _model.LayoutChanged -= ApplyAll;
        _model.PropertyChanged -= OnModelProp;
    }

    private void OnModelProp(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.WaveformSeek) or nameof(MainViewModel.MeterMode) or nameof(MainViewModel.Look) or nameof(MainViewModel.WmpLayout) or nameof(MainViewModel.ImmersiveMode))
            ApplyAll();
    }

    public void ApplyAll()
    {
        var look = _model.Look;
        // Fast exit: untouched default state does not mutate the visual tree.
        if (look.IsDefault && !_model.WaveformSeek && _model.MeterMode == MeterMode.Off && _model.WmpLayout.IsDefault && _meterHost == null && _bgImage == null && _immersivePill == null && _seekPairs.Count == 0)
            return;

        ApplyFontAndPalette(look);
        ApplyBackground(look);
        ApplyWaveformSeek(_model.WaveformSeek);
        ApplyMeters();
        ApplyWmpLayout();
        ApplyImmersive(look.ImmersiveMode);
    }

    private void ApplyFontAndPalette(LookPrefs look)
    {
        _window.FontFamily = string.IsNullOrWhiteSpace(look.CustomFont)
            ? (_originalFont ?? new FontFamily("Segoe UI, Microsoft YaHei UI"))
            : new FontFamily(look.CustomFont + ", Segoe UI, Microsoft YaHei UI");
        if (look.DarkMode || look.CoverColor || _paletteApplied)
        {
            App.RefreshAppearanceResources(_model);
            _paletteApplied = look.DarkMode || look.CoverColor;
        }
    }
    private bool _paletteApplied;

    private void ApplyBackground(LookPrefs look)
    {
        if (_window.Content is not Panel root) return;
        var valid = !string.IsNullOrWhiteSpace(look.BackgroundPath) && File.Exists(look.BackgroundPath);
        if (!valid)
        {
            if (_bgImage != null) { root.Children.Remove(_bgImage); _bgImage = null; }
            return;
        }
        if (_bgImage == null)
        {
            _bgImage = new Image
            {
                Stretch = Stretch.UniformToFill,
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
            };
            if (root is Grid g)
            {
                if (g.RowDefinitions.Count > 0) Grid.SetRowSpan(_bgImage, g.RowDefinitions.Count);
                if (g.ColumnDefinitions.Count > 0) Grid.SetColumnSpan(_bgImage, g.ColumnDefinitions.Count);
            }
            Panel.SetZIndex(_bgImage, -100);
            root.Children.Insert(0, _bgImage);
        }
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(look.BackgroundPath, UriKind.Absolute);
            bmp.DecodePixelWidth = look.LowSpecMode ? 640 : 1280;
            bmp.EndInit();
            bmp.Freeze();
            _bgImage.Source = bmp;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UriFormatException) { }
        _bgImage.Opacity = Math.Clamp(look.BackgroundOpacity, 0.05, 0.9);
        _bgImage.Effect = look.LowSpecMode || look.BackgroundBlur <= 0.5
            ? null
            : new BlurEffect { Radius = Math.Clamp(look.BackgroundBlur, 0, 36) };
    }

    private void EnsureSeekPairs()
    {
        if (_seekPairs.Count > 0 || _window.Content is not DependencyObject root) return;
        foreach (var slider in FindAll<SeekSlider>(root))
        {
            if (slider.Parent is not Panel parent) continue;
            var wave = new WaveformSeekBar
            {
                Height = Math.Max(18, slider.ActualHeight > 0 ? slider.ActualHeight : 20),
                Margin = slider.Margin,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Visibility = Visibility.Collapsed,
            };
            wave.SetBinding(WaveformSeekBar.ProgressProperty, new Binding(nameof(MainViewModel.Progress)) { Mode = BindingMode.TwoWay });
            wave.SetBinding(WaveformSeekBar.PeaksProperty, new Binding(nameof(MainViewModel.CurrentWaveform)));
            if (parent is Grid)
            {
                Grid.SetRow(wave, Grid.GetRow(slider));
                Grid.SetColumn(wave, Grid.GetColumn(slider));
                Grid.SetRowSpan(wave, Grid.GetRowSpan(slider));
                Grid.SetColumnSpan(wave, Grid.GetColumnSpan(slider));
            }
            else if (parent is DockPanel)
            {
                DockPanel.SetDock(wave, DockPanel.GetDock(slider));
            }
            var idx = parent.Children.IndexOf(slider);
            parent.Children.Insert(Math.Max(0, idx + 1), wave);
            _seekPairs.Add((slider, wave, parent));
        }
    }

    private void ApplyWaveformSeek(bool enabled)
    {
        if (enabled) EnsureSeekPairs();
        foreach (var (slider, wave, _) in _seekPairs)
        {
            slider.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
            wave.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void ApplyMeters()
    {
        var layout = _model.WmpLayout;
        var metersSpec = layout.Get(WmpPanelId.Meters);
        var show = _model.MeterMode != MeterMode.Off || metersSpec.Visible;
        if (!show)
        {
            if (_meterHost != null && _meterRow != null)
            {
                _meter!.Visibility = Visibility.Collapsed;
                _meterRow.Height = new GridLength(0);
            }
            return;
        }
        if (_window.Content is not Grid root || root.RowDefinitions.Count < 3) return;
        if (_meter == null)
        {
            _meterHost = root;
            _meter = new MeterPanel { DataContext = _model, Margin = new Thickness(6, 2, 6, 2) };
            _meterRow = new RowDefinition { Height = new GridLength(88) };
            var insertAt = Math.Max(0, root.RowDefinitions.Count - 1);
            root.RowDefinitions.Insert(insertAt, _meterRow);
            foreach (UIElement child in root.Children)
            {
                var r = Grid.GetRow(child);
                if (r >= insertAt) Grid.SetRow(child, r + 1);
            }
            Grid.SetRow(_meter, insertAt);
            Grid.SetColumnSpan(_meter, Math.Max(1, root.ColumnDefinitions.Count));
            root.Children.Add(_meter);
        }
        var top = metersSpec.Dock == "top";
        _meter.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        _meter.Visibility = Visibility.Visible;
        _meterRow!.Height = new GridLength(88);
    }

    private void ApplyWmpLayout()
    {
        var layout = _model.WmpLayout;
        if (_window.Content is not DependencyObject root) return;
        var queueVisible = layout.Get(WmpPanelId.Queue).Visible;
        foreach (var np in FindAll<NowPlayingPane>(root))
            np.ShowsQueue = queueVisible && _window is not Wmp12Window;
        var navVisible = layout.Get(WmpPanelId.Nav).Visible;
        if (_window is Wmp9Window && _window.Content is Grid g && g.RowDefinitions.Count >= 3)
        {
            foreach (var inner in FindAll<Grid>(g))
            {
                if (inner.ColumnDefinitions.Count == 3 && inner.ColumnDefinitions[0].Width.Value > 80 && inner.ColumnDefinitions[0].Width.Value < 200)
                {
                    inner.ColumnDefinitions[0].Width = new GridLength(navVisible ? 156 : 0);
                    break;
                }
            }
        }
        if (_window is Wmp12Window && _window.Content is Grid g12)
        {
            foreach (var inner in FindAll<Grid>(g12))
            {
                if (inner.ColumnDefinitions.Count == 3 && inner.ColumnDefinitions[2].Width.Value > 180)
                {
                    inner.ColumnDefinitions[2].Width = new GridLength(queueVisible ? 250 : 0);
                    break;
                }
            }
        }
    }

    private void ApplyImmersive(bool on)
    {
        if (_window.Content is not Grid root || root.RowDefinitions.Count < 3) return;
        if (on)
        {
            if (_savedTabRow == null)
            {
                foreach (UIElement el in root.Children)
                {
                    if (Grid.GetRow(el) == 1 && el is FrameworkElement fe && fe.ActualHeight >= 22 && fe.ActualHeight <= 48)
                    {
                        _savedTabRow = el;
                        _savedTabVis = el.Visibility;
                        break;
                    }
                }
            }
            if (_savedTabRow != null) _savedTabRow.Visibility = Visibility.Collapsed;
            if (_immersivePill == null)
            {
                var btn = new Button
                {
                    Content = Tr("退出沉浸 (Esc)", "Exit immersive (Esc)"),
                    FontSize = 11, Padding = new Thickness(10, 4, 10, 4),
                    Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x18, 0x1E, 0x26)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand, Focusable = false,
                };
                btn.Click += (_, _) => _model.ToggleImmersiveModeCommand.Execute(null);
                _immersivePill = new Border { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 12, 0), Child = btn };
                Grid.SetRow(_immersivePill, 2);
                Grid.SetColumnSpan(_immersivePill, Math.Max(1, root.ColumnDefinitions.Count));
                Panel.SetZIndex(_immersivePill, 500);
                root.Children.Add(_immersivePill);
            }
            _immersivePill.Visibility = Visibility.Visible;
        }
        else
        {
            if (_savedTabRow != null) { _savedTabRow.Visibility = _savedTabVis; _savedTabRow = null; }
            if (_immersivePill != null) _immersivePill.Visibility = Visibility.Collapsed;
        }
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var sub in FindAll<T>(child)) yield return sub;
        }
    }
}
