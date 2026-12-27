using System.Diagnostics;
using System.Threading.Channels;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;
using OldPlayer.Core.Lyrics;
using OldPlayer.Core.Sources;

namespace OldPlayer.Core;

public enum RepeatMode { Off, All, One }

/// <summary>Which songs go on where they were left: none, those of twenty minutes and more, or all.</summary>
public enum PlaceMemory { Off, Long, All }

/// <summary>Identity object for one slot in the queue; the same track may appear twice.</summary>
public sealed class QueueEntry(Track track)
{
    public Track Track { get; set; } = track;
    public override string ToString() => Track.ToString();
}

/// <summary>Everything a skin needs: queue, transport, covers and lyrics. Events may arrive on any thread.</summary>
public sealed class Player : IDisposable
{
    private readonly Lock _lock = new();
    private readonly List<QueueEntry> _queue = [];
    private List<QueueEntry> _order = []; // play order; equals the queue unless shuffled
    private readonly Dictionary<string, IMediaSource> _sources = [];
    private readonly Random _random = new();
    private QueueEntry? _current;
    private TimeSpan _resumeFrom;
    private DateTimeOffset? _sleepUntil;
    private bool _sleepAfterTrack;
    private Timer? _sleepTimer;
    private bool _shuffle;
    private RepeatMode _repeat;
    private int _failures;

    private readonly Stopwatch _listening = new();

    public Player(LibraryDb library, Func<OutputRequest, FillBuffer, IOutput>? createOutput = null)
    {
        Library = library;
        Engine = new PlaybackEngine(NextItem, createOutput);
        Engine.ItemStarted += OnItemStarted;
        Engine.StateChanged += OnStateChanged;
        Engine.Finished += () =>
        {
            RecordListening();
            bool cleared;
            lock (_lock) { cleared = _sleepAfterTrack; _sleepAfterTrack = false; }
            if (cleared) SleepChanged?.Invoke();
            if (Current is { } last && Remembers(last)) Library.SetResume(last.Id, 0);
        };
        Engine.Failed += OnFailed;
        _worker = Task.Run(async () => { await foreach (var act in _orders.Reader.ReadAllAsync()) act(); });
    }

    public LibraryDb Library { get; }
    public PlaybackEngine Engine { get; }
    public Track? Current { get { lock (_lock) return _current?.Track; } }
    public QueueEntry? CurrentEntry { get { lock (_lock) return _current; } }
    public IReadOnlyList<QueueEntry> Queue { get { lock (_lock) return [.. _queue]; } }
    public TimeSpan Position
    {
        get
        {
            if (Engine.State != PlaybackState.Stopped) return Engine.Position;
            lock (_lock) return _resumeFrom;
        }
    }
    public DateTimeOffset? SleepUntil { get { lock (_lock) return _sleepUntil; } }
    public bool SleepAfterTrack { get { lock (_lock) return _sleepAfterTrack; } }
    public bool HasSleepTimer { get { lock (_lock) return _sleepAfterTrack || _sleepUntil != null; } }

    public event Action<Track>? TrackChanged;
    public event Action? QueueChanged;
    public event Action<PlaybackState>? StateChanged;
    public event Action<string>? Error;
    public event Action? SleepChanged;
    /// <summary>A song was heard for long enough to count: which, since when, and for how many milliseconds.</summary>
    public event Action<Track, DateTimeOffset, long>? Played;
    /// <summary>A song began to play. Unlike <see cref="TrackChanged"/> not raised for new tags or a restored queue.</summary>
    public event Action<Track>? Started;

    public bool Shuffle
    {
        get => _shuffle;
        set
        {
            lock (_lock) { _shuffle = value; Reorder(); }
            Engine.InvalidateNext();
            QueueChanged?.Invoke();
        }
    }

    public RepeatMode Repeat
    {
        get => _repeat;
        set { _repeat = value; Engine.InvalidateNext(); QueueChanged?.Invoke(); }
    }

    /// <summary>Connections that stay in the list are kept, so a song playing from one goes on.</summary>
    public void SetSources(IEnumerable<IMediaSource> sources)
    {
        lock (_lock)
        {
            var wanted = sources.ToList();
            foreach (var gone in _sources.Values.Where(s => wanted.All(w => w.Id != s.Id)).ToList()) { _sources.Remove(gone.Id); gone.Dispose(); }
            foreach (var s in wanted) if (!_sources.TryAdd(s.Id, s)) s.Dispose();
        }
    }

    public IMediaSource? SourceOf(Track t)
    {
        if (!t.IsNetwork) return null;
        lock (_lock) return _sources.GetValueOrDefault(SourceUri.Parse(t.Uri).SourceId);
    }

    // ---- queue ---------------------------------------------------------------------------------

    /// <param name="from">Where to begin; by default at the beginning, or where the song was left if it remembers that.</param>
    public void PlayAll(IEnumerable<Track> tracks, int startIndex = 0, TimeSpan from = default)
    {
        QueueEntry? first;
        KeepPlace();
        lock (_lock)
        {
            _queue.Clear();
            _queue.AddRange(tracks.Select(t => new QueueEntry(t)));
            first = _queue.ElementAtOrDefault(startIndex);
            _failures = 0;
            _resumeFrom = TimeSpan.Zero;
            SetCurrent(first);
            Reorder();
        }
        QueueChanged?.Invoke();
        if (first != null) Start(first, from);
    }

    public void Enqueue(IEnumerable<Track> tracks, bool next)
    {
        lock (_lock)
        {
            var added = tracks.Select(t => new QueueEntry(t)).ToList();
            _queue.InsertRange(next && _current != null ? _queue.IndexOf(_current) + 1 : _queue.Count, added);
            if (_shuffle) _order.InsertRange(next && _current != null ? _order.IndexOf(_current) + 1 : _order.Count, added);
            else Reorder();
        }
        Engine.InvalidateNext();
        QueueChanged?.Invoke();
    }

    public void RemoveFromQueue(QueueEntry entry)
    {
        lock (_lock)
        {
            if (entry == _current) return; // the playing slot stays so "next" keeps its place
            _queue.Remove(entry);
            _order.Remove(entry);
        }
        Engine.InvalidateNext();
        QueueChanged?.Invoke();
    }

    public void MoveInQueue(int from, int to)
    {
        lock (_lock)
        {
            if (from < 0 || from >= _queue.Count || to < 0 || to >= _queue.Count || from == to) return;
            var e = _queue[from];
            _queue.RemoveAt(from);
            _queue.Insert(to, e);
            if (!_shuffle) Reorder();
        }
        Engine.InvalidateNext();
        QueueChanged?.Invoke();
    }

    public void ClearQueue()
    {
        KeepPlace();
        RecordListening();
        bool sleepChanged;
        lock (_lock)
        {
            _queue.Clear();
            _order.Clear();
            _current = null;
            _resumeFrom = TimeSpan.Zero;
            _sleepTimer?.Dispose();
            _sleepTimer = null;
            sleepChanged = _sleepAfterTrack || _sleepUntil != null;
            _sleepAfterTrack = false;
            _sleepUntil = null;
        }
        Engine.InvalidateNext();
        Replace(Engine.Stop);
        if (sleepChanged) SleepChanged?.Invoke();
        QueueChanged?.Invoke();
    }

    /// <summary>Restores the queue from the last session without starting it.</summary>
    public void Restore(IEnumerable<Track> tracks, int index, TimeSpan position = default)
    {
        lock (_lock)
        {
            _queue.Clear();
            _queue.AddRange(tracks.Select(t => new QueueEntry(t)));
            var current = _queue.ElementAtOrDefault(index);
            SetCurrent(current);
            var clamped = position > TimeSpan.Zero ? position : TimeSpan.Zero;
            if (current != null && current.Track.DurationMs > 0 && clamped >= current.Track.Duration - TimeSpan.FromSeconds(1))
                clamped = TimeSpan.Zero;
            _resumeFrom = clamped;
            Reorder();
        }
        QueueChanged?.Invoke();
        if (Current is { } t) TrackChanged?.Invoke(t);
    }

    /// <summary>Takes up another queue where it was left. It plays on when something was playing.</summary>
    public void SwitchQueue(IEnumerable<Track> tracks, int index, TimeSpan position)
    {
        bool playing;
        lock (_lock) playing = _opening || Engine.State == PlaybackState.Playing; // a song still being opened is on its way
        KeepPlace();
        RecordListening();
        if (!playing) Replace(Engine.Stop);
        Restore(tracks, index, position);
        QueueEntry? e;
        TimeSpan from;
        lock (_lock) { e = _current; from = _resumeFrom; }
        if (playing) { if (e != null) Start(e, from); else Replace(Engine.Stop); }
    }

    /// <summary>After tags change, shows the new values everywhere without interrupting playback.</summary>
    public void RefreshTracks(IReadOnlyDictionary<long, Track> updated)
    {
        lock (_lock)
            foreach (var e in _queue)
                if (updated.TryGetValue(e.Track.Id, out var t)) e.Track = t;
        QueueChanged?.Invoke();
        if (Current is { } c && updated.ContainsKey(c.Id)) TrackChanged?.Invoke(c);
    }

    /// <summary>Updates one track in the queue without raising <see cref="TrackChanged"/>.</summary>
    public void UpdateTrack(Track updated)
    {
        lock (_lock)
            foreach (var e in _queue)
                if (e.Track.Id == updated.Id) e.Track = updated;
    }

    private void Reorder()
    {
        if (!_shuffle) { _order = [.. _queue]; return; }
        _order = [.. _queue];
        for (var i = _order.Count - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (_order[i], _order[j]) = (_order[j], _order[i]);
        }
        if (_current is null) return;
        _order.Remove(_current);
        _order.Insert(0, _current);
    }

    private void SetCurrent(QueueEntry? e) => _current = e;

    private QueueEntry? Neighbour(int step, bool wrap)
    {
        if (_order.Count == 0) return null;
        var i = _current is null ? (step > 0 ? 0 : _order.Count - 1) : _order.IndexOf(_current) + step;
        if (i >= 0 && i < _order.Count) return _order[i];
        return wrap ? _order[(i + _order.Count) % _order.Count] : null;
    }

    // ---- places in songs, and playback that follows the cursor ---------------------------------

    private volatile PlaceMemory _remember;
    /// <summary>Set anew, it holds for songs that are left from then on.</summary>
    public PlaceMemory Remember { get => _remember; set => _remember = value; }

    private bool Remembers(Track t) => t.Id > 0 && Remember != PlaceMemory.Off && (Remember == PlaceMemory.All || t.DurationMs >= 20 * 60_000);

    /// <summary>The first and the last ten seconds are no place to go on from.</summary>
    private void KeepPlace()
    {
        QueueEntry? e;
        lock (_lock) e = _current;
        if (e is null || Engine.State == PlaybackState.Stopped || !ReferenceEquals(e, Engine.CurrentItem?.Tag) || !Remembers(e.Track)) return;
        var ms = (long)Position.TotalMilliseconds;
        Library.SetResume(e.Track.Id, ms > 10_000 && ms < e.Track.DurationMs - 10_000 ? ms : 0);
    }

    private TimeSpan PlaceOf(Track t) => Remembers(t) ? TimeSpan.FromMilliseconds(Library.ResumeOf(t.Id)) : TimeSpan.Zero;

    private bool _followCursor;
    private Track? _cursor;
    private QueueEntry? _cursorAfter; // the song the marked one was given out for; short songs are asked for several at a time, and it must come only once

    /// <summary>Whether the song marked in the list is the next to be played, whatever the queue says.</summary>
    public bool FollowCursor
    {
        get { lock (_lock) return _followCursor; }
        set { lock (_lock) { _followCursor = value; (_cursor, _cursorAfter) = (null, null); } Engine.InvalidateNext(); }
    }

    /// <summary>Tells which song is marked. Only once it has been played does the queue go on from there.</summary>
    public void SetCursor(Track? track)
    {
        lock (_lock)
        {
            if (!_followCursor || _cursor?.Id == track?.Id) return;
            (_cursor, _cursorAfter) = (track, null);
        }
        Engine.InvalidateNext();
    }

    /// <summary>The marked song's slot, made right after <paramref name="before"/> when it is not in the queue. Under _lock.</summary>
    private QueueEntry? CursorEntry(QueueEntry? before)
    {
        if (!_followCursor || _cursor is not { } t || t.Id == before?.Track.Id || _cursorAfter != null && _cursorAfter != before) return null;
        _cursorAfter = before;
        if (_queue.Find(q => q.Track.Id == t.Id && q.Track.Uri == t.Uri) is { } there) return there;
        var e = new QueueEntry(t);
        _queue.Insert(before is null ? _queue.Count : _queue.IndexOf(before) + 1, e);
        _order.Insert(before is null ? _order.Count : _order.IndexOf(before) + 1, e);
        ThreadPool.QueueUserWorkItem(_ => QueueChanged?.Invoke());
        return e;
    }

    private PlayItem? NextItem(PlayItem after)
    {
        lock (_lock)
        {
            if (_sleepAfterTrack) return null;
            var before = (QueueEntry)after.Tag;
            if (_repeat == RepeatMode.One) return ToItem(before);
            if (CursorEntry(before) is { } marked) return ToItem(marked);
            var from = _order.Contains(before) ? before : _current;
            if (from is null) return null;
            var i = _order.IndexOf(from) + 1;
            if (i >= _order.Count)
            {
                if (_repeat != RepeatMode.All) return null;
                i = 0;
            }
            return ToItem(_order[i]);
        }
    }

    private PlayItem ToItem(QueueEntry e)
    {
        var t = e.Track;
        return new PlayItem(e, dop => OpenDecoder(t, dop), TimeSpan.FromMilliseconds(t.CueStartMs),
            t.CueEndMs is { } end ? TimeSpan.FromMilliseconds(end) : null, t.Gain)
        {
            Follows = before => Continues(((QueueEntry)before.Tag).Track, e.Track), InAlbum = StandsInAlbum(e), From = PlaceOf(t),
            Mix = t.IsNetwork ? null : new MixInfo(t.Album.Length > 0 ? t.AlbumKey : "", t.DiscNo * 1000 + t.TrackNo),
        };
    }

    /// <summary>Whether <paramref name="b"/> comes right after <paramref name="a"/> on their album.</summary>
    private static bool Continues(Track a, Track b) => a.AlbumKey == b.AlbumKey && a.Album.Length > 0 && a.TrackNo > 0
        && (a.DiscNo == b.DiscNo ? b.TrackNo == a.TrackNo + 1 : b.DiscNo == a.DiscNo + 1 && b.TrackNo == 1);

    private bool StandsInAlbum(QueueEntry e)
    {
        lock (_lock)
        {
            var i = _order.IndexOf(e);
            return i > 0 && Continues(_order[i - 1].Track, e.Track) || i >= 0 && i + 1 < _order.Count && Continues(e.Track, _order[i + 1].Track);
        }
    }

    /// <summary>Opens a song for something other than playing it.</summary>
    public FFmpegDecoder OpenApart(Track t)
    {
        if (ArchiveUri.IsArchive(t.Uri))
        {
            var (arc, entry) = ArchiveUri.Parse(t.Uri);
            return new FFmpegDecoder(ArchiveReader.OpenSeekableStream(arc, entry), Path.GetFileName(entry));
        }
        if (!t.IsNetwork) return OpenDecoder(t, false);
        var source = SourceOf(t) ?? throw new DecoderException(Tr("这首歌所在的网络曲库已被移除", "The network library of this song has been removed"));
        var path = SourceUri.Parse(t.Uri).Path;
        return new FFmpegDecoder(source.Open(path), path);
    }

    private FFmpegDecoder OpenDecoder(Track t, bool dop)
    {
        if (CdDrive.IsCd(t.Uri)) return CdDrive.Open(t.Uri);
        if (ArchiveUri.IsArchive(t.Uri))
        {
            var (arc, entry) = ArchiveUri.Parse(t.Uri);
            return new FFmpegDecoder(ArchiveReader.OpenSeekableStream(arc, entry), Path.GetFileName(entry), dop);
        }
        if (!t.IsNetwork) return new FFmpegDecoder(t.Uri, dop);
        var source = SourceOf(t) ?? throw new DecoderException(Tr("这首歌所在的网络曲库已被移除", "The network library of this song has been removed"));
        var path = SourceUri.Parse(t.Uri).Path;
        return new FFmpegDecoder(source.Open(path, _reading.Token), path, dop);
    }

    // ---- transport -----------------------------------------------------------------------------

    // Opening a file or a device can take seconds, over a network especially. All of that runs here, one after the
    // other, so no window ever waits for it.
    private readonly Channel<Action> _orders = Channel.CreateUnbounded<Action>();
    private readonly Task _worker;
    private CancellationTokenSource _reading = new(); // cancelling it frees whoever waits for the network
    private int _newest, _startsWaiting;
    private bool _opening; // the newest order is a song that has not begun yet

    private void Order(Action act) => _orders.Writer.TryWrite(() =>
    {
        try { act(); }
        catch (Exception e) { Error?.Invoke(e.Message); }
    });

    /// <summary>Replaces whatever was playing or still waiting to play.</summary>
    private void Replace(Action act, bool opens = false)
    {
        CancellationTokenSource old;
        int mine;
        lock (_lock)
        {
            (old, _reading) = (_reading, new CancellationTokenSource());
            mine = ++_newest;
            _startsWaiting++;
            _opening = opens;
        }
        old.Cancel();
        Order(() =>
        {
            try { if (mine == Volatile.Read(ref _newest)) act(); }
            finally { lock (_lock) { _startsWaiting--; if (mine == _newest) _opening = false; } }
        });
    }

    private void Start(QueueEntry e, TimeSpan from = default)
    {
        KeepPlace();
        RecordListening();
        lock (_lock) { SetCurrent(e); _cursorAfter = null; }
        if (from == TimeSpan.Zero) from = PlaceOf(e.Track);
        Replace(() =>
        {
            using var slow = new Timer(_ => Error?.Invoke(Tr($"正在连接“{e.Track.DisplayTitle}”…", $"Connecting to “{e.Track.DisplayTitle}”…")), null, e.Track.IsNetwork ? 1000 : Timeout.Infinite, Timeout.Infinite);
            Engine.Play(ToItem(e), from);
        }, true);
    }

    public void Seek(TimeSpan position)
    {
        if (Engine.State == PlaybackState.Stopped)
        {
            lock (_lock)
            {
                if (_current is null) return;
                var clamped = position < TimeSpan.Zero ? TimeSpan.Zero : position;
                if (_current.Track.DurationMs > 0 && clamped > _current.Track.Duration) clamped = _current.Track.Duration;
                _resumeFrom = clamped;
            }
            return;
        }
        CancellationTokenSource? old = null;
        int mine;
        lock (_lock)
        {
            // The engine reopens the song at the new place. A song still being opened must not be cut off, though.
            if (_startsWaiting == 0) (old, _reading) = (_reading, new CancellationTokenSource());
            mine = ++_newestSeek;
        }
        old?.Cancel();
        Order(() => { if (mine == Volatile.Read(ref _newestSeek)) Engine.Seek(position); });
    }

    private int _newestSeek;

    public void Apply(EngineSettings settings) => Order(() =>
    {
        Engine.Apply(settings);
        StateChanged?.Invoke(Engine.State); // the output's description may be a new one
    });

    public void SetEffects(IReadOnlyList<EffectSpec> effects) => Order(() => Engine.SetEffects(effects));

    /// <summary>Repeats a part of the current song until <see cref="ClearLoop"/> or another song.</summary>
    public void SetLoop(TimeSpan from, TimeSpan to) => Order(() => { Engine.SetLoop(from, to); LoopChanged?.Invoke(); });
    public void ClearLoop() { Engine.ClearLoop(); LoopChanged?.Invoke(); }
    public event Action? LoopChanged;

    public void PlayEntry(QueueEntry e)
    {
        lock (_lock) _resumeFrom = TimeSpan.Zero;
        Start(e);
    }

    public void TogglePlay() => Order(() =>
    {
        switch (Engine.State)
        {
            case PlaybackState.Playing: Engine.Pause(); break;
            case PlaybackState.Paused: Engine.Resume(); break;
            default:
                QueueEntry? e;
                TimeSpan from;
                lock (_lock) { e = _current ?? _order.FirstOrDefault(); from = _resumeFrom; }
                if (e != null) Start(e, from);
                break;
        }
    });

    public void Next()
    {
        QueueEntry? e;
        lock (_lock) { e = CursorEntry(_current) ?? Neighbour(1, true); if (e != null) _resumeFrom = TimeSpan.Zero; }
        if (e is null) return;
        KeepPlace();
        RecordListening(true);
        Start(e);
    }

    /// <summary>Restarts the track first, like the iPod did, and goes back only near its beginning.</summary>
    public void Previous()
    {
        if (Position.TotalSeconds > 3) { Seek(TimeSpan.Zero); return; }
        QueueEntry? e;
        lock (_lock) { e = Neighbour(-1, true); if (e != null) _resumeFrom = TimeSpan.Zero; }
        if (e != null) Start(e);
    }

    public void Stop() { KeepPlace(); RecordListening(); lock (_lock) _resumeFrom = TimeSpan.Zero; Replace(Engine.Stop); }

    public void SetSleepTimer(TimeSpan? duration, bool afterTrack = false)
    {
        lock (_lock)
        {
            _sleepTimer?.Dispose();
            _sleepTimer = null;
            _sleepAfterTrack = afterTrack;
            _sleepUntil = !afterTrack && duration is { Ticks: > 0 } d ? DateTimeOffset.UtcNow + d : null;
            if (_sleepUntil != null) _sleepTimer = new Timer(_ => OnSleepExpired(), null, duration!.Value, Timeout.InfiniteTimeSpan);
        }
        Engine.InvalidateNext();
        SleepChanged?.Invoke();
    }

    public void CancelSleepTimer() => SetSleepTimer(null, false);

    private void OnSleepExpired()
    {
        lock (_lock)
        {
            if (_sleepUntil is null) return;
            _sleepTimer?.Dispose();
            _sleepTimer = null;
            _sleepUntil = null;
        }
        Order(Engine.Pause);
        SleepChanged?.Invoke();
    }

    // ---- engine events -------------------------------------------------------------------------

    private Track? _listeningTo;
    private DateTimeOffset _listeningSince;

    private void OnItemStarted(PlayItem item, SourceInfo info)
    {
        var e = (QueueEntry)item.Tag;
        RecordListening();
        QueueEntry? heard = null;
        lock (_lock)
        {
            if (_current != e) heard = _current; // the one before it came to its end
            if (_cursor?.Id == e.Track.Id) (_cursor, _cursorAfter) = (null, null);
            SetCurrent(e);
            if (Engine.State != PlaybackState.Stopped) _resumeFrom = TimeSpan.Zero;
            _failures = 0;
        }
        if (heard != null && Remembers(heard.Track)) Library.SetResume(heard.Track.Id, 0);
        LoopChanged?.Invoke();
        _listeningSince = DateTimeOffset.UtcNow;
        _listeningTo = e.Track;
        if (Engine.State == PlaybackState.Playing) _listening.Restart(); else _listening.Reset();
        TrackChanged?.Invoke(e.Track);
        Started?.Invoke(e.Track);
    }

    private void OnStateChanged(PlaybackState s)
    {
        if (s != PlaybackState.Stopped) lock (_lock) _resumeFrom = TimeSpan.Zero;
        if (s == PlaybackState.Playing) _listening.Start(); else _listening.Stop();
        StateChanged?.Invoke(s);
    }

    private void RecordListening(bool passedOver = false)
    {
        var track = Interlocked.Exchange(ref _listeningTo, null);
        var (ms, since) = (_listening.ElapsedMilliseconds, _listeningSince);
        _listening.Reset();
        if (track is null) return;
        if (!LibraryDb.CountsAsPlay(ms, track.DurationMs))
        {
            if (passedOver && track.Id > 0 && LibraryDb.CountsAsSkip(ms, track.DurationMs)) Library.RecordSkip(track.Id);
            return;
        }
        if (track.Id > 0) Library.RecordPlay(track.Id, ms);
        Played?.Invoke(track, since, ms);
    }

    private void OnFailed(PlayItem? item, Exception e)
    {
        var entry = item?.Tag as QueueEntry;
        Error?.Invoke(entry is null ? e.Message : Tr($"无法播放“{entry.Track.DisplayTitle}”：{e.Message}", $"Cannot play “{entry.Track.DisplayTitle}”: {e.Message}"));
        // Only decoder trouble is about this one file. A device problem would fail for every track, so stop there.
        if (e is not DecoderException and not IOException and not HttpRequestException) return;
        if (Engine.State != PlaybackState.Stopped) return;
        QueueEntry? next;
        lock (_lock)
        {
            if (++_failures >= Math.Min(10, _order.Count)) return;
            next = Neighbour(1, _repeat == RepeatMode.All);
        }
        if (next != null) Start(next);
    }

    // ---- extras --------------------------------------------------------------------------------

    public async Task<byte[]?> CoverAsync(Track t, CancellationToken cancel = default)
    {
        try
        {
            if (ArchiveUri.IsArchive(t.Uri))
            {
                var (arc, entry) = ArchiveUri.Parse(t.Uri);
                return await Task.Run(() => ArchiveReader.FindBeside(arc, entry, ["cover.jpg", "folder.jpg", "front.jpg", "cover.png", "Cover.jpg", "Folder.jpg"]), cancel);
            }
            return SourceOf(t) is { } s ? await s.CoverAsync(SourceUri.Parse(t.Uri).Path, cancel)
                : t.IsNetwork ? null : await Task.Run(() => TagService.ReadCover(t.Uri), cancel);
        }
        catch (Exception e) when (e is IOException or HttpRequestException or OperationCanceledException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>What the listener edited comes first, then a lyric file beside the song, then lyrics inside its tags.</summary>
    public async Task<LyricDocument> LyricsAsync(Track t, CancellationToken cancel = default)
    {
        try
        {
            string? text;
            if (t.Id > 0 && Library.OwnLyrics(t.Id) is { } own) return LyricParser.Parse(own);
            if (ArchiveUri.IsArchive(t.Uri))
            {
                var (arc, entry) = ArchiveUri.Parse(t.Uri);
                var baseName = Path.GetFileNameWithoutExtension(entry);
                var names = new[] { baseName, t.Title }.Where(n => !string.IsNullOrEmpty(n) && !n.Contains('/')).Distinct()
                    .SelectMany(n => new[] { ".ttml", ".spl", ".lrc", ".srt", ".txt" }.Select(e => n + e));
                var bytes = await Task.Run(() => ArchiveReader.FindBeside(arc, entry, names), cancel);
                text = bytes is null ? null : TextFile.Decode(bytes);
            }
            else if (SourceOf(t) is { } s) text = await s.LyricsAsync(SourceUri.Parse(t.Uri).Path, cancel);
            else if (t.IsNetwork) return LyricDocument.Empty;
            else text = await Task.Run(() => LocalLyrics(t), cancel);
            return text is null ? LyricDocument.Empty : LyricParser.Parse(text);
        }
        catch (Exception e) when (e is IOException or HttpRequestException or OperationCanceledException or UnauthorizedAccessException)
        {
            return LyricDocument.Empty;
        }
    }

    private static string? LocalLyrics(Track t)
    {
        foreach (var ext in new[] { ".ttml", ".spl", ".lrc", ".srt", ".txt" })
        {
            var beside = Path.ChangeExtension(t.Uri, ext);
            if (!t.IsCue && File.Exists(beside)) return TextFile.Read(beside);
            // Tracks cut from one file look for "Title.lrc" or "Artist - Title.lrc" instead.
            var folder = Path.GetDirectoryName(t.Uri)!;
            foreach (var name in new[] { t.Title, $"{t.Artist} - {t.Title}" })
            {
                if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
                var candidate = Path.Combine(folder, name + ext);
                if (File.Exists(candidate)) return TextFile.Read(candidate);
            }
        }
        return t.IsCue ? null : TagService.ReadLyrics(t.Uri);
    }

    public void Dispose()
    {
        KeepPlace();
        RecordListening();
        lock (_lock) { _sleepTimer?.Dispose(); _sleepTimer = null; }
        _reading.Cancel();
        _orders.Writer.TryComplete();
        _worker.Wait(TimeSpan.FromSeconds(5));
        Engine.Dispose();
        SetSources([]);
    }
}
