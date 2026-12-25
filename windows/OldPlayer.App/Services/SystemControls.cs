using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;
using Windows.Media;
using Windows.Storage.Streams;

namespace OldPlayer.App.Services;

/// <summary>Media keys, the volume flyout and headset buttons, plus the tray icon.</summary>
public sealed class SystemControls : IDisposable
{
    private readonly MainViewModel _model;
    // The controls need an owner; an idle MediaPlayer gives one that does not depend on which skin window exists.
    private readonly Windows.Media.Playback.MediaPlayer _owner = new();
    private readonly SystemMediaTransportControls _smtc;
    private readonly System.Windows.Forms.NotifyIcon _tray;

    public SystemControls(MainViewModel model)
    {
        _model = model;
        _owner.CommandManager.IsEnabled = false;
        _smtc = _owner.SystemMediaTransportControls;
        _smtc.IsEnabled = _smtc.IsPlayEnabled = _smtc.IsPauseEnabled = _smtc.IsNextEnabled = _smtc.IsPreviousEnabled = _smtc.IsStopEnabled = true;
        _smtc.ButtonPressed += (_, e) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            switch (e.Button)
            {
                case SystemMediaTransportControlsButton.Play when !model.IsPlaying:
                case SystemMediaTransportControlsButton.Pause when model.IsPlaying: model.PlayPauseCommand.Execute(null); break;
                case SystemMediaTransportControlsButton.Next: model.NextCommand.Execute(null); break;
                case SystemMediaTransportControlsButton.Previous: model.PreviousCommand.Execute(null); break;
                case SystemMediaTransportControlsButton.Stop: model.StopCommand.Execute(null); break;
            }
        });
        _smtc.PlaybackPositionChangeRequested += (_, e) => model.Player.Seek(e.RequestedPlaybackPosition);

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add(Tr("显示播放器", "Show player"), null, (_, _) => App.ShowShell());
        menu.Items.Add(Tr("迷你模式", "Mini mode"), null, (_, _) => App.ToggleMiniMode());
        menu.Items.Add(Tr("播放 / 暂停", "Play / Pause"), null, (_, _) => model.PlayPauseCommand.Execute(null));
        menu.Items.Add(Tr("上一首", "Previous"), null, (_, _) => model.PreviousCommand.Execute(null));
        menu.Items.Add(Tr("下一首", "Next"), null, (_, _) => model.NextCommand.Execute(null));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(Tr("退出", "Exit"), null, (_, _) => App.Quit());
        _tray = new System.Windows.Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!), Text = "Old Player", ContextMenuStrip = menu, Visible = true,
        };
        _tray.MouseClick += (_, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) App.ShowShell(); };
        model.PropertyChanged += OnModel;
        model.Player.Played += OnPlayed;
        UpdateStatus();
        UpdateJumpList();
    }

    private void OnPlayed(Track track, DateTimeOffset since, long listenedMs) =>
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(UpdateJumpList);

    private void UpdateJumpList()
    {
        if (System.Windows.Application.Current is not { } app || Environment.ProcessPath is not { Length: > 0 } exe) return;
        try
        {
            var list = new System.Windows.Shell.JumpList { ShowRecentCategory = false, ShowFrequentCategory = false };
            var category = Tr("最近播放", "Recently played");
            foreach (var t in _model.Library.RecentHistory(30).Select(h => h.Track).DistinctBy(t => t.Id).Take(10))
            {
                list.JumpItems.Add(new System.Windows.Shell.JumpTask
                {
                    CustomCategory = category,
                    Title = t.DisplayTitle,
                    Description = $"{t.DisplayArtist} - {t.DisplayAlbum}",
                    ApplicationPath = exe,
                    Arguments = $"--play={t.Id}",
                    IconResourcePath = exe,
                });
            }
            System.Windows.Shell.JumpList.SetJumpList(app, list);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidOperationException) { }
    }

    private void OnModel(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsPlaying): UpdateStatus(); break;
            case nameof(MainViewModel.Current): UpdateTrack(_model.Current); break;
            case nameof(MainViewModel.PositionText) when _model.IsPlaying: UpdateTimeline(); break;
        }
    }

    private void UpdateStatus()
    {
        _smtc.PlaybackStatus = _model.Current is null ? MediaPlaybackStatus.Closed : _model.IsPlaying ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
        UpdateTimeline();
    }

    private void UpdateTimeline()
    {
        var length = _model.Length;
        _smtc.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
        {
            StartTime = TimeSpan.Zero, MinSeekTime = TimeSpan.Zero, EndTime = length, MaxSeekTime = length, Position = length * _model.Progress,
        });
    }

    private async void UpdateTrack(Track? t)
    {
        if (t is null) return;
        var text = $"{t.DisplayTitle} - {t.DisplayArtist}";
        _tray.Text = text.Length > 120 ? text[..120] : text;
        var show = _smtc.DisplayUpdater;
        show.Type = MediaPlaybackType.Music;
        (show.MusicProperties.Title, show.MusicProperties.Artist, show.MusicProperties.AlbumTitle) = (t.DisplayTitle, t.DisplayArtist, t.Album);
        var cover = await _model.Player.CoverAsync(t);
        if (!ReferenceEquals(t, _model.Current)) return;
        show.Thumbnail = null;
        if (cover is { Length: > 0 })
        {
            var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(cover.AsBuffer());
            stream.Seek(0);
            show.Thumbnail = RandomAccessStreamReference.CreateFromStream(stream);
        }
        show.Update();
        UpdateStatus();
    }

    public void Dispose()
    {
        _model.PropertyChanged -= OnModel;
        _model.Player.Played -= OnPlayed;
        _tray.Visible = false;
        _tray.Dispose();
        _owner.Dispose();
    }
}
