using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OldPlayer.App.Services;
using OldPlayer.Core;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;
using OldPlayer.Core.Lyrics;
using OldPlayer.Core.Plugins;
using OldPlayer.Core.Sources;
using OldPlayer.Core.Visuals;

namespace OldPlayer.App.ViewModels;

public enum Section { Artists, Albums, Songs, Genres, Playlists, Recent, Added, Favorites, Stats, Queue, Folders, AlbumArtists, Composers, Years, Decades }
public enum SongSort { Default, Title, Artist, Year, Added, Plays }

/// <summary>A row in an artist, album, genre or playlist list.</summary>
public sealed record GroupItem(string Title, string Subtitle, IReadOnlyList<Track> Tracks, long PlaylistId = 0, long SmartPlaylistId = 0,
    long? FolderId = null, FolderNode? Folder = null, GroupItem? Parent = null)
{
    public bool IsSmart => SmartPlaylistId > 0;
    public override string ToString() => $"{Title}, {Subtitle}";
    public Track? Cover => Tracks.Count > 0 ? Tracks[0] : null;
}

public sealed record SkinInfo(string Id, string Name);

/// <summary>State and commands shared by every skin. Lives on the UI thread; player events are marshalled here.</summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    public static readonly IReadOnlyList<SkinInfo> Skins =
    [
        new("wmp11", Tr("WMP 11 黑色玻璃", "WMP 11 black glass")), new("wmp10", Tr("WMP 10 XP 蓝", "WMP 10 XP blue")), new("wmp9", Tr("WMP 9 经典银", "WMP 9 classic silver")), new("wmp12", Tr("WMP 12 浅蓝", "WMP 12 pale blue")),
        new("winamp", Tr("经典绿显", "Classic Green LCD")), new("zune", Tr("极简暗黑", "Minimal Dark")),
        new("iphone", Tr("老 iPhone 音乐", "Old iPhone Music")), new("ipod", Tr("iPod 转盘", "iPod click wheel")),
    ];

    private readonly Dispatcher _ui = Application.Current.Dispatcher;
    private readonly DispatcherTimer _clock;
    private readonly LibraryScanner _scanner;
    private readonly FolderWatcher _watcher;
    private CancellationTokenSource? _scan, _trackLoad;
    private bool _rescanPending, _disposed;

    public Settings Settings { get; }
    public LibraryDb Library { get; }
    public Player Player { get; }
    public VizBook Viz { get; }
    public IReadOnlyList<SkinInfo> AllSkins => [.. Skins, .. Plugins.Themes.Select(t => new SkinInfo(t.Id, t.Name))];
    public PluginBook Plugins { get; }
    public LastFmScrobbler LastFm { get; }
    /// <summary>The player's own effects, then those of plugins.</summary>
    public IReadOnlyList<VizPreset> AllViz { get; private set; }

    public MainViewModel(Settings settings)
    {
        Settings = settings;
        Library = new LibraryDb(Path.Combine(Settings.DataFolder, "library.db"));
        _scanner = new LibraryScanner(Library);
        _watcher = new FolderWatcher(() => _ui.BeginInvoke(OnFolderActivity));
        Viz = VizBook.Load(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "shared", "viz-presets.json")));
        Player = new Player(Library) { Shuffle = settings.Shuffle, Repeat = settings.Repeat };
        Player.Engine.Volume = settings.Volume;
        Player.Apply(settings.Engine);
        Player.Engine.SetEqualizer(settings.EqEnabled, settings.EqPreamp, settings.EqGains);
        Player.Engine.SetParametricEq(settings.ParametricEqEnabled, settings.ParametricEqPreamp, settings.ParametricEqBands);
        StartSound();

        _clock = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => Tick(), _ui);
        Player.TrackChanged += t => _ui.BeginInvoke(() => OnTrack(t));
        Player.StateChanged += s => _ui.BeginInvoke(() =>
        {
            IsPlaying = s == PlaybackState.Playing;
            if (IsPlaying) _clock.Start();
            else { _clock.Stop(); Tick(); }
            OutputText = Player.Engine.OutputDescription;
        });
        Player.QueueChanged += () => _ui.BeginInvoke(RefreshQueue);
        Player.SleepChanged += () => _ui.BeginInvoke(UpdateSleep);
        Player.Error += m => { ErrorLog.Write("player", m); _ui.BeginInvoke(() => ShowMessage(m)); };

        Plugins = new PluginBook(Path.Combine(Settings.DataFolder, "plugins"), File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "shared", "plugin-api.js")),
            Updates.Show(Updater.Current), new PluginHost(this));
        LastFm = new LastFmScrobbler(Path.Combine(Settings.DataFolder, "lastfm-queue.json"));
        _lastFmPendingCount = LastFm.PendingCount;
        Plugins.Changed += () => _ui.BeginInvoke(OnPlugins);
        Player.Started += t => { Plugins.TrackStarted(t); _ = LastFm.OnTrackStartedAsync(LastFmConfig(), t); };
        Player.StateChanged += s => Plugins.StateChanged(s == PlaybackState.Playing);
        Player.Played += (t, since, ms) => { Plugins.Played(t, since, ms); _ = OnPlayedLastFmAsync(t, since); };
        AllViz = [.. Viz.Presets, .. Plugins.Effects];

        _skin = Skins.Any(s => s.Id == settings.Skin) ? settings.Skin : "wmp11";
        _currentViz = AllViz.FirstOrDefault(p => p.Id == settings.Viz) ?? AllViz[0];
        _vizLowRes = settings.VizLowRes;
        _vocalLevel = Math.Clamp(settings.SingVocalLevel, 0f, 1f);
        (_showReading, _showTranslation, _chineseReading) = (settings.ShowReading, settings.ShowTranslation, settings.ChineseReading ?? Lang.English);
        Player.Engine.SetSing(false, _vocalLevel);
        Player.Engine.SingStateChanged += s => _ui.BeginInvoke(() => OnSingState(s));
        InitConnect();
        ReloadSources();
        ReadGrouping();
        Reload();
        WatchFolders();
        var byId = _all.ToDictionary(t => t.Id);
        Player.Restore(settings.QueueIds.Where(byId.ContainsKey).Select(i => byId[i]), settings.QueueIndex, TimeSpan.FromMilliseconds(settings.QueuePositionMs));
    }

    // ---- transport -----------------------------------------------------------------------------

    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private Track? _current;
    [ObservableProperty] private ImageSource? _cover;
    [ObservableProperty] private LyricDocument _lyrics = LyricDocument.Empty;
    [ObservableProperty] private int _lyricOffsetMs;
    [ObservableProperty] private string _outputText = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _positionText = "0:00";
    [ObservableProperty] private string _remainingText = "-0:00";
    [ObservableProperty] private string _durationText = "0:00";
    [ObservableProperty] private string _sleepText = "";
    private double _progress;
    private bool _dragging;

    public bool HasTrack => Current != null;
    // The two lines under each line of the lyrics. LyricsView and the desktop lyrics look here.
    [ObservableProperty] private bool _showReading, _showTranslation, _chineseReading;
    public bool LyricsHaveMore => Lyrics.Lines.Any(l => l.Reading != null || l.Translation is { Length: > 0 } || l.Text.Any(c => c is >= '\u4E00' and <= '\u9FFF'));
    partial void OnLyricsChanged(LyricDocument value) => OnPropertyChanged(nameof(LyricsHaveMore));
    partial void OnShowReadingChanged(bool value) { Settings.ShowReading = value; Settings.Save(); Views.TaskbarLyrics.Update(this); }
    partial void OnShowTranslationChanged(bool value) { Settings.ShowTranslation = value; Settings.Save(); Views.TaskbarLyrics.Update(this); }
    partial void OnChineseReadingChanged(bool value)
    {
        if (value == (Settings.ChineseReading ?? Lang.English)) return;
        Settings.ChineseReading = value;
        Settings.Save();
        ReloadLyrics();
    }

    public string LyricOffsetText => Tr($"{LyricOffsetMs / 1000.0:+0.0;-0.0;0.0} 秒", $"{LyricOffsetMs / 1000.0:+0.0;-0.0;0.0} s");
    partial void OnLyricOffsetMsChanged(int value) => OnPropertyChanged(nameof(LyricOffsetText));

    public void SetLyricOffset(int offsetMs)
    {
        LyricOffsetMs = offsetMs;
        if (Current is not { } t) return;
        var updated = t with { LyricOffsetMs = offsetMs };
        Current = updated;
        if (t.Id <= 0) return;
        Library.SetLyricOffset(t.Id, offsetMs);
        var i = _all.FindIndex(x => x.Id == t.Id);
        if (i >= 0) _all[i] = updated;
        Player.UpdateTrack(updated);
    }

    public void ShiftLyricOffset(int deltaMs) => SetLyricOffset(LyricOffsetMs + deltaMs);
    [RelayCommand] private void ResetLyricOffset() => SetLyricOffset(0);

    public void ReloadLyrics()
    {
        if (Current is { } t) OnTrack(t);
    }
    public string FormatText => Current is not { } t ? "" : string.Join(" · ", new[]
    {
        t.Codec, t.SampleRate > 0 ? $"{t.SampleRate / 1000.0:0.#} kHz" : "", t.BitDepth > 0 ? $"{t.BitDepth} bit" : "",
        t.BitRate > 0 ? $"{t.BitRate} kbps" : "",
    }.Where(s => s.Length > 0));

    /// <summary>0..1. Skins bind their seek bars here; setting it while dragging only moves the thumb.</summary>
    public double Progress
    {
        get => _progress;
        set
        {
            if (!SetProperty(ref _progress, Math.Clamp(value, 0, 1))) return;
            if (!_dragging) Player.Seek(Length * _progress);
            else UpdateTimes(Length * _progress);
        }
    }

    public void BeginSeek() => _dragging = true;

    public void EndSeek()
    {
        if (!_dragging) return;
        _dragging = false;
        if (Current != null) { Player.Seek(Length * _progress); Tick(); }
    }

    public TimeSpan Length => Player.Engine.Duration > TimeSpan.Zero ? Player.Engine.Duration : Current?.Duration ?? TimeSpan.Zero;

    public double Volume
    {
        get => Player.Engine.Volume;
        set
        {
            Player.Engine.Volume = (float)value;
            Settings.Volume = Player.Engine.Volume;
            if (value > 0) IsMuted = false;
            OnPropertyChanged();
        }
    }

    [ObservableProperty] private bool _isMuted;
    private float _beforeMute = 0.8f;

    [RelayCommand]
    private void ToggleMute()
    {
        if (!IsMuted) { _beforeMute = Player.Engine.Volume; Player.Engine.Volume = 0; IsMuted = true; }
        else { Player.Engine.Volume = _beforeMute; IsMuted = false; }
        OnPropertyChanged(nameof(Volume));
    }

    public bool Shuffle
    {
        get => Player.Shuffle;
        set { Player.Shuffle = Settings.Shuffle = value; OnPropertyChanged(); }
    }

    public RepeatMode Repeat
    {
        get => Player.Repeat;
        set
        {
            Player.Repeat = Settings.Repeat = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsRepeating));
            OnPropertyChanged(nameof(IsRepeatOne));
        }
    }

    public bool IsRepeating => Repeat != RepeatMode.Off;
    public bool IsRepeatOne => Repeat == RepeatMode.One;

    [RelayCommand] private void PlayPause() => Player.TogglePlay();
    [RelayCommand] private void Next() => Player.Next();
    [RelayCommand] private void Previous() => Player.Previous();
    [RelayCommand] private void Stop() => Player.Stop();
    [RelayCommand] private void ToggleShuffle() => Shuffle = !Shuffle;
    [RelayCommand] private void CycleRepeat() => Repeat = (RepeatMode)(((int)Repeat + 1) % 3);

    private void Tick()
    {
        UpdateSleep();
        if (_dragging) return;
        var position = Player.Position;
        var length = Length;
        _progress = length > TimeSpan.Zero ? Math.Clamp(position / length, 0, 1) : 0;
        OnPropertyChanged(nameof(Progress));
        UpdateTimes(position);
    }

    private void UpdateSleep()
    {
        if (Player.SleepAfterTrack) SleepText = Tr("播完这首再停", "Stop after song");
        else if (Player.SleepUntil is { } until)
        {
            var mins = Math.Max(1, (int)Math.Ceiling((until - DateTimeOffset.UtcNow).TotalMinutes));
            SleepText = Tr($"睡眠 {mins} 分", $"Sleep {mins} min");
        }
        else SleepText = "";
    }

    public void SetSleep(TimeSpan? duration, bool afterTrack = false)
    {
        Player.SetSleepTimer(duration, afterTrack);
        ShowMessage(afterTrack ? Tr("将在播完这首歌后停止", "Will stop after this song")
            : duration is { } d ? Tr($"将在 {(int)d.TotalMinutes} 分钟后暂停播放", $"Will pause in {(int)d.TotalMinutes} min")
            : Tr("已关闭睡眠定时器", "Sleep timer off"));
    }

    [RelayCommand] private void CancelSleep() => SetSleep(null, false);

    private void UpdateTimes(TimeSpan position)
    {
        var length = Length;
        PositionText = Track.Format(position);
        DurationText = Track.Format(length);
        RemainingText = "-" + Track.Format(length > position ? length - position : TimeSpan.Zero);
    }

    /// <summary>The cover shrunk to a blur, for backgrounds.</summary>
    [ObservableProperty] private ImageSource? _backdrop;

    private async void OnTrack(Track t)
    {
        _trackLoad?.Cancel();
        var cancel = (_trackLoad = new CancellationTokenSource()).Token;
        Current = t;
        LyricOffsetMs = t.LyricOffsetMs;
        OnTrackStage5(t);
        OnPropertyChanged(nameof(HasTrack));
        OnPropertyChanged(nameof(FormatText));
        OutputText = Player.Engine.OutputDescription;
        RefreshQueue();
        Tick();
        try
        {
            var cover = await CoverOf(t, 900);
            if (cancel.IsCancellationRequested) return;
            Cover = cover;
            Backdrop = await Task.Run(() => Blur(cover as BitmapSource), cancel);
            var lyrics = await Player.LyricsAsync(t, cancel);
            if (lyrics.Lines.Count == 0 && await Plugins.LyricsAsync(t, cancel) is { } text) lyrics = LyricParser.Parse(text);
            if (lyrics.Lines.Count == 0 && Settings.OnlineLyrics) lyrics = await LrcLib.FindAsync(t, Path.Combine(CacheFolder, "lyrics"), cancel);
            var pinyin = ChineseReading;
            lyrics = await Task.Run(() => Readings.Add(lyrics, pinyin), cancel);
            if (!cancel.IsCancellationRequested) Lyrics = lyrics;
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { ShowMessage(e.Message); }
    }

    private DispatcherTimer? _messageTimer;

    public void ShowMessage(string text)
    {
        Message = text;
        _messageTimer?.Stop();
        _messageTimer = new DispatcherTimer(TimeSpan.FromSeconds(6), DispatcherPriority.Background, (s, _) =>
        {
            ((DispatcherTimer)s!).Stop();
            Message = "";
        }, _ui);
    }

    // ---- covers --------------------------------------------------------------------------------

    private readonly ConcurrentDictionary<(string, int), Task<ImageSource?>> _covers = new();
    private readonly ConcurrentQueue<(string, int)> _coverOrder = new();

    public void ClearCoverCache()
    {
        _covers.Clear();
        while (_coverOrder.TryDequeue(out _)) { }
    }

    public void ReloadCurrentCover()
    {
        if (Current is { } t) OnTrack(t);
    }

    /// <summary>Decoded once per album and size, off the UI thread.</summary>
    public Task<ImageSource?> CoverOf(Track t, int pixels)
    {
        var key = t.Album.Length > 0 ? $"{t.AlbumKey}|{Path.GetDirectoryName(t.Uri)}" : t.Uri;
        var cacheKey = (key, pixels);
        if (_covers.TryGetValue(cacheKey, out var existing)) return existing;
        while (_covers.Count >= 600 && _coverOrder.TryDequeue(out var oldest))
            _covers.TryRemove(oldest, out _);
        var task = _covers.GetOrAdd(cacheKey, _ => Task.Run(async () =>
        {
            var bytes = await Player.CoverAsync(t);
            if (bytes is null || bytes.Length == 0)
                bytes = await Plugins.CoverAsync(t, CancellationToken.None);
            if ((bytes is null || bytes.Length == 0) && Settings.OnlineCovers && t.Album.Length > 0)
                bytes = await OnlineCovers.FindAsync(t, Path.Combine(CacheFolder, "online-covers"), CancellationToken.None);
            if (bytes is null || bytes.Length == 0) return null;
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                image.DecodePixelWidth = pixels;
                image.StreamSource = new MemoryStream(bytes);
                image.EndInit();
                image.Freeze();
                return (ImageSource?)image;
            }
            catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException or IOException) { return null; }
        }));
        _coverOrder.Enqueue(cacheKey);
        return task;
    }

    private static ImageSource? Blur(BitmapSource? cover)
    {
        if (cover is null) return null;
        const int n = 40;
        var small = new FormatConvertedBitmap(new TransformedBitmap(cover, new ScaleTransform(n / (double)cover.PixelWidth, n / (double)cover.PixelHeight)),
            PixelFormats.Bgr32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight;
        byte[] a = new byte[w * h * 4], b = new byte[a.Length];
        small.CopyPixels(a, w * 4, 0);
        for (var pass = 0; pass < 6; pass++) // alternating box blurs come close to a Gaussian
        {
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                    for (var c = 0; c < 3; c++)
                    {
                        var sum = 0;
                        for (var k = -3; k <= 3; k++)
                            sum += pass % 2 == 0 ? a[(y * w + Math.Clamp(x + k, 0, w - 1)) * 4 + c] : a[(Math.Clamp(y + k, 0, h - 1) * w + x) * 4 + c];
                        b[(y * w + x) * 4 + c] = (byte)(sum / 7);
                    }
            (a, b) = (b, a);
        }
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, a, w * 4);
        result.Freeze();
        return result;
    }

    // ---- library -------------------------------------------------------------------------------

    private List<Track> _all = [];
    private Dictionary<long, Track> _byId = [];
    private bool _playlistsDirty = true;
    private IReadOnlyList<GroupItem> _cachedPlaylists = [];

    private void InvalidatePlaylists() => _playlistsDirty = true;

    [ObservableProperty] private Section _section = Section.Albums;
    [ObservableProperty] private SongSort _sort = SongSort.Default;
    [ObservableProperty] private bool _sortDescending;
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private IReadOnlyList<GroupItem> _groups = [];
    [ObservableProperty] private GroupItem? _openGroup;
    [ObservableProperty] private IReadOnlyList<Track> _songs = [];
    [ObservableProperty] private IReadOnlyList<GroupItem> _playlists = [];
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _scanText = "";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private StatsView? _stats;
    public ObservableCollection<QueueEntry> Queue { get; } = [];
    public IReadOnlyList<Track> AllTracks => _shown;
    public bool IsEmpty => _all.Count == 0;
    public bool ShowsGroups => Section == Section.Folders ? OpenGroup is null or { Folder.Folders.Count: > 0 }
        : OpenGroup is null && (Section is Section.Artists or Section.Albums or Section.Genres or Section.Playlists || IsMoreView);
    public bool ShowsSongs => !ShowsGroups && Section is not Section.Stats;
    /// <summary>Skins with room for it show the folders as a tree beside the songs.</summary>
    public bool ShowsTree => Section == Section.Folders;
    public bool ShowsTiles => ShowsGroups && !ShowsTree;
    public bool ShowsList => ShowsSongs || ShowsTree;
    public bool ShowsStats => Section == Section.Stats;
    public string Title => OpenGroup?.Title ?? SectionName(Section);
    public string SortLabel => _sortBy is null && Sort == SongSort.Default ? Tr("排序", "Sort") : (_sortBy?.Title ?? SortName(Sort)) + (SortDescending ? " ↓" : " ↑");

    public static string SortName(SongSort s) => s switch
    {
        SongSort.Title => Tr("标题", "Title"),
        SongSort.Artist => Tr("艺术家", "Artist"),
        SongSort.Year => Tr("年份", "Year"),
        SongSort.Added => Tr("添加时间", "Date added"),
        SongSort.Plays => Tr("播放次数", "Plays"),
        _ => Tr("默认", "Default"),
    };

    public void SetSort(SongSort by)
    {
        if (by == Sort && by != SongSort.Default) SortDescending = !SortDescending;
        else
        {
            _sortBy = null;
            Sort = by;
            SortDescending = by is SongSort.Year or SongSort.Added or SongSort.Plays;
        }
        OnPropertyChanged(nameof(SortLabel));
        Refresh();
    }

    public void SetRating(IEnumerable<Track> tracks, int rating)
    {
        var value = Math.Clamp(rating, 0, 5);
        foreach (var t in tracks)
        {
            if (t.Id <= 0) continue;
            Library.SetRating(t.Id, value);
            var updated = t with { Rating = value };
            var idx = _all.FindIndex(x => x.Id == t.Id);
            if (idx >= 0) { _all[idx] = updated; _byId[updated.Id] = updated; }
            Player.UpdateTrack(updated);
            if (Current?.Id == t.Id) Current = updated;
        }
        InvalidatePlaylists();
        Refresh();
    }

    [RelayCommand]
    private void ToggleFavorite(Track? t)
    {
        if ((t ?? Current) is { Id: > 0 } target) SetRating([target], target.Rating >= 4 ? 0 : 5);
    }

    private IReadOnlyList<Track> ApplySort(IEnumerable<Track> tracks, Func<IEnumerable<Track>, IEnumerable<Track>> defaultOrder)
    {
        if (_sortBy is { } column) return TrackQuery.Sort(tracks, column.Format, SortDescending);
        if (Sort == SongSort.Default) return [.. _query is { Sorts: true } ? tracks : defaultOrder(tracks)];
        return Sort switch
        {
            SongSort.Title => SortDescending ? [.. tracks.OrderByDescending(t => t.DisplayTitle, Names)] : [.. tracks.OrderBy(t => t.DisplayTitle, Names)],
            SongSort.Artist => SortDescending
                ? [.. tracks.OrderByDescending(t => t.DisplayArtist, Names).ThenBy(t => t.DisplayAlbum, Names).ThenBy(t => t.TrackNo)]
                : [.. tracks.OrderBy(t => t.DisplayArtist, Names).ThenBy(t => t.DisplayAlbum, Names).ThenBy(t => t.TrackNo)],
            SongSort.Year => SortDescending
                ? [.. tracks.OrderBy(t => t.Year == 0).ThenByDescending(t => t.Year).ThenBy(t => t.DisplayTitle, Names)]
                : [.. tracks.OrderBy(t => t.Year == 0).ThenBy(t => t.Year).ThenBy(t => t.DisplayTitle, Names)],
            SongSort.Added => SortDescending
                ? [.. tracks.OrderByDescending(t => t.AddedAt).ThenBy(t => t.DisplayTitle, Names)]
                : [.. tracks.OrderBy(t => t.AddedAt).ThenBy(t => t.DisplayTitle, Names)],
            SongSort.Plays => SortDescending
                ? [.. tracks.OrderByDescending(t => t.PlayCount).ThenBy(t => t.DisplayTitle, Names)]
                : [.. tracks.OrderBy(t => t.PlayCount).ThenBy(t => t.DisplayTitle, Names)],
            _ => [.. defaultOrder(tracks)],
        };
    }

    public static string SectionName(Section s) => s switch
    {
        Section.Artists => Tr("艺术家", "Artists"), Section.Albums => Tr("专辑", "Albums"), Section.Songs => Tr("歌曲", "Songs"), Section.Genres => Tr("流派", "Genres"),
        Section.Playlists => Tr("播放列表", "Playlists"), Section.Recent => Tr("最近播放", "Recently played"), Section.Added => Tr("最近添加", "Recently added"),
        Section.Favorites => Tr("我喜欢的", "Favorites"), Section.Stats => Tr("听歌统计", "Statistics"),
        Section.Folders => Tr("文件夹", "Folders"), Section.AlbumArtists => Tr("专辑艺术家", "Album artists"), Section.Composers => Tr("作曲", "Composers"),
        Section.Years => Tr("年份", "Years"), Section.Decades => Tr("年代", "Decades"), _ => Tr("正在播放列表", "Now playing list"),
    };

    partial void OnSectionChanged(Section value) { OpenGroup = null; Refresh(); }
    partial void OnSearchChanged(string value)
    {
        if (value.Length > 0) Page = "library"; // the results are shown there
        Refresh();
    }
    partial void OnOpenGroupChanged(GroupItem? value) => Refresh();

    /// <summary>Re-reads the database, then rebuilds whatever is on screen.</summary>
    public void Reload()
    {
        _all = Library.AllTracks();
        _byId = new Dictionary<long, Track>(_all.Count);
        foreach (var t in _all) _byId[t.Id] = t;
        _tagNames = TrackQuery.NamesIn(_all);
        _shown = [.. _all.Where(Rules.Shows)];
        _folderRoot = null;
        InvalidatePlaylists();
        OnPropertyChanged(nameof(FolderRoot));
        OnPropertyChanged(nameof(AllTracks));
        OnPropertyChanged(nameof(IsEmpty));
        Refresh();
    }

    private static readonly StringComparer Names = StringComparer.Create(System.Globalization.CultureInfo.CurrentCulture, true);

    private bool Matches(Track t)
    {
        var q = Search;
        if (q.Length == 0) return true;
        return t.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || t.Artist.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || t.Album.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || t.AlbumArtist.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || t.Uri.Contains(q, StringComparison.CurrentCultureIgnoreCase);
    }

    public static IReadOnlyList<Track> InAlbumOrder(IEnumerable<Track> tracks) =>
        [.. tracks.OrderBy(t => t.DisplayAlbum, Names).ThenBy(t => t.DiscNo).ThenBy(t => t.TrackNo).ThenBy(t => t.CueStartMs).ThenBy(t => t.Title, Names)];

    public IReadOnlyList<GroupItem> GroupsOf(Section section, IEnumerable<Track> from) => section switch
    {
        Section.Artists when Rules.ArtistSeparators.Count == 0 => [.. from.GroupBy(t => t.GroupArtist, Names).OrderBy(g => g.Key, Names)
            .Select(g =>
            {
                var ordered = InAlbumOrder(g);
                var albums = new HashSet<string>(StringComparer.Ordinal);
                foreach (var t in ordered) albums.Add(t.DisplayAlbum);
                var nAlbums = albums.Count;
                return new GroupItem(g.Key, Tr($"{nAlbums} 张专辑，{ordered.Count} 首", $"{Lang.Many(nAlbums, "album")}, {Lang.Many(ordered.Count, "song")}"), ordered);
            })],
        Section.Albums => [.. from.GroupBy(t => t.AlbumKey, Names).Select(g => (Key: g.First(), Items: g))
            .OrderBy(g => g.Key.DisplayAlbum, Names)
            .Select(g => new GroupItem(g.Key.DisplayAlbum, g.Items.Select(t => t.GroupArtist).Distinct(Names).Take(2).Count() > 1 ? Tr("群星", "Various artists") : g.Key.GroupArtist, InAlbumOrder(g.Items)))],
        Section.Genres when !Rules.SplitGenres => [.. from.GroupBy(t => t.Genre.Length > 0 ? t.Genre : Tr("未知流派", "Unknown genre"), Names).OrderBy(g => g.Key, Names)
            .Select(g => new GroupItem(g.Key, Tr($"{g.Count()} 首", $"{Lang.Many(g.Count(), "song")}"), InAlbumOrder(g)))],
        Section.Playlists => BuildPlaylists(),
        Section.Folders => FolderGroups(null),
        _ => FacetOf(section) is { } facet ? FacetGroups(facet, from) : [],
    };

    private IReadOnlyList<GroupItem> BuildPlaylists()
    {
        if (!_playlistsDirty) return _cachedPlaylists;
        var allItems = Library.AllPlaylistItemIds();
        var list = new List<GroupItem>();
        foreach (var p in Library.Playlists())
        {
            var tracks = new List<Track>();
            if (allItems.TryGetValue(p.Id, out var ids))
            {
                tracks.Capacity = ids.Count;
                foreach (var id in ids)
                    if (_byId.TryGetValue(id, out var t)) tracks.Add(t);
            }
            list.Add(new GroupItem(p.Name, Tr($"{p.Count} 首", $"{Lang.Many(p.Count, "song")}"), tracks, p.Id, FolderId: p.FolderId));
        }
        foreach (var sp in Library.SmartPlaylists())
        {
            var matched = SmartPlaylistEngine.Evaluate(_shown, SmartSpec.Parse(sp.RulesJson));
            list.Add(new GroupItem(sp.Name, Tr($"智能 · {matched.Count} 首", $"Smart · {Lang.Many(matched.Count, "song")}"), matched, 0, sp.Id, sp.FolderId));
        }
        _cachedPlaylists = list;
        _playlistsDirty = false;
        return list;
    }

    private void Refresh()
    {
        _shown = [.. _all.Where(Rules.Shows)];
        ReadSearch();
        var visible = Matching(_shown).ToList();
        if (ShowsGroups)
            Groups = Section switch
            {
                Section.Playlists => [.. GroupsOf(Section, _shown).Where(g => _query != null || g.Title.Contains(Search, StringComparison.CurrentCultureIgnoreCase))],
                Section.Folders => [.. FolderGroups(OpenGroup).Where(g => _query != null || g.Title.Contains(Search, StringComparison.CurrentCultureIgnoreCase))],
                _ => GroupsOf(Section, visible),
            };
        var songs = ShowsTree && OpenGroup is null or { Folder: not null } ? ApplySort(Matching(InFolder(OpenGroup?.Folder)), x => x)
            : OpenGroup is { } open ? ApplySort(Matching(open.Tracks), x => x) : Section switch
        {
            Section.Songs => ApplySort(visible, x => x.OrderBy(t => t.DisplayTitle, Names)),
            Section.Recent => ApplySort(Library.RecentHistory(300).Select(h => h.Track).DistinctBy(t => t.Id).Where(Rules.Shows) is var recent ? Matching(recent) : [], x => x),
            Section.Added => ApplySort(visible, x => x.OrderByDescending(t => t.AddedAt).ThenBy(t => t.DisplayTitle, Names)),
            Section.Favorites => ApplySort(visible.Where(t => t.Rating >= 4), x => x.OrderByDescending(t => t.Rating).ThenBy(t => t.DisplayTitle, Names)),
            Section.Queue => [.. Player.Queue.Select(q => q.Track)],
            _ => [],
        };
        Songs = Together(Filtered(songs));
        if (Section == Section.Stats) Stats = StatsView.Build(Library, LocalStatsRange, _all);
        RefreshPlaylists();
        var total = TimeSpan.FromMilliseconds(visible.Sum(t => t.DurationMs));
        Summary = Tr($"{visible.Count} 首，{(int)total.TotalHours} 小时 {total.Minutes} 分", $"{Lang.Many(visible.Count, "song")}, {(int)total.TotalHours} h {total.Minutes} min");
        if (SearchProblem.Length > 0) Summary = SearchProblem;
        foreach (var n in new[] { nameof(ShowsGroups), nameof(ShowsSongs), nameof(ShowsStats), nameof(ShowsTree), nameof(ShowsTiles), nameof(ShowsList), nameof(IsMoreView), nameof(MoreViewName),
            nameof(CanFilter), nameof(ShowsFilters), nameof(ShowsPlaylistTabs), nameof(Title) }) OnPropertyChanged(n);
        FiltersChanged?.Invoke();
    }

    private void RefreshQueue()
    {
        var now = Player.Queue;
        if (!now.SequenceEqual(Queue))
        {
            Queue.Clear();
            foreach (var e in now) Queue.Add(e);
        }
        if (Player.Current is null && Current != null)
        {
            _trackLoad?.Cancel();
            Current = null;
            Cover = null;
            Backdrop = null;
            Lyrics = LyricDocument.Empty;
            LyricOffsetMs = 0;
            OnPropertyChanged(nameof(HasTrack));
            OnPropertyChanged(nameof(FormatText));
            Tick();
        }
        OnPropertyChanged(nameof(CurrentEntry));
    }

    public QueueEntry? CurrentEntry => Player.CurrentEntry;

    [RelayCommand]
    private void PlaySong(Track? t)
    {
        if (t is null) return;
        var list = Songs.Contains(t) ? Songs : [t];
        var index = 0;
        for (var i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], t)) { index = i; break; }
        Player.PlayAll(list, index);
    }

    [RelayCommand] private void PlayGroup(GroupItem? g) { if (g is { Tracks.Count: > 0 }) Player.PlayAll(g.Tracks); }
    [RelayCommand] private void Open(GroupItem? g) => OpenGroup = g;
    [RelayCommand] private void Back() => OpenGroup = OpenGroup?.Parent;
    [RelayCommand] private void PlayQueueEntry(QueueEntry? e) { if (e != null) Player.PlayEntry(e); }
    [RelayCommand] private void RemoveQueueEntry(QueueEntry? e) { if (e != null) Player.RemoveFromQueue(e); }
    [RelayCommand] private void ClearQueue() => Player.ClearQueue();
    [RelayCommand] private void ShuffleAll() { Shuffle = true; if (_shown.Count > 0) Player.PlayAll(_shown, Random.Shared.Next(_shown.Count)); }

    public void WatchFolders() => _watcher.Watch(Settings.Folders);

    public void PlayTrackById(long id)
    {
        var track = _all.FirstOrDefault(t => t.Id == id) ?? Library.AllTracks().FirstOrDefault(t => t.Id == id);
        if (track != null) Player.PlayAll([track], 0);
    }

    private void OnFolderActivity()
    {
        if (_disposed) return;
        if (IsScanning) { _rescanPending = true; return; }
        _ = ScanLocalAsync();
    }

    private async Task ScanLocalAsync()
    {
        if (_disposed || IsScanning || Settings.Folders.Count == 0) return;
        _scan = new CancellationTokenSource();
        var cancel = _scan.Token;
        IsScanning = true;
        try
        {
            var result = await Task.Run(() => _scanner.Scan(Settings.Folders, null, cancel, Settings.Library), cancel);
            Reload();
            if (result.Added + result.Removed > 0)
                ShowMessage(Tr($"自动更新了 {result.Added} 首，移除 {result.Removed} 首", $"{result.Added} updated, {result.Removed} removed"));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { ErrorLog.Write("scan", e.Message, e); ShowMessage(Tr($"扫描中断：{e.Message}", $"Scan stopped: {e.Message}")); }
        finally
        {
            IsScanning = false;
            ScanText = "";
            if (_rescanPending && !_disposed) { _rescanPending = false; _ = ScanLocalAsync(); }
        }
    }

    [RelayCommand] private Task Rescan() => ScanAsync(true);

    /// <param name="byHand">The scan at start-up only speaks when something changed.</param>
    public async Task ScanAsync(bool byHand)
    {
        if (IsScanning) { _scan?.Cancel(); return; }
        _scan = new CancellationTokenSource();
        var cancel = _scan.Token;
        IsScanning = true;
        ScanText = Tr("正在查找音乐…", "Looking for music…");
        try
        {
            var last = DateTime.MinValue;
            var progress = new Progress<ScanProgress>(p =>
            {
                if (DateTime.UtcNow - last < TimeSpan.FromMilliseconds(100) && p.Done < p.Total) return;
                last = DateTime.UtcNow;
                ScanText = Tr($"正在读取 {p.Done} / {p.Total}", $"Reading {p.Done} / {p.Total}");
            });
            var result = await Task.Run(() => _scanner.Scan(Settings.Folders, progress, cancel, Settings.Library), cancel);
            var (remote, troubles) = await ScanSourcesAsync(cancel);
            Reload();
            if (troubles.Count > 0) { ShowMessage(string.Join('\n', troubles)); return; }
            var failed = result.Failed.Count > 0 ? Tr($"，{result.Failed.Count} 个文件无法读取", $", {Lang.Many(result.Failed.Count, "file")} could not be read") : "";
            if (result.Locked.Count > 0)
                failed += Tr($"\n有加密的下载文件不能播放：{StreamingDownloads.Describe(result.Locked)}。它们只能在原来的软件里播放。",
                    $"\nProtected downloads cannot be played: {StreamingDownloads.Describe(result.Locked)}. Only their own app can play them.");
            if (result.Added + remote + result.Removed + result.Failed.Count > 0) ShowMessage(Tr($"更新了 {result.Added + remote} 首，移除 {result.Removed} 首{failed}", $"{result.Added + remote} updated, {result.Removed} removed{failed}"));
            else if (byHand) ShowMessage(Tr("曲库已是最新", "The library is up to date") + failed);
        }
        catch (OperationCanceledException) { Reload(); }
        catch (Exception e) { ErrorLog.Write("scan", e.Message, e); Reload(); ShowMessage(Tr($"扫描中断：{e.Message}", $"Scan stopped: {e.Message}")); }
        finally
        {
            IsScanning = false;
            ScanText = "";
            if (_rescanPending && !_disposed) { _rescanPending = false; _ = ScanLocalAsync(); }
        }
    }

    /// <summary>A server that cannot be reached keeps its songs in the library and does not stop the others.</summary>
    private async Task<(int Added, List<string> Troubles)> ScanSourcesAsync(CancellationToken cancel)
    {
        var added = 0;
        var troubles = new List<string>();
        foreach (var config in Settings.Sources.ToList())
        {
            ScanText = Tr($"正在读取 {config.Name}…", $"Reading {config.Name}…");
            var progress = new Progress<int>(n => ScanText = Tr($"正在读取 {config.Name}：{n} 首", $"Reading {config.Name}: {Lang.Many(n, "song")}"));
            try
            {
                added += await Task.Run(async () =>
                {
                    using var source = SourceFactory.Create(config, CacheFolder);
                    var prefix = SourceUri.Make(config.Id, "");
                    var known = Library.Fingerprints().Where(k => k.Key.StartsWith(prefix, StringComparison.Ordinal)).ToDictionary(k => k.Key, k => k.Value);
                    var (seen, batch, fresh) = (new HashSet<string>(), new List<Track>(), 0);
                    await foreach (var (uri, track) in source.EnumerateAsync(known, cancel))
                    {
                        seen.Add(uri);
                        if (seen.Count % 25 == 0) ((IProgress<int>)progress).Report(seen.Count);
                        if (track is null) continue;
                        if (!known.ContainsKey(uri)) fresh++;
                        batch.Add(track);
                        if (batch.Count >= 100) { Library.Upsert(batch); batch.Clear(); }
                    }
                    Library.Upsert(batch);
                    // Reached the end without an error, so anything not seen is really gone from the server.
                    Library.Remove([.. known.Keys.Where(k => !seen.Contains(k))]);
                    return fresh;
                }, cancel);
            }
            catch (Exception e) when (e is not OperationCanceledException || !cancel.IsCancellationRequested)
            {
                troubles.Add($"{config.Name}：{(e is OperationCanceledException ? Tr("连接超时", "The connection timed out") : e.Message)}");
            }
        }
        return (added, troubles);
    }

    public static string CacheFolder => Path.Combine(Settings.DataFolder, "cache");
    public void ReloadSources() => Player.SetSources(Settings.Sources.Select(s => SourceFactory.Create(s, CacheFolder)));

    public void AddToPlaylist(long id, IEnumerable<Track> tracks)
    {
        Library.AddToPlaylist(id, tracks.Select(t => t.Id));
        InvalidatePlaylists();
        Refresh();
    }

    /// <summary>Shows a playlist again after its content changed.</summary>
    public void ReopenPlaylist(long id)
    {
        InvalidatePlaylists();
        Refresh();
        OpenGroup = Playlists.FirstOrDefault(p => p.PlaylistId == id);
    }

    public void AfterTagEdit(IEnumerable<string> paths)
    {
        var changed = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        Library.Upsert([.. changed.Select(TagService.Read)]);
        _covers.Clear();
        Reload();
        Player.RefreshTracks(_all.Where(t => changed.Contains(t.Uri)).ToDictionary(t => t.Id));
    }

    /// <summary>Plays files handed over by the shell, a drop or the open dialog, using library rows where they exist.</summary>
    public async Task OpenFilesAsync(IEnumerable<string> paths)
    {
        var known = _all.Where(t => !t.IsNetwork).ToLookup(t => t.Uri, StringComparer.OrdinalIgnoreCase);
        var (tracks, failed, locked) = await Task.Run(() =>
        {
            var found = new List<Track>();
            var bad = 0;
            var shut = new Dictionary<string, int>();
            foreach (var path in paths.SelectMany<string, string>(p => Directory.Exists(p)
                         ? Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Where(f => AudioFiles.IsAudio(f) || ArchiveReader.IsArchiveFile(f)).Order(StringComparer.CurrentCultureIgnoreCase) : [p]))
                if (ArchiveReader.IsArchiveFile(path))
                {
                    try
                    {
                        foreach (var e in ArchiveReader.ListAudio(path))
                        {
                            var uri = ArchiveUri.Make(path, e.Path);
                            if (known[uri].Any()) { found.AddRange(known[uri]); continue; }
                            var name = Path.GetFileName(e.Path);
                            found.Add(new Track { Uri = uri, Title = Path.GetFileNameWithoutExtension(name), Album = Path.GetFileNameWithoutExtension(path), Codec = Path.GetExtension(name).TrimStart('.').ToUpperInvariant(), Size = e.Size });
                        }
                    }
                    catch (Exception e) when (e is IOException or InvalidDataException) { bad++; }
                }
                else if (known[path].Any()) found.AddRange(known[path].OrderBy(t => t.CueStartMs));
                else if (StreamingDownloads.LockedBy(path) is { } app) shut[app.Id] = shut.GetValueOrDefault(app.Id) + 1;
                else
                    try { found.Add(TagService.Read(path)); }
                    catch (Exception e) when (e is DecoderException or IOException or UnauthorizedAccessException) { bad++; }
            return (found, bad, shut);
        });
        if (tracks.Count > 0) Player.PlayAll(tracks);
        if (locked.Count > 0) ShowMessage(Tr($"这是加密的下载文件，只能在原来的软件里播放：{StreamingDownloads.Describe(locked)}", $"These downloads are protected and only play in their own app: {StreamingDownloads.Describe(locked)}"));
        else if (failed > 0) ShowMessage(Tr($"{failed} 个文件无法打开", $"{Lang.Many(failed, "file")} could not be opened"));
    }

    /// <summary>Measures loudness and stores the ReplayGain in the library. The files themselves are not touched.</summary>
    public async Task MeasureGainAsync(IReadOnlyList<Track> tracks)
    {
        var local = tracks.Where(t => !t.IsNetwork).ToList();
        if (local.Count == 0) { ShowMessage(Tr("网络歌曲不能在这里计算响度", "The loudness of network songs cannot be measured here")); return; }
        if (IsScanning) { ShowMessage(Tr("请等当前扫描结束", "Wait until the current scan is done")); return; }
        _scan = new CancellationTokenSource();
        var cancel = _scan.Token;
        IsScanning = true;
        int done = 0, failed = 0;
        var measured = new ConcurrentDictionary<long, bool>();
        try
        {
            foreach (var album in local.GroupBy(t => t.AlbumKey))
            {
                var meters = new ConcurrentBag<(Track Track, LoudnessMeter Meter)>();
                await Parallel.ForEachAsync(album, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = cancel }, (t, stop) =>
                {
                    try
                    {
                        using var decoder = new FFmpegDecoder(t.Uri);
                        var end = t.CueEndMs is { } ms ? TimeSpan.FromMilliseconds(ms) : (TimeSpan?)null;
                        var meter = LoudnessMeter.Measure(decoder, TimeSpan.FromMilliseconds(t.CueStartMs), end, stop);
                        meters.Add((t, meter));
                        if (LoudnessMeter.Integrated(meter) is { } lufs)
                        {
                            Library.SetGain(t.Id, LoudnessMeter.TargetLufs - lufs, meter.Peak);
                            measured[t.Id] = false;
                        }
                    }
                    catch (Exception e) when (e is DecoderException or IOException) { Interlocked.Increment(ref failed); }
                    var n = Interlocked.Increment(ref done);
                    _ui.BeginInvoke(() => ScanText = Tr($"正在计算响度 {n} / {local.Count}", $"Measuring loudness {n} / {local.Count}"));
                    return ValueTask.CompletedTask;
                });
                // An album figure only makes sense when the whole album was measured.
                if (album.First().Album.Length > 0 && meters.Count == _all.Count(t => t.AlbumKey == album.Key)
                    && LoudnessMeter.Integrated(meters.Select(m => m.Meter)) is { } whole)
                {
                    Library.SetAlbumGain(meters.Select(m => m.Track.Id), LoudnessMeter.TargetLufs - whole, meters.Max(m => m.Meter.Peak));
                    foreach (var m in meters) measured.TryUpdate(m.Track.Id, true, false);
                }
            }
            if (Settings.GainInFiles)
            {
                ScanText = Tr("正在写入响度标签…", "Writing loudness tags…");
                failed += await Task.Run(() => WriteGains(Library.AllTracks().Where(t => measured.ContainsKey(t.Id))
                    .Select(t => measured[t.Id] ? t : t with { AlbumGain = null, AlbumPeak = null }), cancel));
            }
            ShowMessage(Tr($"已计算 {done - failed} 首的响度", $"Loudness measured for {Lang.Many(done - failed, "song")}") + (failed > 0 ? Tr($"，{failed} 首失败", $", {failed} failed") : ""));
        }
        catch (OperationCanceledException) { ShowMessage(Tr("已停止计算响度", "Measuring stopped")); }
        finally
        {
            (IsScanning, ScanText) = (false, "");
            Reload();
            Player.RefreshTracks(_all.ToDictionary(t => t.Id));
        }
    }

    public void ApplyEngine(EngineSettings engine)
    {
        Settings.Engine = engine;
        Player.Apply(engine);
    }

    public void ApplyParametricEq(bool enabled, string name, double preamp, List<ParametricBand> bands)
    {
        Settings.ParametricEqEnabled = enabled;
        Settings.ParametricEqName = name;
        Settings.ParametricEqPreamp = preamp;
        Settings.ParametricEqBands = bands;
        Player.Engine.SetParametricEq(enabled, preamp, bands);
        Settings.Save();
    }

    public async Task<SyncSummary> SyncWebDavAsync(string url, string user, string password, CancellationToken cancel)
    {
        var summary = await WebDavSync.SyncAsync(Library, url, user, password, cancel);
        Settings.SyncUrl = url;
        Settings.SyncUser = user;
        Settings.SyncProtectedPassword = password.Length > 0 ? SourceConfig.Protect(password) : "";
        Settings.LastSyncAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Settings.Save();
        Reload();
        Player.RefreshTracks(_all.ToDictionary(t => t.Id));
        return summary;
    }

    public void SetSpeed(double speed)
    {
        var clamped = Math.Clamp(speed, 0.5, 2.0);
        ApplyEngine(Settings.Engine with { PlaybackSpeed = clamped });
        Settings.Save();
        ShowMessage(Tr($"播放速度：{clamped:0.##}x", $"Playback speed: {clamped:0.##}x"));
    }

    public void ImportM3u(string path)
    {
        try
        {
            var entries = M3u.Parse(File.ReadAllBytes(path));
            var (matched, total) = M3u.Match(entries, _all, Path.GetDirectoryName(path));
            var name = Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrWhiteSpace(name)) name = Tr("导入的列表", "Imported playlist");
            var id = Library.CreatePlaylist(name);
            if (matched.Count > 0) Library.SetPlaylist(id, matched.Select(t => t.Id));
            Reload();
            ShowMessage(Tr($"已导入“{name}”：{matched.Count} / {total} 首", $"Imported “{name}”: {matched.Count} / {total} songs"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write("m3u", e.Message, e);
            ShowMessage(Tr($"导入失败：{e.Message}", $"Import failed: {e.Message}"));
        }
    }

    public void ExportM3u(GroupItem list, string path)
    {
        try
        {
            var content = M3u.Export(list.Tracks, Path.GetDirectoryName(path));
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, content);
            File.Move(tmp, path, true);
            ShowMessage(Tr($"已导出 {list.Tracks.Count} 首到 {Path.GetFileName(path)}", $"Exported {list.Tracks.Count} songs to {Path.GetFileName(path)}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write("m3u", e.Message, e);
            ShowMessage(Tr($"导出失败：{e.Message}", $"Export failed: {e.Message}"));
        }
    }

    public BackupSettings ExportableSettings() => new(
        Skin: Settings.Skin, Viz: Settings.Viz, Language: Settings.Language,
        EqEnabled: Settings.EqEnabled, EqPreamp: Settings.EqPreamp, EqGains: Settings.EqGains,
        ReplayGain: Settings.Engine.ReplayGain.ToString(), ReplayGainPreampDb: Settings.Engine.ReplayGainPreampDb,
        CrossfadeSeconds: Settings.Engine.CrossfadeSeconds, PlaybackSpeed: Settings.Engine.PlaybackSpeed,
        OnlineLyrics: Settings.OnlineLyrics, OnlineCovers: Settings.OnlineCovers, LyricOffsetMs: Settings.LyricOffsetMs,
        Shuffle: Settings.Shuffle, Repeat: Settings.Repeat.ToString(), WheelClicks: Settings.WheelClicks, VizLowRes: Settings.VizLowRes,
        ShowReading: ShowReading, ShowTranslation: ShowTranslation, SmartMix: Settings.Engine.SmartMix,
        PitchSemitones: Settings.Engine.PitchSemitones, FadeMs: Settings.Engine.FadeMs, SmartCrossfade: Settings.Engine.SmartCrossfade, SkipSilence: Settings.Engine.SkipSilence,
        VolumeLimit: Settings.Engine.VolumeLimit, RememberPlaces: Settings.RememberPlaces.ToString(), FollowCursor: Settings.FollowCursor,
        Effects: EffectBook.Write(Effects), SoundPresets: Settings.SoundPresets,
        LyricScale: LyricLook.Scale, LyricCentered: LyricLook.Centered, LyricSpacing: LyricLook.Spacing, LyricBlur: LyricLook.Blur, LyricGlow: LyricLook.Glow,
        MeterMode: Settings.MeterMode, WaveformSeek: Settings.WaveformSeek, WmpLayout: Settings.WmpLayout,
        CoverColor: Settings.Look.CoverColor, CustomFont: Settings.Look.CustomFont, DarkMode: Settings.Look.DarkMode, LowSpecMode: Settings.Look.LowSpecMode);

    public void ExportBackup(string path)
    {
        try
        {
            var json = Backup.ExportJson(Library, ExportableSettings());
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, true);
            ShowMessage(Tr("备份已保存", "Backup saved"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write("backup", e.Message, e);
            ShowMessage(Tr($"备份失败：{e.Message}", $"Backup failed: {e.Message}"));
        }
    }

    public void ImportBackup(string path)
    {
        try
        {
            var data = Backup.Parse(File.ReadAllText(path));
            var s = data.Settings;
            if (s.Skin != null && Skins.Any(k => k.Id == s.Skin)) Skin = s.Skin;
            if (s.Viz != null && AllViz.FirstOrDefault(v => v.Id == s.Viz) is { } viz) CurrentViz = viz;
            if (s.Language != null) Settings.Language = s.Language;
            if (s.EqEnabled != null) Settings.EqEnabled = s.EqEnabled.Value;
            if (s.EqPreamp != null) Settings.EqPreamp = s.EqPreamp.Value;
            if (s.EqGains is { Length: 10 }) Settings.EqGains = s.EqGains;
            Player.Engine.SetEqualizer(Settings.EqEnabled, Settings.EqPreamp, Settings.EqGains);
            var eng = Settings.Engine;
            if (Enum.TryParse<ReplayGainMode>(s.ReplayGain, out var rg)) eng = eng with { ReplayGain = rg };
            if (s.ReplayGainPreampDb != null) eng = eng with { ReplayGainPreampDb = s.ReplayGainPreampDb.Value };
            if (s.CrossfadeSeconds != null) eng = eng with { CrossfadeSeconds = s.CrossfadeSeconds.Value };
            if (s.SmartMix != null) eng = eng with { SmartMix = s.SmartMix.Value };
            if (s.ShowReading != null) ShowReading = s.ShowReading.Value;
            if (s.ShowTranslation != null) ShowTranslation = s.ShowTranslation.Value;
            if (s.PlaybackSpeed != null) eng = eng with { PlaybackSpeed = Math.Clamp(s.PlaybackSpeed.Value, 0.5, 2.0) };
            if (s.PitchSemitones != null) eng = eng with { PitchSemitones = Math.Clamp(s.PitchSemitones.Value, -12, 12) };
            if (s.FadeMs != null) eng = eng with { FadeMs = Math.Clamp(s.FadeMs.Value, 0, 5000) };
            if (s.SmartCrossfade != null) eng = eng with { SmartCrossfade = s.SmartCrossfade.Value };
            if (s.SkipSilence != null) eng = eng with { SkipSilence = s.SkipSilence.Value };
            if (s.VolumeLimit != null) eng = eng with { VolumeLimit = Math.Clamp(s.VolumeLimit.Value, 0.1, 1) };
            ApplyEngine(eng);
            if (s.Effects != null) SetEffects(EffectBook.Read(s.Effects));
            if (s.SoundPresets != null) Settings.SoundPresets = SoundPreset.Write(SoundPreset.Read(s.SoundPresets));
            SetPlaying(Enum.TryParse<PlaceMemory>(s.RememberPlaces, out var places) ? places : Settings.RememberPlaces, s.FollowCursor ?? Settings.FollowCursor);
            SetLyricLook(LyricLook with
            {
                Scale = Math.Clamp(s.LyricScale ?? LyricLook.Scale, 0.5, 2.5), Centered = s.LyricCentered ?? LyricLook.Centered, Spacing = Math.Clamp(s.LyricSpacing ?? LyricLook.Spacing, 0.3, 4),
                Blur = s.LyricBlur ?? LyricLook.Blur, Glow = s.LyricGlow ?? LyricLook.Glow,
            });
            if (s.OnlineLyrics != null) Settings.OnlineLyrics = s.OnlineLyrics.Value;
            if (s.OnlineCovers != null) Settings.OnlineCovers = s.OnlineCovers.Value;
            if (s.LyricOffsetMs != null) Settings.LyricOffsetMs = s.LyricOffsetMs.Value;
            if (s.Shuffle != null) Shuffle = s.Shuffle.Value;
            if (Enum.TryParse<RepeatMode>(s.Repeat, out var rep)) Repeat = rep;
            if (s.WheelClicks != null) Settings.WheelClicks = s.WheelClicks.Value;
            if (s.VizLowRes != null) VizLowRes = s.VizLowRes.Value;
            if (s.MeterMode != null && Enum.TryParse<MeterMode>(s.MeterMode, true, out var mm)) SetMeterMode(mm);
            if (s.WaveformSeek != null) SetWaveformSeek(s.WaveformSeek.Value);
            if (s.WmpLayout != null) UpdateWmpLayout(WmpLayout.Parse(s.WmpLayout));
            if (s.CoverColor != null || s.CustomFont != null || s.DarkMode != null || s.LowSpecMode != null)
                UpdateLook(Look with
                {
                    CoverColor = s.CoverColor ?? Look.CoverColor,
                    CustomFont = s.CustomFont ?? Look.CustomFont,
                    DarkMode = s.DarkMode ?? Look.DarkMode,
                    LowSpecMode = s.LowSpecMode ?? Look.LowSpecMode,
                });
            Settings.Save();

            var res = Backup.Restore(Library, data);
            Reload();
            Player.RefreshTracks(_all.ToDictionary(t => t.Id));
            ShowMessage(Tr(
                $"已恢复：{res.TracksMatched} 首曲目信息、{res.PlaylistsRestored} 个播放列表、{res.SmartPlaylistsRestored} 个智能列表、{res.HistoryAdded} 条记录",
                $"Restored: {res.TracksMatched} tracks, {res.PlaylistsRestored} playlists, {res.SmartPlaylistsRestored} smart playlists, {res.HistoryAdded} history rows"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ErrorLog.Write("backup", e.Message, e);
            ShowMessage(Tr($"恢复失败：{e.Message}", $"Restore failed: {e.Message}"));
        }
    }

    // ---- look ----------------------------------------------------------------------------------

    /// <summary>What the main area of a WMP skin shows: now, library or lyrics.</summary>
    [ObservableProperty] private string _page = "library";

    [ObservableProperty] private string _skin;
    [ObservableProperty] private VizPreset _currentViz;
    [ObservableProperty] private bool _vizLowRes;
    [ObservableProperty] private bool _singEnabled;
    [ObservableProperty] private float _vocalLevel;
    /// <summary>Singing is on, but the first seconds are not separated yet.</summary>
    [ObservableProperty] private bool _singPreparing;

    public string VizQualityLabel => VizLowRes ? Tr("低清", "SD") : Tr("高清", "HD");
    public string VocalLevelText => $"{(int)Math.Round(VocalLevel * 100)}%";

    partial void OnSkinChanged(string value) => Settings.Skin = value;
    partial void OnCurrentVizChanged(VizPreset value) => Settings.Viz = value.Id;
    partial void OnVizLowResChanged(bool value)
    {
        Settings.VizLowRes = value;
        Settings.Save();
        OnPropertyChanged(nameof(VizQualityLabel));
    }
    partial void OnSingEnabledChanged(bool value)
    {
        if (value && !Player.Engine.CanSing)
        {
            ShowMessage(Tr("比特完美输出和多声道输出不改动声音，请先切换到标准输出再唱歌", "Bit-perfect and multichannel output leave the sound alone. Switch to standard output to sing."));
            SingEnabled = false;
            return;
        }
        Player.Engine.SetSing(value, VocalLevel);
        if (!value) SingPreparing = false;
    }
    private void OnSingState(SingState s)
    {
        SingPreparing = s == SingState.Preparing;
        if (s is not (SingState.TooSlow or SingState.Failed)) return;
        SingEnabled = false;
        ShowMessage(s == SingState.TooSlow
            ? Tr("这台电脑来不及实时分离人声，已关闭唱歌", "This computer is too slow to separate the vocals while playing. Sing is off.")
            : Tr("无法分离人声：缺少模型文件或内存不足", "Cannot separate the vocals: the model file is missing or there is too little memory."));
    }
    partial void OnVocalLevelChanged(float value)
    {
        var clamped = Math.Clamp(value, 0f, 1f);
        if (Math.Abs(clamped - value) > 1e-4f) _vocalLevel = clamped;
        Settings.SingVocalLevel = clamped;
        Settings.Save();
        Player.Engine.SetSing(SingEnabled, clamped);
        OnPropertyChanged(nameof(VocalLevelText));
    }
    [RelayCommand] private void SetSkin(string id) => Skin = id;
    [RelayCommand] private void NextViz() => StepViz(1);
    [RelayCommand] private void PreviousViz() => StepViz(-1);
    [RelayCommand] private void ToggleVizLowRes() => VizLowRes = !VizLowRes;
    [RelayCommand] private void ToggleSing() => SingEnabled = !SingEnabled;

    private void StepViz(int by)
    {
        var i = 0;
        while (i < AllViz.Count - 1 && AllViz[i] != CurrentViz) i++;
        CurrentViz = AllViz[(i + by + AllViz.Count) % AllViz.Count];
    }

    // ---- plugins -------------------------------------------------------------------------------

    private void OnPlugins()
    {
        AllViz = [.. Viz.Presets, .. Plugins.Effects];
        OnPropertyChanged(nameof(AllViz));
        OnPropertyChanged(nameof(AllSkins));
        if (!AllViz.Contains(CurrentViz)) CurrentViz = AllViz.FirstOrDefault(p => p.Id == CurrentViz.Id) ?? AllViz[0];
    }

    private sealed class PluginHost(MainViewModel model) : IPluginHost
    {
        private Player Player => model.Player;
        public Track? Current => Player.Current;
        public bool Playing => Player.Engine.State == PlaybackState.Playing;
        public long PositionMs => (long)Player.Position.TotalMilliseconds;

        public void Control(string action, long ms)
        {
            switch (action)
            {
                case "play" when !Playing: case "pause" when Playing: case "toggle": Player.TogglePlay(); break;
                case "stop": Player.Stop(); break;
                case "next": Player.Next(); break;
                case "previous": Player.Previous(); break;
                case "seek" when Player.Engine.State != PlaybackState.Stopped: Player.Seek(TimeSpan.FromMilliseconds(ms)); break;
            }
        }

        public void Message(string text) => model._ui.BeginInvoke(() => model.ShowMessage(text));
        public void Open(Uri page) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        public string Hide(string secret) => secret.Length == 0 ? "" : SourceConfig.Protect(secret);
        public string Reveal(string hidden) => SourceConfig.Unprotect(hidden);

        public IReadOnlyList<Track> FindTracks(PluginLibraryQuery q)
        {
            IEnumerable<Track> list = model._all;
            if (q.Artist.Length > 0) list = list.Where(t => t.DisplayArtist.Contains(q.Artist, StringComparison.CurrentCultureIgnoreCase));
            if (q.Album.Length > 0) list = list.Where(t => t.Album.Contains(q.Album, StringComparison.CurrentCultureIgnoreCase));
            if (q.Genre.Length > 0) list = list.Where(t => t.Genre.Contains(q.Genre, StringComparison.CurrentCultureIgnoreCase));
            if (q.Title.Length > 0) list = list.Where(t => t.DisplayTitle.Contains(q.Title, StringComparison.CurrentCultureIgnoreCase));
            if (q.MinRating > 0) list = list.Where(t => t.Rating >= q.MinRating);
            if (q.MinYear > 0) list = list.Where(t => t.Year >= q.MinYear);
            if (q.MaxYear > 0) list = list.Where(t => t.Year > 0 && t.Year <= q.MaxYear);
            return [.. list.Take(q.Limit)];
        }

        public long CreatePlaylist(string name, IReadOnlyList<long> trackIds)
        {
            var id = model.Library.CreatePlaylist(name);
            if (trackIds.Count > 0) model.Library.SetPlaylist(id, trackIds);
            model._ui.BeginInvoke(model.Reload);
            return id;
        }
    }

    public void SaveState()
    {
        var queue = Player.Queue;
        Settings.QueueIds = [.. queue.Select(q => q.Track.Id).Take(5000)];
        Settings.QueueIndex = queue.ToList().IndexOf(Player.CurrentEntry!);
        Settings.QueuePositionMs = (long)Player.Position.TotalMilliseconds;
        if (Settings.QueueSlot > 0) KeepQueue(Settings.QueueSlot);
        Settings.Save();
    }

    public LastFmConfig LastFmConfig() => new(
        Settings.LastFmEnabled,
        Settings.LastFmNowPlaying,
        Settings.LastFmApiKey.Trim(),
        SourceConfig.Unprotect(Settings.LastFmProtectedApiSecret),
        Settings.LastFmUsername.Trim(),
        SourceConfig.Unprotect(Settings.LastFmProtectedSessionKey));

    private async Task OnPlayedLastFmAsync(Track track, DateTimeOffset since)
    {
        var cfg = LastFmConfig();
        if (!cfg.Enabled) return;
        var res = await LastFm.EnqueueAndFlushAsync(cfg, track, since.ToUnixTimeMilliseconds());
        _ = _ui.BeginInvoke(() =>
        {
            LastFmPendingCount = res.Remaining;
            if (res.Error is { Length: > 0 } err) ShowMessage(Tr($"Last.fm 提交失败：{err}", $"Last.fm submit failed: {err}"));
        });
    }

    [ObservableProperty] private string _statsMode = "local";
    [ObservableProperty] private StatsRange _localStatsRange = StatsRange.Days30;
    [ObservableProperty] private string _lastFmPeriod = "1month";
    [ObservableProperty] private LastFmStatsView? _lastFmStats;
    [ObservableProperty] private string _lastFmStatus = "";
    [ObservableProperty] private bool _lastFmBusy;
    [ObservableProperty] private int _lastFmPendingCount;

    public bool IsLocalStatsMode => StatsMode == "local";
    public bool IsLastFmStatsMode => StatsMode == "lastfm";

    partial void OnStatsModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsLocalStatsMode));
        OnPropertyChanged(nameof(IsLastFmStatsMode));
        if (value == "lastfm" && LastFmStats is null && LastFmConfig().HasReadCredentials && !LastFmBusy)
            _ = RefreshLastFmStatsAsync();
    }

    partial void OnLocalStatsRangeChanged(StatsRange value)
    {
        Stats = StatsView.Build(Library, value, _all);
    }

    partial void OnLastFmPeriodChanged(string value)
    {
        if (LastFmConfig().HasReadCredentials && !LastFmBusy && StatsMode == "lastfm")
            _ = RefreshLastFmStatsAsync();
    }

    public void SetStatsMode(string mode) => StatsMode = mode == "lastfm" ? "lastfm" : "local";
    public void SetLocalStatsRange(StatsRange range) => LocalStatsRange = range;
    public void SetLastFmPeriod(string period) => LastFmPeriod = period;

    public void SaveLastFmSettings(bool enabled, bool nowPlaying, string apiKey, string apiSecret, string username, string sessionKey)
    {
        Settings.LastFmEnabled = enabled;
        Settings.LastFmNowPlaying = nowPlaying;
        Settings.LastFmApiKey = apiKey.Trim();
        if (apiSecret.Length > 0) Settings.LastFmProtectedApiSecret = SourceConfig.Protect(apiSecret.Trim());
        Settings.LastFmUsername = username.Trim();
        if (sessionKey.Length > 0) Settings.LastFmProtectedSessionKey = SourceConfig.Protect(sessionKey.Trim());
        Settings.Save();
        LastFmPendingCount = LastFm.PendingCount;
    }

    public async Task<(bool Ok, string Message)> SignInLastFmAsync(string apiKey, string apiSecret, string username, string password)
    {
        var key = apiKey.Trim();
        var secret = apiSecret.Length > 0 ? apiSecret.Trim() : SourceConfig.Unprotect(Settings.LastFmProtectedApiSecret);
        var user = username.Trim();
        if (key.Length == 0 || secret.Length == 0 || user.Length == 0 || password.Length == 0)
            return (false, Tr("请填写 API Key、API Secret、用户名和密码", "Fill in API key, API secret, username and password"));
        try
        {
            var client = new LastFmClient();
            var (sk, resolvedUser) = await client.AuthenticateAsync(key, secret, user, password);
            SaveLastFmSettings(Settings.LastFmEnabled, Settings.LastFmNowPlaying, key, secret, resolvedUser, sk);
            return (true, Tr($"已登录 Last.fm：{resolvedUser}", $"Signed in to Last.fm: {resolvedUser}"));
        }
        catch (Exception e)
        {
            ErrorLog.Write("lastfm", e.Message, e);
            return (false, Tr($"登录失败：{e.Message}", $"Sign-in failed: {e.Message}"));
        }
    }

    public void SignOutLastFm()
    {
        Settings.LastFmEnabled = false;
        Settings.LastFmProtectedSessionKey = "";
        Settings.LastFmProtectedApiSecret = "";
        Settings.LastFmUsername = "";
        Settings.Save();
        LastFmStats = null;
        LastFmStatus = Tr("已退出 Last.fm 登录", "Signed out of Last.fm");
    }

    public async Task<LastFmFlushResult> FlushLastFmAsync()
    {
        var res = await LastFm.FlushAsync(LastFmConfig());
        LastFmPendingCount = res.Remaining;
        LastFmStatus = res.Error is { Length: > 0 } err
            ? Tr($"补发失败：{err}", $"Flush failed: {err}")
            : Tr($"已补发 {res.Submitted} 条，待发 {res.Remaining} 条", $"Submitted {res.Submitted}, {res.Remaining} pending");
        return res;
    }

    public async Task RefreshLastFmStatsAsync()
    {
        var cfg = LastFmConfig();
        if (!cfg.HasReadCredentials)
        {
            LastFmStatus = Tr("请先在设置中填写 Last.fm API Key 和用户名", "Configure Last.fm API key and username in Settings first");
            return;
        }
        LastFmBusy = true;
        LastFmStatus = Tr("正在从 Last.fm 读取统计…", "Loading stats from Last.fm…");
        try
        {
            var client = new LastFmClient();
            var data = await client.FetchStatsAsync(cfg.ApiKey, cfg.Username, LastFmPeriod, 10);
            LastFmStats = LastFmStatsView.From(data);
            LastFmStatus = Tr($"已更新：{data.User}（总计 {data.TotalScrobbles:N0} 次）", $"Updated: {data.User} ({data.TotalScrobbles:N0} scrobbles)");
        }
        catch (Exception e)
        {
            ErrorLog.Write("lastfm", e.Message, e);
            LastFmStatus = Tr($"读取失败：{e.Message}", $"Load failed: {e.Message}");
        }
        finally
        {
            LastFmBusy = false;
            LastFmPendingCount = LastFm.PendingCount;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _watcher.Dispose();
        _scan?.Cancel();
        _clock.Stop();
        SaveState();
        Player.Dispose(); // may still report the last song to the plugins
        DisposeConnect();
        Plugins.Dispose();
        HttpRangeStream.Trim(CacheFolder, Settings.CacheLimitMb << 20);
        Library.Dispose();
    }
}

public sealed record StatsView(
    StatsRange Range,
    string PeriodLabel,
    string PeriodSummary,
    string DetailSummary,
    string Week,
    string Total,
    IReadOnlyList<StatRow> Artists,
    IReadOnlyList<StatRow> Songs,
    IReadOnlyList<StatRow> Albums,
    IReadOnlyList<StatRow> Genres)
{
    public static string RangeLabel(StatsRange r) => r switch
    {
        StatsRange.Days7 => Tr("7 天", "7 days"),
        StatsRange.Days30 => Tr("30 天", "30 days"),
        StatsRange.Days90 => Tr("90 天", "90 days"),
        StatsRange.ThisYear => Tr("今年", "This year"),
        _ => Tr("全部时间", "All time"),
    };

    public static StatsView Build(LibraryDb db, StatsRange range = StatsRange.Days30, IReadOnlyList<Track>? preloadedTracks = null)
    {
        var tracks = preloadedTracks ?? db.AllTracks();
        var history = db.AllHistory();
        var snap = LocalStats.Summarize(tracks, history, range);
        var weekSnap = LocalStats.Summarize(tracks, history, StatsRange.Days7);
        static string Text(int plays, long ms) => Tr($"{plays} 次，{ms / 3_600_000.0:0.0} 小时", $"{Lang.Many(plays, "play")}, {ms / 3_600_000.0:0.0} h");
        static IReadOnlyList<StatRow> Rows(IReadOnlyList<PlayStat> list)
        {
            var max = Math.Max(1, list.Count > 0 ? list[0].Plays : 1);
            return [.. list.Select(s => new StatRow(s.Label, Tr($"{s.Plays} 次", $"{Lang.Many(s.Plays, "play")}"), s.Plays / (double)max))];
        }
        var detail = Tr(
            $"{snap.UniqueTracks} 首歌曲 · {snap.UniqueArtists} 位艺术家 · {snap.ActiveDays} 个听歌日",
            $"{Lang.Many(snap.UniqueTracks, "song")} · {Lang.Many(snap.UniqueArtists, "artist")} · {Lang.Many(snap.ActiveDays, "active day")}");
        return new StatsView(
            range,
            RangeLabel(range),
            Text(snap.PeriodPlays, snap.PeriodMs),
            detail,
            Text(weekSnap.PeriodPlays, weekSnap.PeriodMs),
            Text(snap.AllTimePlays, snap.AllTimeMs),
            Rows(snap.TopArtists),
            Rows(snap.TopSongs),
            Rows(snap.TopAlbums),
            Rows(snap.TopGenres));
    }
}

public sealed record LastFmStatsView(
    string User,
    string TotalText,
    IReadOnlyList<StatRow> Artists,
    IReadOnlyList<StatRow> Tracks,
    IReadOnlyList<StatRow> Albums,
    IReadOnlyList<StatRow> Recent)
{
    public static LastFmStatsView From(LastFmStats s)
    {
        static IReadOnlyList<StatRow> Rows(IReadOnlyList<PlayStat> list)
        {
            var max = Math.Max(1, list.Count > 0 ? list[0].Plays : 1);
            return [.. list.Select(p => new StatRow(p.Label, Tr($"{p.Plays} 次", $"{Lang.Many(p.Plays, "play")}"), p.Plays / (double)max))];
        }
        var recent = s.RecentTracks.Select(r =>
        {
            var label = r.Artist.Length > 0 ? $"{r.Artist} - {r.Track}" : r.Track;
            var val = r.NowPlaying
                ? Tr("正在播放", "Now")
                : r.PlayedAtSec > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(r.PlayedAtSec).ToLocalTime().ToString("MM-dd HH:mm")
                    : "";
            return new StatRow(label, val, r.NowPlaying ? 1.0 : 0.35);
        }).ToList();
        return new LastFmStatsView(
            s.User,
            Tr($"{s.TotalScrobbles:N0} 次记录", $"{s.TotalScrobbles:N0} scrobbles"),
            Rows(s.TopArtists),
            Rows(s.TopTracks),
            Rows(s.TopAlbums),
            recent);
    }
}

public sealed record StatRow(string Label, string Value, double Share);
