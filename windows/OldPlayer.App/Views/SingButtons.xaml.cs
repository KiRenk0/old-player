using System.Windows;
using OldPlayer.App.ViewModels;

namespace OldPlayer.App.Views;

/// <summary>The microphone of Sing and the way to Selfie Sing, beside the lyrics.</summary>
public partial class SingButtons
{
    public SingButtons() => InitializeComponent();

    private void OnSelfieSing(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel model) SelfieSingWindow.Open(model, Window.GetWindow(this));
    }
}
