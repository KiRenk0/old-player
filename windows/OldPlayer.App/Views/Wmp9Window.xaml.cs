namespace OldPlayer.App.Views;

public partial class Wmp9Window
{
    public Wmp9Window() => InitializeComponent();
    protected override void FocusSearch() { Model.Page = "library"; SearchBox.Focus(); SearchBox.SelectAll(); }
}
