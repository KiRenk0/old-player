using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;
using OldPlayer.App.Controls;
using OldPlayer.App.Services;
using OldPlayer.App.ViewModels;
using OldPlayer.App.Views;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Sources;

namespace OldPlayer.App.Dialogs;

/// <summary>Everything takes effect at once; there is no separate apply step.</summary>
public partial class SettingsDialog
{
    private sealed record Choice(string Label, object? Value)
    {
        public override string ToString() => Label; // what a screen reader says
    }
    private sealed record EqPresetFile(string Id, string Zh, string En, double[] Gains);

    private readonly MainViewModel _model = App.Model!;
    private Settings Settings => _model.Settings;
    private readonly List<DragSlider> _faders = []; // preamp first, then the ten bands
    private bool _loading = true;

    public SettingsDialog()
    {
        DataContext = _model;
        InitializeComponent();
        LoadSound();
        LoadEq();
        LoadEffects();
        LoadRest();
        LoadAppearance();
        LoadConnect();
        ShowPlugins();
        _loading = false;
        _model.Plugins.Changed += OnPluginsChanged;
    }

    public int StartPage { set => Pages.SelectedIndex = value; }

    private void OnPage(object sender, SelectionChangedEventArgs e)
    {
        if (Sheets is null) return;
        for (var i = 0; i < Sheets.Children.Count; i++) Sheets.Children[i].Visibility = i == Pages.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void Fill(ComboBox box, IEnumerable<Choice> choices, object? value)
    {
        var list = choices.ToList();
        box.ItemsSource = list;
        box.SelectedItem = list.FirstOrDefault(c => Equals(c.Value, value)) ?? list[0];
    }

    private static T Picked<T>(ComboBox box) => (T)((Choice)box.SelectedItem).Value!;

    // ---- sound ---------------------------------------------------------------------------------

    private void LoadSound()
    {
        var engine = Settings.Engine;
        var devices = new List<Choice> { new(Tr("系统默认设备（共享）", "System default (shared)"), (OutputKind.WasapiShared, (string?)null)) };
        try
        {
            devices.AddRange(OutputFactory.ListDevices().OrderBy(d => d.Kind).Select(d => new Choice(d.Kind switch
            {
                OutputKind.WasapiShared => Tr($"{d.Name}（共享）", $"{d.Name} (shared)"), OutputKind.WasapiExclusive => Tr($"{d.Name}（独占）", $"{d.Name} (exclusive)"), _ => $"ASIO: {d.Name}",
            }, (d.Kind, (string?)d.Id))));
        }
        catch (System.Runtime.InteropServices.COMException) { } // audio service stopped: only the default stays
        Fill(Device, devices, (engine.Output, engine.DeviceId));
        BitPerfect.IsChecked = engine.BitPerfect;
        Dop.IsChecked = engine.Dop;
        PcmToDsd.IsChecked = engine.PcmToDsd;
        Fill(Latency, new[] { 30, 50, 100, 200, 400 }.Select(v => new Choice(Tr($"{v} 毫秒", $"{v} ms"), v)), engine.LatencyMs);
        Fill(GainMode, [new(Tr("关闭", "Off"), ReplayGainMode.Off), new(Tr("按单曲", "By song"), ReplayGainMode.Track), new(Tr("按专辑", "By album"), ReplayGainMode.Album), new(Tr("自动（连续播放专辑时按专辑）", "Automatic (by album within albums)"), ReplayGainMode.Auto)], engine.ReplayGain);
        Fill(GainPreamp, Enumerable.Range(-6, 13).Select(v => new Choice($"{v:+0;-0;0} dB", (double)v)), engine.ReplayGainPreampDb);
        Fill(Crossfade, new[] { -1, 0, 2, 4, 6, 8, 12 }.Select(v => new Choice(v < 0 ? Tr("智能过渡（按节拍、调性和人声衔接）", "Smart (joined by beat, key and voice)") : v == 0 ? Tr("关闭（无缝衔接）", "Off (gapless)") : Tr($"{v} 秒", $"{v} s"), (double)v)), engine.SmartMix ? -1.0 : engine.CrossfadeSeconds);
        Fill(SpeedBox, new[] { 0.5, 0.75, 0.9, 1.0, 1.1, 1.25, 1.5, 1.75, 2.0 }.Select(v => new Choice(v == 1.0 ? Tr("1.0x（正常）", "1.0x (normal)") : $"{v:0.##}x", v)), engine.PlaybackSpeed);
        SmartCrossfade.IsChecked = engine.SmartCrossfade;
        Fill(FadeBox, new[] { 0, 100, 200, 300, 500, 1000, 2000 }.Select(v => new Choice(v == 0 ? Tr("关闭", "Off") : Tr($"{v / 1000.0:0.#} 秒", $"{v / 1000.0:0.#} s"), v)), engine.FadeMs);
        SkipSilence.IsChecked = engine.SkipSilence;
        Fill(PitchBox, Enumerable.Range(-12, 25).Reverse().Select(v => new Choice(ViewModels.MainViewModel.PitchText(v), (double)v)), engine.PitchSemitones);
        Fill(VolumeTop, Enumerable.Range(3, 8).Reverse().Select(v => new Choice(v == 10 ? Tr("不限制", "No limit") : $"{v * 10}%", v / 10.0)), engine.VolumeLimit);
        BestResampling.IsChecked = engine.BestResampling;
        Dither.IsChecked = engine.Dither;
        Fill(PlacesBox, [new(Tr("关闭", "Off"), PlaceMemory.Off), new(Tr("20 分钟以上的歌曲", "Songs of 20 minutes and more"), PlaceMemory.Long), new(Tr("所有歌曲", "All songs"), PlaceMemory.All)], Settings.RememberPlaces);
        FollowCursor.IsChecked = Settings.FollowCursor;
        UpdateSound();
    }

    private void OnPlaying(object sender, RoutedEventArgs e)
    {
        if (!_loading) _model.SetPlaying(Picked<PlaceMemory>(PlacesBox), FollowCursor.IsChecked == true);
    }

    private void UpdateSound()
    {
        var exclusive = Picked<(OutputKind Kind, string?)>(Device).Kind != OutputKind.WasapiShared;
        BitPerfect.IsEnabled = Dop.IsEnabled = exclusive;
        PcmToDsd.IsEnabled = exclusive && BitPerfect.IsChecked != true;
    }

    private void OnSound(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var (kind, id) = Picked<(OutputKind, string?)>(Device);
        UpdateSound();
        _model.ApplyEngine(Settings.Engine with
        {
            Output = kind, DeviceId = id, BitPerfect = BitPerfect.IsChecked == true, Dop = Dop.IsChecked == true, PcmToDsd = PcmToDsd.IsChecked == true, LatencyMs = Picked<int>(Latency),
            ReplayGain = Picked<ReplayGainMode>(GainMode), ReplayGainPreampDb = Picked<double>(GainPreamp), CrossfadeSeconds = Math.Max(0, Picked<double>(Crossfade)), SmartMix = Picked<double>(Crossfade) < 0,
            PlaybackSpeed = Picked<double>(SpeedBox), PitchSemitones = Picked<double>(PitchBox), FadeMs = Picked<int>(FadeBox),
            SmartCrossfade = SmartCrossfade.IsChecked == true, SkipSilence = SkipSilence.IsChecked == true, VolumeLimit = Picked<double>(VolumeTop),
            BestResampling = BestResampling.IsChecked == true, Dither = Dither.IsChecked == true,
        });
        Settings.Save();
    }

    // ---- equaliser -----------------------------------------------------------------------------

    private static double ToLevel(double db) => (db + 12) / 24;
    private static double ToDb(double level) => Math.Round((level * 24 - 12) * 2) / 2; // half-decibel steps

    private void LoadEq()
    {
        EqOn.IsChecked = Settings.EqEnabled;
        AddFader(Tr("前级", "Preamp"), Settings.EqPreamp);
        for (var i = 0; i < Equalizer.Frequencies.Length; i++)
        {
            var f = Equalizer.Frequencies[i];
            AddFader(f >= 1000 ? $"{f / 1000:0}k" : $"{f:0}", Settings.EqGains[i]);
        }
        var file = Path.Combine(AppContext.BaseDirectory, "shared", "eq-presets.json");
        var presets = JsonSerializer.Deserialize<EqPresetFile[]>(File.ReadAllText(file), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        _ownPresets = [.. presets.Select(p => new Choice(Tr(p.Zh, p.En), p.Gains))];
        ShowEqPresets();
        PeqOn.IsChecked = Settings.ParametricEqEnabled;
        UpdatePeqStatus();
    }

    private void UpdatePeqStatus()
    {
        PeqStatus.Text = Settings.ParametricEqBands.Count == 0
            ? Tr("尚未导入 AutoEq 参数文件（.txt）。", "No AutoEq parametric file (.txt) imported yet.")
            : Tr($"当前：{Settings.ParametricEqName}（{Settings.ParametricEqBands.Count} 个频段，前级 {Settings.ParametricEqPreamp:+0.#;-0.#;0} dB）",
                $"Profile: {Settings.ParametricEqName} ({Settings.ParametricEqBands.Count} bands, preamp {Settings.ParametricEqPreamp:+0.#;-0.#;0} dB)");
    }

    private void OnPeqToggle(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _model.ApplyParametricEq(PeqOn.IsChecked == true, Settings.ParametricEqName, Settings.ParametricEqPreamp, Settings.ParametricEqBands);
        UpdatePeqStatus();
    }

    private void OnImportAutoEq(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = Tr("导入 AutoEq 参数文件", "Import AutoEq file"), Filter = "Text (*.txt)|*.txt" };
        if (dialog.ShowDialog(this) != true) return;
        var profile = AutoEqParser.Parse(File.ReadAllText(dialog.FileName), Path.GetFileNameWithoutExtension(dialog.FileName));
        if (profile.Bands.Count == 0)
        {
            MessageBox.Show(this, Tr("未能在这个文件里识别到 Filter 参数", "No Filter entries were found in this file"), "Old Player", MessageBoxButton.OK);
            return;
        }
        _loading = true;
        PeqOn.IsChecked = true;
        _loading = false;
        _model.ApplyParametricEq(true, profile.Name, profile.PreampDb, profile.Bands);
        UpdatePeqStatus();
    }

    private void OnClearAutoEq(object sender, RoutedEventArgs e)
    {
        _loading = true;
        PeqOn.IsChecked = false;
        _loading = false;
        _model.ApplyParametricEq(false, "", 0, []);
        UpdatePeqStatus();
    }

    private List<Choice> _ownPresets = [];

    private void ShowEqPresets()
    {
        var before = _loading;
        _loading = true; // showing the name of what is set must not set it again
        EqPreset.ItemsSource = _ownPresets.Concat(_model.Plugins.EqPresets.Select(p => new Choice(p.Name, p.Gains))).ToList();
        EqPreset.SelectedItem = EqPreset.Items.Cast<Choice>().FirstOrDefault(c => ((double[])c.Value!).SequenceEqual(Settings.EqGains));
        _loading = before;
    }

    private void AddFader(string name, double db)
    {
        var fader = new DragSlider { Style = (Style)FindResource("Fader"), Value = ToLevel(db) };
        var value = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, FontSize = 11, Margin = new Thickness(0, 0, 0, 6), Text = $"{db:+0.#;-0.#;0}" };
        fader.ValueChanged += (_, _) =>
        {
            value.Text = $"{ToDb(fader.Value):+0.#;-0.#;0}";
            if (_loading) return;
            EqPreset.SelectedItem = null;
            ApplyEq();
        };
        fader.MouseDoubleClick += (_, _) => fader.Value = 0.5;
        var label = new TextBlock { Text = name, HorizontalAlignment = HorizontalAlignment.Center, FontSize = 11, Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(value, Dock.Top);
        DockPanel.SetDock(label, Dock.Bottom);
        Faders.Children.Add(new DockPanel { Children = { value, label, fader } });
        _faders.Add(fader);
    }

    private void OnEq(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        ApplyEq();
        Settings.Save();
    }

    private void OnEqPreset(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || EqPreset.SelectedItem is not Choice { Value: double[] gains }) return;
        _loading = true;
        for (var i = 0; i < gains.Length; i++) _faders[i + 1].Value = ToLevel(gains[i]);
        _faders[0].Value = ToLevel(-Math.Max(0, gains.Max())); // leave room for the boost
        EqOn.IsChecked = true;
        _loading = false;
        ApplyEq();
        Settings.Save();
    }

    private void ApplyEq()
    {
        Settings.EqEnabled = EqOn.IsChecked == true;
        Settings.EqPreamp = ToDb(_faders[0].Value);
        Settings.EqGains = [.. _faders.Skip(1).Select(f => ToDb(f.Value))];
        _model.Player.Engine.SetEqualizer(Settings.EqEnabled, Settings.EqPreamp, Settings.EqGains);
    }

    // ---- lyrics, folders, sources, other -------------------------------------------------------

    private void LoadRest()
    {
        ResetUpdate();
        (Reading.IsChecked, Translation.IsChecked, Pinyin.IsChecked) = (_model.ShowReading, _model.ShowTranslation, _model.ChineseReading);
        Online.IsChecked = Settings.OnlineLyrics;
        Desktop.IsChecked = Settings.DesktopLyrics;
        DesktopLocked.IsChecked = Settings.DesktopLyricsLocked;
        Fill(DesktopSize, new[] { 22, 28, 34, 42, 52, 64 }.Select(v => new Choice(v.ToString(), (double)v)), Settings.DesktopLyricsSize);
        FolderList.ItemsSource = Settings.Folders.ToList();
        ShowSources();
        SyncUrlBox.Text = Settings.SyncUrl;
        SyncUserBox.Text = Settings.SyncUser;
        SyncStatus.Text = Settings.LastSyncAt > 0
            ? Tr($"上次同步：{DateTimeOffset.FromUnixTimeMilliseconds(Settings.LastSyncAt).ToLocalTime():g}", $"Last sync: {DateTimeOffset.FromUnixTimeMilliseconds(Settings.LastSyncAt).ToLocalTime():g}")
            : "";
        Fill(LanguageBox, [new("跟随 Windows / Same as Windows", ""), new("中文", "zh"), new("English", "en")], Settings.Language);
        Tray.IsChecked = Settings.CloseToTray;
        UpdateFileAssoc();
        OnlineCovers.IsChecked = Settings.OnlineCovers;
        AutoUpdateOn.IsChecked = Settings.AutoCheckUpdates;
        TagLookupOn.IsChecked = Settings.TagLookup;
        AcoustIdBox.Text = Settings.AcoustIdKey;
        GainInFilesOn.IsChecked = Settings.GainInFiles;
        Fill(Cache, new long[] { 512, 1024, 2048, 4096, 8192 }.Select(v => new Choice(v < 1024 ? $"{v} MB" : $"{v / 1024} GB", v)), Settings.CacheLimitMb);
        Fill(VizQualityBox, [new(Tr("高清 (HD)", "High definition (HD)"), false), new(Tr("低清（复古 / 省性能）", "Low definition (retro / light)"), true)], Settings.VizLowRes);
        DataPlace.Text = Tr($"设置、曲库和缓存保存在 {Settings.DataFolder}", $"Settings, library and cache are kept in {Settings.DataFolder}");
        LoadLyricLook();
        LoadHotkeys();
        LoadLastFm();
    }

    private void OnLines(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        (_model.ShowReading, _model.ShowTranslation, _model.ChineseReading) = (Reading.IsChecked == true, Translation.IsChecked == true, Pinyin.IsChecked == true);
    }

    private void OnLyrics(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var turnedOn = !Settings.OnlineLyrics && Online.IsChecked == true;
        Settings.OnlineLyrics = Online.IsChecked == true;
        Settings.DesktopLyricsLocked = DesktopLocked.IsChecked == true;
        Settings.DesktopLyricsSize = Picked<double>(DesktopSize);
        Settings.DesktopLyrics = Desktop.IsChecked == true;
        DesktopLyrics.Update(_model);
        Settings.Save();
        if (turnedOn && _model.Lyrics.Lines.Count == 0) _model.ReloadLyrics();
    }

    private async void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Tr("选择音乐文件夹", "Choose a music folder"), Multiselect = true };
        if (dialog.ShowDialog(this) != true) return;
        foreach (var f in dialog.FolderNames)
            if (!Settings.Folders.Contains(f, StringComparer.OrdinalIgnoreCase)) Settings.Folders.Add(f);
        await FoldersChanged();
    }

    private async void OnBrowseSmb(object sender, RoutedEventArgs e)
    {
        var dialog = new SmbBrowseDialog { Owner = this };
        if (dialog.ShowDialog() != true || dialog.SelectedUncPath is not { } path) return;
        if (!Settings.Folders.Contains(path, StringComparer.OrdinalIgnoreCase)) Settings.Folders.Add(path);
        await FoldersChanged();
    }

    private async void OnStreamingDownloads(object sender, RoutedEventArgs e)
    {
        var dialog = new StreamingDialog(Settings.Folders) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        Settings.Folders.AddRange(dialog.Chosen.Where(f => !Settings.Folders.Contains(f, StringComparer.OrdinalIgnoreCase)));
        await FoldersChanged();
    }

    private void OnDuplicates(object sender, RoutedEventArgs e) =>
        new DuplicatesDialog(_model) { Owner = this }.ShowDialog();

    private async void OnRemoveFolder(object sender, RoutedEventArgs e)
    {
        if (FolderList.SelectedItem is not string f) return;
        Settings.Folders.Remove(f);
        await FoldersChanged();
    }

    private void UpdateFileAssoc()
    {
        var on = FileAssociations.IsRegistered();
        FileAssocButton.Content = on ? Tr("取消“打开方式”登记", "Unregister from “Open with”") : Tr("登记到系统的“打开方式”", "Register in Windows “Open with”");
        FileAssocHint.Text = on
            ? Tr("已登记到当前 Windows 账户。可在系统“默认应用”中设为默认播放器。", "Registered for this Windows account. You can also choose Old Player in Windows Default apps.")
            : Tr("登记后可以在资源管理器里右键或双击音频文件用 Old Player 打开。", "Once registered, you can open audio files in Old Player from Explorer’s “Open with” menu or Default apps.");
    }

    private void OnFileAssoc(object sender, RoutedEventArgs e)
    {
        try
        {
            if (FileAssociations.IsRegistered()) FileAssociations.Unregister();
            else FileAssociations.Register();
            UpdateFileAssoc();
        }
        catch (Exception x) when (x is UnauthorizedAccessException or IOException or System.Security.SecurityException or InvalidOperationException)
        {
            FileAssocHint.Text = x.Message;
        }
    }

    private void OnLibraryRules(object sender, RoutedEventArgs e) => new LibraryRulesDialog(_model) { Owner = this }.ShowDialog();

    private async Task FoldersChanged()
    {
        Settings.Save();
        FolderList.ItemsSource = Settings.Folders.ToList();
        _model.WatchFolders();
        if (!_model.IsScanning) await _model.RescanCommand.ExecuteAsync(null);
    }

    private void ShowSources() => SourceList.ItemsSource = Settings.Sources.Select(s => new Choice($"{s.Name} ({s.Address})", s)).ToList();

    private async void OnAddSource(object sender, RoutedEventArgs e)
    {
        var address = SourceAddress.Text.Trim();
        _ = Uri.TryCreate(address, UriKind.Absolute, out var uri);
        var kind = SourceKindBox.SelectedIndex switch
        {
            0 => SourceKind.WebDav,
            1 => SourceKind.Subsonic,
            2 => SourceKind.Jellyfin,
            3 => SourceKind.Emby,
            4 => SourceKind.Ftp,
            5 => SourceKind.Sftp,
            _ => SourceKind.WebDav,
        };
        var okScheme = kind switch
        {
            SourceKind.Ftp => uri?.Scheme == "ftp",
            SourceKind.Sftp => uri?.Scheme is "sftp" or "ssh",
            _ => uri?.Scheme is "http" or "https",
        };
        if (uri is null || !okScheme)
        {
            SourceStatus.Text = kind switch
            {
                SourceKind.Ftp => Tr("地址要以 ftp:// 开头", "The address must start with ftp://"),
                SourceKind.Sftp => Tr("地址要以 sftp:// 开头", "The address must start with sftp://"),
                _ => Tr("地址要以 http:// 或 https:// 开头", "The address must start with http:// or https://"),
            };
            return;
        }
        var config = new SourceConfig(Guid.NewGuid().ToString("N")[..8], kind,
            SourceName.Text.Trim() is { Length: > 0 } name ? name : uri.Host, address, SourceUser.Text.Trim(),
            SourcePassword.Password.Length > 0 ? SourceConfig.Protect(SourcePassword.Password) : "");
        AddSource.IsEnabled = false;
        SourceStatus.Text = Tr("正在连接…", "Connecting…");
        try
        {
            using var source = SourceFactory.Create(config, MainViewModel.CacheFolder);
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await source.TestAsync(limit.Token);
        }
        catch (Exception x) when (x is HttpRequestException or IOException or OperationCanceledException or JsonException or System.Xml.XmlException
                                       or UnauthorizedAccessException or InvalidOperationException or NotSupportedException or KeyNotFoundException)
        {
            SourceStatus.Text = x switch
            {
                OperationCanceledException => Tr("连接超时", "The connection timed out"),
                JsonException or System.Xml.XmlException or KeyNotFoundException => Tr("这个地址返回的不是音乐服务的内容，请检查类型和地址", "What this address returns is not from a music service. Check kind and address"),
                _ => x.Message,
            };
            return;
        }
        finally { AddSource.IsEnabled = true; }
        Settings.Sources.Add(config);
        Settings.Save();
        _model.ReloadSources();
        ShowSources();
        SourceStatus.Text = Tr("已添加，正在读取歌曲", "Added, reading songs");
        SourcePassword.Clear();
        if (!_model.IsScanning) await _model.RescanCommand.ExecuteAsync(null);
        SourceStatus.Text = Tr("已添加", "Added");
    }

    private void OnRemoveSource(object sender, RoutedEventArgs e)
    {
        if (SourceList.SelectedItem is not Choice { Value: SourceConfig config }) return;
        Settings.Sources.Remove(config);
        Settings.Save();
        _model.Library.Remove(_model.EveryTrack.Where(t => t.Uri.StartsWith($"src://{config.Id}/", StringComparison.Ordinal)).Select(t => t.Uri).ToList());
        _model.ReloadSources();
        _model.Reload();
        ShowSources();
    }

    private async void OnWebDavSync(object sender, RoutedEventArgs e)
    {
        var url = SyncUrlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            SyncStatus.Text = Tr("地址要以 http:// 或 https:// 开头", "The URL must start with http:// or https://");
            return;
        }
        var user = SyncUserBox.Text.Trim();
        var password = SyncPasswordBox.Password.Length > 0 ? SyncPasswordBox.Password : SourceConfig.Unprotect(Settings.SyncProtectedPassword);
        SyncBtn.IsEnabled = false;
        SyncStatus.Text = Tr("正在同步…", "Syncing…");
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var r = await _model.SyncWebDavAsync(url, user, password, limit.Token);
            SyncStatus.Text = Tr($"同步完成：{r.TracksMerged} 首曲目、{r.PlaylistsMerged} 个列表、{r.HistoryAdded} 条记录",
                $"Synced: {r.TracksMerged} tracks, {r.PlaylistsMerged} playlists, {r.HistoryAdded} history rows");
        }
        catch (Exception x)
        {
            ErrorLog.Write("sync", x.Message, x);
            SyncStatus.Text = Tr($"同步失败：{x.Message}", $"Sync failed: {x.Message}");
        }
        finally { SyncBtn.IsEnabled = true; }
    }

    // ---- update --------------------------------------------------------------------------------

    private Release? _update;
    private CancellationTokenSource? _download;

    private void ShowUpdate(string button, string status) { UpdateButton.Content = button; UpdateStatus.Text = status; }
    private static string Version => Tr("当前版本 ", "This is version ") + Updates.Show(Updater.Current);

    public void ShowFoundUpdate(Release found)
    {
        _update = found;
        UpdatePage.Visibility = Visibility.Visible;
        ShowUpdate(Tr("下载并更新", "Download and update"), $"{Version}\n" + Tr($"有新版本 {found.Name}（{found.Size / 1e6:0} MB）。更新后播放器会重新启动，设置和曲库都会保留。",
            $"Version {found.Name} is out ({found.Size / 1e6:0} MB). The player starts again afterwards; settings and library stay."));
    }

    private void ResetUpdate(string? status = null)
    {
        _update = null;
        ShowUpdate(Tr("检查更新", "Check for updates"), $"{Version}{(status is null ? "" : "\n" + status)}");
    }

    /// <summary>One button for the three steps: look, fetch and install, stop fetching.</summary>
    private async void OnUpdate(object sender, RoutedEventArgs e)
    {
        if (_download is { } running) { running.Cancel(); return; }
        try
        {
            if (_update is null)
            {
                UpdateButton.IsEnabled = false;
                ShowUpdate(Tr("正在检查…", "Checking…"), Version);
                var found = await Updater.FindAsync();
                if (found.Version <= Updater.Current) { ResetUpdate(Tr("已经是最新版本", "This is the newest version")); return; }
                _update = found;
                UpdatePage.Visibility = Visibility.Visible;
                ShowUpdate(Tr("下载并更新", "Download and update"), $"{Version}\n" + Tr($"有新版本 {found.Name}（{found.Size / 1e6:0} MB）。更新后播放器会重新启动，设置和曲库都会保留。",
                    $"Version {found.Name} is out ({found.Size / 1e6:0} MB). The player starts again afterwards; settings and library stay."));
                return;
            }
            var release = _update;
            _download = new CancellationTokenSource();
            ShowUpdate(Tr("取消下载", "Stop"), Tr("正在连接…", "Connecting…"));
            var progress = new Progress<double>(p => { if (_download != null) UpdateStatus.Text = p < 1 ? Tr($"正在下载 {release.Name}：{p:0%}", $"Downloading {release.Name}: {p:0%}") : Tr("正在解压…", "Unpacking…"); });
            var folder = await Updater.PrepareAsync(release, progress, _download.Token);
            Updater.Restart(folder);
        }
        catch (Exception x) when (x is HttpRequestException or IOException or OperationCanceledException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ResetUpdate(x switch
            {
                OperationCanceledException when _download?.IsCancellationRequested == true => Tr("已取消", "Stopped"),
                OperationCanceledException => Tr("连接超时", "The connection timed out"),
                HttpRequestException => Tr("连不上 GitHub，请检查网络：", "Cannot reach GitHub. Check the network: ") + x.Message,
                _ => x.Message,
            });
        }
        finally { _download?.Dispose(); _download = null; UpdateButton.IsEnabled = true; }
    }

    private void OnUpdatePage(object sender, RoutedEventArgs e) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_update?.Page ?? Updates.Page) { UseShellExecute = true })?.Dispose();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        KeepFields();
        Settings.Save();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _download?.Cancel();
        _model.Plugins.Changed -= OnPluginsChanged;
        base.OnClosed(e);
    }

    private void OnLicences(object sender, RoutedEventArgs e) =>
        ShowText(Tr("第三方软件许可", "Third-party licences"), File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "shared", "licences.txt")));

    private void ShowText(string title, string content)
    {
        var text = new TextBox
        {
            Text = content, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            BorderThickness = new Thickness(0), Padding = new Thickness(14), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        text.SetResourceReference(BackgroundProperty, "Pane.Back");
        text.SetResourceReference(ForegroundProperty, "Pane.Text");
        new DialogWindow { Title = title, Owner = this, Width = 680, Height = 560, Content = text }.ShowDialog();
    }

    private void OnOther(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (Picked<string>(LanguageBox) is var code && code != Settings.Language)
        {
            Settings.Language = code;
            LanguageHint.Text = code == "en" ? "Takes effect at the next start" : "下次启动时生效 / Takes effect at the next start";
            LanguageHint.Visibility = Visibility.Visible;
        }
        var coversTurnedOn = !Settings.OnlineCovers && OnlineCovers.IsChecked == true;
        Settings.OnlineCovers = OnlineCovers.IsChecked == true;
        Settings.AutoCheckUpdates = AutoUpdateOn.IsChecked == true;
        Settings.TagLookup = TagLookupOn.IsChecked == true;
        Settings.GainInFiles = GainInFilesOn.IsChecked == true;
        Settings.CloseToTray = Tray.IsChecked == true;
        Settings.CacheLimitMb = Picked<long>(Cache);
        _model.VizLowRes = Picked<bool>(VizQualityBox);
        Settings.Save();
        if (coversTurnedOn) { _model.ClearCoverCache(); _model.ReloadCurrentCover(); }
    }

    private void OnAcoustId(object sender, RoutedEventArgs e) { Settings.AcoustIdKey = AcoustIdBox.Text.Trim(); Settings.Save(); }

    private void OnExportBackup(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = Tr("导出备份", "Export backup"),
            Filter = "Old Player Backup (*.json)|*.json",
            FileName = $"oldplayer-backup-{DateTime.Now:yyyyMMdd}.json",
        };
        if (dialog.ShowDialog(this) == true) _model.ExportBackup(dialog.FileName);
    }

    private void OnImportBackup(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = Tr("恢复备份", "Restore backup"),
            Filter = "Old Player Backup (*.json)|*.json",
        };
        if (dialog.ShowDialog(this) != true) return;
        _model.ImportBackup(dialog.FileName);
        _loading = true;
        LoadSound();
        Online.IsChecked = Settings.OnlineLyrics;
        OnlineCovers.IsChecked = Settings.OnlineCovers;
        AutoUpdateOn.IsChecked = Settings.AutoCheckUpdates;
        Fill(VizQualityBox, [new(Tr("高清 (HD)", "High definition (HD)"), false), new(Tr("低清（复古 / 省性能）", "Low definition (retro / light)"), true)], Settings.VizLowRes);
        _loading = false;
    }

    private void OnErrorLog(object sender, RoutedEventArgs e) =>
        new ErrorLogDialog { Owner = this }.ShowDialog();

    // ---- global hotkeys ------------------------------------------------------------------------

    private readonly Dictionary<string, TextBox> _hotkeyBoxes = [];

    private void LoadHotkeys()
    {
        HotkeysEnabled.IsChecked = Settings.GlobalHotkeysEnabled;
        HotkeyRows.Children.Clear();
        _hotkeyBoxes.Clear();
        foreach (var info in GlobalHotkeyManager.Actions)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var label = new TextBlock { Text = Tr(info.Zh, info.En), VerticalAlignment = VerticalAlignment.Center };
            var value = Settings.GlobalHotkeys.TryGetValue(info.Id, out var v) ? v : info.DefaultKeys;
            var box = new TextBox { Text = value, IsReadOnly = true };
            box.SetResourceReference(StyleProperty, "FieldBox");
            box.PreviewKeyDown += (_, e) =>
            {
                e.Handled = true;
                var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
                if (key is System.Windows.Input.Key.Back or System.Windows.Input.Key.Delete)
                {
                    box.Text = "";
                    Settings.GlobalHotkeys[info.Id] = "";
                    ApplyHotkeysFromUi();
                    return;
                }
                if (key is System.Windows.Input.Key.LeftCtrl or System.Windows.Input.Key.RightCtrl
                    or System.Windows.Input.Key.LeftAlt or System.Windows.Input.Key.RightAlt
                    or System.Windows.Input.Key.LeftShift or System.Windows.Input.Key.RightShift
                    or System.Windows.Input.Key.LWin or System.Windows.Input.Key.RWin) return;
                var mods = System.Windows.Input.Keyboard.Modifiers;
                if (mods == System.Windows.Input.ModifierKeys.None) return;
                var formatted = HotkeySpec.Format(mods, key);
                box.Text = formatted;
                Settings.GlobalHotkeys[info.Id] = formatted;
                ApplyHotkeysFromUi();
            };
            Grid.SetColumn(box, 1);
            row.Children.Add(label);
            row.Children.Add(box);
            HotkeyRows.Children.Add(row);
            _hotkeyBoxes[info.Id] = box;
        }
        UpdateHotkeyStatus();
    }

    private void OnHotkeysToggle(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Settings.GlobalHotkeysEnabled = HotkeysEnabled.IsChecked == true;
        ApplyHotkeysFromUi();
    }

    private void OnResetHotkeys(object sender, RoutedEventArgs e)
    {
        Settings.GlobalHotkeys = GlobalHotkeyManager.DefaultMap();
        foreach (var (id, box) in _hotkeyBoxes) box.Text = Settings.GlobalHotkeys[id];
        ApplyHotkeysFromUi();
    }

    private void ApplyHotkeysFromUi()
    {
        Settings.Save();
        App.ApplyGlobalHotkeys();
        UpdateHotkeyStatus();
    }

    private void UpdateHotkeyStatus()
    {
        HotkeyStatus.Text = !Settings.GlobalHotkeysEnabled
            ? Tr("全局快捷键已关闭。", "Global hotkeys are off.")
            : App.HotkeyConflicts.Count == 0
                ? Tr("全部全局快捷键已生效。", "All global hotkeys are active.")
                : Tr("以下快捷键未能注册：\n", "These hotkeys could not be registered:\n") + string.Join('\n', App.HotkeyConflicts);
    }

    // ---- Last.fm -------------------------------------------------------------------------------

    private void LoadLastFm()
    {
        LastFmOn.IsChecked = Settings.LastFmEnabled;
        LastFmNow.IsChecked = Settings.LastFmNowPlaying;
        LastFmKeyBox.Text = Settings.LastFmApiKey;
        LastFmUserBox.Text = Settings.LastFmUsername;
        LastFmSecretBox.Clear();
        LastFmPassBox.Clear();
        LastFmSessionBox.Clear();
        UpdateLastFmInfo();
    }

    private void UpdateLastFmInfo()
    {
        var hasSecret = Settings.LastFmProtectedApiSecret.Length > 0;
        var hasSession = Settings.LastFmProtectedSessionKey.Length > 0;
        LastFmPendingText.Text = Tr(
            $"待补发记录：{_model.LastFm.PendingCount} 条 · API Secret：{(hasSecret ? "已保存" : "未设置")} · Session Key：{(hasSession ? "已保存" : "未设置")}",
            $"Queued scrobbles: {_model.LastFm.PendingCount} · API Secret: {(hasSecret ? "saved" : "not set")} · Session Key: {(hasSession ? "saved" : "not set")}");
    }

    private void OnLastFmSave(object sender, RoutedEventArgs e)
    {
        _model.SaveLastFmSettings(
            LastFmOn.IsChecked == true,
            LastFmNow.IsChecked == true,
            LastFmKeyBox.Text,
            LastFmSecretBox.Password,
            LastFmUserBox.Text,
            LastFmSessionBox.Password);
        LastFmSecretBox.Clear();
        LastFmSessionBox.Clear();
        UpdateLastFmInfo();
        LastFmSettingsStatus.Text = Tr("Last.fm 设置已保存。", "Last.fm settings saved.");
    }

    private async void OnLastFmSignIn(object sender, RoutedEventArgs e)
    {
        LastFmSignInBtn.IsEnabled = false;
        LastFmSettingsStatus.Text = Tr("正在登录 Last.fm…", "Signing in to Last.fm…");
        try
        {
            var (ok, msg) = await _model.SignInLastFmAsync(LastFmKeyBox.Text, LastFmSecretBox.Password, LastFmUserBox.Text, LastFmPassBox.Password);
            LastFmSettingsStatus.Text = msg;
            if (ok)
            {
                LastFmUserBox.Text = Settings.LastFmUsername;
                LastFmSecretBox.Clear();
                LastFmPassBox.Clear();
                LastFmSessionBox.Clear();
            }
            UpdateLastFmInfo();
        }
        finally { LastFmSignInBtn.IsEnabled = true; }
    }

    private async void OnLastFmFlush(object sender, RoutedEventArgs e)
    {
        LastFmFlushBtn.IsEnabled = false;
        try
        {
            var res = await _model.FlushLastFmAsync();
            LastFmSettingsStatus.Text = res.Error is { Length: > 0 } err
                ? Tr($"补发失败：{err}", $"Flush failed: {err}")
                : Tr($"已补发 {res.Submitted} 条，待发 {res.Remaining} 条。", $"Submitted {res.Submitted}, {res.Remaining} pending.");
            UpdateLastFmInfo();
        }
        finally { LastFmFlushBtn.IsEnabled = true; }
    }

    private void OnLastFmSignOut(object sender, RoutedEventArgs e)
    {
        _model.SignOutLastFm();
        LoadLastFm();
        LastFmSettingsStatus.Text = Tr("已退出 Last.fm 登录并清除保存的密钥。", "Signed out of Last.fm and cleared stored credentials.");
    }
}
