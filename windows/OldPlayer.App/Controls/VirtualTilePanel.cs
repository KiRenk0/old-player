using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace OldPlayer.App.Controls;

/// <summary>Wrapping grid of equal tiles that only creates the ones on screen, so thousands of albums scroll smoothly.</summary>
public sealed class VirtualTilePanel : VirtualizingPanel, IScrollInfo
{
    public static readonly DependencyProperty TileWidthProperty = DependencyProperty.Register(nameof(TileWidth), typeof(double),
        typeof(VirtualTilePanel), new FrameworkPropertyMetadata(148.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty TileHeightProperty = DependencyProperty.Register(nameof(TileHeight), typeof(double),
        typeof(VirtualTilePanel), new FrameworkPropertyMetadata(188.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public double TileWidth { get => (double)GetValue(TileWidthProperty); set => SetValue(TileWidthProperty, value); }
    public double TileHeight { get => (double)GetValue(TileHeightProperty); set => SetValue(TileHeightProperty, value); }

    private Size _viewport, _extent;
    private double _offset;

    private int Columns(double width) => Math.Max(1, (int)(width / TileWidth));

    protected override Size MeasureOverride(Size available)
    {
        var items = ItemsControl.GetItemsOwner(this)?.Items.Count ?? 0;
        var width = double.IsInfinity(available.Width) ? TileWidth * 4 : available.Width;
        var height = double.IsInfinity(available.Height) ? TileHeight * 3 : available.Height;
        var columns = Columns(width);
        _viewport = new Size(width, height);
        _extent = new Size(width, Math.Ceiling(items / (double)columns) * TileHeight);
        _offset = Math.Clamp(_offset, 0, Math.Max(0, _extent.Height - height));
        ScrollOwner?.InvalidateScrollInfo();

        var first = Math.Max(0, (int)(_offset / TileHeight) * columns);
        var last = Math.Min(items - 1, (int)Math.Ceiling((_offset + height) / TileHeight) * columns - 1);

        var children = InternalChildren; // touching this creates the generator
        var generator = ItemContainerGenerator;
        for (var i = children.Count - 1; i >= 0; i--)
        {
            var position = new GeneratorPosition(i, 0);
            var index = generator.IndexFromGeneratorPosition(position);
            if (index >= first && index <= last) continue;
            generator.Remove(position, 1);
            RemoveInternalChildRange(i, 1);
        }
        if (last < first) return new Size(width, height);

        var start = generator.GeneratorPositionFromIndex(first);
        var child = start.Offset == 0 ? start.Index : start.Index + 1;
        using (generator.StartAt(start, GeneratorDirection.Forward, true))
            for (var i = first; i <= last; i++, child++)
            {
                var element = (UIElement)generator.GenerateNext(out var isNew);
                if (isNew)
                {
                    if (child >= children.Count) AddInternalChild(element);
                    else InsertInternalChild(child, element);
                    generator.PrepareItemContainer(element);
                }
                element.Measure(new Size(TileWidth, TileHeight));
            }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        var columns = Columns(size.Width);
        var gap = Math.Max(0, (size.Width - columns * TileWidth) / (columns + 1)); // spread leftover space evenly
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var index = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            InternalChildren[i].Arrange(new Rect(gap + index % columns * (TileWidth + gap), index / columns * TileHeight - _offset, TileWidth, TileHeight));
        }
        return size;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        if (args.Action is System.Collections.Specialized.NotifyCollectionChangedAction.Reset) { RemoveInternalChildRange(0, InternalChildren.Count); _offset = 0; }
        else if (args.Action is System.Collections.Specialized.NotifyCollectionChangedAction.Remove or System.Collections.Specialized.NotifyCollectionChangedAction.Replace)
            RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
        InvalidateMeasure();
    }

    public ScrollViewer? ScrollOwner { get; set; }
    public bool CanHorizontallyScroll { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public double ExtentWidth => _extent.Width;
    public double ExtentHeight => _extent.Height;
    public double ViewportWidth => _viewport.Width;
    public double ViewportHeight => _viewport.Height;
    public double HorizontalOffset => 0;
    public double VerticalOffset => _offset;

    public void SetVerticalOffset(double offset)
    {
        offset = Math.Clamp(offset, 0, Math.Max(0, _extent.Height - _viewport.Height));
        if (Math.Abs(offset - _offset) < 0.1) return;
        _offset = offset;
        ScrollOwner?.InvalidateScrollInfo();
        InvalidateMeasure();
    }

    public void SetHorizontalOffset(double offset) { }
    public void LineUp() => SetVerticalOffset(_offset - 24);
    public void LineDown() => SetVerticalOffset(_offset + 24);
    public void MouseWheelUp() => SetVerticalOffset(_offset - 96);
    public void MouseWheelDown() => SetVerticalOffset(_offset + 96);
    public void PageUp() => SetVerticalOffset(_offset - _viewport.Height);
    public void PageDown() => SetVerticalOffset(_offset + _viewport.Height);
    public void LineLeft() { }
    public void LineRight() { }
    public void MouseWheelLeft() { }
    public void MouseWheelRight() { }
    public void PageLeft() { }
    public void PageRight() { }

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            if (!ReferenceEquals(InternalChildren[i], visual) && !InternalChildren[i].IsAncestorOf(visual)) continue;
            var top = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0)) / Columns(_viewport.Width) * TileHeight;
            if (top < _offset) SetVerticalOffset(top);
            else if (top + TileHeight > _offset + _viewport.Height) SetVerticalOffset(top + TileHeight - _viewport.Height);
            break;
        }
        return rectangle;
    }
}
