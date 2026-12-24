using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using Microsoft.Win32;
using OldPlayer.App.Controls;
using OldPlayer.App.Dialogs;
using OldPlayer.App.ViewModels;

namespace OldPlayer.App.Views;

/// <summary>What every skin's window does the same way: placement, keys, drops, menus, taskbar buttons, closing.</summary>
public class SkinWindow : Window
{
    private bool _closing;

    protected MainViewModel Model { get; } = App.Model!;
    /// <summary>The iPod has its own fixed shape and does not share the size of the big windows.</summary>
    protected virtual bool KeepsSize => true;

    public SkinWindow()
    {
        DataContext = Model;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        FontSize = 12.5;
        UseLayoutRounding = true;
        AllowDrop = true;
        Title = "Old Player";
        TaskbarItemInfo = TaskbarButtons();
    }

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        if (Model.Settings.WindowPlace is not { Length: 5 } p) { WindowStartupLocation = WindowStartupLocation.CenterScreen; return; }
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (!screen.Contains(new Point(p[0] + 60, p[1] + 20))) { WindowStartupLocation = WindowStartupLocation.CenterScreen; return; }
        (Left, Top) = (p[0], p[1]);
        if (!KeepsSize) return;
        (Width, Height) = (Math.Max(MinWidth, p[2]), Math.Max(MinHeight, p[3]));
        if (p[4] > 0) WindowState = WindowState.Maximized;
    }

    // ---- window buttons ------------------------------------------------------------------------

    protected void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    protected void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    protected void OnClose(object sender, RoutedEventArgs e) => Close();
    protected void OnFullScreen(object sender, RoutedEventArgs e) => FullScreenViz.Show(Model);
    protected void OnSettings(object sender, RoutedEventArgs e) => ShowSettings();

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        // A chromeless maximised window hangs over the screen edge by the width of its resize border.
        if (Content is FrameworkElement root && WindowChrome.GetWindowChrome(this) != null)
            root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : default;
    }

    private void SavePlace()
    {
        var r = RestoreBounds;
        if (r.IsEmpty) return;
        var old = Model.Settings.WindowPlace;
        var keep = !KeepsSize && old is { Length: 5 };
        Model.Settings.WindowPlace = [r.Left, r.Top, keep ? old![2] : KeepsSize ? r.Width : 1080, keep ? old![3] : KeepsSize ? r.Height : 700,
            KeepsSize && WindowState == WindowState.Maximized ? 1 : 0];
    }

    /// <summary>Closes without treating it as the user quitting; used when another skin takes over.</summary>
    public void CloseForGood()
    {
        if (!_closing) SavePlace();
        _closing = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_closing) return;
        if (Model.Settings.CloseToTray) { e.Cancel = true; Hide(); return; }
        SavePlace();
        _closing = true;
        Dispatcher.BeginInvoke(App.Quit);
    }

    // ---- keys and drops ------------------------------------------------------------------------

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.OriginalSource is TextBoxBase) return;
        var engine = Model.Player.Engine;
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Space: Model.PlayPauseCommand.Execute(null); break;
            case Key.Right when ctrl: Model.NextCommand.Execute(null); break;
            case Key.Left when ctrl: Model.PreviousCommand.Execute(null); break;
            case Key.Right: engine.Seek(engine.Position + TimeSpan.FromSeconds(5)); break;
            case Key.Left: engine.Seek(TimeSpan.FromSeconds(Math.Max(0, engine.Position.TotalSeconds - 5))); break;
            case Key.OemPlus when ctrl: Model.Volume = Math.Min(1, Model.Volume + 0.05); break;
            case Key.OemMinus when ctrl: Model.Volume = Math.Max(0, Model.Volume - 0.05); break;
            case Key.O when ctrl: OpenFiles(); break;
            case Key.F11: FullScreenViz.Show(Model); break;
            default: e.Handled = false; break;
        }
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override async void OnDrop(DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) await Model.OpenFilesAsync(files);
    }

    // ---- menus ---------------------------------------------------------------------------------

    private static void DropDown(ContextMenu menu, object sender)
    {
        menu.PlacementTarget = (UIElement)sender;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private static MenuItem Item(string text, Action action, bool on = false, string keys = "")
    {
        var item = new MenuItem { Header = text, IsChecked = on, InputGestureText = keys };
        item.Click += (_, _) => action();
        return item;
    }

    protected ContextMenu VizMenu()
    {
        var menu = new ContextMenu();
        foreach (var group in Model.AllViz.GroupBy(v => v.Group))
        {
            var items = group.ToList();
            if (items.Count == 1) { menu.Items.Add(Item(items[0].FullName, () => Choose(items[0]), items[0] == Model.CurrentViz)); continue; }
            var sub = new MenuItem { Header = group.Key, IsChecked = items.Contains(Model.CurrentViz) };
            foreach (var v in items) sub.Items.Add(Item(v.Name, () => Choose(v), v == Model.CurrentViz));
            menu.Items.Add(sub);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("全屏显示", () => FullScreenViz.Show(Model), keys: "F11"));
        return menu;

        void Choose(Core.Visuals.VizPreset v) => (Model.CurrentViz, Model.Page) = (v, "now");
    }

    protected ContextMenu SkinMenu()
    {
        var menu = new ContextMenu();
        foreach (var s in Model.AllSkins) menu.Items.Add(Item(s.Name, () => Dispatcher.BeginInvoke(() => Model.Skin = s.Id), s.Id == Model.Skin));
        return menu;
    }

    protected ContextMenu MainMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item("打开文件…", OpenFiles, keys: "Ctrl+O"));
        menu.Items.Add(Item("打开文件夹…", OpenFolder));
        menu.Items.Add(new Separator());
        foreach (var (name, source) in new[] { ("效果", VizMenu()), ("皮肤", SkinMenu()) })
        {
            var sub = new MenuItem { Header = name };
            foreach (var i in source.Items.Cast<object>().ToList()) { source.Items.Remove(i); sub.Items.Add(i); }
            menu.Items.Add(sub);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("设置…", ShowSettings));
        menu.Items.Add(Item("退出", App.Quit));
        return menu;
    }

    protected void OnVizMenu(object sender, RoutedEventArgs e) => DropDown(VizMenu(), sender);
    protected void OnSkinMenu(object sender, RoutedEventArgs e) => DropDown(SkinMenu(), sender);
    protected void OnMainMenu(object sender, RoutedEventArgs e) => DropDown(MainMenu(), sender);
    protected void OnBarMenu(object sender, MouseButtonEventArgs e) { MainMenu().IsOpen = true; e.Handled = true; }

    protected void ShowSettings() => new SettingsDialog { Owner = this }.ShowDialog();

    private async void OpenFiles()
    {
        var filter = string.Join(';', Core.Library.AudioFiles.Extensions.Select(x => "*" + x));
        var dialog = new OpenFileDialog { Multiselect = true, Filter = $"音频文件|{filter}|所有文件|*.*" };
        if (dialog.ShowDialog(this) == true) await Model.OpenFilesAsync(dialog.FileNames);
    }

    private async void OpenFolder()
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog(this) == true) await Model.OpenFilesAsync([dialog.FolderName]);
    }

    // ---- taskbar thumbnail buttons -------------------------------------------------------------

    private TaskbarItemInfo TaskbarButtons()
    {
        ImageSource Icon(string key)
        {
            var image = new DrawingImage(new DrawingGroup
            {
                Children =
                {
                    new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 24, 24))),
                    new GeometryDrawing(Brushes.White, null, (Geometry)FindResource(key)),
                },
            });
            image.Freeze();
            return image;
        }
        ThumbButtonInfo Button(string key, string text, ICommand command) => new() { ImageSource = Icon(key), Description = text, Command = command };
        ImageSource play = Icon("I.Play"), pause = Icon("I.Pause");
        var middle = Button("I.Play", "播放 / 暂停", Model.PlayPauseCommand);
        void Update(object? s, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is null or nameof(MainViewModel.IsPlaying)) middle.ImageSource = Model.IsPlaying ? pause : play;
        }
        Update(null, new PropertyChangedEventArgs(null));
        Model.PropertyChanged += Update;
        Closed += (_, _) => Model.PropertyChanged -= Update;
        return new TaskbarItemInfo
        {
            ThumbButtonInfos = [Button("I.Previous", "上一首", Model.PreviousCommand), middle, Button("I.Next", "下一首", Model.NextCommand)],
        };
    }
}
