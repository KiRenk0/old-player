using System.Windows;

namespace OldPlayer.App.Views;

public partial class Wmp10Window
{
    public Wmp10Window() => InitializeComponent();
    protected override void FocusSearch() { Model.Page = "library"; SearchBox.Focus(); SearchBox.SelectAll(); }
}
