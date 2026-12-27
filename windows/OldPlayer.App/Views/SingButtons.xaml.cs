using System.Windows;
using OldPlayer.App.ViewModels;

namespace OldPlayer.App.Views;

/// <summary>The microphone of Sing and the way to Selfie Sing, beside the lyrics.</summary>
public partial class SingButtons
{
    public SingButtons() => InitializeComponent();

    private void OnLines(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model) return;
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = LinesButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Left };
        void Add(string text, bool on, Action<bool> set)
        {
            var item = new System.Windows.Controls.MenuItem { Header = text, IsCheckable = true, IsChecked = on };
            item.Click += (_, _) => set(item.IsChecked);
            menu.Items.Add(item);
        }
        Add(Tr("显示读音", "Show pronunciation"), model.ShowReading, v => model.ShowReading = v);
        Add(Tr("显示翻译", "Show translation"), model.ShowTranslation, v => model.ShowTranslation = v);
        Add(Tr("中文歌词也标拼音", "Pinyin for Chinese lyrics too"), model.ChineseReading, v => model.ChineseReading = v);
        menu.IsOpen = true;
    }

    private void OnSelfieSing(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel model) SelfieSingWindow.Open(model, Window.GetWindow(this));
    }
}
