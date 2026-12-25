using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Controls;

/// <summary>Five code-drawn stars for rating a song (0..5). Clicking the active star clears it.</summary>
public sealed class StarRating : FrameworkElement
{
    public static readonly DependencyProperty RatingProperty = DependencyProperty.Register(
        nameof(Rating), typeof(int), typeof(StarRating),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender, OnRatingChanged));

    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
        nameof(Track), typeof(Track), typeof(StarRating), new PropertyMetadata(null));

    public static readonly DependencyProperty InteractiveProperty = DependencyProperty.Register(
        nameof(Interactive), typeof(bool), typeof(StarRating), new PropertyMetadata(true));

    private static readonly Geometry Star = MakeStar();
    private static readonly Brush Gold = Freeze(new SolidColorBrush(Color.FromRgb(0xE8, 0xA8, 0x25)));
    private static readonly Brush Empty = Freeze(new SolidColorBrush(Color.FromArgb(0x45, 0x80, 0x80, 0x80)));
    private const double Step = 14;
    private int _hover;

    public int Rating { get => (int)GetValue(RatingProperty); set => SetValue(RatingProperty, value); }
    public Track? Track { get => (Track?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public bool Interactive { get => (bool)GetValue(InteractiveProperty); set => SetValue(InteractiveProperty, value); }

    public StarRating()
    {
        Width = Step * 5;
        Height = 18;
        Cursor = Cursors.Hand;
        BackgroundHit();
    }

    private void BackgroundHit() => ToolTip = Tr("点击评分（再点当前星级清除）", "Click to rate (click active star to clear)");

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }

    private static Geometry MakeStar()
    {
        var g = Geometry.Parse("M12,2.5 L14.9,8.6 L21.5,9.5 L16.7,14.1 L17.9,20.7 L12,17.5 L6.1,20.7 L7.3,14.1 L2.5,9.5 L9.1,8.6 Z");
        g.Freeze();
        return g;
    }

    private static void OnRatingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        AutomationProperties.SetName(d, Tr($"{(int)e.NewValue} 星", $"{(int)e.NewValue} stars"));

    private int StarAt(Point p) => Math.Clamp((int)(p.X / Step) + 1, 1, 5);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Interactive) return;
        var next = StarAt(e.GetPosition(this));
        if (next != _hover) { _hover = next; InvalidateVisual(); }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != 0) { _hover = 0; InvalidateVisual(); }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!Interactive || Track is not { Id: > 0 } t) return;
        var clicked = StarAt(e.GetPosition(this));
        var next = clicked == Rating ? 0 : clicked;
        var model = Window.GetWindow(this)?.DataContext as MainViewModel ?? App.Model;
        model?.SetRating([t], next);
        e.Handled = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var shown = _hover > 0 ? _hover : Rating;
        var scale = 12.0 / 24.0;
        var y = (ActualHeight - 12) / 2;
        for (var i = 0; i < 5; i++)
        {
            dc.PushTransform(new TransformGroup
            {
                Children = { new ScaleTransform(scale, scale), new TranslateTransform(i * Step + 1, y) },
            });
            dc.DrawGeometry(i < shown ? Gold : Empty, null, Star);
            dc.Pop();
        }
    }
}
