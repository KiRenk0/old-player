using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Dialogs;

/// <summary>Finds what QQ Music, NetEase and others have downloaded and lets the user pick which folders to add.</summary>
public partial class StreamingDialog
{
    private readonly IReadOnlyList<string> _present;
    private readonly CancellationTokenSource _stop = new();

    /// <summary>The folders to add, set when the dialog returns true.</summary>
    public IReadOnlyList<string> Chosen { get; private set; } = [];

    public StreamingDialog(IReadOnlyList<string> present)
    {
        _present = [.. present];
        InitializeComponent();
        Loaded += async (_, _) => await FindAsync();
        Closed += (_, _) => _stop.Cancel();
    }

    private async Task FindAsync()
    {
        Status.Text = Tr("正在查找下载文件夹…", "Looking for download folders…");
        try
        {
            var found = await Task.Run(() => StreamingDownloads.Find(StreamingDownloads.Candidates(), _stop.Token));
            foreach (var f in found) Show(f);
            Status.Text = found.Count == 0
                ? Tr("常见的位置里没有找到下载的歌曲。如果你改过下载目录，请自己选择。", "No downloaded songs in the usual places. If you moved the download folder, choose it yourself.")
                : Tr("找到这些下载文件夹：", "Found these download folders:");
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status.Text = e.Message; }
    }

    private void Show(DownloadFolder f)
    {
        var have = StreamingDownloads.Covers(_present, f.Path);
        var count = Tr($"{f.Playable} 首可以播放", $"{Lang.Many(f.Playable, "song")} can be played")
            + (f.Locked > 0 ? Tr($"，{f.Locked} 个加密文件不能播放", $", {Lang.Many(f.Locked, "protected file")} cannot") : "") + (have ? Tr("（已在曲库里）", " (already in the library)") : "");
        var detail = new TextBlock { Text = $"{f.Path}\n{count}", FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
        var box = new CheckBox
        {
            Tag = f.Path, IsChecked = have || f.Playable > 0, IsEnabled = !have && f.Playable > 0, Margin = new Thickness(0, 6, 0, 6),
            Content = new StackPanel { Children = { new TextBlock { Text = f.App.Name, FontWeight = FontWeights.SemiBold }, detail } },
        };
        System.Windows.Automation.AutomationProperties.SetName(box, $"{f.App.Name}, {f.Path}, {count}");
        box.Checked += (_, _) => Count();
        box.Unchecked += (_, _) => Count();
        Rows.Children.Add(box);
        Count();
    }

    private IEnumerable<string> Picked => Rows.Children.OfType<CheckBox>().Where(b => b is { IsEnabled: true, IsChecked: true }).Select(b => (string)b.Tag);
    private void Count() => AddButton.IsEnabled = Picked.Any();

    private void OnAdd(object sender, RoutedEventArgs e) => Finish([.. Picked]);

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Tr("选择下载文件夹", "Choose the download folder"), Multiselect = true };
        if (dialog.ShowDialog(this) == true) Finish([.. Picked, .. dialog.FolderNames]);
    }

    private void Finish(IReadOnlyList<string> folders)
    {
        Chosen = [.. folders.Distinct(StringComparer.OrdinalIgnoreCase)];
        DialogResult = true;
    }
}
