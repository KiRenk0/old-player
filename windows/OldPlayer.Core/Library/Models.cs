using OldPlayer.Core.Audio;

namespace OldPlayer.Core.Library;

/// <summary>
/// A row in the library. <c>Uri</c> is a plain path for local files or <c>src://{sourceId}/{path}</c> for network ones.
/// CUE tracks share their file's Uri and differ by <c>CueStartMs</c>.
/// </summary>
public sealed record Track
{
    public long Id { get; init; }
    public required string Uri { get; init; }
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    public string AlbumArtist { get; init; } = "";
    public string Genre { get; init; } = "";
    public string Composer { get; init; } = "";
    public int Year { get; init; }
    public int TrackNo { get; init; }
    public int DiscNo { get; init; }
    public long DurationMs { get; init; }
    public string Codec { get; init; } = "";
    public int SampleRate { get; init; }
    public int BitDepth { get; init; }
    public int Channels { get; init; }
    public int BitRate { get; init; } // kbps
    public long CueStartMs { get; init; }
    public long? CueEndMs { get; init; }
    public double? TrackGain { get; init; }
    public double? TrackPeak { get; init; }
    public double? AlbumGain { get; init; }
    public double? AlbumPeak { get; init; }
    public long Size { get; init; }
    public long ModifiedAt { get; init; }
    public long AddedAt { get; init; }
    public int PlayCount { get; init; }
    public long? LastPlayedAt { get; init; }
    public int Rating { get; init; }
    public int LyricOffsetMs { get; init; }
    public long? FirstPlayedAt { get; init; }
    /// <summary>Times it was passed over soon after it began.</summary>
    public int SkipCount { get; init; }
    /// <summary>Where to go on, for songs that remember their place.</summary>
    public long ResumeMs { get; init; }
    public TagSet Tags { get; init; } = TagSet.Empty;

    /// <summary>Lists hand this to screen readers.</summary>
    public override string ToString() => $"{DisplayTitle}, {DisplayArtist}, {DurationText}";

    public bool IsNetwork => Uri.StartsWith("src://", StringComparison.Ordinal);
    public bool IsCue => CueStartMs > 0 || CueEndMs != null;
    public TimeSpan Duration => TimeSpan.FromMilliseconds(DurationMs);
    public string DisplayTitle => Title.Length > 0 ? Title : Path.GetFileNameWithoutExtension(Uri);
    public string DisplayArtist => Artist.Length > 0 ? Artist : Tr("未知艺术家", "Unknown artist");
    public string DisplayAlbum => Album.Length > 0 ? Album : Tr("未知专辑", "Unknown album");
    public string GroupArtist => AlbumArtist.Length > 0 ? AlbumArtist : DisplayArtist;
    /// <summary>Without an album artist, songs of one album in one folder belong together even when the singers differ.</summary>
    public string AlbumKey => $"{(AlbumArtist.Length > 0 || Album.Length == 0 ? AlbumArtist : Uri[..(Uri.LastIndexOfAny(['/', '\\']) + 1)])}\u001f{DisplayAlbum}";
    public string DurationText => Format(Duration);
    public ReplayGain Gain => new(TrackGain, TrackPeak, AlbumGain, AlbumPeak);

    public static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
}

public sealed record Album(string Key, string Title, string Artist, int Year, IReadOnlyList<Track> Tracks)
{
    public Track Cover => Tracks[0];
}

public sealed record Playlist(long Id, string Name, int Count, long? FolderId = null);

public sealed record SmartPlaylist(long Id, string Name, string RulesJson, long CreatedAt, long? FolderId = null);

public sealed record PlaylistFolder(long Id, string Name);

public sealed record Bookmark(long Id, long TrackId, long PositionMs, string Name, long CreatedAt);

/// <summary>A queue that was set aside, to be taken up again where it was left.</summary>
public sealed record SavedQueue(long Id, string Name, IReadOnlyList<long> TrackIds, int Index, long PositionMs, long UpdatedAt);

public sealed record HistoryRow(long TrackId, long PlayedAt, long ListenedMs);

public sealed record PlayStat(string Label, int Plays, long ListenedMs);

public static class AudioFiles
{
    public static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".mp2", ".mp1", ".aac", ".m4a", ".m4b", ".mp4", ".alac", ".flac", ".wav", ".w64", ".rf64", ".aif",
        ".aiff", ".aifc", ".au", ".snd", ".caf", ".ogg", ".oga", ".opus", ".spx", ".wma", ".asf", ".ape", ".wv", ".tta",
        ".tak", ".mpc", ".mp+", ".mpp", ".dsf", ".dff", ".dts", ".dtshd", ".ac3", ".eac3", ".ec3", ".thd", ".mlp",
        ".amr", ".awb", ".3gp", ".ra", ".rm", ".mka", ".webm", ".shn", ".voc", ".gsm", ".at3", ".oma", ".aa3",
        // Tracker music, played by libopenmpt.
        ".mod", ".xm", ".it", ".s3m", ".mptm", ".stm", ".mtm", ".med", ".okt", ".mo3",
        ".umx", ".ult", ".far", ".mdl", ".dbm", ".amf", ".ptm", ".psm", ".669",
    };

    public static bool IsAudio(string path) => Extensions.Contains(Path.GetExtension(path));
}
