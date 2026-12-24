using System.Windows;

namespace OldPlayer.App.Views;

public partial class Wmp11Window
{
    public Wmp11Window() => InitializeComponent();

    private void OnSearchFocus(object sender, RoutedEventArgs e) => Model.Page = "library";
}
