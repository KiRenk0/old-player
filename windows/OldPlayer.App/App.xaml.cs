using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Net.Http;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OldPlayer.App.Services;
using OldPlayer.App.ViewModels;
using OldPlayer.App.Views;
using OldPlayer.Core;
using OldPlayer.Core.Audio;

namespace OldPlayer.App;

public partial class App
{
#if DEBUG
    /// <summary>With OLDPLAYER_INSTANCE set, a check runs beside the player in use instead of handing its options to it.</summary>
    private static readonly string InstanceName = "OldPlayer-single-instance" + Environment.GetEnvironmentVariable("OLDPLAYER_INSTANCE");
#else
    private const string InstanceName = "OldPlayer-single-instance";
#endif
    private Mutex? _instance;
    private SystemControls? _controls;
    private GlobalHotkeyManager? _hotkeys;

    public static MainViewModel? Model { get; private set; }
    /// <summary>The window of the skin in use.</summary>
    public static SkinWindow? Shell { get; private set; }
    private static MiniPlayerWindow? _mini;
    public static List<string> HotkeyConflicts { get; private set; } = [];

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (Updater.InstalledFrom(e.Args)) { Shutdown(); return; }
        if (e.Args.Contains("--register-assoc")) { try { FileAssociations.Register(Environment.ProcessPath); } catch { } Shutdown(); return; }
        if (e.Args.Contains("--unregister-assoc")) { try { FileAssociations.Unregister(); } catch { } Shutdown(); return; }
        var files = e.Args.Where(a => !a.StartsWith("--")).Select(Path.GetFullPath).ToArray();
        _instance = new Mutex(true, InstanceName, out var first);
        if (!first)
        {
            HandOver([.. e.Args.Where(a => a.StartsWith("--")), .. files]);
            Shutdown();
            return;
        }

        ErrorLog.Init(Path.Combine(Settings.DataFolder, "error.log"));
        DispatcherUnhandledException += OnCrash;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) ErrorLog.Write("fatal", ex.Message, ex);
            else ErrorLog.Write("fatal", args.ExceptionObject?.ToString() ?? "unknown");
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            ErrorLog.Write("task", args.Exception.Message, args.Exception);
            args.SetObserved();
        };
        FFmpegDecoder.Initialize(Path.Combine(AppContext.BaseDirectory, "ffmpeg"));
        var settings = Settings.Load();
        Lang.Choose(e.Args.LastOrDefault(a => a.StartsWith("--lang="))?[7..] ?? settings.Language);
        Model = new MainViewModel(settings);
        foreach (var a in e.Args.Where(a => a.StartsWith("--") && !a.StartsWith("--dialog="))) ApplyOption(a);
        Model.PropertyChanged += (_, p) => { if (p.PropertyName == nameof(MainViewModel.Skin)) ShowSkin(); };
        Controls.SpokenNames.Register();
        FileAssociations.RefreshIfRegistered();
        ShowSkin();
        foreach (var a in e.Args.Where(a => a.StartsWith("--dialog="))) ApplyOption(a);
        _controls = new SystemControls(Model);
        _hotkeys = new GlobalHotkeyManager(OnGlobalHotkey);
        ApplyGlobalHotkeys();
        DesktopLyrics.Update(Model);
        TaskbarLyrics.Update(Model);
        TaskbarPlayer.Update(Model);
        Listen();
        Updater.CleanUp();
        if (TakesFocus && Model.Settings.AutoCheckUpdates) _ = CheckUpdatesOnStartupAsync(Model);
        if (files.Length > 0) _ = Model.OpenFilesAsync(files);
        else if (Model.Settings.Folders.Count > 0) _ = Model.ScanAsync(false);
    }

    public static void ApplyGlobalHotkeys()
    {
        if (Current is not App app || Model is not { } model || app._hotkeys is null) return;
        HotkeyConflicts = app._hotkeys.Apply(model.Settings.GlobalHotkeysEnabled, model.Settings.GlobalHotkeys);
    }

    private static void OnGlobalHotkey(string action)
    {
        if (Model is not { } model) return;
        switch (action)
        {
            case "PlayPause": model.PlayPauseCommand.Execute(null); break;
            case "Previous": model.PreviousCommand.Execute(null); break;
            case "Next": model.NextCommand.Execute(null); break;
            case "VolumeUp": model.Volume = Math.Min(1, model.Volume + 0.05); break;
            case "VolumeDown": model.Volume = Math.Max(0, model.Volume - 0.05); break;
            case "Mute": model.ToggleMuteCommand.Execute(null); break;
            case "DesktopLyrics":
                model.Settings.DesktopLyrics = !model.Settings.DesktopLyrics;
                model.Settings.Save();
                DesktopLyrics.Update(model);
                break;
        }
    }

    /// <summary>--skin=ipod --viz=scope --page=now --section=Songs --do=next, and --lang=en at the start only. Also reaches a player that is already running.</summary>
    private static void ApplyOption(string option)
    {
        var parts = option[2..].Split('=', 2);
        if (parts.Length < 2 || Model is not { } model) return;
        switch (parts[0])
        {
            case "skin" when model.AllSkins.Any(s => s.Id == parts[1]): model.Skin = parts[1]; break;
            case "viz" when model.AllViz.FirstOrDefault(v => v.Id == parts[1]) is { } viz: model.CurrentViz = viz; break;
            case "viz-quality": model.VizLowRes = parts[1].Equals("low", StringComparison.OrdinalIgnoreCase); break;
            case "page": model.Page = parts[1]; break;
            case "section" when Enum.TryParse<Section>(parts[1], true, out var section): model.Section = section; break;
            case "seek" when double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var at): model.Player.Seek(TimeSpan.FromSeconds(at)); break;
            case "play" when long.TryParse(parts[1], out var id): model.PlayTrackById(id); break;
            case "volume" when double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var vol): model.Volume = Math.Clamp(vol / 100.0, 0, 1); break;
            case "speed" when double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var spd): model.SetSpeed(Math.Clamp(spd, 0.5, 2.0)); break;
            case "url" when parts[1].StartsWith("http://", StringComparison.OrdinalIgnoreCase) || parts[1].StartsWith("https://", StringComparison.OrdinalIgnoreCase):
                model.PlayStreamUrl(parts[1]); break;
            case "status-file":
                try { File.WriteAllText(parts[1], System.Text.Json.JsonSerializer.Serialize(model.BuildStatusSnapshot())); }
                catch (IOException) { }
                break;
#if DEBUG
            case "output": // kind[,part of the device name][,exact]
                var want = parts[1].Split(',');
                var kind = Enum.Parse<OutputKind>(want[0]);
                model.ApplyEngine(model.Settings.Engine with
                {
                    Output = kind, BitPerfect = want.Contains("exact"),
                    DeviceId = want.Length > 1 ? OutputFactory.ListDevices().First(d => d.Kind == kind && d.Name.Contains(want[1])).Id : null,
                });
                break;
            case "desktop": model.Settings.DesktopLyrics = parts[1] == "on"; DesktopLyrics.Update(model); break;
            case "taskbar": model.SetTaskbarLyrics(parts[1] != "off", parts[1] == "right"); break;
            case "taskbar-player": model.SetTaskbarPlayer(parts[1] != "off", parts[1] == "right"); break;
            case "meter" when Enum.TryParse<MeterMode>(parts[1], true, out var mm): model.SetMeterMode(mm); break;
            case "waveform": model.SetWaveformSeek(parts[1] == "on"); break;
            case "look":
                var flag = parts[1].ToLowerInvariant();
                if (flag == "dark") model.UpdateLook(model.Look with { DarkMode = true });
                else if (flag == "cover") model.UpdateLook(model.Look with { CoverColor = true });
                else if (flag == "immersive") model.UpdateLook(model.Look with { ImmersiveMode = true });
                else if (flag == "lowspec") model.UpdateLook(model.Look with { LowSpecMode = true });
                else if (flag == "reset") model.UpdateLook(new LookPrefs());
                break;
            case "search": model.Search = parts[1]; break;
            case "loop": if (parts[1] == "start") model.MarkLoopStart(); else if (parts[1] == "end") model.MarkLoopEnd(); else model.ClearLoop(); break;
            case "bookmark": model.AddBookmark(parts[1]); break;
            case "filter": model.FiltersOpen = parts[1] == "on"; break;
            case "group": model.SongGrouping = parts[1]; break;
            case "open": model.OpenGroup = (model.Section == ViewModels.Section.Playlists ? model.Playlists : model.Groups).FirstOrDefault(g => g.Title == parts[1]); break;
            case "sing": model.SingEnabled = parts[1] != "off"; if (float.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var vocals)) model.VocalLevel = vocals; break;
            case "selfie": SelfieSingWindow.StageOnly = parts[1] != "on"; SelfieSingWindow.Open(model, Shell); if (parts[1] == "record") SelfieSingWindow.ToggleTake(); break; // stage and record leave camera and microphone alone
            case "pose": (Shell as IphoneWindow)?.Pose(parts[1]); (Shell as IpodWindow)?.Pose(parts[1]); break;
            case "dialog":
                var songs = model.AllTracks.Where(t => !t.IsNetwork && !t.IsCue).Take(6).ToList();
                if (parts[1] == "gain") { _ = model.MeasureGainAsync(songs); break; }
                System.Windows.Window dialog = parts[1] switch
                {
                    "tag" => new Dialogs.TagDialog(model, songs[..1]), "tags" => new Dialogs.TagDialog(model, songs), "rename" => new Dialogs.RenameDialog(model, songs),
                    "streaming" => new Dialogs.StreamingDialog(model.Settings.Folders),
                    "convert" => new Dialogs.ConvertDialog(model, songs), "tagtools" => new Dialogs.TagToolsDialog(model, songs), "move" => new Dialogs.FileJobsDialog(model, songs), "check" => new Dialogs.CheckDialog(model, songs),
                    "compare" => new Dialogs.CompareDialog(model, songs[0], songs[1]), "lookup" => new Dialogs.LookupDialog(model, songs), "cd" => new Dialogs.CdDialog(model),
                    "info" => new Dialogs.SongInfoDialog(songs[0]), "rules" => new Dialogs.LibraryRulesDialog(model), "bookmarks" => new Dialogs.BookmarksDialog(model), "lyrics" => new Dialogs.LyricEditorDialog(model, model.Current!), "card" => new Dialogs.LyricCardDialog(model, model.Current!), "smart" => new Dialogs.SmartPlaylistDialog(model),
                    "appearance" => new Dialogs.SettingsDialog { StartPage = 11 },
                    "connect" => new Dialogs.SettingsDialog { StartPage = 12 },
                    "radio" => new Dialogs.RadioPodcastDialog(model),
                    "upnp" => new Dialogs.UpnpBrowseDialog(model),
                    "lan" => new Dialogs.LanRemoteDialog(model),
                    "vst3" => new Dialogs.Vst3Dialog(model),
                    "layout" => new Dialogs.WmpLayoutDialog(model),
                    "palette" => new Dialogs.CommandPaletteDialog(model, Shell),
                    var page => new Dialogs.SettingsDialog { StartPage = int.Parse(page) },
                };
                dialog.Owner = Shell;
                dialog.Show();
                break;
#endif
            case "do":
                switch (parts[1].ToLowerInvariant())
                {
                    case "play": if (!model.IsPlaying) model.PlayPauseCommand.Execute(null); break;
                    case "pause": if (model.IsPlaying) model.PlayPauseCommand.Execute(null); break;
                    case "resume": if (!model.IsPlaying) model.PlayPauseCommand.Execute(null); break;
                    case "toggle": model.PlayPauseCommand.Execute(null); break;
                    case "next": model.NextCommand.Execute(null); break;
                    case "previous": model.PreviousCommand.Execute(null); break;
                    case "stop": model.StopCommand.Execute(null); break;
                    case "back": model.BackCommand.Execute(null); break;
                    case "vol-up": model.Volume = Math.Min(1, model.Volume + 0.05); break;
                    case "vol-down": model.Volume = Math.Max(0, model.Volume - 0.05); break;
                    case "mute": model.ToggleMuteCommand.Execute(null); break;
                    case "shuffle": model.Shuffle = !model.Shuffle; break;
                    case "repeat": model.CycleRepeatCommand.Execute(null); break;
                    case "sing": model.ToggleSingCommand.Execute(null); break;
                    case "immersive": model.ToggleImmersiveModeCommand.Execute(null); break;
                    case "quit": Quit(); break;
                }
                break;
        }
    }

    /// <summary>Off during automated checks, which must not catch what the user types elsewhere.</summary>
    public static bool TakesFocus { get; } = Environment.GetEnvironmentVariable("OLDPLAYER_NO_FOCUS") is null;

    private void ShowSkin()
    {
        var skin = Model!.Skin;
        var pluginTheme = Model.Plugins.Themes.FirstOrDefault(t => t.Id == skin);
        var effective = pluginTheme?.Base ?? skin;
        var theme = effective switch
        {
            "wmp9" => "Wmp9",
            "wmp10" => "Wmp10",
            "wmp11" => "Wmp11",
            "winamp" => "Winamp",
            "zune" => "Zune",
            _ => "Wmp12",
        };
        var dict = new ResourceDictionary { Source = new Uri($"/OldPlayer;component/Themes/{theme}.xaml", UriKind.Relative) };
        if (pluginTheme != null)
        {
            static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
            dict["Accent"] = Brush(pluginTheme.Accent);
            dict["Frame"] = Brush(pluginTheme.Frame);
            dict["Pane.Back"] = Brush(pluginTheme.PaneBack);
            dict["Pane.Text"] = Brush(pluginTheme.PaneText);
            dict["Pane.Dim"] = Brush(pluginTheme.PaneDim);
            dict["Bar.Back"] = Brush(pluginTheme.BarBack);
        }
        Resources.MergedDictionaries[0] = dict;
        ApplyAppearance(dict, Model);
        SkinWindow next = effective switch
        {
            "wmp9" => new Wmp9Window(),
            "wmp10" => new Wmp10Window(),
            "wmp12" => new Wmp12Window(),
            "winamp" => new WinampWindow(),
            "zune" => new ZuneWindow(),
            "iphone" => new IphoneWindow(),
            "ipod" => new IpodWindow(),
            _ => new Wmp11Window(),
        };
        var old = Shell;
        Shell = next;
        MainWindow = next;
        next.Show();
        old?.CloseForGood();
    }

    public static void RefreshAppearanceResources(MainViewModel model)
    {
        if (Current is not App app) return;
        var pluginTheme = model.Plugins.Themes.FirstOrDefault(t => t.Id == model.Skin);
        var effective = pluginTheme?.Base ?? model.Skin;
        var theme = effective switch
        {
            "wmp9" => "Wmp9", "wmp10" => "Wmp10", "wmp11" => "Wmp11",
            "winamp" => "Winamp", "zune" => "Zune", _ => "Wmp12",
        };
        var dict = new ResourceDictionary { Source = new Uri($"/OldPlayer;component/Themes/{theme}.xaml", UriKind.Relative) };
        if (pluginTheme != null)
        {
            static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
            dict["Accent"] = Brush(pluginTheme.Accent);
            dict["Frame"] = Brush(pluginTheme.Frame);
            dict["Pane.Back"] = Brush(pluginTheme.PaneBack);
            dict["Pane.Text"] = Brush(pluginTheme.PaneText);
            dict["Pane.Dim"] = Brush(pluginTheme.PaneDim);
            dict["Bar.Back"] = Brush(pluginTheme.BarBack);
        }
        ApplyAppearance(dict, model);
        app.Resources.MergedDictionaries[0] = dict;
    }

    private static void ApplyAppearance(ResourceDictionary dict, MainViewModel model)
    {
        var look = model.Look;
        if (look.DarkMode)
        {
            static SolidColorBrush S(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));
            dict["Frame"] = S(0x14, 0x17, 0x1C);
            dict["Frame.Edge"] = S(0x2A, 0x31, 0x3C);
            dict["Title.Back"] = S(0x16, 0x1A, 0x21);
            dict["Tabs.Back"] = S(0x1B, 0x1F, 0x27);
            dict["Tab.On"] = S(0x28, 0x34, 0x44);
            dict["Tab.Hover"] = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
            dict["Pane.Back"] = S(0x1A, 0x1E, 0x25);
            dict["Pane.Alt"] = S(0x20, 0x25, 0x2E);
            dict["Pane.Text"] = S(0xEC, 0xF1, 0xF7);
            dict["Pane.Dim"] = S(0x9A, 0xA6, 0xB5);
            dict["Pane.Line"] = S(0x30, 0x38, 0x45);
            dict["Header.Back"] = S(0x1E, 0x23, 0x2C);
            dict["Nav.Back"] = S(0x17, 0x1B, 0x22);
            dict["Side.Back"] = S(0x17, 0x1B, 0x22);
            dict["Side.Text"] = S(0xD8, 0xE1, 0xEC);
            dict["Side.Hover"] = S(0x26, 0x2E, 0x3A);
            dict["Row.Hover"] = S(0x24, 0x2C, 0x38);
            dict["Row.HoverEdge"] = S(0x38, 0x46, 0x58);
            dict["Row.On"] = S(0x24, 0x3A, 0x52);
            dict["Row.OnEdge"] = S(0x46, 0x76, 0xA8);
            dict["Bar.Back"] = S(0x12, 0x15, 0x1A);
            dict["Pill.Back"] = S(0x22, 0x27, 0x30);
            dict["Pill.Edge"] = S(0x3A, 0x43, 0x52);
            dict["Chrome.Text"] = S(0xEE, 0xF3, 0xF9);
            dict["Chrome.Dim"] = S(0xA2, 0xAE, 0xBD);
            dict["Button.Hover"] = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
            dict["Field.Back"] = S(0x12, 0x16, 0x1C);
            dict["Field.Text"] = S(0xEC, 0xF1, 0xF7);
            dict["Field.Edge"] = S(0x3C, 0x47, 0x57);
            dict["Scroll.Back"] = S(0x17, 0x1B, 0x22);
            dict["Scroll.Thumb"] = S(0x3A, 0x45, 0x54);
        }
        if (look.CoverColor && model.CoverPalette is { } pal)
        {
            var c = Color.FromRgb(pal.Accent.R, pal.Accent.G, pal.Accent.B);
            dict["Accent"] = new SolidColorBrush(c);
            dict["Seek.Fill"] = new SolidColorBrush(c);
        }
    }

    public static void ToggleMiniMode()
    {
        if (_mini != null) { ExitMiniMode(); return; }
        if (Model is not { } model) return;
        _mini = new MiniPlayerWindow(model);
        Shell?.Hide();
        _mini.Show();
    }

    public static void ExitMiniMode()
    {
        var m = _mini;
        _mini = null;
        m?.ForceClose();
        ShowShell();
    }

    public static void ShowShell()
    {
        if (_mini != null) { var m = _mini; _mini = null; m.ForceClose(); }
        if (Shell is not { } shell) return;
        shell.Show();
        if (shell.WindowState == WindowState.Minimized) shell.WindowState = WindowState.Normal;
        if (TakesFocus) shell.Activate();
    }

    public static void Quit()
    {
        var m = _mini;
        _mini = null;
        m?.ForceClose();
        Shell?.CloseForGood();
        Shell = null;
        Current.Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkeys?.Dispose();
        _controls?.Dispose();
        Model?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    // ---- second start hands its files to the first ---------------------------------------------

    private static void HandOver(string[] lines)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", InstanceName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(2000);
            using var writer = new StreamWriter(pipe);
            foreach (var line in lines) writer.WriteLine(line);
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Receives on a pool thread, so a busy window never makes a second start give up; acts here, in order.</summary>
    private async void Listen()
    {
        var inbox = Channel.CreateUnbounded<List<string>>();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var lines = new List<string>();
                try
                {
                    await using var pipe = new NamedPipeServerStream(InstanceName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync();
                    using var reader = new StreamReader(pipe);
                    while (await reader.ReadLineAsync() is { } line) lines.Add(line);
                }
                catch (IOException) { await Task.Delay(500); continue; }
                inbox.Writer.TryWrite(lines);
            }
        });
        await foreach (var lines in inbox.Reader.ReadAllAsync())
        {
            try
            {
                foreach (var option in lines.Where(l => l.StartsWith("--"))) ApplyOption(option);
                if (lines.Count == 0 || !lines[0].StartsWith("--do=")) ShowShell(); // remote control should not steal the focus
                var files = lines.Where(l => !l.StartsWith("--")).ToList();
                if (files.Count > 0) await Model!.OpenFilesAsync(files);
            }
            catch (Exception e) // one bad request must not end the listening
            {
                Log(e);
                Model?.ShowMessage(Tr($"出错了：{e.Message}", $"Something went wrong: {e.Message}"));
            }
        }
    }

    private static async Task CheckUpdatesOnStartupAsync(MainViewModel model)
    {
        await Task.Delay(2500);
        Release found;
        try { found = await Updater.FindAsync(); }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or InvalidDataException) { return; }
        if (found.Version <= Updater.Current || string.Equals(found.Name, model.Settings.IgnoredUpdateVersion, StringComparison.OrdinalIgnoreCase)) return;

        await (Current?.Dispatcher.InvokeAsync(() =>
        {
            if (Shell is not { IsLoaded: true } owner || Current is null) return;
            var btnStyle = Current.FindResource("GlossButton") as Style;
            var dialog = new Dialogs.DialogWindow
            {
                Title = Tr("发现新版本", "Update available"),
                Owner = owner,
                Width = 440,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
            };
            var text = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 14),
                Text = Tr($"有新版本 {found.Name} 可用（当前 {Updates.Show(Updater.Current)}，约 {found.Size / 1e6:0} MB）。\n更新后播放器会自动重新启动，设置与曲库都会保留。",
                    $"Version {found.Name} is available (current {Updates.Show(Updater.Current)}, about {found.Size / 1e6:0} MB).\nThe player restarts automatically afterwards; settings and library stay."),
            };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Text");

            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            Button MakeButton(string label, Action onClick, double rightMargin = 8)
            {
                var b = new Button { Content = label, Style = btnStyle, Margin = new Thickness(0, 0, rightMargin, 0), Padding = new Thickness(12, 4, 12, 4) };
                b.Click += (_, _) => onClick();
                return b;
            }
            buttons.Children.Add(MakeButton(Tr("下载并更新", "Download and update"), () =>
            {
                dialog.Close();
                var settingsDialog = new Dialogs.SettingsDialog { Owner = owner, StartPage = 8 };
                settingsDialog.ShowFoundUpdate(found);
                settingsDialog.ShowDialog();
            }));
            buttons.Children.Add(MakeButton(Tr("查看更新内容", "What is new"), () =>
            {
                Process.Start(new ProcessStartInfo(found.Page) { UseShellExecute = true })?.Dispose();
            }));
            buttons.Children.Add(MakeButton(Tr("忽略此版本", "Ignore this version"), () =>
            {
                model.Settings.IgnoredUpdateVersion = found.Name;
                model.Settings.Save();
                dialog.Close();
            }));
            buttons.Children.Add(MakeButton(Tr("稍后提醒", "Later"), () => dialog.Close(), 0));

            dialog.Content = new StackPanel { Margin = new Thickness(18), Children = { text, buttons } };
            dialog.ShowDialog();
        }).Task ?? Task.CompletedTask);
    }

    public static void Log(Exception e) => ErrorLog.Write("ui", e.Message, e);

    private static void OnCrash(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log(e.Exception);
        if (Shell is null) return; // could not even start: let it end
        Model?.ShowMessage(Tr($"出错了：{e.Exception.Message}", $"Something went wrong: {e.Exception.Message}"));
        e.Handled = true;
    }
}
