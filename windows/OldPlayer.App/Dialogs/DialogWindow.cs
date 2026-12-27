using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace OldPlayer.App.Dialogs;

/// <summary>Common look for the dialogs, in the colours of the current skin.</summary>
public class DialogWindow : Window
{
    public DialogWindow()
    {
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        FontSize = 12.5;
        ShowActivated = App.TakesFocus;
        UseLayoutRounding = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Pane.Back");
        SetResourceReference(TextElement.ForegroundProperty, "Pane.Text");
        foreach (var type in new[] { typeof(CheckBox), typeof(RadioButton), typeof(Label), typeof(GroupBox) })
        {
            var style = new Style(type);
            style.Setters.Add(new Setter(ForegroundProperty, new DynamicResourceExtension("Pane.Text")));
            if (type == typeof(CheckBox)) style.Setters.Add(new Setter(TemplateProperty, new DynamicResourceExtension("TickBox")));
            Resources[type] = style;
        }
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
    }
}

/// <summary>One-line question.</summary>
public static class Prompt
{
    /// <summary>The trimmed answer, or null when cancelled or empty.</summary>
    public static string? Ask(Window? owner, string title, string initial)
    {
        var box = new TextBox { Text = initial, MinWidth = 300, Margin = new Thickness(0, 0, 0, 14) };
        box.SetResourceReference(FrameworkElement.StyleProperty, "FieldBox");
        var ok = new Button { Content = Tr("确定", "OK"), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = Tr("取消", "Cancel"), IsCancel = true };
        foreach (var b in new[] { ok, cancel }) b.SetResourceReference(FrameworkElement.StyleProperty, "GlossButton");
        var window = new DialogWindow
        {
            Title = title, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            Content = new StackPanel
            {
                Margin = new Thickness(18),
                Children = { box, new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } } },
            },
        };
        ok.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return window.ShowDialog() == true && box.Text.Trim() is { Length: > 0 } text ? text : null;
    }
}
