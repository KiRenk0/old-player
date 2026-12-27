using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using OldPlayer.Core.Cast;
using OldPlayer.Core.Library;
using OldPlayer.Core.Sources;

namespace OldPlayer.App.ViewModels;

/// <summary>Stage 6 networking &amp; connect: radio/podcasts, UPnP renderer host, LAN remote, ListenBrainz, Discord RPC.</summary>
public sealed partial class MainViewModel
{
    private UpnpRendererHost? _upnpRenderer;
    private LanRemoteServer? _lanServer;
    private LanAuth? _lanAuth;
    private DiscordPresence? _discord;
    private readonly ListenBrainzClient _listenBrainz = new();
    private List<PendingListen> _lbQueue = [];
    private string LbQueuePath => Path.Combine(Services.Settings.DataFolder, "listenbrainz-queue.json");

    public bool UpnpRendererRunning => _upnpRenderer?.IsRunning == true;
    public bool LanRemoteRunning => _lanServer?.IsRunning == true;
    public string LanPairCode => _lanAuth?.PairCode ?? "";
    public int LanActivePort => _lanServer?.Port ?? Settings.LanRemotePort;
    public int ListenBrainzPendingCount => _lbQueue.Count;

    public event Action? ConnectChanged;

    internal void InitConnect()
    {
        LoadLbQueue();
        if (Settings.UpnpRendererEnabled) SetUpnpRenderer(true);
        if (Settings.LanRemoteEnabled) SetLanRemote(true, Settings.LanShareLibrary);
        if (Settings.DiscordPresenceEnabled) SetDiscordPresence(true);
        Player.Started += t =>
        {
            SyncDiscord(t, true);
            _ = SubmitListenBrainzNowPlayingAsync(t);
        };
        Player.StateChanged += s => SyncDiscord(Current, s == Core.Audio.PlaybackState.Playing);
        Player.Played += (t, since, ms) => { _ = SubmitListenBrainzPlayedAsync(t, since); };
    }

    internal void DisposeConnect()
    {
        _upnpRenderer?.Dispose();
        _upnpRenderer = null;
        _lanServer?.Dispose();
        _lanServer = null;
        _discord?.Dispose();
        _discord = null;
        _listenBrainz.Dispose();
    }

    public List<RadioStation> GetRadioStations() => RadioPodcastStore.ReadStations(Settings.RadioStationsJson);
    public void SaveRadioStations(List<RadioStation> list)
    {
        Settings.RadioStationsJson = RadioPodcastStore.WriteStations(list);
        Settings.Save();
        ConnectChanged?.Invoke();
    }

    public List<PodcastFeed> GetPodcastFeeds() => RadioPodcastStore.ReadFeeds(Settings.PodcastFeedsJson);
    public void SavePodcastFeeds(List<PodcastFeed> list)
    {
        Settings.PodcastFeedsJson = RadioPodcastStore.WriteFeeds(list);
        Settings.Save();
        ConnectChanged?.Invoke();
    }

    public void PlayStreamUrl(string url, string title = "", string artist = "", string album = "")
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        var clean = url.Trim();
        var track = new Track
        {
            Id = 0,
            Uri = clean,
            Title = title.Length > 0 ? title : clean,
            Artist = artist.Length > 0 ? artist : Tr("网络流", "Stream"),
            Album = album,
            Codec = "STREAM",
        };
        Player.PlayAll([track], 0);
    }

    public void SetUpnpRenderer(bool enabled)
    {
        Settings.UpnpRendererEnabled = enabled;
        Settings.Save();
        if (!enabled)
        {
            _upnpRenderer?.Dispose();
            _upnpRenderer = null;
            ConnectChanged?.Invoke();
            return;
        }
        try
        {
            _upnpRenderer ??= new UpnpRendererHost(
                url => _ui.BeginInvoke(() => PlayStreamUrl(url, Tr("UPnP 投送", "UPnP stream"))),
                () => _ui.BeginInvoke(() => { if (!IsPlaying) Player.TogglePlay(); }),
                () => _ui.BeginInvoke(() => { if (IsPlaying) Player.TogglePlay(); }),
                () => _ui.BeginInvoke(() => Player.Stop()));
            _upnpRenderer.Start(0);
        }
        catch (Exception e) when (e is HttpListenerException or SocketException or IOException)
        {
            Core.ErrorLog.Write("upnp", e.Message, e);
            ShowMessage(Tr($"UPnP 接收端启动失败：{e.Message}", $"UPnP renderer failed: {e.Message}"));
        }
        ConnectChanged?.Invoke();
    }

    public void SetLanRemote(bool enabled, bool shareLibrary)
    {
        Settings.LanRemoteEnabled = enabled;
        Settings.LanShareLibrary = shareLibrary;
        Settings.Save();
        if (!enabled)
        {
            _lanServer?.Dispose();
            _lanServer = null;
            ConnectChanged?.Invoke();
            return;
        }
        _lanAuth ??= new LanAuth();
        _lanAuth.ShareLibrary = shareLibrary;
        if (_lanServer is not { IsRunning: true })
        {
            _lanServer = new LanRemoteServer(
                _lanAuth,
                () => new LanStatus(
                    Current?.DisplayTitle ?? "",
                    Current?.DisplayArtist ?? "",
                    Current?.DisplayAlbum ?? "",
                    IsPlaying,
                    (long)Player.Engine.Position.TotalMilliseconds,
                    Current?.DurationMs ?? 0,
                    (float)Volume),
                cmd => _ui.BeginInvoke(() => RunLanCommand(cmd)),
                () => _shown.Where(t => !t.IsNetwork).ToList(),
                id => _all.FirstOrDefault(t => t.Id == id && !t.IsNetwork)?.Uri);
            try { _lanServer.Start(Settings.LanRemotePort); }
            catch (Exception e) when (e is HttpListenerException or SocketException or IOException)
            {
                Core.ErrorLog.Write("lan", e.Message, e);
                ShowMessage(Tr($"局域网遥控启动失败：{e.Message}", $"LAN remote failed: {e.Message}"));
            }
        }
        ConnectChanged?.Invoke();
    }

    public string RotateLanPairCode()
    {
        _lanAuth ??= new LanAuth();
        var code = _lanAuth.RotateCode();
        ConnectChanged?.Invoke();
        return code;
    }

    public void RevokeLanTokens()
    {
        _lanAuth?.RevokeAll();
        ConnectChanged?.Invoke();
    }

    private void RunLanCommand(string cmd)
    {
        switch (cmd.ToLowerInvariant())
        {
            case "play": if (!IsPlaying) Player.TogglePlay(); break;
            case "pause": if (IsPlaying) Player.TogglePlay(); break;
            case "toggle": Player.TogglePlay(); break;
            case "next": Player.Next(); break;
            case "previous": Player.Previous(); break;
            case "stop": Player.Stop(); break;
            case "mute": ToggleMute(); break;
            case "vol-up": Volume = Math.Min(1, Volume + 0.05); break;
            case "vol-down": Volume = Math.Max(0, Volume - 0.05); break;
        }
    }

    public static string GetLanAddress(int port)
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address))
                        return $"http://{ua.Address}:{port}/";
            }
        }
        catch (NetworkInformationException) { }
        return $"http://127.0.0.1:{port}/";
    }

    public void SetDiscordPresence(bool enabled)
    {
        Settings.DiscordPresenceEnabled = enabled;
        Settings.Save();
        if (!enabled)
        {
            _discord?.Dispose();
            _discord = null;
        }
        else
        {
            _discord ??= new DiscordPresence();
            if (_discord.Connect()) SyncDiscord(Current, IsPlaying);
        }
        ConnectChanged?.Invoke();
    }

    private void SyncDiscord(Track? track, bool playing)
    {
        if (!Settings.DiscordPresenceEnabled || _discord is null) return;
        if (track is null) _discord.Update("", "", false);
        else _discord.Update(track.DisplayTitle, track.DisplayArtist, playing);
    }

    public void SaveListenBrainz(bool enabled, string username, string tokenPlain)
    {
        Settings.ListenBrainzEnabled = enabled;
        Settings.ListenBrainzUser = username.Trim();
        if (tokenPlain.Length > 0) Settings.ListenBrainzProtectedToken = ListenBrainzConfig.Protect(tokenPlain.Trim());
        Settings.Save();
        ConnectChanged?.Invoke();
    }

    public void ClearListenBrainz()
    {
        Settings.ListenBrainzEnabled = false;
        Settings.ListenBrainzUser = "";
        Settings.ListenBrainzProtectedToken = "";
        Settings.Save();
        _lbQueue.Clear();
        SaveLbQueue();
        ConnectChanged?.Invoke();
    }

    private ListenBrainzConfig LbConfig() => new(Settings.ListenBrainzEnabled, Settings.ListenBrainzUser, Settings.ListenBrainzProtectedToken);

    private async Task SubmitListenBrainzNowPlayingAsync(Track track)
    {
        var cfg = LbConfig();
        if (!cfg.Enabled) return;
        var token = cfg.Token();
        if (token.Length == 0) return;
        try
        {
            var payload = ListenBrainzClient.BuildPayloadJson("playing_now", track);
            await _listenBrainz.SubmitAsync(token, payload, CancellationToken.None);
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or IOException) { }
    }

    private async Task SubmitListenBrainzPlayedAsync(Track track, DateTimeOffset since)
    {
        var cfg = LbConfig();
        if (!cfg.Enabled) return;
        var token = cfg.Token();
        if (token.Length == 0) return;
        var item = new PendingListen(track.DisplayArtist, track.DisplayTitle, track.DisplayAlbum, track.DurationMs, since.ToUnixTimeSeconds());
        try
        {
            await _listenBrainz.SubmitAsync(token, ListenBrainzClient.BuildPayloadJson("single", item.Artist, item.Title, item.Album, item.DurationMs, item.ListenedAtSec), CancellationToken.None);
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or IOException)
        {
            lock (_lbQueue) _lbQueue.Add(item);
            SaveLbQueue();
            _ = _ui.BeginInvoke(() => ConnectChanged?.Invoke());
        }
    }

    public async Task<(int Submitted, int Remaining)> FlushListenBrainzAsync()
    {
        var token = LbConfig().Token();
        if (token.Length == 0) return (0, _lbQueue.Count);
        List<PendingListen> copy;
        lock (_lbQueue) copy = [.. _lbQueue];
        var (submitted, remaining) = await _listenBrainz.FlushQueueAsync(token, copy, CancellationToken.None);
        lock (_lbQueue) _lbQueue = remaining;
        SaveLbQueue();
        ConnectChanged?.Invoke();
        return (submitted, remaining.Count);
    }

    private void LoadLbQueue()
    {
        try
        {
            if (File.Exists(LbQueuePath))
                _lbQueue = JsonSerializer.Deserialize<List<PendingListen>>(File.ReadAllText(LbQueuePath)) ?? [];
        }
        catch (Exception e) when (e is IOException or JsonException) { _lbQueue = []; }
    }

    private void SaveLbQueue()
    {
        try
        {
            List<PendingListen> copy;
            lock (_lbQueue) copy = [.. _lbQueue];
            File.WriteAllText(LbQueuePath, JsonSerializer.Serialize(copy));
        }
        catch (IOException) { }
    }

    public object BuildStatusSnapshot() => new
    {
        title = Current?.DisplayTitle ?? "",
        artist = Current?.DisplayArtist ?? "",
        album = Current?.DisplayAlbum ?? "",
        playing = IsPlaying,
        state = Player.Engine.State.ToString(),
        positionMs = (long)Player.Engine.Position.TotalMilliseconds,
        durationMs = Current?.DurationMs ?? 0,
        volume = Math.Round(Volume * 100),
        speed = Settings.Engine.PlaybackSpeed,
        skin = Skin,
        uri = Current?.Uri ?? "",
    };
}
