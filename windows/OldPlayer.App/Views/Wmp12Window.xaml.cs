using System.Windows;

namespace OldPlayer.App.Views;

public partial class Wmp12Window
{
    public Wmp12Window() => InitializeComponent();
    private void OnHome(object sender, RoutedEventArgs e) { Model.OpenGroup = null; Model.Page = "library"; }
    private void OnSearchFocus(object sender, RoutedEventArgs e) => Model.Page = "library";
}
