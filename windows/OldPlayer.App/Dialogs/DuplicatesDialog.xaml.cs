using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Dialogs;

public partial class DuplicatesDialog
{
    private readonly MainViewModel _model;

    public DuplicatesDialog(MainViewModel model)
    {
        _model = model;
        InitializeComponent();
        Refresh();
    }

    private void Refresh()
    {
        GroupPanel.Children.Clear();
        var groups = DuplicateFinder.Find(_model.AllTracks);
        SummaryText.Text = groups.Count == 0
            ? Tr("没有找到重复歌曲", "No duplicate songs found")
            : Tr($"找到 {groups.Count} 组重复歌曲", $"Found {groups.Count} duplicate groups");

        foreach (var g in groups)
        {
            var card = new Border
            {
                Margin = new Thickness(0, 0, 0, 10),
                Padding = new Thickness(10),
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1),
            };
            card.SetResourceReference(Border.BorderBrushProperty, "Pane.Line");
            var stack = new StackPanel();
            var header = new TextBlock
            {
                Text = $"{g.Recommended.DisplayTitle} — {g.Recommended.DisplayArtist}  ({g.Reason}, {g.Tracks.Count})",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 6),
            };
            stack.Children.Add(header);

            foreach (var t in g.Tracks)
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var actions = new StackPanel { Orientation = Orientation.Horizontal };
                DockPanel.SetDock(actions, Dock.Right);

                var playBtn = MakeBtn(Tr("播放", "Play"), () => _model.Player.PlayAll([t], 0));
                var folderBtn = MakeBtn(Tr("打开位置", "Folder"), () =>
                {
                    if (!t.IsNetwork && File.Exists(t.Uri))
                        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{t.Uri}\""));
                }, !t.IsNetwork && File.Exists(t.Uri));
                var removeBtn = MakeBtn(Tr("从曲库移除", "Remove"), () =>
                {
                    _model.Library.Remove([t.Uri]);
                    _model.Reload();
                    Refresh();
                });
                var delBtn = MakeBtn(Tr("移至回收站", "Recycle"), () =>
                {
                    var answer = MessageBox.Show(this,
                        Tr($"把以下文件移至回收站？\n\n{t.Uri}", $"Move this file to the Recycle Bin?\n\n{t.Uri}"),
                        "Old Player", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
                    if (answer != MessageBoxResult.OK) return;
                    try
                    {
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                            t.Uri, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                        _model.Library.Remove([t.Uri]);
                        _model.Reload();
                        Refresh();
                    }
                    catch (Exception x) when (x is IOException or UnauthorizedAccessException)
                    {
                        MessageBox.Show(this, x.Message, "Old Player", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }, !t.IsNetwork && !t.IsCue && File.Exists(t.Uri));

                actions.Children.Add(playBtn);
                actions.Children.Add(folderBtn);
                actions.Children.Add(removeBtn);
                actions.Children.Add(delBtn);

                var info = new StackPanel();
                var tag = ReferenceEquals(t, g.Recommended) ? Tr("  [推荐保留]", "  [Keep]") : "";
                var spec = string.Join(" · ", new[]
                {
                    t.Codec, t.BitDepth > 0 ? $"{t.BitDepth} bit" : "", t.SampleRate > 0 ? $"{t.SampleRate / 1000.0:0.#} kHz" : "",
                    t.BitRate > 0 ? $"{t.BitRate} kbps" : "", t.Size > 0 ? $"{t.Size / (1024.0 * 1024.0):0.1} MB" : "", t.DurationText,
                }.Where(s => s.Length > 0));
                info.Children.Add(new TextBlock { Text = spec + tag, FontWeight = ReferenceEquals(t, g.Recommended) ? FontWeights.SemiBold : FontWeights.Normal });
                var path = new TextBlock { Text = t.Uri, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
                path.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
                info.Children.Add(path);

                row.Children.Add(actions);
                row.Children.Add(info);
                stack.Children.Add(row);
            }
            card.Child = stack;
            GroupPanel.Children.Add(card);
        }
    }

    private static Button MakeBtn(string text, Action onClick, bool enabled = true)
    {
        var b = new Button { Content = text, Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(6, 2, 6, 2), IsEnabled = enabled };
        b.SetResourceReference(StyleProperty, "GlossButton");
        b.Click += (_, _) => onClick();
        return b;
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => Refresh();
}
