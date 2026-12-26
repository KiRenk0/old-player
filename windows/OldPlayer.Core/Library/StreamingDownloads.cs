namespace OldPlayer.Core.Library;

/// <summary>A folder where a streaming client keeps downloads, with what is in it.</summary>
public sealed record DownloadFolder(StreamingApp App, string Path, int Playable, int Locked);

/// <param name="Locked">Extensions of downloads that only the client itself can play.</param>
/// <param name="Folders">Folder names that give the client away wherever they are in a path, in lower case.</param>
public sealed record StreamingApp(string Id, string Zh, string En, string[] Locked, string[] Folders)
{
    public string Name => Tr(Zh, En);
}

/// <summary>
/// Knows the downloads of streaming clients. Ordinary audio among them is played like any other file. Protected files
/// are only recognised, so the user learns why they are missing; nothing here decrypts them.
/// Kept in step with StreamingDownloads.kt and .swift through shared/testdata/streaming.json.
/// </summary>
public static class StreamingDownloads
{
    public static readonly IReadOnlyList<StreamingApp> Apps =
    [
        new("qq", "QQ音乐", "QQ Music", ["qmc0", "qmc2", "qmc3", "qmcflac", "qmcogg", "mflac", "mflac0", "mgg", "mgg0", "mgg1", "mggl"], ["qqmusic"]),
        new("netease", "网易云音乐", "NetEase Cloud Music", ["ncm"], ["cloudmusic", "netease"]),
        new("kugou", "酷狗音乐", "KuGou", ["kgm", "kgma", "vpr", "kgg"], ["kugou", "kugoumusic", "kgmusic"]),
        new("kuwo", "酷我音乐", "Kuwo", ["kwm"], ["kuwo", "kuwomusic", "kwdownload"]),
        new("youtube", "YouTube Music", "YouTube Music", ["exo"], ["youtube music", "youtube and youtube music", "youtube 和 youtube music"]),
        new("apple", "Apple Music / iTunes", "Apple Music / iTunes", ["m4p"], ["itunes", "apple music"]),
    ];

    /// <summary>The client whose protected format this is, null for anything else.</summary>
    public static StreamingApp? LockedBy(string name)
    {
        var dot = name.LastIndexOf('.');
        if (dot < 0) return null;
        var extension = name[(dot + 1)..].ToLowerInvariant();
        return Apps.FirstOrDefault(a => a.Locked.Contains(extension));
    }

    /// <summary>The client whose folder this file is in, judged by the names of the folders.</summary>
    public static StreamingApp? PlaceOf(string path)
    {
        var parts = path.ToLowerInvariant().Split('/', '\\');
        return Apps.FirstOrDefault(a => parts.SkipLast(1).Any(a.Folders.Contains));
    }

    /// <summary>"3 from QQ Music, 1 from KuGou"</summary>
    public static string Describe(IReadOnlyDictionary<string, int> locked) => string.Join(Tr("、", ", "),
        Apps.Where(a => locked.GetValueOrDefault(a.Id) > 0).Select(a => Tr($"{a.Zh} {locked[a.Id]} 个", $"{locked[a.Id]} from {a.En}")));

    // Places the clients are known or believed to use. They change between versions and the user can move them, so a
    // place only counts once songs were found in it.
    private static readonly (string App, string Path)[] InMusic =
    [
        ("qq", "QQMusic"), ("qq", "VipSongsDownload"), ("netease", "CloudMusic"), ("kugou", "KuGou"), ("kugou", "KugouMusic"),
        ("kuwo", "KwDownload"), ("kuwo", "KuwoMusic"), ("apple", "iTunes"), ("apple", "Apple Music"),
    ];
    private static readonly (string App, string Path)[] InRoot =
        [("qq", "QQMusic"), ("qq", "QQMusicDownload"), ("netease", "CloudMusic"), ("kugou", "KuGou"), ("kugou", "KugouMusic"), ("kuwo", "KwDownload"), ("kuwo", "KuwoMusic")];

    public static IEnumerable<(StreamingApp App, string Path)> Candidates()
    {
        static StreamingApp App(string id) => Apps.First(a => a.Id == id);
        var music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        if (music.Length > 0) foreach (var (id, path) in InMusic) yield return (App(id), Path.Combine(music, path));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 0) yield return (App("youtube"), Path.Combine(home, "Downloads", "Takeout"));
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            foreach (var (id, path) in InRoot) yield return (App(id), Path.Combine(drive.Name, path));
    }

    /// <summary>The candidates that hold songs. Only reads names, but may take a while on a slow drive.</summary>
    public static List<DownloadFolder> Find(IEnumerable<(StreamingApp App, string Path)> candidates, CancellationToken cancel)
    {
        var found = new List<DownloadFolder>();
        foreach (var (app, folder) in candidates.DistinctBy(c => c.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(folder)) continue;
            // The client itself may be installed under the same name, and brings sound effects that are no songs.
            if (Directory.EnumerateFiles(folder, "*.exe").Any()) continue;
            var (playable, locked) = (0, 0);
            foreach (var path in Directory.EnumerateFiles(folder, "*", LibraryScanner.Walk))
            {
                cancel.ThrowIfCancellationRequested();
                if (AudioFiles.IsAudio(path)) playable++;
                else if (LockedBy(path) != null) locked++;
            }
            if (playable + locked > 0) found.Add(new DownloadFolder(app, folder, playable, locked));
        }
        return found;
    }

    /// <summary>True when one of the folders is this one or contains it.</summary>
    public static bool Covers(IEnumerable<string> folders, string path) => folders.Any(f => LibraryScanner.IsUnder(Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar, f));
}
