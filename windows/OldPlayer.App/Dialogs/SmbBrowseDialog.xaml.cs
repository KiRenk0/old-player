using System.IO;
using System.Windows;
using System.Windows.Input;
using OldPlayer.Core.Sources;

namespace OldPlayer.App.Dialogs;

public partial class SmbBrowseDialog
{
    private sealed record Entry(string Label, string UncPath);

    private string _server = "";
    private string? _currentUnc;
    public string? SelectedUncPath { get; private set; }

    public SmbBrowseDialog() => InitializeComponent();

    private async void OnConnect(object sender, RoutedEventArgs e)
    {
        var (server, initial) = SmbBrowser.NormalizeServer(ServerBox.Text);
        if (server.Length == 0) { StatusText.Text = Tr("请输入服务器名或 IP 地址", "Enter a server name or IP address"); return; }
        _server = server;
        var user = UserBox.Text.Trim();
        var password = PasswordBox.Password;
        ConnectButton.IsEnabled = false;
        StatusText.Text = Tr("正在连接…", "Connecting…");
        try
        {
            if (initial != null)
            {
                if (user.Length > 0) await Task.Run(() => SmbBrowser.Connect($@"\\{server}", user, password));
                await OpenFolderAsync(initial);
            }
            else
            {
                await LoadSharesAsync(user, password);
            }
        }
        catch (IOException x) { StatusText.Text = x.Message; }
        finally { ConnectButton.IsEnabled = true; }
    }

    private async Task LoadSharesAsync(string? user = null, string? password = null)
    {
        var shares = await Task.Run(() => SmbBrowser.ListShares(_server, user, password));
        _currentUnc = null;
        PathText.Text = $@"\\{_server}";
        FolderList.ItemsSource = shares.Select(s => new Entry(string.IsNullOrEmpty(s.Comment) ? s.Name : $"{s.Name}  —  {s.Comment}", s.UncPath)).ToList();
        UpButton.IsEnabled = false;
        AddButton.IsEnabled = false;
        StatusText.Text = shares.Count == 0 ? Tr("没有找到可浏览的共享文件夹", "No browsable shares found") : Tr($"共 {shares.Count} 个共享，双击进入", $"{shares.Count} shares; double-click to open");
    }

    private async Task OpenFolderAsync(string unc)
    {
        StatusText.Text = Tr("正在读取文件夹…", "Loading folders…");
        var folders = await Task.Run(() => SmbBrowser.ListFolders(unc));
        _currentUnc = unc;
        PathText.Text = unc;
        FolderList.ItemsSource = folders.Select(f => new Entry(Path.GetFileName(f), f)).ToList();
        UpButton.IsEnabled = true;
        AddButton.IsEnabled = true;
        StatusText.Text = Tr($"双击进入子文件夹，或点击“添加此文件夹”", "Double-click a subfolder, or click Add this folder");
    }

    private async void OnItemDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FolderList.SelectedItem is not Entry entry) return;
        try { await OpenFolderAsync(entry.UncPath); }
        catch (IOException x) { StatusText.Text = x.Message; }
    }

    private void OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        AddButton.IsEnabled = _currentUnc != null || FolderList.SelectedItem is Entry;
    }

    private async void OnUp(object sender, RoutedEventArgs e)
    {
        if (_currentUnc is null) return;
        try
        {
            if (SmbBrowser.ParentUnc(_currentUnc) is { } parent) await OpenFolderAsync(parent);
            else await LoadSharesAsync();
        }
        catch (IOException x) { StatusText.Text = x.Message; }
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        SelectedUncPath = _currentUnc ?? (FolderList.SelectedItem as Entry)?.UncPath;
        if (SelectedUncPath is null) return;
        DialogResult = true;
    }
}
