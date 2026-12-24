using OldPlayer.Core.Audio;

namespace OldPlayer.Core.Library;

/// <summary>Null fields are left as they are.</summary>
public sealed record TagEdit
{
    public string? Title { get; init; }
    public string? Artist { get; init; }
    public string? Album { get; init; }
    public string? AlbumArtist { get; init; }
    public string? Genre { get; init; }
    public string? Composer { get; init; }
    public int? Year { get; init; }
    public int? TrackNo { get; init; }
    public int? DiscNo { get; init; }
    public string? Lyrics { get; init; }
    /// <summary>Empty array removes the cover.</summary>
    public byte[]? Cover { get; init; }
}

public static class TagService
{
    /// <summary>Tags from TagLib, stream facts from FFmpeg when TagLib does not know the format.</summary>
    public static Track Read(string path)
    {
        var info = new FileInfo(path);
        var track = new Track
        {
            Uri = path, Title = Path.GetFileNameWithoutExtension(path), Size = info.Length,
            ModifiedAt = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
        };
        var haveAudio = false;
        try
        {
            using var file = TagLib.File.Create(path, TagLib.ReadStyle.Average);
            var tag = file.Tag;
            var audio = file.Properties;
            var codec = audio.Codecs.OfType<TagLib.IAudioCodec>().FirstOrDefault();
            haveAudio = audio.Duration > TimeSpan.Zero && audio.AudioSampleRate > 0;
            track = track with
            {
                Title = Clean(tag.Title) is { Length: > 0 } title ? title : track.Title,
                Artist = Join(tag.Performers), Album = Clean(tag.Album), AlbumArtist = Join(tag.AlbumArtists),
                Genre = Join(tag.Genres), Composer = Join(tag.Composers), Year = (int)tag.Year,
                TrackNo = (int)tag.Track, DiscNo = (int)tag.Disc,
                DurationMs = (long)audio.Duration.TotalMilliseconds, SampleRate = audio.AudioSampleRate,
                BitDepth = audio.BitsPerSample, Channels = audio.AudioChannels, BitRate = audio.AudioBitrate,
                Codec = CodecName(path, codec?.Description),
                TrackGain = Known(tag.ReplayGainTrackGain), TrackPeak = Known(tag.ReplayGainTrackPeak),
                AlbumGain = Known(tag.ReplayGainAlbumGain), AlbumPeak = Known(tag.ReplayGainAlbumPeak),
            };
        }
        catch (Exception e) when (e is TagLib.UnsupportedFormatException or TagLib.CorruptFileException
                                      or ArgumentException or IndexOutOfRangeException or OverflowException or NullReferenceException)
        {
            // TagLib does not know this container or the tag is broken; the audio may still be fine.
        }
        if (haveAudio) return track;

        using var decoder = new FFmpegDecoder(path);
        var d = decoder.Info;
        return track with
        {
            DurationMs = (long)d.Duration.TotalMilliseconds, SampleRate = d.SampleRate, BitDepth = d.BitDepth,
            Channels = d.Channels, BitRate = (int)(d.BitRate / 1000), Codec = d.Codec.ToUpperInvariant(),
        };
    }

    private static double? Known(double v) => double.IsNaN(v) ? null : v;
    /// <summary>Text the file stored in the wrong encoding is beyond repair here; an empty field lets better ones step in.</summary>
    private static string Clean(string? s) => s is null || s.Contains('\uFFFD') ? "" : s.Trim('\0', ' ', '\r', '\n');
    private static string Join(string[]? values) =>
        values is null ? "" : string.Join(" / ", values.Select(Clean).Where(v => v.Length > 0).Distinct());

    private static string CodecName(string path, string? description)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        if (ext is "M4A" or "MP4" or "M4B")
            return description?.Contains("alac", StringComparison.OrdinalIgnoreCase) == true
                   || description?.Contains("lossless", StringComparison.OrdinalIgnoreCase) == true ? "ALAC" : "AAC";
        return ext;
    }

    public static byte[]? ReadCover(string path)
    {
        try
        {
            using var file = TagLib.File.Create(path, TagLib.ReadStyle.None);
            var pictures = file.Tag.Pictures;
            var best = pictures.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? pictures.FirstOrDefault();
            if (best?.Data?.Data is { Length: > 0 } data) return data;
        }
        catch (Exception) { /* fall through to a folder image */ }

        var folder = Path.GetDirectoryName(path);
        if (folder is null || !Directory.Exists(folder)) return null;
        foreach (var name in new[] { "cover", "folder", "front", "album", Path.GetFileNameWithoutExtension(path) })
            foreach (var ext in new[] { ".jpg", ".png", ".jpeg", ".webp", ".bmp" })
            {
                var candidate = Path.Combine(folder, name + ext);
                if (File.Exists(candidate)) return File.ReadAllBytes(candidate);
            }
        return null;
    }

    public static string? ReadLyrics(string path)
    {
        try
        {
            using var file = TagLib.File.Create(path, TagLib.ReadStyle.None);
            return Clean(file.Tag.Lyrics) is { Length: > 0 } lyrics ? lyrics : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// Edits a copy next to the original, checks that the copy still opens with the same audio length, then swaps
    /// it in. The original is untouched if anything fails.
    /// </summary>
    public static void Write(string path, TagEdit edit)
    {
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}{Path.GetExtension(path)}");
        try
        {
            File.Copy(path, temp);
            File.SetAttributes(temp, FileAttributes.Normal);
            TimeSpan before;
            using (var d = new FFmpegDecoder(path)) before = d.Info.Duration;

            using (var file = TagLib.File.Create(temp))
            {
                Apply(file.Tag, edit);
                file.Save();
            }

            using (var d = new FFmpegDecoder(temp))
            {
                if (Math.Abs((d.Info.Duration - before).TotalSeconds) > 0.5 || d.Read(new float[4096 * d.OutputChannels]) == 0)
                    throw new InvalidDataException("写入标签后音频校验未通过，已保留原文件");
            }
            File.Replace(temp, path, null);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static void Apply(TagLib.Tag tag, TagEdit e)
    {
        if (e.Title != null) tag.Title = e.Title;
        if (e.Artist != null) tag.Performers = Split(e.Artist);
        if (e.Album != null) tag.Album = e.Album;
        if (e.AlbumArtist != null) tag.AlbumArtists = Split(e.AlbumArtist);
        if (e.Genre != null) tag.Genres = Split(e.Genre);
        if (e.Composer != null) tag.Composers = Split(e.Composer);
        if (e.Year is { } year) tag.Year = (uint)Math.Max(0, year);
        if (e.TrackNo is { } no) tag.Track = (uint)Math.Max(0, no);
        if (e.DiscNo is { } disc) tag.Disc = (uint)Math.Max(0, disc);
        if (e.Lyrics != null) tag.Lyrics = e.Lyrics;
        if (e.Cover != null)
            tag.Pictures = e.Cover.Length == 0 ? []
                : [new TagLib.Picture(new TagLib.ByteVector(e.Cover)) { Type = TagLib.PictureType.FrontCover }];
    }

    private static string[] Split(string s) =>
        s.Split(" / ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public sealed record RenameStep(string From, string To, string? Problem);

/// <summary>Renames files from their tags. Plan first, show it, then apply; Apply returns what is needed to undo.</summary>
public static class BatchRename
{
    public static IReadOnlyList<RenameStep> Plan(IEnumerable<Track> tracks, string pattern)
    {
        var steps = new List<RenameStep>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tracks.Where(t => !t.IsNetwork && !t.IsCue))
        {
            var name = Sanitize(pattern
                .Replace("{track}", t.TrackNo > 0 ? t.TrackNo.ToString("00") : "00")
                .Replace("{disc}", Math.Max(1, t.DiscNo).ToString())
                .Replace("{title}", t.DisplayTitle).Replace("{artist}", t.DisplayArtist)
                .Replace("{album}", t.DisplayAlbum).Replace("{year}", t.Year > 0 ? t.Year.ToString() : ""));
            var to = Path.Combine(Path.GetDirectoryName(t.Uri)!, name + Path.GetExtension(t.Uri));
            if (to == t.Uri) continue;
            var problem = name.Length == 0 ? "文件名为空"
                : !taken.Add(to) ? "与另一首重名"
                : File.Exists(to) && !string.Equals(to, t.Uri, StringComparison.OrdinalIgnoreCase) ? "目标已存在"
                : null;
            steps.Add(new RenameStep(t.Uri, to, problem));
        }
        return steps;
    }

    public static List<RenameStep> Apply(IEnumerable<RenameStep> steps)
    {
        var undo = new List<RenameStep>();
        foreach (var s in steps.Where(s => s.Problem is null))
        {
            File.Move(s.From, s.To, false);
            undo.Insert(0, new RenameStep(s.To, s.From, null));
            // Keep a lyric file with the same name attached to its song.
            var lrc = Path.ChangeExtension(s.From, ".lrc");
            var target = Path.ChangeExtension(s.To, ".lrc");
            if (File.Exists(lrc) && !File.Exists(target))
            {
                File.Move(lrc, target);
                undo.Insert(0, new RenameStep(target, lrc, null));
            }
        }
        return undo;
    }

    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim().TrimEnd('.');
        return name.Length > 180 ? name[..180].TrimEnd() : name;
    }
}
