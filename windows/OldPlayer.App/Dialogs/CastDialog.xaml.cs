using System.IO;
using System.Windows;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Cast;

namespace OldPlayer.App.Dialogs;

public partial class CastDialog
{
    private sealed record Entry(string Label, CastDevice Device);

    private readonly MainViewModel _model;
    private readonly List<CastDevice> _devices = [];
    private CastMediaServer? _server;
    private ChromecastCaster? _chromecast;
    private CastDevice? _active;
    private CancellationTokenSource? _scan;

    public CastDialog(MainViewModel model)
    {
        _model = model;
        InitializeComponent();
        StatusText.Text = Tr("点击“搜索设备”查找局域网中的 DLNA 或 Chromecast 设备。", "Click Scan to find DLNA or Chromecast devices on your LAN.");
    }

    private async void OnScan(object sender, RoutedEventArgs e)
    {
        _scan?.Cancel();
        _scan = new CancellationTokenSource();
        ScanBtn.IsEnabled = false;
        StatusText.Text = Tr("正在搜索局域网设备…", "Scanning LAN…");
        try
        {
            var dlna = DlnaCaster.DiscoverAsync(TimeSpan.FromSeconds(3), _scan.Token);
            var cast = ChromecastCaster.DiscoverAsync(TimeSpan.FromSeconds(3), _scan.Token);
            var results = await Task.WhenAll(dlna, cast);
            _devices.Clear();
            _devices.AddRange(results[0]);
            _devices.AddRange(results[1]);
            RefreshList();
            StatusText.Text = _devices.Count == 0
                ? Tr("没有找到设备。也可以手动输入 Chromecast 的 IP 地址。", "No devices found. You can also enter a Chromecast IP address.")
                : Tr($"找到 {_devices.Count} 台设备。", $"Found {_devices.Count} device(s).");
        }
        catch (Exception x) when (x is IOException or OperationCanceledException or System.Net.Sockets.SocketException)
        {
            StatusText.Text = x.Message;
        }
        finally { ScanBtn.IsEnabled = true; }
    }

    private void OnAddIp(object sender, RoutedEventArgs e)
    {
        var ip = ManualIp.Text.Trim();
        if (ip.Length == 0) return;
        _devices.Add(new CastDevice($"cast:{ip}", $"Chromecast ({ip})", CastKind.Chromecast, ip));
        RefreshList();
        DeviceList.SelectedIndex = _devices.Count - 1;
    }

    private void RefreshList() =>
        DeviceList.ItemsSource = _devices.Select(d => new Entry($"[{(d.Kind == CastKind.Dlna ? "DLNA" : "Cast")}] {d.Name} ({d.Address})", d)).ToList();

    private async void OnCast(object sender, RoutedEventArgs e)
    {
        if (DeviceList.SelectedItem is not Entry entry) { StatusText.Text = Tr("请先选择一台设备", "Select a device first"); return; }
        if (_model.Current is not { } track) { StatusText.Text = Tr("当前没有正在播放的歌曲", "No song selected"); return; }
        if (track.IsNetwork) { StatusText.Text = Tr("目前仅支持投送本地歌曲", "Only local songs can be cast right now"); return; }
        try
        {
            _server ??= new CastMediaServer();
            var len = new FileInfo(track.Uri).Length;
            var url = _server.SetTrack(Path.GetFileName(track.Uri), len, () => File.OpenRead(track.Uri));
            if (_model.IsPlaying) _model.Player.TogglePlay();
            StatusText.Text = Tr($"正在投送到 {entry.Device.Name}…", $"Casting to {entry.Device.Name}…");
            if (entry.Device.Kind == CastKind.Dlna)
                await DlnaCaster.CastTrackAsync(entry.Device, url, track, CancellationToken.None);
            else
            {
                _chromecast ??= new ChromecastCaster();
                await _chromecast.CastTrackAsync(entry.Device, url, track, CancellationToken.None);
            }
            _active = entry.Device;
            StatusText.Text = Tr($"正在 {entry.Device.Name} 上播放：{track.DisplayTitle}", $"Playing on {entry.Device.Name}: {track.DisplayTitle}");
        }
        catch (Exception x)
        {
            StatusText.Text = Tr($"投送失败：{x.Message}", $"Cast failed: {x.Message}");
        }
    }

    private async void OnPause(object sender, RoutedEventArgs e)
    {
        if (_active is null) return;
        try { if (_active.Kind == CastKind.Dlna) await DlnaCaster.PauseAsync(_active, CancellationToken.None); else if (_chromecast != null) await _chromecast.PauseAsync(CancellationToken.None); }
        catch (Exception x) { StatusText.Text = x.Message; }
    }

    private async void OnResume(object sender, RoutedEventArgs e)
    {
        if (_active is null) return;
        try { if (_active.Kind == CastKind.Dlna) await DlnaCaster.ResumeAsync(_active, CancellationToken.None); else if (_chromecast != null) await _chromecast.ResumeAsync(CancellationToken.None); }
        catch (Exception x) { StatusText.Text = x.Message; }
    }

    private async void OnStop(object sender, RoutedEventArgs e)
    {
        if (_active is null) return;
        try { if (_active.Kind == CastKind.Dlna) await DlnaCaster.StopAsync(_active, CancellationToken.None); else if (_chromecast != null) await _chromecast.StopAsync(CancellationToken.None); }
        catch (Exception x) { StatusText.Text = x.Message; }
        _active = null;
    }

    protected override void OnClosed(EventArgs e)
    {
        _scan?.Cancel();
        _chromecast?.Dispose();
        _server?.Dispose();
        base.OnClosed(e);
    }
}
