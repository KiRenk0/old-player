using System.Windows;
using System.Windows.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Cast;

namespace OldPlayer.App.Dialogs;

/// <summary>Discover and browse UPnP / DLNA MediaServers on the local network.</summary>
public sealed class UpnpBrowseDialog : DialogWindow
{
    private readonly MainViewModel _model;
    private readonly ListBox _serverList = new();
    private readonly ListBox _itemList = new();
    private readonly TextBlock _status = new();
    private List<UpnpServer> _servers = [];
    private UpnpServer? _currentServer;
    private UpnpBrowseResult _result = new([], []);
    private readonly Stack<string> _stack = [];
    private string _objectId = "0";

    public UpnpBrowseDialog(MainViewModel model)
    {
        _model = model;
        Title = Tr("浏览局域网 UPnP / DLNA 媒体库", "Browse UPnP / DLNA Media Servers");
        Width = 640;
        Height = 480;

        var root = new DockPanel { Margin = new Thickness(16) };
        var hint = new TextBlock
        {
            Text = Tr("仅在点击“扫描”时向局域网发送 SSDP 查询，不连接任何外网服务器。", "Sends a LAN SSDP discovery query only when you click Scan. Nothing is sent over the internet."),
            TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 8),
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(hint);

        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var scanBtn = MakeBtn(Tr("扫描媒体服务器", "Scan servers"), OnScan);
        var upBtn = MakeBtn(Tr("上一级", "Up"), OnUp);
        var playBtn = MakeBtn(Tr("播放 / 打开", "Open / Play"), OnActivate);
        scanBtn.Margin = new Thickness(0, 0, 8, 0);
        upBtn.Margin = new Thickness(0, 0, 8, 0);
        top.Children.Add(scanBtn);
        top.Children.Add(upBtn);
        top.Children.Add(playBtn);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        _status.Margin = new Thickness(0, 8, 0, 0);
        _status.TextWrapping = TextWrapping.Wrap;
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(_status);

        var split = new Grid();
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        split.ColumnDefinitions.Add(new ColumnDefinition());
        _serverList.SetResourceReference(StyleProperty, "PlainList");
        _serverList.SetResourceReference(ListBox.ItemContainerStyleProperty, "GlassRow");
        _serverList.Margin = new Thickness(0, 0, 8, 0);
        _serverList.SelectionChanged += async (_, _) =>
        {
            var i = _serverList.SelectedIndex;
            if (i < 0 || i >= _servers.Count) return;
            _currentServer = _servers[i];
            _stack.Clear();
            _objectId = "0";
            await LoadFolderAsync("0");
        };
        _itemList.SetResourceReference(StyleProperty, "PlainList");
        _itemList.SetResourceReference(ListBox.ItemContainerStyleProperty, "GlassRow");
        _itemList.MouseDoubleClick += (_, _) => OnActivate(null, new RoutedEventArgs());
        Grid.SetColumn(_itemList, 1);
        split.Children.Add(_serverList);
        split.Children.Add(_itemList);
        root.Children.Add(split);
        Content = root;

        _status.Text = Tr("点击“扫描媒体服务器”开始发现设备。", "Click Scan servers to discover local media servers.");
    }

    private Button MakeBtn(string text, RoutedEventHandler click)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 4, 12, 4) };
        b.SetResourceReference(StyleProperty, "GlossButton");
        b.Click += click;
        return b;
    }

    private async void OnScan(object? sender, RoutedEventArgs e)
    {
        _status.Text = Tr("正在搜索局域网 UPnP 媒体服务器…", "Scanning LAN for UPnP MediaServers…");
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            _servers = await UpnpMediaServerBrowser.DiscoverAsync(TimeSpan.FromSeconds(3), cts.Token);
            _serverList.ItemsSource = _servers.Select(s => s.Name).ToList();
            _status.Text = _servers.Count == 0
                ? Tr("未发现 UPnP 媒体服务器。", "No UPnP media servers found.")
                : Tr($"发现 {_servers.Count} 台服务器。", $"Found {_servers.Count} server(s).");
        }
        catch (Exception x) { _status.Text = x.Message; }
    }

    private async Task LoadFolderAsync(string id)
    {
        if (_currentServer is null) return;
        _status.Text = Tr("正在读取目录…", "Loading directory…");
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            _result = await UpnpMediaServerBrowser.BrowseAsync(_currentServer, id, cts.Token);
            _objectId = id;
            var lines = new List<string>();
            lines.AddRange(_result.Containers.Select(c => $"📁 {c.Title}"));
            lines.AddRange(_result.Items.Select(it => string.IsNullOrEmpty(it.Artist) ? $"♪ {it.Title}" : $"♪ {it.Artist} — {it.Title}"));
            _itemList.ItemsSource = lines;
            _status.Text = Tr($"{_result.Containers.Count} 个文件夹 · {_result.Items.Count} 首曲目", $"{_result.Containers.Count} folder(s) · {_result.Items.Count} item(s)");
        }
        catch (Exception x) { _status.Text = x.Message; }
    }

    private async void OnUp(object? sender, RoutedEventArgs e)
    {
        if (_stack.Count == 0) return;
        await LoadFolderAsync(_stack.Pop());
    }

    private async void OnActivate(object? sender, RoutedEventArgs e)
    {
        var idx = _itemList.SelectedIndex;
        if (idx < 0) return;
        if (idx < _result.Containers.Count)
        {
            _stack.Push(_objectId);
            await LoadFolderAsync(_result.Containers[idx].Id);
        }
        else
        {
            var item = _result.Items[idx - _result.Containers.Count];
            _model.PlayStreamUrl(item.MediaUrl, item.Title, item.Artist, item.Album);
            _status.Text = Tr($"正在播放：{item.Title}", $"Playing: {item.Title}");
        }
    }
}
