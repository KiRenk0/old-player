using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using OldPlayer.App.ViewModels;

namespace OldPlayer.App.Dialogs;

/// <summary>What the tools for files have in common: fields, a table, and work that shows how far it is and can be stopped.</summary>
public abstract class ToolDialog : DialogWindow
{
    protected readonly MainViewModel Model;
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ProgressBar _bar = new() { Height = 4, Maximum = 1, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Hidden, BorderThickness = new Thickness(0) };
    private readonly Button _close;
    private readonly DockPanel _content = new() { Margin = new Thickness(18) };
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal };
    private CancellationTokenSource? _work;
    private UIElement? _inputs;

    protected ToolDialog(MainViewModel model, string title, double width, double height)
    {
        Model = model;
        (Title, Width, Height, MinWidth, MinHeight) = (title, width, height, Math.Min(width, 560), Math.Min(height, 380));
        _close = Button(Tr("关闭", "Close"), () => { if (_work is null) Close(); else _work.Cancel(); });
        _status.SetBinding(ToolTipProperty, new Binding(nameof(TextBlock.Text)) { Source = _status });
        _bar.SetResourceReference(ForegroundProperty, "Accent");
        Closing += (_, e) => { if (_work != null) { e.Cancel = true; _work.Cancel(); } };
        // Escape would close the window under running work.
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape && _work != null) { _work.Cancel(); e.Handled = true; } };
    }

    protected string Status { get => _status.Text; set => _status.Text = value; }
    protected bool Working => _work != null;

    /// <param name="top">Everything above the table; it is switched off while work is going on.</param>
    protected void Compose(FrameworkElement top, FrameworkElement table, params UIElement[] buttons)
    {
        _inputs = top;
        foreach (var b in buttons) _buttons.Children.Add(b);
        _buttons.Children.Add(_close);
        _close.Margin = new Thickness();
        var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(_buttons, Dock.Right);
        foot.Children.Add(_buttons);
        foot.Children.Add(_status);
        DockPanel.SetDock(foot, Dock.Bottom);
        DockPanel.SetDock(_bar, Dock.Bottom);
        DockPanel.SetDock(top, Dock.Top);
        foreach (var part in new UIElement[] { foot, _bar, top, table }) _content.Children.Add(part);
        Content = _content;
    }

    /// <summary>Runs work off the window's thread. Close becomes Stop until it is done.</summary>
    protected async Task Work(Func<IProgress<double>, CancellationToken, Task> run)
    {
        if (_work != null) return;
        using var source = new CancellationTokenSource();
        _work = source;
        _close.Content = Tr("停止", "Stop");
        if (_inputs != null) _inputs.IsEnabled = false;
        foreach (UIElement b in _buttons.Children) if (b != _close) b.IsEnabled = false;
        (_bar.Value, _bar.Visibility) = (0, Visibility.Visible);
        var progress = new Progress<double>(v => _bar.Value = v); // made here, so that it reports here
        try { await Task.Run(() => run(progress, source.Token)); }
        catch (OperationCanceledException) { Status = Tr("已停止", "Stopped"); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or Core.Audio.DecoderException or System.Net.Http.HttpRequestException or System.IO.InvalidDataException or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException or NAudio.MmException) { Status = e.Message; }
        finally
        {
            _work = null;
            _close.Content = Tr("关闭", "Close");
            if (_inputs != null) _inputs.IsEnabled = true;
            foreach (UIElement b in _buttons.Children) b.IsEnabled = true;
            _bar.Visibility = Visibility.Hidden;
        }
    }

    protected void Ui(Action act) => Dispatcher.BeginInvoke(act);

    // ---- pieces --------------------------------------------------------------------------------

    protected static Button Button(string text, Action act)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
        b.SetResourceReference(StyleProperty, "GlossButton");
        b.Click += (_, _) => act();
        return b;
    }

    protected static TextBox Box(string text, double width = double.NaN, Action? changed = null)
    {
        var box = new TextBox { Text = text, Width = width, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        box.SetResourceReference(StyleProperty, "FieldBox");
        if (changed != null) box.TextChanged += (_, _) => changed();
        return box;
    }

    protected static CheckBox Tick(string text, bool on, Action? changed = null, string? tip = null)
    {
        var box = new CheckBox { Content = text, IsChecked = on, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = tip };
        box.Click += (_, _) => changed?.Invoke();
        return box;
    }

    protected sealed record Choice<T>(string Label, T Value) { public override string ToString() => Label; }

    protected static ComboBox Pick<T>(IEnumerable<(string Label, T Value)> choices, T now, double width, Action<T> chosen)
    {
        var list = choices.Select(c => new Choice<T>(c.Label, c.Value)).ToList();
        var box = new ComboBox { ItemsSource = list, Width = width, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        box.SelectedItem = list.Find(c => EqualityComparer<T>.Default.Equals(c.Value, now)) ?? list.FirstOrDefault();
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is Choice<T> c) chosen(c.Value); };
        return box;
    }

    protected static TextBlock Text(string text, double width = double.NaN) => new() { Text = text, Width = width, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };

    protected static TextBlock Hint(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
        return t;
    }

    /// <summary>One line of inputs; those that do not fit go on below.</summary>
    protected static WrapPanel Row(params UIElement[] parts)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var p in parts) { if (p is FrameworkElement f) f.Margin = new Thickness(f.Margin.Left, 2, f.Margin.Right, 2); row.Children.Add(p); }
        return row;
    }

    /// <summary>A line whose middle part takes what room there is.</summary>
    protected static DockPanel Wide(UIElement before, UIElement middle, params UIElement[] after)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(before, Dock.Left);
        row.Children.Add(before);
        foreach (var a in after.Reverse()) { DockPanel.SetDock(a, Dock.Right); row.Children.Add(a); }
        row.Children.Add(middle);
        return row;
    }

    protected static StackPanel Stack(params UIElement[] parts)
    {
        var all = new StackPanel();
        foreach (var p in parts) all.Children.Add(p);
        return all;
    }

    protected static ListView Table(params (string Title, string Path, double Width)[] columns)
    {
        var view = new GridView();
        view.SetResourceReferenceSafe(GridView.ColumnHeaderContainerStyleProperty, "ColumnHeader");
        foreach (var (title, path, width) in columns) view.Columns.Add(new GridViewColumn { Header = title, Width = width, DisplayMemberBinding = new Binding(path) });
        var list = new ListView { View = view, Background = System.Windows.Media.Brushes.Transparent };
        list.SetResourceReference(BorderBrushProperty, "Pane.Line");
        list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "SongRow");
        VirtualizingPanel.SetIsVirtualizing(list, true);
        return list;
    }

    /// <summary>Large batches must be inspectable down to the last path, with Cancel as the default.</summary>
    internal static bool ConfirmFiles(Window? owner, string question, IReadOnlyList<string> files)
    {
        var dialog = new DialogWindow { Title = question, Owner = owner, Width = 670, Height = 390, MinWidth = 380, MinHeight = 220 };
        var ok = Button(Tr("确认", "Confirm"), () => dialog.DialogResult = true);
        var cancel = Button(Tr("取消", "Cancel"), () => dialog.DialogResult = false);
        cancel.IsDefault = true;
        var buttons = Row(ok, cancel);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(buttons, Dock.Bottom);
        var list = new ListBox { ItemsSource = files, Margin = new Thickness(0, 0, 0, 12) };
        list.SetResourceReference(StyleProperty, "PlainList");
        list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "GlassRow");
        dialog.Content = new DockPanel { Margin = new Thickness(16), Children = { buttons, list } };
        return dialog.ShowDialog() == true;
    }

    protected static string? AskFolder(Window owner, string at)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = System.IO.Directory.Exists(at) ? at : "" };
        return dialog.ShowDialog(owner) == true ? dialog.FolderName : null;
    }

    protected static string Why(Exception x) => (x.HResult & 0xFFFF) is 32 or 33 or 1175 ? Tr("文件正被占用（正在播放的歌请先停止）", "The file is in use (stop it first if it is playing)") : x.Message;
}

internal static class GridViewExtensions
{
    /// <summary>A GridView is no element and cannot follow resources itself.</summary>
    public static void SetResourceReferenceSafe(this GridView view, DependencyProperty property, string key)
    {
        if (Application.Current.TryFindResource(key) is { } value) view.SetValue(property, value);
    }
}
