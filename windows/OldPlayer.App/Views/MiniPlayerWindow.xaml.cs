using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using OldPlayer.App.ViewModels;

namespace OldPlayer.App.Views;

public partial class MiniPlayerWindow
{
    private readonly MainViewModel _model;
    private bool _forceClose;

    public MiniPlayerWindow(MainViewModel model)
    {
        _model = model;
        DataContext = model;
        ShowActivated = App.TakesFocus;
        InitializeComponent();
        if (model.Settings.MiniPlace is { Length: 2 } p)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = p[0];
            Top = p[1];
        }
        else
        {
            var area = SystemParameters.WorkArea;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = area.Right - Width - 20;
            Top = area.Bottom - Height - 20;
        }
    }

    public void ForceClose()
    {
        SavePlace();
        _forceClose = true;
        Close();
    }

    private void SavePlace()
    {
        _model.Settings.MiniPlace = [Left, Top];
        _model.Settings.Save();
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void OnRestore(object sender, RoutedEventArgs e) => App.ExitMiniMode();
    private void OnClose(object sender, RoutedEventArgs e) => App.ExitMiniMode();

    protected override void OnClosing(CancelEventArgs e)
    {
        SavePlace();
        if (!_forceClose) { e.Cancel = true; App.ExitMiniMode(); }
        base.OnClosing(e);
    }
}
