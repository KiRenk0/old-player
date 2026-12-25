using System.Windows;

namespace OldPlayer.App.Views;

public partial class Wmp11Window
{
    public Wmp11Window() => InitializeComponent();
    protected override void FocusSearch() { Model.Page = "library"; SearchBox.Focus(); SearchBox.SelectAll(); }
}
