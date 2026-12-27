using System.Windows;
using System.Windows.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Sources;

namespace OldPlayer.App.Dialogs;

/// <summary>LAN web remote control, optional library sharing, and peer remote client.</summary>
public sealed class LanRemoteDialog : DialogWindow
{
    private readonly MainViewModel _model;
    private readonly CheckBox _enableCheck = new();
    private readonly CheckBox _shareCheck = new();
    private readonly TextBlock _infoText = new();
    private readonly TextBox _peerUrl = new();
    private readonly TextBox _peerCode = new();
    private readonly TextBlock _status = new();
    private LanLinkClient? _client;
    private bool _loading = true;

    public LanRemoteDialog(MainViewModel model)
    {
        _model = model;
        Title = Tr("局域网遥控与曲库共享", "LAN Remote & Library Share");
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;

        var root = new StackPanel { Margin = new Thickness(18) };
        var head = new TextBlock { Text = Tr("局域网网页遥控", "LAN Web Remote"), FontSize = 15, Margin = new Thickness(0, 0, 0, 6) };
        var hint = new TextBlock
        {
            Text = Tr("默认关闭。开启后仅在局域网内监听配对码验证后的控制请求；未勾选“共享曲库”时不会暴露文件或歌曲列表。",
                "Off by default. When enabled, accepts pairing-code protected controls on your local network only. Library files and track lists stay hidden unless Share library is enabled."),
            TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 10),
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
        root.Children.Add(head);
        root.Children.Add(hint);

        _enableCheck.Content = Tr("开启局域网遥控服务", "Enable LAN remote server");
        _enableCheck.IsChecked = _model.Settings.LanRemoteEnabled;
        _enableCheck.Checked += OnToggle;
        _enableCheck.Unchecked += OnToggle;
        root.Children.Add(_enableCheck);

        _shareCheck.Content = Tr("同时向已配对设备共享本地曲库", "Also share local library with paired devices");
        _shareCheck.Margin = new Thickness(0, 6, 0, 10);
        _shareCheck.IsChecked = _model.Settings.LanShareLibrary;
        _shareCheck.Checked += OnToggle;
        _shareCheck.Unchecked += OnToggle;
        root.Children.Add(_shareCheck);

        _infoText.FontSize = 13;
        _infoText.TextWrapping = TextWrapping.Wrap;
        _infoText.Margin = new Thickness(0, 0, 0, 10);
        root.Children.Add(_infoText);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
        var rot = MakeBtn(Tr("换配对码", "Rotate code"), (_, _) => { _model.RotateLanPairCode(); Refresh(); });
        rot.Margin = new Thickness(0, 0, 8, 0);
        btns.Children.Add(rot);
        btns.Children.Add(MakeBtn(Tr("断开所有已配对设备", "Revoke devices"), (_, _) => { _model.RevokeLanTokens(); _status.Text = Tr("已清除所有配对令牌。", "All pairing tokens revoked."); }));
        root.Children.Add(btns);

        var peerHead = new TextBlock { Text = Tr("遥控另一台 Old Player", "Control another Old Player"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
        root.Children.Add(peerHead);
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        _peerUrl.SetResourceReference(StyleProperty, "FieldBox");
        _peerUrl.Text = "http://192.168.1.";
        _peerUrl.Margin = new Thickness(0, 2, 0, 2);
        _peerCode.SetResourceReference(StyleProperty, "FieldBox");
        _peerCode.Margin = new Thickness(0, 2, 0, 2);
        var l1 = new TextBlock { Text = Tr("地址", "Address"), VerticalAlignment = VerticalAlignment.Center };
        var l2 = new TextBlock { Text = Tr("配对码", "Pair code"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(l2, 1); Grid.SetColumn(_peerUrl, 1); Grid.SetRow(_peerCode, 1); Grid.SetColumn(_peerCode, 1);
        grid.Children.Add(l1); grid.Children.Add(_peerUrl); grid.Children.Add(l2); grid.Children.Add(_peerCode);
        root.Children.Add(grid);

        var pbtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var pairBtn = MakeBtn(Tr("配对", "Pair"), OnPairPeer);
        var prevBtn = MakeBtn("⏮", (_, _) => SendCmd("previous"));
        var playBtn = MakeBtn("⏯", (_, _) => SendCmd("toggle"));
        var nextBtn = MakeBtn("⏭", (_, _) => SendCmd("next"));
        pairBtn.Margin = new Thickness(0, 0, 8, 0);
        prevBtn.Margin = new Thickness(0, 0, 6, 0);
        playBtn.Margin = new Thickness(0, 0, 6, 0);
        pbtns.Children.Add(pairBtn); pbtns.Children.Add(prevBtn); pbtns.Children.Add(playBtn); pbtns.Children.Add(nextBtn);
        root.Children.Add(pbtns);

        _status.TextWrapping = TextWrapping.Wrap;
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
        root.Children.Add(_status);
        Content = root;

        _loading = false;
        Refresh();
    }

    private Button MakeBtn(string text, RoutedEventHandler click)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 4, 12, 4) };
        b.SetResourceReference(StyleProperty, "GlossButton");
        b.Click += click;
        return b;
    }

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _model.SetLanRemote(_enableCheck.IsChecked == true, _shareCheck.IsChecked == true);
        Refresh();
    }

    private void Refresh()
    {
        _infoText.Text = _model.LanRemoteRunning
            ? Tr($"地址：{MainViewModel.GetLanAddress(_model.LanActivePort)}\n6 位配对码：{_model.LanPairCode}",
                 $"URL: {MainViewModel.GetLanAddress(_model.LanActivePort)}\n6-digit pair code: {_model.LanPairCode}")
            : Tr("服务当前已关闭。", "Server is currently stopped.");
    }

    private async void OnPairPeer(object? sender, RoutedEventArgs e)
    {
        try
        {
            _client?.Dispose();
            _client = new LanLinkClient(_peerUrl.Text.Trim());
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _client.PairAsync(_peerCode.Text.Trim(), cts.Token);
            _status.Text = Tr("已配对，可直接控制对方播放。", "Paired and ready to control playback.");
        }
        catch (Exception x) { _status.Text = x.Message; }
    }

    private async void SendCmd(string cmd)
    {
        if (_client is null) { _status.Text = Tr("请先配对", "Pair first"); return; }
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _client.ControlAsync(cmd, cts.Token);
            _status.Text = Tr($"已发送：{cmd}", $"Sent: {cmd}");
        }
        catch (Exception x) { _status.Text = x.Message; }
    }

    protected override void OnClosed(EventArgs e)
    {
        _client?.Dispose();
        base.OnClosed(e);
    }
}
