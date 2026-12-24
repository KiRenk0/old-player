using System.Windows;
using System.Windows.Media.Animation;

namespace OldPlayer.App.Views;

public partial class NowPlayingPane
{
    /// <summary>WMP 12 keeps its list outside this pane.</summary>
    public bool ShowsQueue { set => Side.Width = new GridLength(value ? 270 : 0); }

    public NowPlayingPane()
    {
        InitializeComponent();
        MouseEnter += (_, _) => Fade(1);
        MouseLeave += (_, _) => Fade(0);
    }

    private void Fade(double to) => Bar.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(to > 0 ? 150 : 600)));
}
