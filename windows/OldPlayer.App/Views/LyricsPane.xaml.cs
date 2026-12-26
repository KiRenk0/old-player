using System.Windows;
using OldPlayer.App.ViewModels;

namespace OldPlayer.App.Views;

public partial class LyricsPane
{
    public LyricsPane()
    {
        InitializeComponent();
    }

    private void OnEarlier(object sender, RoutedEventArgs e) => Shift(500);
    private void OnLater(object sender, RoutedEventArgs e) => Shift(-500);

    private void Shift(int ms)
    {
        if (DataContext is not MainViewModel model) return;
        model.ShiftLyricOffset(ms);
    }

    private void OnSelfieSing(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel model)
            SelfieSingWindow.Open(model, Window.GetWindow(this));
    }
}
