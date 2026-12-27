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
    /// <summary>Any other tag by its name in capitals. Several values are joined with " / "; empty ones remove the tag.</summary>
    public IReadOnlyDictionary<string, string>? Fields { get; init; }

    /// <summary>Sorts names and values into the properties above.</summary>
    public static TagEdit From(IReadOnlyDictionary<string, string> tags)
    {
        string? Text(string name) => tags.GetValueOrDefault(name);
        int? Number(string name) => Text(name) is { } v ? (int)Math.Clamp(TitleFormat.Int(v), 0, 99999) : null;
        var own = new HashSet<string> { TagFields.Title, TagFields.Artist, TagFields.Album, TagFields.AlbumArtist, TagFields.Genre, TagFields.Composer, TagFields.TrackNo, TagFields.DiscNo, "LYRICS" };
        return new TagEdit
        {
            Title = Text(TagFields.Title), Artist = Text(TagFields.Artist), Album = Text(TagFields.Album), AlbumArtist = Text(TagFields.AlbumArtist), Genre = Text(TagFields.Genre),
            Composer = Text(TagFields.Composer), TrackNo = Number(TagFields.TrackNo), DiscNo = Number(TagFields.DiscNo), Lyrics = Text("LYRICS"),
            Year = Text(TagFields.Date) is { } date ? (int)TitleFormat.Int(date.Length > 4 ? date[..4] : date) : null,
            Fields = tags.Where(t => !own.Contains(t.Key)).ToDictionary(),
        };
    }

    public static Dictionary<string, string> GainTags(ReplayGain gain)
    {
        var all = new Dictionary<string, string>();
        void Put(string name, double? v, string form, string unit) { if (v is { } n) all[name] = n.ToString(form, System.Globalization.CultureInfo.InvariantCulture) + unit; }
        Put("REPLAYGAIN_TRACK_GAIN", gain.TrackDb, "0.00", " dB");
        Put("REPLAYGAIN_TRACK_PEAK", gain.TrackPeak, "0.000000", "");
        Put("REPLAYGAIN_ALBUM_GAIN", gain.AlbumDb, "0.00", " dB");
        Put("REPLAYGAIN_ALBUM_PEAK", gain.AlbumPeak, "0.000000", "");
        return all;
    }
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
        return Fill(track, new TagLib.File.LocalFileAbstraction(path), () => new FFmpegDecoder(path));
    }

    /// <summary>Completes <paramref name="track"/> from any kind of file, local or on a server.</summary>
    internal static Track Fill(Track track, TagLib.File.IFileAbstraction source, Func<FFmpegDecoder> open)
    {
        var haveAudio = false;
        try
        {
            using var file = TagLib.File.Create(source, null, TagLib.ReadStyle.Average);
            var tag = file.Tag;
            var audio = file.Properties;
            var codec = audio.Codecs.OfType<TagLib.IAudioCodec>().FirstOrDefault();
            haveAudio = audio.Duration > TimeSpan.Zero && audio.AudioSampleRate > 0;
            track = track with
            {
                Title = Clean(tag.Title) is { Length: > 0 } title ? title : track.Title,
                Artist = Join(tag.Performers), Album = Clean(tag.Album) is { Length: > 0 } album ? album : track.Album, AlbumArtist = Join(tag.AlbumArtists),
                Genre = Join(tag.Genres), Composer = Join(tag.Composers), Year = (int)tag.Year,
                TrackNo = (int)tag.Track, DiscNo = (int)tag.Disc,
                DurationMs = (long)audio.Duration.TotalMilliseconds, SampleRate = audio.AudioSampleRate,
                BitDepth = audio.BitsPerSample, Channels = audio.AudioChannels, BitRate = audio.AudioBitrate,
                Codec = CodecName(source.Name, codec?.Description),
                TrackGain = Known(tag.ReplayGainTrackGain), TrackPeak = Known(tag.ReplayGainTrackPeak),
                AlbumGain = Known(tag.ReplayGainAlbumGain), AlbumPeak = Known(tag.ReplayGainAlbumPeak),
                Tags = ExtraTags.Read(file),
            };
        }
        catch (Exception e) when (e is TagLib.UnsupportedFormatException or TagLib.CorruptFileException
                                      or ArgumentException or IndexOutOfRangeException or OverflowException or NullReferenceException)
        {
            // TagLib does not know this container or the tag is broken; the audio may still be fine.
        }
        if (haveAudio) return track;

        using var decoder = open();
        var d = decoder.Info;
        var tags = decoder.ReadTags();
        string Text(string key, string old) => old.Length > 0 ? old : Clean(tags.GetValueOrDefault(key));
        int Number(string key, int old) => old > 0 ? old
            : int.TryParse(new string([.. (tags.GetValueOrDefault(key) ?? "").TrimStart().TakeWhile(char.IsAsciiDigit)]), out var n) ? n : 0;
        double? Gain(string key, double? old) => old ?? (double.TryParse((tags.GetValueOrDefault(key) ?? "").Split(' ')[0],
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null);
        return track with
        {
            Title = Clean(tags.GetValueOrDefault("title")) is { Length: > 0 } name ? name : track.Title,
            Album = Clean(tags.GetValueOrDefault("album")) is { Length: > 0 } album2 ? album2 : track.Album,
            Artist = Text("artist", track.Artist), AlbumArtist = Text("album_artist", track.AlbumArtist), Genre = Text("genre", track.Genre),
            Composer = Text("composer", track.Composer), Year = Number("date", track.Year), TrackNo = Number("track", track.TrackNo), DiscNo = Number("disc", track.DiscNo),
            TrackGain = Gain("replaygain_track_gain", track.TrackGain), TrackPeak = Gain("replaygain_track_peak", track.TrackPeak),
            AlbumGain = Gain("replaygain_album_gain", track.AlbumGain), AlbumPeak = Gain("replaygain_album_peak", track.AlbumPeak),
            DurationMs = (long)d.Duration.TotalMilliseconds, SampleRate = d.SampleRate, BitDepth = d.BitDepth,
            Channels = d.Channels, BitRate = (int)(d.BitRate / 1000), Codec = d.Codec.ToUpperInvariant(),
            Tags = track.Tags.Count > 0 ? track.Tags : TagSet.From(tags),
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
        if (CoverIn(new TagLib.File.LocalFileAbstraction(path)) is { } inside) return inside;
        if (WithDecoder(path, d => d.ReadPicture()) is { } picture) return picture;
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

    internal static byte[]? CoverIn(TagLib.File.IFileAbstraction source)
    {
        try
        {
            using var file = TagLib.File.Create(source, null, TagLib.ReadStyle.None);
            var pictures = file.Tag.Pictures;
            var best = pictures.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? pictures.FirstOrDefault();
            return best?.Data?.Data is { Length: > 0 } data ? data : null;
        }
        catch (Exception) { return null; }
    }

    public static string? ReadLyrics(string path) => LyricsIn(new TagLib.File.LocalFileAbstraction(path))
        ?? WithDecoder(path, d => d.ReadTags().FirstOrDefault(t => t.Key.StartsWith("lyrics", StringComparison.OrdinalIgnoreCase)).Value);

    /// <summary>Second opinion, only for files TagLib gives up on: opening a decoder is slower.</summary>
    private static T? WithDecoder<T>(string path, Func<FFmpegDecoder, T?> read) where T : class
    {
        try { using (TagLib.File.Create(path, TagLib.ReadStyle.None)) return null; }
        catch (Exception) { /* so ask FFmpeg */ }
        try { using var d = new FFmpegDecoder(path); return read(d); }
        catch (Exception) { return null; }
    }

    internal static string? LyricsIn(TagLib.File.IFileAbstraction source)
    {
        try
        {
            using var file = TagLib.File.Create(source, null, TagLib.ReadStyle.None);
            return Clean(file.Tag.Lyrics) is { Length: > 0 } lyrics ? lyrics : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// Edits a copy next to the original, compares every decoded sample, then swaps
    /// it in. The original is untouched if anything fails.
    /// </summary>
    public static void Write(string path, TagEdit edit, Track? expected = null)
    {
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}{Path.GetExtension(path)}");
        try
        {
            using var original = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var stamp = FileStamp.Read(original.SafeFileHandle);
            if (expected != null && (expected.Size > 0 && expected.Size != original.Length || expected.ModifiedAt > 0 &&
                expected.ModifiedAt != new DateTimeOffset(File.GetLastWriteTimeUtc(original.SafeFileHandle)).ToUnixTimeMilliseconds()))
                throw new IOException(Tr("预览后文件有变动，请刷新后重试", "The file has changed since the preview. Refresh and try again."));
            File.Copy(path, temp);
            File.SetAttributes(temp, FileAttributes.Normal);

            TagLib.File file;
            try
            {
                try { file = TagLib.File.Create(temp); }
                catch (Exception e) when (e is not IOException && BlankStrayHandler(temp)) { file = TagLib.File.Create(temp); }
            }
            catch (Exception e) when (e is not IOException) { throw new NotSupportedException(Tr("这个文件里的标签结构不规范，无法安全改写", "The tags in this file are malformed and cannot be rewritten safely"), e); }
            using (file)
            {
                Apply(file, edit);
                file.Save();
            }

            // A bad edit can leave the first packet and the reported duration intact while cutting off the end.
            using (var before = new FFmpegDecoder(path, strict: true))
            using (var after = new FFmpegDecoder(temp, strict: true))
            using (var a = new CheckedPcm(before))
            using (var b = new CheckedPcm(after))
            {
                static InvalidDataException Failed() => new(Tr("写入标签后音频校验未通过，已保留原文件", "Audio verification failed after the tag edit. Original kept."));
                if (before.Info.Codec != after.Info.Codec || before.OutputChannels != after.OutputChannels || before.OutputRate != after.OutputRate || before.Info.BitDepth != after.Info.BitDepth) throw Failed();
                var left = new float[8192 * a.Channels];
                var right = new float[left.Length];
                while (true)
                {
                    var n = a.Read(left);
                    if (b.Read(right) != n || !left.AsSpan(0, n * a.Channels).SequenceEqual(right.AsSpan(0, n * b.Channels))) throw Failed();
                    if (n == 0) break;
                }
                a.EnsureValid();
                b.EnsureValid();
            }
            stamp.RequireUnchanged(path);
            File.Replace(temp, path, null);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    /// <summary>Tags for a file that was just made and that nobody has yet. No copy is needed for those.</summary>
    internal static void WriteNew(string path, TagEdit edit)
    {
        using var file = TagLib.File.Create(path);
        Apply(file, edit);
        file.Save();
    }

    /// <summary>Everything a file says, long values included, for handing it on to another file.</summary>
    internal static SortedDictionary<string, string> ReadAll(Track track)
    {
        var tags = TagFields.Of(track);
        if (track.IsNetwork || track.IsCue) return tags;
        try
        {
            using var file = TagLib.File.Create(track.Uri, TagLib.ReadStyle.None);
            foreach (var (name, value) in ExtraTags.Read(file, true).Items) tags[name] = value;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { /* what the library knows has to do */ }
        return tags;
    }

    /// <summary>
    /// Some music shops leave an empty "hdlr" box among the iTunes tags, which TagLib cannot pass. Renames it to
    /// "free", which has the same size and means nothing.
    /// </summary>
    private static bool BlankStrayHandler(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
        var head = new byte[8];
        var changed = false;
        (long Start, long End) Find(long from, long to, string name)
        {
            while (from + 8 <= to)
            {
                f.Position = from;
                f.ReadExactly(head);
                long size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head);
                if (size < 8 || from + size > to) break; // also ends at boxes over 4 GB, which only audio data can be
                if (System.Text.Encoding.Latin1.GetString(head, 4, 4) == name)
                {
                    if (name != "hdlr") return (from + 8, from + size);
                    f.Position = from + 4;
                    f.Write("free"u8);
                    changed = true;
                }
                from += size;
            }
            return (0, 0);
        }
        var box = (Start: 0L, End: f.Length);
        foreach (var name in new[] { "moov", "udta", "meta", "ilst" })
        {
            box = Find(box.Start, box.End, name);
            if (box.End == 0) return false;
            if (name == "meta") box.Start += 4; // version and flags
        }
        Find(box.Start, box.End, "hdlr");
        return changed;
    }

    internal static void Apply(TagLib.File file, TagEdit e)
    {
        var tag = file.Tag;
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
        foreach (var (name, value) in e.Fields ?? new Dictionary<string, string>())
        {
            uint Count() => (uint)Math.Clamp(TitleFormat.Int(value), 0, 9999);
            double Level() => double.TryParse(value.Split(' ')[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : double.NaN;
            switch (name)
            {
                case "TOTALTRACKS": tag.TrackCount = Count(); break;
                case "TOTALDISCS": tag.DiscCount = Count(); break;
                case "REPLAYGAIN_TRACK_GAIN": tag.ReplayGainTrackGain = Level(); break;
                case "REPLAYGAIN_TRACK_PEAK": tag.ReplayGainTrackPeak = Level(); break;
                case "REPLAYGAIN_ALBUM_GAIN": tag.ReplayGainAlbumGain = Level(); break;
                case "REPLAYGAIN_ALBUM_PEAK": tag.ReplayGainAlbumPeak = Level(); break;
                default: ExtraTags.Write(file, name, Split(value)); break;
            }
        }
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
        var format = TitleFormat.IsPattern(pattern) ? TitleFormat.Parse(pattern) : null;
        foreach (var t in tracks.Where(t => !t.IsNetwork && !t.IsCue))
        {
            // A song without a number loses the number and what separates it from the rest.
            var name = Sanitize(format != null ? format.Apply(t) : (t.TrackNo > 0 ? pattern.Replace("{track}", t.TrackNo.ToString("00")) : System.Text.RegularExpressions.Regex.Replace(pattern, @"\{track\}[\s._-]*", ""))
                .Replace("{disc}", Math.Max(1, t.DiscNo).ToString())
                .Replace("{title}", t.DisplayTitle).Replace("{artist}", t.DisplayArtist)
                .Replace("{album}", t.DisplayAlbum).Replace("{year}", t.Year > 0 ? t.Year.ToString() : ""));
            var to = Path.Combine(Path.GetDirectoryName(t.Uri)!, name + Path.GetExtension(t.Uri));
            if (to == t.Uri) continue;
            var problem = name.Length == 0 ? Tr("文件名为空", "The name is empty")
                : !taken.Add(to) ? Tr("与另一首重名", "Same name as another song")
                : File.Exists(to) && !string.Equals(to, t.Uri, StringComparison.OrdinalIgnoreCase) ? Tr("目标已存在", "The file already exists")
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

    internal static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim().TrimEnd('.');
        return name.Length > 180 ? name[..180].TrimEnd() : name;
    }
}
