namespace OldPlayer.Core.Library;

/// <summary>Watches music folders for added, changed, renamed or deleted audio/CUE files and triggers one debounced rescan.</summary>
public sealed class FolderWatcher : IDisposable
{
    private readonly Action _onChanged;
    private readonly TimeSpan _debounce;
    private readonly Timer _timer;
    private readonly Lock _lock = new();
    private readonly List<FileSystemWatcher> _watchers = [];
    private bool _disposed;

    public FolderWatcher(Action onChanged, TimeSpan? debounce = null)
    {
        _onChanged = onChanged;
        _debounce = debounce ?? TimeSpan.FromSeconds(2);
        _timer = new Timer(_ => Fire(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public void Watch(IEnumerable<string> folders)
    {
        lock (_lock)
        {
            ClearWatchers();
            if (_disposed) return;
            foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(folder)) continue;
                try
                {
                    var w = new FileSystemWatcher(folder)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    };
                    w.Created += (_, e) => OnPath(e.FullPath, isDeleteOrRename: false);
                    w.Changed += (_, e) => OnPath(e.FullPath, isDeleteOrRename: false);
                    w.Deleted += (_, e) => OnPath(e.FullPath, isDeleteOrRename: true);
                    w.Renamed += (_, e) =>
                    {
                        if (IsRelevant(e.OldFullPath, isDeleteOrRename: true) || IsRelevant(e.FullPath, isDeleteOrRename: false))
                            Schedule();
                    };
                    w.Error += (_, _) => Schedule();
                    w.EnableRaisingEvents = true;
                    _watchers.Add(w);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
            }
        }
    }

    private void OnPath(string path, bool isDeleteOrRename)
    {
        if (IsRelevant(path, isDeleteOrRename)) Schedule();
    }

    private static bool IsRelevant(string path, bool isDeleteOrRename)
    {
        if (AudioFiles.IsAudio(path) || path.EndsWith(".cue", StringComparison.OrdinalIgnoreCase)) return true;
        if (isDeleteOrRename && Path.GetExtension(path).Length == 0) return true; // deleted/moved folder
        return Directory.Exists(path);
    }

    private void Schedule()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _timer.Change(_debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private void Fire()
    {
        lock (_lock) if (_disposed) return;
        _onChanged();
    }

    private void ClearWatchers()
    {
        foreach (var w in _watchers)
        {
            try { w.EnableRaisingEvents = false; w.Dispose(); }
            catch (ObjectDisposedException) { }
        }
        _watchers.Clear();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _timer.Dispose();
            ClearWatchers();
        }
    }
}
