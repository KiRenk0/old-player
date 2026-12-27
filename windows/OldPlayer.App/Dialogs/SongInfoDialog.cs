using System.Windows;
using System.Windows.Controls;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Dialogs;

/// <summary>Everything the library knows about one song. The texts can be selected and copied.</summary>
public sealed class SongInfoDialog : DialogWindow
{
    public SongInfoDialog(Track t)
    {
        (Title, Width, Height, MinWidth, MinHeight) = (Tr("歌曲信息", "Song info"), 520, 600, 380, 320);
        var rows = new StackPanel { Margin = new Thickness(18, 6, 18, 14) };
        foreach (var (heading, facts) in SongFacts.Of(t))
        {
            var head = new TextBlock { Text = heading, FontSize = 15, Margin = new Thickness(0, 12, 0, 5) };
            rows.Children.Add(head);
            foreach (var (name, value) in facts)
            {
                var label = new TextBlock { Text = name, Width = 150, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = name };
                label.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
                var text = new TextBox { Text = value, IsReadOnly = true, BorderThickness = default, Background = null, TextWrapping = TextWrapping.Wrap, Padding = default };
                text.SetResourceReference(ForegroundProperty, "Pane.Text");
                System.Windows.Automation.AutomationProperties.SetName(text, name);
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), Children = { label, text } };
                rows.Children.Add(row);
            }
        }
        Content = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
}
