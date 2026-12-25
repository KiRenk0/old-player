namespace OldPlayer.App.Views;

public partial class WinampWindow
{
    public WinampWindow() => InitializeComponent();
    protected override void FocusSearch() { Model.Page = "library"; SearchBox.Focus(); SearchBox.SelectAll(); }
}
