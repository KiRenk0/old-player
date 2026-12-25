using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OldPlayer.App.ViewModels;
using OldPlayer.App.Visuals;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Visuals;
using OpenTK.Wpf;

namespace OldPlayer.App.Controls;

/// <summary>The visualiser. Click for the next effect, double-click for full screen.</summary>
public sealed class VizView : Border
{
    private readonly AudioAnalyzer _audio = new();
    private GLWpfControl? _gl;
    private VizRenderer? _renderer;
    private VizPreset? _shown;
    private bool _shownLowRes;
    private int _shownWidth, _shownHeight;
    private bool _failed;

    public static readonly DependencyProperty ClickChangesProperty =
        DependencyProperty.Register(nameof(ClickChanges), typeof(bool), typeof(VizView), new PropertyMetadata(true));
    public bool ClickChanges { get => (bool)GetValue(ClickChangesProperty); set => SetValue(ClickChangesProperty, value); }

    private MainViewModel? Model => DataContext as MainViewModel;

    public VizView()
    {
        Background = Brushes.Black;
        ClipToBounds = true;
        Loaded += (_, _) => Start();
        Unloaded += (_, _) => Shut();
        IsVisibleChanged += (_, _) => { if (_gl != null) _gl.RenderContinuously = IsVisible; };
    }

    private void Start()
    {
        if (_gl != null || _failed) return;
        try
        {
            _gl = new GLWpfControl();
            _gl.Start(new GLWpfControlSettings { MajorVersion = 3, MinorVersion = 3, RenderContinuously = IsVisible });
            _gl.Render += Draw;
            Child = _gl;
        }
        catch (Exception e) { Fail(e); }
    }

    private void Draw(TimeSpan elapsed)
    {
        if (Model is not { } model || _gl is null || _failed) return;
        int w = _gl.FrameBufferWidth, h = _gl.FrameBufferHeight;
        if (w < 2 || h < 2) return;
        var engine = model.Player.Engine;
        var preset = model.CurrentViz;
        var lowRes = model.VizLowRes;
        var paused = engine.State == PlaybackState.Paused;
        var changed = !ReferenceEquals(_shown, preset) || _shownLowRes != lowRes || _shownWidth != w || _shownHeight != h;
        if (paused)
        {
            // Freeze the current frame and analyser state while paused; redraw only if preset, quality, or size changes.
            if (!changed) return;
        }
        else
        {
            _audio.Update(engine.SnapshotAudible, engine.Tap.SampleRate, preset.BarCount, elapsed.TotalSeconds);
            if (_audio.Idle && !changed) return; // the last picture stays up at no cost
        }
        try
        {
            _renderer ??= new VizRenderer(Path.Combine(AppContext.BaseDirectory, "shared", "shaders"), model.Viz, Environment.TickCount);
            _renderer.Render(preset, _audio, _gl.Framebuffer, w, h, paused ? 0 : elapsed.TotalSeconds, lowRes);
            _shown = preset;
            _shownLowRes = lowRes;
            (_shownWidth, _shownHeight) = (w, h);
        }
        catch (InvalidOperationException e) { Fail(e); }
    }

    /// <summary>No OpenGL 3.3 or no WPF interop on this graphics driver: say so and keep the music going.</summary>
    private void Fail(Exception e)
    {
        _failed = true;
        App.Log(e);
        Dispatcher.BeginInvoke(() =>
        {
            Shut();
            Child = new TextBlock
            {
                Text = Tr($"此显卡驱动无法显示动效\n{e.Message}", $"This graphics driver cannot show the visualisation\n{e.Message}"), Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20),
            };
        });
    }

    private void Shut()
    {
        if (_gl is null) return;
        _gl.Render -= Draw;
        Child = null;
        _renderer = null; // its GL objects go with the control's context
        _gl.Dispose();
        _gl = null;
        _shown = null;
        _shownWidth = _shownHeight = 0;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!ClickChanges || Model is not { } model) return;
        if (e.ClickCount == 2) FullScreenViz.Show(model);
        else if (e.ClickCount == 1) model.NextVizCommand.Execute(null);
        e.Handled = true;
    }
}

/// <summary>Full-screen effect on the current monitor. Esc or double-click leaves; arrow keys change the effect.</summary>
public static class FullScreenViz
{
    public static void Show(MainViewModel model)
    {
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
        var view = new VizView { ClickChanges = false };
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Background = Brushes.Black, Cursor = Cursors.None,
            DataContext = model, Content = view, ShowInTaskbar = false, Title = "Old Player",
        };
        if (owner != null)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            (window.Left, window.Top) = (owner.Left + 40, owner.Top + 40); // picks the monitor to maximise on
        }
        window.Loaded += (_, _) => window.WindowState = WindowState.Maximized;
        window.MouseDoubleClick += (_, _) => window.Close();
        window.KeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Escape: window.Close(); break;
                case Key.Right: model.NextVizCommand.Execute(null); break;
                case Key.Left: model.PreviousVizCommand.Execute(null); break;
                case Key.Q: case Key.L: model.ToggleVizLowResCommand.Execute(null); break;
                case Key.Space: model.PlayPauseCommand.Execute(null); break;
            }
        };
        window.Show();
    }
}
