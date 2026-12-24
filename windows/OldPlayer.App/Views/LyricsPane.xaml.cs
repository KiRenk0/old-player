using System.Windows;
using OldPlayer.App.ViewModels;

namespace OldPlayer.App.Views;

public partial class LyricsPane
{
    public LyricsPane()
    {
        InitializeComponent();
        Loaded += (_, _) => Shift(0);
    }

    private void OnEarlier(object sender, RoutedEventArgs e) => Shift(500);
    private void OnLater(object sender, RoutedEventArgs e) => Shift(-500);

    private void Shift(int ms)
    {
        if (DataContext is not MainViewModel model) return;
        model.Settings.LyricOffsetMs += ms;
        Offset.Text = Tr($"{model.Settings.LyricOffsetMs / 1000.0:+0.0;-0.0;0.0} 秒", $"{model.Settings.LyricOffsetMs / 1000.0:+0.0;-0.0;0.0} s");
    }
}
