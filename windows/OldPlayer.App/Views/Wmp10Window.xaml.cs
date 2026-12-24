using System.Windows;

namespace OldPlayer.App.Views;

public partial class Wmp10Window
{
    public Wmp10Window() => InitializeComponent();

    private void OnSearchFocus(object sender, RoutedEventArgs e) => Model.Page = "library";
}
