using System.Windows;
using System.Windows.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Dialogs;

/// <summary>How names are split and which songs are hidden.</summary>
public sealed class LibraryRulesDialog : DialogWindow
{
    public LibraryRulesDialog(MainViewModel model)
    {
        (Title, Width, SizeToContent, ResizeMode) = (Tr("曲库显示", "Library display"), 520, SizeToContent.Height, ResizeMode.NoResize);
        var rules = model.Settings.Library;
        var rows = new StackPanel { Margin = new Thickness(18) };

        TextBox Field(string text, bool lines = false)
        {
            var box = new TextBox { Text = text, Margin = new Thickness(0, 4, 0, 10), AcceptsReturn = lines, Height = lines ? 66 : double.NaN, VerticalScrollBarVisibility = lines ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden };
            box.SetResourceReference(StyleProperty, "FieldBox");
            return box;
        }
        void Label(string text, string? hint = null)
        {
            rows.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
            if (hint is null) return;
            var small = new TextBlock { Text = hint, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            small.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
            rows.Children.Add(small);
        }

        var split = new CheckBox { Content = Tr("拆分合写的艺术家和作曲", "Split joint artists and composers"), IsChecked = rules.ArtistSeparators.Count > 0 };
        rows.Children.Add(split);
        var separators = Field(string.Join("  ", (rules.ArtistSeparators.Count > 0 ? rules.ArtistSeparators : LibraryRules.UsualSeparators).Select(s => s.Trim())));
        separators.ToolTip = Tr("用空格隔开", "Separated by spaces");
        separators.Margin = new Thickness(0, 6, 0, 10);
        rows.Children.Add(separators);
        Label(Tr("不拆分的名字，每行一个", "Names to keep whole, one a line"), Tr("例如 Simon & Garfunkel", "Such as Simon & Garfunkel"));
        var exceptions = Field(string.Join('\n', rules.ArtistExceptions), true);
        rows.Children.Add(exceptions);
        void Enable() => separators.IsEnabled = exceptions.IsEnabled = split.IsChecked == true;
        split.Click += (_, _) => Enable();
        Enable();

        var genres = new CheckBox { Content = Tr("一首歌有多个流派时，分别列出", "List a song under each of its genres"), IsChecked = rules.SplitGenres, Margin = new Thickness(0, 0, 0, 14) };
        rows.Children.Add(genres);
        Label(Tr("不显示这些文件夹，每行一个", "Folders to hide, one a line"), Tr("里面的新歌曲也不再读取。已有的评分和播放次数会保留，文件不受影响。", "New songs in them are not read either. Ratings and play counts stay, and so do the files."));
        var folders = Field(string.Join('\n', rules.ExcludedFolders), true);
        rows.Children.Add(folders);
        Label(Tr("不显示短于多少秒的歌曲（0 表示全部显示）", "Hide songs shorter than this many seconds (0 shows all)"));
        var shortest = Field(rules.ShortestSeconds.ToString());
        (shortest.Width, shortest.HorizontalAlignment) = (80, HorizontalAlignment.Left);
        rows.Children.Add(shortest);

        var ok = new Button { Content = Tr("保存", "Save"), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = Tr("取消", "Cancel"), IsCancel = true };
        foreach (var b in new[] { ok, cancel }) b.SetResourceReference(StyleProperty, "GlossButton");
        rows.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } });
        Content = rows;

        static string[] Lines(TextBox box) => box.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        ok.Click += (_, _) =>
        {
            model.ApplyRules(new LibraryRules
            {
                // A slash only separates with room around it: "AC/DC" is one name.
                ArtistSeparators = split.IsChecked == true ? [.. separators.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(s => s == "/" ? " / " : s)] : [],
                ArtistExceptions = Lines(exceptions), SplitGenres = genres.IsChecked == true, ExcludedFolders = Lines(folders),
                ShortestSeconds = int.TryParse(shortest.Text.Trim(), out var n) ? Math.Clamp(n, 0, 3600) : 0,
            });
            if (IsLoaded && System.Windows.Interop.ComponentDispatcher.IsThreadModal) DialogResult = true; else Close();
        };
    }
}
