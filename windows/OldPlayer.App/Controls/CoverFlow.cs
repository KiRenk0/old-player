using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using OldPlayer.App.ViewModels;

namespace OldPlayer.App.Controls;

/// <summary>A row of sleeves standing on a black mirror. Drag, use the wheel or click a side sleeve to browse.</summary>
public sealed class CoverFlow : Border
{
    private sealed class Slot
    {
        public required Model3DGroup Model;
        public required ScaleTransform3D Scale;
        public required AxisAngleRotation3D Turn;
        public required TranslateTransform3D Move;
        public required DiffuseMaterial Front, Mirror, Back, BackMirror;
    }

    public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(nameof(Items), typeof(IReadOnlyList<GroupItem>), typeof(CoverFlow),
        new PropertyMetadata(Array.Empty<GroupItem>(), (d, _) => ((CoverFlow)d).Reset()));
    public static readonly DependencyProperty IndexProperty = DependencyProperty.Register(nameof(Index), typeof(int), typeof(CoverFlow),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => { var cf = (CoverFlow)d; cf.IndexChanged?.Invoke(); cf.StartLoop(); }, (d, v) => ((CoverFlow)d).Limit((int)v)));
    public static readonly DependencyProperty BackContentProperty = DependencyProperty.Register(nameof(BackContent), typeof(FrameworkElement), typeof(CoverFlow),
        new PropertyMetadata(null, (d, e) => ((CoverFlow)d).SetBackContent((FrameworkElement?)e.NewValue)));
    public static readonly DependencyProperty FlipWidthFactorProperty = DependencyProperty.Register(nameof(FlipWidthFactor), typeof(double), typeof(CoverFlow),
        new PropertyMetadata(1.0));
    public static readonly DependencyProperty FlipZoomZProperty = DependencyProperty.Register(nameof(FlipZoomZ), typeof(double), typeof(CoverFlow),
        new PropertyMetadata(0.52));

    public IReadOnlyList<GroupItem> Items { get => (IReadOnlyList<GroupItem>)GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
    public int Index { get => (int)GetValue(IndexProperty); set => SetValue(IndexProperty, value); }
    public FrameworkElement? BackContent { get => (FrameworkElement?)GetValue(BackContentProperty); set => SetValue(BackContentProperty, value); }
    public double FlipWidthFactor { get => (double)GetValue(FlipWidthFactorProperty); set => SetValue(FlipWidthFactorProperty, value); }
    public double FlipZoomZ { get => (double)GetValue(FlipZoomZProperty); set => SetValue(FlipZoomZProperty, value); }
    public GroupItem? Selected => Index < Items.Count ? Items[Index] : null;
    public bool IsFlipped => _flipTarget > 0.5;
    public bool IsFlippingOrFlipped => _flipTarget > 0.5 || _flip > 0.001;
    public event Action? IndexChanged;
    public event Action<GroupItem>? Opened;
    public event Action<double>? FlipProgressChanged;

    private const int Reach = 9;
    private const double CameraY = 0.42, CameraZ = 3.0;
    private const double FlipOffsetY = -0.05, FlipOpenSeconds = 0.58, FlipCloseSeconds = 0.52;
    private static readonly MeshGeometry3D FrontMesh = Quad(0, 1, false), MirrorMesh = Quad(-1, 0, true);
    private static readonly MeshGeometry3D BackMesh = QuadBack(0, 1), BackMirrorMesh = QuadBack(-1, 0);
    private readonly Grid _root = new();
    private readonly Viewport3D _view = new() { ClipToBounds = true };
    private readonly Border _scrim = new() { Background = Brushes.Transparent, Visibility = Visibility.Collapsed };
    private readonly Border _backHost = new()
    {
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top,
        Opacity = 0,
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };
    private readonly PerspectiveCamera _camera = new() { Position = new Point3D(0, CameraY, CameraZ), LookDirection = new Vector3D(0, 0, -1) };
    private readonly Model3DGroup _scene = new();
    private readonly Dictionary<int, Slot> _slots = [];
    private readonly List<int> _evict = [];
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ImageSource, ImageBrush> MirrorBrushes = new();
    private double _position, _speed;
    private double _flip, _flipTarget;
    private int _flippedIndex = -1;
    private TimeSpan _last;
    private Point? _press;
    private double _pressPosition;
    private bool _dragged, _rendering;

    public CoverFlow()
    {
        Background = Brushes.Black;
        ClipToBounds = true;
        _view.Camera = _camera;
        _view.Children.Add(new ModelVisual3D { Content = _scene });
        RenderOptions.SetBitmapScalingMode(_view, BitmapScalingMode.HighQuality);
        _scrim.MouseLeftButtonUp += (_, e) => { FlipClose(); e.Handled = true; };
        _root.Children.Add(_view);
        _root.Children.Add(_scrim);
        _root.Children.Add(_backHost);
        Child = _root;
        _scene.Children.Add(new AmbientLight(Colors.White));
        SizeChanged += (_, e) =>
        {
            if (e.NewSize.Height < 1) return;
            // The field of view is horizontal, so derive it from the height the sleeves should fill; tall windows keep room for the neighbours.
            _camera.FieldOfView = Math.Min(150, 2 * Math.Atan(Math.Max(0.28, 0.27 * e.NewSize.Width / e.NewSize.Height)) * 180 / Math.PI);
            if (IsFlippingOrFlipped) { PositionBackHost(); StartLoop(); }
        };
        Loaded += (_, _) => StartLoop();
        Unloaded += (_, _) => StopLoop();
        IsVisibleChanged += (_, _) => { if (IsVisible) StartLoop(); else StopLoop(); };
    }

    private void StartLoop()
    {
        if (!IsLoaded || !IsVisible || _rendering) return;
        _rendering = true;
        _last = default;
        CompositionTarget.Rendering += OnFrame;
    }

    private void StopLoop()
    {
        if (!_rendering) return;
        _rendering = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void SetBackContent(FrameworkElement? content)
    {
        _backHost.Child = content;
    }

    private int Limit(int v) => Math.Clamp(v, 0, Math.Max(0, Items.Count - 1));

    private static double EaseInOut(double t) => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;

    private static MeshGeometry3D Quad(double bottom, double top, bool flip)
    {
        var mesh = new MeshGeometry3D
        {
            Positions = [new(-0.5, bottom, 0), new(0.5, bottom, 0), new(0.5, top, 0), new(-0.5, top, 0)],
            TextureCoordinates = flip ? [new(0, 1), new(1, 1), new(1, 0), new(0, 0)] : [new(0, 1), new(1, 1), new(1, 0), new(0, 0)],
            TriangleIndices = [0, 1, 2, 0, 2, 3],
        };
        mesh.Freeze();
        return mesh;
    }

    private static MeshGeometry3D QuadBack(double bottom, double top)
    {
        // Normal points to (0, 0, -1) in local space so it is culled until the sleeve rotates past 90 degrees around Y.
        var mesh = new MeshGeometry3D
        {
            Positions = [new(-0.5, bottom, 0), new(0.5, bottom, 0), new(0.5, top, 0), new(-0.5, top, 0)],
            TextureCoordinates = [new(1, 1), new(0, 1), new(0, 0), new(1, 0)],
            TriangleIndices = [1, 0, 3, 1, 3, 2],
        };
        mesh.Freeze();
        return mesh;
    }

    private Rect ProjectFlippedRect()
    {
        double w = _view.ActualWidth, h = _view.ActualHeight;
        if (w < 2 || h < 2) return Rect.Empty;
        var tanHalfX = Math.Tan(_camera.FieldOfView * Math.PI / 360.0);
        var dz = CameraZ - FlipZoomZ;
        if (dz <= 0.1 || tanHalfX <= 0.001) return Rect.Empty;
        var halfW = 0.5 * FlipWidthFactor;
        var ndcLeft = -halfW / (dz * tanHalfX);
        var ndcRight = halfW / (dz * tanHalfX);
        var tanHalfY = tanHalfX * (h / w);
        var ndcTop = (1.0 + FlipOffsetY - CameraY) / (dz * tanHalfY);
        var ndcBot = (0.0 + FlipOffsetY - CameraY) / (dz * tanHalfY);
        var x = (ndcLeft + 1) * 0.5 * w;
        var r = (ndcRight + 1) * 0.5 * w;
        var y = (1 - ndcTop) * 0.5 * h;
        var b = (1 - ndcBot) * 0.5 * h;
        return new Rect(x, y, Math.Max(1, r - x), Math.Max(1, b - y));
    }

    private void PositionBackHost()
    {
        var rect = ProjectFlippedRect();
        if (rect.IsEmpty) return;
        _backHost.Width = rect.Width;
        _backHost.Height = rect.Height;
        _backHost.Margin = new Thickness(rect.X, rect.Y, 0, 0);
    }

    private void CaptureBack(Slot slot)
    {
        if (BackContent is not { } content) return;
        if (!ReferenceEquals(_backHost.Child, content)) _backHost.Child = content;
        _backHost.Visibility = Visibility.Visible;
        PositionBackHost();
        var rect = ProjectFlippedRect();
        if (rect.IsEmpty) return;
        _backHost.Measure(new Size(rect.Width, rect.Height));
        _backHost.Arrange(new Rect(rect.X, rect.Y, rect.Width, rect.Height));
        _backHost.UpdateLayout();
        content.UpdateLayout();

        var dpi = VisualTreeHelper.GetDpi(this);
        var pw = Math.Max(1, (int)Math.Ceiling(rect.Width * dpi.DpiScaleX));
        var ph = Math.Max(1, (int)Math.Ceiling(rect.Height * dpi.DpiScaleY));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.Fill }, null, new Rect(0, 0, rect.Width, rect.Height));
        var backBmp = new RenderTargetBitmap(pw, ph, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        backBmp.Render(visual);
        backBmp.Freeze();
        slot.Back.Brush = new ImageBrush(backBmp);

        const int mh = 220;
        var mw = Math.Max(1, (int)Math.Round(mh * (rect.Width / Math.Max(1, rect.Height))));
        var mirror = new DrawingVisual();
        using (var dc = mirror.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(1, -1, 0, mh / 2.0));
            dc.DrawRectangle(new ImageBrush(backBmp), null, new Rect(0, 0, mw, mh));
            dc.Pop();
            dc.DrawRectangle(new LinearGradientBrush([new(Color.FromArgb(0x8A, 0, 0, 0), 0), new(Colors.Black, 0.62)], 90), null, new Rect(0, 0, mw, mh));
        }
        var mirrorBmp = new RenderTargetBitmap(mw, mh, 96, 96, PixelFormats.Pbgra32);
        mirrorBmp.Render(mirror);
        mirrorBmp.Freeze();
        slot.BackMirror.Brush = new ImageBrush(mirrorBmp);
    }

    public void FlipOpen()
    {
        if (Items.Count == 0) return;
        _position = Index;
        _speed = 0;
        _flippedIndex = Index;
        Place();
        if (_slots.TryGetValue(_flippedIndex, out var slot))
        {
            _backHost.Visibility = Visibility.Visible;
            _backHost.Opacity = 0;
            _backHost.IsHitTestVisible = false;
            PositionBackHost();
            _backHost.UpdateLayout();
            CaptureBack(slot);
        }
        _flipTarget = 1;
        _scrim.Visibility = Visibility.Visible;
        StartLoop();
    }

    public void FlipClose()
    {
        if (_flipTarget < 0.5 && _flip <= 0.001) return;
        if (_flippedIndex >= 0 && _slots.TryGetValue(_flippedIndex, out var slot) && _backHost.Opacity > 0.5)
            CaptureBack(slot);
        _backHost.Opacity = 0;
        _backHost.IsHitTestVisible = false;
        _scrim.Visibility = Visibility.Collapsed;
        _flipTarget = 0;
        StartLoop();
    }

    public void SnapFlipped()
    {
        FlipOpen();
        if (Items.Count == 0) return;
        _flip = 1;
        _flipTarget = 1;
        Place();
        PositionBackHost();
        _backHost.Visibility = Visibility.Visible;
        _backHost.Opacity = 1;
        _backHost.IsHitTestVisible = true;
        _scrim.Visibility = Visibility.Visible;
        FlipProgressChanged?.Invoke(1);
    }

    public void ResetFlipImmediate()
    {
        _flip = 0;
        _flipTarget = 0;
        _flippedIndex = -1;
        _backHost.Opacity = 0;
        _backHost.IsHitTestVisible = false;
        _backHost.Visibility = Visibility.Collapsed;
        _scrim.Visibility = Visibility.Collapsed;
        FlipProgressChanged?.Invoke(0);
        Place();
    }

    private void Reset()
    {
        foreach (var s in _slots.Values) _scene.Children.Remove(s.Model);
        _slots.Clear();
        CoerceValue(IndexProperty);
        _position = Index;
        _speed = 0;
        ResetFlipImmediate();
        IndexChanged?.Invoke();
    }

    /// <summary>Jumps without the long ride.</summary>
    public void JumpTo(int index)
    {
        Index = index;
        _position = Index;
        _speed = 0;
        ResetFlipImmediate();
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        var dt = _last == default ? 0 : Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now;
        if (!IsVisible) { StopLoop(); return; }
        if (dt <= 0) return;

        var moving = false;
        if (_press is null && !IsFlippingOrFlipped)
        {
            // Critically damped spring towards the chosen sleeve.
            var distance = Index - _position;
            if (Math.Abs(distance) < 0.0005 && Math.Abs(_speed) < 0.001)
            {
                if (_position != Index) { _position = Index; _speed = 0; moving = true; }
            }
            else
            {
                const double k = 9;
                _speed += (k * k * distance - 2 * k * _speed) * dt;
                _position += _speed * dt;
                moving = true;
            }
        }
        else if (_press is not null) moving = true;

        var flipping = false;
        if (_flip != _flipTarget)
        {
            var duration = _flipTarget > _flip ? FlipOpenSeconds : FlipCloseSeconds;
            _flip = _flipTarget > _flip ? Math.Min(1, _flip + dt / duration) : Math.Max(0, _flip - dt / duration);
            flipping = true;
            FlipProgressChanged?.Invoke(EaseInOut(_flip));
            if (_flip >= 1 && _flipTarget >= 1)
            {
                PositionBackHost();
                _backHost.Opacity = 1;
                _backHost.IsHitTestVisible = true;
            }
            else if (_flip <= 0 && _flipTarget <= 0)
            {
                _flippedIndex = -1;
                _backHost.Visibility = Visibility.Collapsed;
            }
        }

        if (!moving && !flipping) { StopLoop(); return; }
        Place();
    }

    private void Place()
    {
        if (Items.Count == 0) return;
        int from = Math.Max(0, (int)_position - Reach), to = Math.Min(Items.Count - 1, (int)_position + Reach + 1);
        _evict.Clear();
        foreach (var k in _slots.Keys)
            if (k < from || k > to) _evict.Add(k);
        foreach (var gone in _evict) { _scene.Children.Remove(_slots[gone].Model); _slots.Remove(gone); }
        var f = EaseInOut(_flip);
        for (var i = from; i <= to; i++)
        {
            if (!_slots.TryGetValue(i, out var slot)) _slots[i] = slot = Create(i);
            var d = i - _position;
            var near = Math.Clamp(d, -1, 1);
            var beyond = d - near;
            if (f > 0 && i == _flippedIndex)
            {
                var angle = 180.0 * f;
                slot.Turn.Angle = angle;
                slot.Scale.ScaleX = 1.0 + (FlipWidthFactor - 1.0) * f;
                slot.Scale.ScaleY = 1.0;
                slot.Move.OffsetX = 0;
                slot.Move.OffsetY = FlipOffsetY * f;
                slot.Move.OffsetZ = FlipZoomZ * f + 0.25 * Math.Sin(Math.PI * f);
                var lit = (byte)(255 * (0.78 + 0.22 * Math.Abs(Math.Cos(angle * Math.PI / 180.0))));
                slot.Front.AmbientColor = slot.Mirror.AmbientColor = slot.Back.AmbientColor = slot.BackMirror.AmbientColor = Color.FromRgb(lit, lit, lit);
            }
            else
            {
                slot.Scale.ScaleX = slot.Scale.ScaleY = 1.0;
                slot.Move.OffsetY = 0;
                slot.Turn.Angle = -near * 68;
                slot.Move.OffsetX = near * 0.92 + beyond * 0.34 + (f > 0 ? Math.Sign(d) * 0.22 * f : 0);
                slot.Move.OffsetZ = -Math.Abs(near) * 0.55 - 0.45 * f;
                var dim = 1.0 - 0.62 * f;
                var shade = (byte)(255 * dim * Math.Clamp(1 - Math.Abs(near) * 0.22 - Math.Max(0, Math.Abs(beyond) - 4) * 0.16, 0, 1));
                slot.Front.AmbientColor = slot.Mirror.AmbientColor = Color.FromRgb(shade, shade, shade);
            }
        }
    }

    private Slot Create(int index)
    {
        var scale = new ScaleTransform3D { CenterY = 0.5 };
        var turn = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
        var move = new TranslateTransform3D();
        DiffuseMaterial front = new(), mirror = new(), back = new() { Brush = Brushes.White }, backMirror = new() { Brush = Brushes.Black };
        var slot = new Slot
        {
            Scale = scale, Turn = turn, Move = move, Front = front, Mirror = mirror, Back = back, BackMirror = backMirror,
            Model = new Model3DGroup
            {
                Children =
                {
                    new GeometryModel3D(FrontMesh, front),
                    new GeometryModel3D(MirrorMesh, mirror),
                    new GeometryModel3D(BackMesh, back),
                    new GeometryModel3D(BackMirrorMesh, backMirror),
                },
                Transform = new Transform3DGroup { Children = { scale, new RotateTransform3D(turn, new Point3D(0, 0.5, 0)), move } },
            },
        };
        _scene.Children.Add(slot.Model);
        Paint(slot, CoverImage.Blank);
        LoadCover(slot, Items[index]);
        return slot;
    }

    private static async void LoadCover(Slot slot, GroupItem item)
    {
        if (item.Cover is not { } track || App.Model is not { } model) return;
        if (await model.CoverOf(track, 420) is { } image) Paint(slot, image);
    }

    private static void Paint(Slot slot, ImageSource image)
    {
        var scale = Math.Min(image.Width, image.Height);
        var square = new Rect((image.Width - scale) / 2 / image.Width, (image.Height - scale) / 2 / image.Height, scale / image.Width, scale / image.Height);
        slot.Front.Brush = new ImageBrush(image) { Viewbox = square };
        // The mirror image is painted once per ImageSource: upside down and sinking into black.
        slot.Mirror.Brush = MirrorBrushes.GetValue(image, img =>
        {
            const int size = 220;
            var picture = new DrawingVisual();
            using (var dc = picture.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(1, -1, 0, size / 2.0));
                dc.DrawRectangle(new ImageBrush(img) { Viewbox = square }, null, new Rect(0, 0, size, size));
                dc.Pop();
                dc.DrawRectangle(new LinearGradientBrush([new(Color.FromArgb(0x8A, 0, 0, 0), 0), new(Colors.Black, 0.62)], 90), null, new Rect(0, 0, size, size));
            }
            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(picture);
            bitmap.Freeze();
            var brush = new ImageBrush(bitmap);
            brush.Freeze();
            return brush;
        });
    }

    // ---- pointer -------------------------------------------------------------------------------

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (IsFlippingOrFlipped) return;
        Index += e.Delta > 0 ? -1 : 1;
        StartLoop();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (IsFlippingOrFlipped) return;
        _press = e.GetPosition(this);
        (_pressPosition, _dragged) = (_position, false);
        CaptureMouse();
        StartLoop();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsFlippingOrFlipped || _press is not { } p) return;
        var dx = e.GetPosition(this).X - p.X;
        if (Math.Abs(dx) > 4) _dragged = true;
        if (!_dragged) return;
        _position = Math.Clamp(_pressPosition - dx / (ActualHeight * 0.28), -0.4, Items.Count - 0.6);
        Index = (int)Math.Round(_position);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_press is null) return;
        _press = null;
        _speed = 0;
        ReleaseMouseCapture();
        if (IsFlippingOrFlipped || _dragged) return;
        if (VisualTreeHelper.HitTest(_view, e.GetPosition(_view)) is not RayMeshGeometry3DHitTestResult hit) return;
        var pair = _slots.FirstOrDefault(s => s.Value.Model.Children.Contains(hit.ModelHit));
        if (pair.Value is null) return;
        var index = pair.Key;
        if (index == Index && Math.Abs(_position - Index) < 0.25 && Selected is { } item) Opened?.Invoke(item);
        else Index = index;
    }
}
