namespace OldPlayer.App.Views;

public partial class ZuneWindow
{
    public ZuneWindow() => InitializeComponent();
    protected override void FocusSearch() { Model.Page = "library"; SearchBox.Focus(); SearchBox.SelectAll(); }
}
