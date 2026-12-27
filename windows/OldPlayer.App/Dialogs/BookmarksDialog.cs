using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Dialogs;

/// <summary>The bookmarks of all songs.</summary>
public sealed class BookmarksDialog : DialogWindow
{
    private sealed record Row(string Label, Bookmark Mark) { public override string ToString() => Label; }

    public BookmarksDialog(MainViewModel model)
    {
        (Title, Width, Height, MinWidth, MinHeight) = (Tr("书签", "Bookmarks"), 560, 420, 380, 240);
        var list = new ListBox { DisplayMemberPath = nameof(Row.Label) };
        list.SetResourceReference(StyleProperty, "PlainList");
        list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "GlassRow");
        var none = new TextBlock { Text = Tr("还没有书签。播放时按 Ctrl+B 可以加一个。", "No bookmarks yet. Press Ctrl+B while a song plays to add one."), TextWrapping = TextWrapping.Wrap };
        none.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");

        Button Button(string text, Action<Row> act)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
            b.SetResourceReference(StyleProperty, "GlossButton");
            b.Click += (_, _) => { if (list.SelectedItem is Row r) act(r); };
            return b;
        }
        void Show()
        {
            var at = list.SelectedIndex;
            var songs = model.AllTracks.ToDictionary(t => t.Id);
            var rows = model.Library.Bookmarks().Where(b => songs.ContainsKey(b.TrackId)).Select(b => (b, t: songs[b.TrackId]))
                .OrderBy(x => x.t.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.b.TrackId).ThenBy(x => x.b.PositionMs)
                .Select(x => new Row($"{x.t.Title} – {x.t.Artist}   {Track.Format(TimeSpan.FromMilliseconds(x.b.PositionMs))}" + (x.b.Name.Length > 0 ? $"   {x.b.Name}" : ""), x.b)).ToList();
            list.ItemsSource = rows;
            list.SelectedIndex = Math.Min(Math.Max(at, 0), rows.Count - 1);
            none.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        void Play(Row r) => model.OpenBookmark(r.Mark);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0),
            Children =
            {
                Button(Tr("从这里播放", "Play from here"), Play),
                Button(Tr("改名…", "Rename…"), r =>
                {
                    if (Prompt.Ask(this, Tr("书签名称", "Name of the bookmark"), r.Mark.Name) is not { } name) return;
                    model.Library.AddBookmark(r.Mark.TrackId, r.Mark.PositionMs, name, r.Mark.CreatedAt);
                    model.Library.DeleteBookmark(r.Mark.Id);
                    Show();
                }),
                Button(Tr("删除", "Delete"), r => { model.Library.DeleteBookmark(r.Mark.Id); Show(); }),
            },
        };
        list.MouseDoubleClick += (_, _) => { if (list.SelectedItem is Row r) Play(r); };
        list.KeyDown += (_, e) => { if (e.Key == Key.Enter && list.SelectedItem is Row r) Play(r); };
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(none, Dock.Top);
        Content = new DockPanel { Margin = new Thickness(18), Children = { buttons, none, list } };
        Show();
    }
}
