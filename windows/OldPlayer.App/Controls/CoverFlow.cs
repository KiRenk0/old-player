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
        public required AxisAngleRotation3D Turn;
        public required TranslateTransform3D Move;
        public required DiffuseMaterial Front, Mirror;
    }

    public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(nameof(Items), typeof(IReadOnlyList<GroupItem>), typeof(CoverFlow),
        new PropertyMetadata(Array.Empty<GroupItem>(), (d, _) => ((CoverFlow)d).Reset()));
    public static readonly DependencyProperty IndexProperty = DependencyProperty.Register(nameof(Index), typeof(int), typeof(CoverFlow),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((CoverFlow)d).IndexChanged?.Invoke(), (d, v) => ((CoverFlow)d).Limit((int)v)));

    public IReadOnlyList<GroupItem> Items { get => (IReadOnlyList<GroupItem>)GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
    public int Index { get => (int)GetValue(IndexProperty); set => SetValue(IndexProperty, value); }
    public GroupItem? Selected => Index < Items.Count ? Items[Index] : null;
    public event Action? IndexChanged;
    public event Action<GroupItem>? Opened;

    private const int Reach = 9;
    private static readonly MeshGeometry3D FrontMesh = Quad(0, 1, false), MirrorMesh = Quad(-1, 0, true);
    private readonly Viewport3D _view = new() { ClipToBounds = true };
    private readonly PerspectiveCamera _camera = new() { Position = new Point3D(0, 0.42, 3), LookDirection = new Vector3D(0, 0, -1) };
    private readonly Model3DGroup _scene = new();
    private readonly Dictionary<int, Slot> _slots = [];
    private double _position, _speed;
    private TimeSpan _last;
    private Point? _press;
    private double _pressPosition;
    private bool _dragged;

    public CoverFlow()
    {
        Background = Brushes.Black;
        ClipToBounds = true;
        _view.Camera = _camera;
        _view.Children.Add(new ModelVisual3D { Content = _scene });
        RenderOptions.SetBitmapScalingMode(_view, BitmapScalingMode.HighQuality);
        Child = _view;
        _scene.Children.Add(new AmbientLight(Colors.White));
        SizeChanged += (_, e) =>
        {
            if (e.NewSize.Height < 1) return;
            // The field of view is horizontal, so derive it from the height the sleeves should fill; tall windows keep room for the neighbours.
            _camera.FieldOfView = Math.Min(150, 2 * Math.Atan(Math.Max(0.28, 0.27 * e.NewSize.Width / e.NewSize.Height)) * 180 / Math.PI);
        };
        Loaded += (_, _) => { CompositionTarget.Rendering -= OnFrame; CompositionTarget.Rendering += OnFrame; };
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnFrame;
    }

    private int Limit(int v) => Math.Clamp(v, 0, Math.Max(0, Items.Count - 1));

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

    private void Reset()
    {
        foreach (var s in _slots.Values) _scene.Children.Remove(s.Model);
        _slots.Clear();
        CoerceValue(IndexProperty);
        _position = Index;
        _speed = 0;
        Place();
        IndexChanged?.Invoke();
    }

    /// <summary>Jumps without the long ride.</summary>
    public void JumpTo(int index)
    {
        Index = index;
        _position = Index;
        _speed = 0;
        Place();
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        var dt = Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now;
        if (!IsVisible || dt <= 0) return;
        if (_press is null)
        {
            // Critically damped spring towards the chosen sleeve.
            var distance = Index - _position;
            if (Math.Abs(distance) < 0.0005 && Math.Abs(_speed) < 0.001) { if (_position == Index) return; _position = Index; _speed = 0; }
            else
            {
                const double k = 9;
                _speed += (k * k * distance - 2 * k * _speed) * dt;
                _position += _speed * dt;
            }
        }
        Place();
    }

    private void Place()
    {
        if (Items.Count == 0) return;
        int from = Math.Max(0, (int)_position - Reach), to = Math.Min(Items.Count - 1, (int)_position + Reach + 1);
        foreach (var gone in _slots.Keys.Where(i => i < from || i > to).ToList()) { _scene.Children.Remove(_slots[gone].Model); _slots.Remove(gone); }
        for (var i = from; i <= to; i++)
        {
            if (!_slots.TryGetValue(i, out var slot)) _slots[i] = slot = Create(i);
            var d = i - _position;
            var near = Math.Clamp(d, -1, 1);
            var beyond = d - near;
            slot.Turn.Angle = -near * 68;
            slot.Move.OffsetX = near * 0.92 + beyond * 0.34;
            slot.Move.OffsetZ = -Math.Abs(near) * 0.55;
            var shade = (byte)(255 * Math.Clamp(1 - Math.Abs(near) * 0.22 - Math.Max(0, Math.Abs(beyond) - 4) * 0.16, 0, 1));
            slot.Front.AmbientColor = slot.Mirror.AmbientColor = Color.FromRgb(shade, shade, shade);
        }
    }

    private Slot Create(int index)
    {
        var turn = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
        var move = new TranslateTransform3D();
        DiffuseMaterial front = new(), mirror = new();
        var slot = new Slot
        {
            Turn = turn, Move = move, Front = front, Mirror = mirror,
            Model = new Model3DGroup
            {
                Children = { new GeometryModel3D(FrontMesh, front), new GeometryModel3D(MirrorMesh, mirror) },
                Transform = new Transform3DGroup { Children = { new RotateTransform3D(turn), move } },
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
        // The mirror image is painted once: upside down and sinking into black.
        const int size = 220;
        var picture = new DrawingVisual();
        using (var dc = picture.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(1, -1, 0, size / 2.0));
            dc.DrawRectangle(new ImageBrush(image) { Viewbox = square }, null, new Rect(0, 0, size, size));
            dc.Pop();
            dc.DrawRectangle(new LinearGradientBrush([new(Color.FromArgb(0x8A, 0, 0, 0), 0), new(Colors.Black, 0.62)], 90), null, new Rect(0, 0, size, size));
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(picture);
        bitmap.Freeze();
        slot.Mirror.Brush = new ImageBrush(bitmap);
    }

    // ---- pointer -------------------------------------------------------------------------------

    protected override void OnMouseWheel(MouseWheelEventArgs e) { Index += e.Delta > 0 ? -1 : 1; e.Handled = true; }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _press = e.GetPosition(this);
        (_pressPosition, _dragged) = (_position, false);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_press is not { } p) return;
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
        if (_dragged) return;
        if (VisualTreeHelper.HitTest(_view, e.GetPosition(_view)) is not RayMeshGeometry3DHitTestResult hit) return;
        var index = _slots.First(s => s.Value.Model.Children.Contains(hit.ModelHit)).Key;
        if (index == Index && Selected is { } item) Opened?.Invoke(item);
        else Index = index;
    }
}
