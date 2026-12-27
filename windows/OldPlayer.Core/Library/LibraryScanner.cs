using System.Collections.Concurrent;
using OldPlayer.Core.Audio;

namespace OldPlayer.Core.Library;

public sealed record ScanProgress(int Done, int Total, string Current);
/// <param name="Locked">Protected downloads that were seen and left out, counted by the id of their streaming client.</param>
public sealed record ScanResult(int Added, int Removed, IReadOnlyList<(string Path, string Error)> Failed, IReadOnlyDictionary<string, int> Locked);

/// <summary>Reads music folders into the database. Never writes to them.</summary>
public sealed class LibraryScanner(LibraryDb db)
{
    internal static readonly EnumerationOptions Walk = new()
    {
        RecurseSubdirectories = true, IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.System | FileAttributes.Hidden,
    };

    /// <param name="rules">New files in its excluded folders are not read. Known ones stay, with their ratings.</param>
    public ScanResult Scan(IReadOnlyList<string> folders, IProgress<ScanProgress>? progress, CancellationToken cancel, LibraryRules? rules = null)
    {
        var known = db.Fingerprints();
        var reachable = folders.Where(Directory.Exists).ToList();
        var audio = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var archives = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cues = new List<string>();
        var locked = new Dictionary<string, HashSet<string>>(); // sets, because folders may lie inside each other
        foreach (var folder in reachable)
            foreach (var path in Directory.EnumerateFiles(folder, "*", Walk))
            {
                cancel.ThrowIfCancellationRequested();
                if (AudioFiles.IsAudio(path)) audio.Add(path);
                else if (ArchiveReader.IsArchiveFile(path)) archives.Add(path);
                else if (path.EndsWith(".cue", StringComparison.OrdinalIgnoreCase)) cues.Add(path);
                else if (StreamingDownloads.LockedBy(path) is { } app)
                {
                    if (!locked.TryGetValue(app.Id, out var paths)) locked[app.Id] = paths = new(StringComparer.OrdinalIgnoreCase);
                    paths.Add(path);
                }
            }

        var sheets = MapCues(cues, audio);
        var todo = audio.Where(p => known.TryGetValue(p, out var k) ? k != Fingerprint(p, sheets.GetValueOrDefault(p).Path) : rules?.Excludes(p) != true).ToList();

        var failed = new ConcurrentBag<(string, string)>();
        var batch = new List<Track>();
        var done = 0;
        Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancel }, path =>
        {
            try
            {
                var tracks = Load(path, sheets.TryGetValue(path, out var s) ? s : default);
                lock (batch)
                {
                    batch.AddRange(tracks);
                    if (batch.Count >= 200) { db.Upsert(batch); batch.Clear(); }
                }
            }
            catch (Exception e) when (e is not OperationCanceledException) { failed.Add((path, e.Message)); }
            progress?.Report(new ScanProgress(Interlocked.Increment(ref done), todo.Count, path));
        });
        db.Upsert(batch);

        // Scan playable tracks inside archives (.zip / .tar / .tar.gz / .tgz).
        var seenArcUris = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var arcAdded = 0;
        var arcBatch = new List<Track>();
        foreach (var arc in archives)
        {
            cancel.ThrowIfCancellationRequested();
            if (rules?.Excludes(arc) == true) continue;
            var arcInfo = new FileInfo(arc);
            var arcMod = new DateTimeOffset(arcInfo.LastWriteTimeUtc).ToUnixTimeMilliseconds();
            List<ArchiveEntry> entries;
            try { entries = ArchiveReader.ListAudio(arc); }
            catch (Exception e) when (e is IOException or InvalidDataException) { failed.Add((arc, e.Message)); continue; }
            foreach (var entry in entries)
            {
                var uri = ArchiveUri.Make(arc, entry.Path);
                seenArcUris.Add(uri);
                if (known.TryGetValue(uri, out var k) && k == (entry.Size, arcMod)) continue;
                try
                {
                    var name = Path.GetFileName(entry.Path);
                    var track = new Track
                    {
                        Uri = uri,
                        Title = Path.GetFileNameWithoutExtension(name),
                        Album = Path.GetFileNameWithoutExtension(arc),
                        Codec = Path.GetExtension(name).TrimStart('.').ToUpperInvariant(),
                        Size = entry.Size,
                        ModifiedAt = arcMod,
                    };
                    using var s = ArchiveReader.OpenSeekableStream(arc, entry.Path);
                    using var file = new ArchiveTagFile(name, s);
                    track = TagService.Fill(track, file, () => new FFmpegDecoder(file.ReadStream, name));
                    arcBatch.Add(track);
                    arcAdded++;
                    if (arcBatch.Count >= 100) { db.Upsert(arcBatch); arcBatch.Clear(); }
                }
                catch (Exception e) when (e is IOException or InvalidDataException or DecoderException) { failed.Add((uri, e.Message)); }
            }
        }
        db.Upsert(arcBatch);

        // Only forget files whose folder is actually reachable: an unplugged drive must not empty the library.
        // Folders the user removed from the list do go.
        var gone = known.Keys.Where(k => !k.StartsWith("src://", StringComparison.Ordinal) && !audio.Contains(k) && !seenArcUris.Contains(k)
            && !folders.Except(reachable).Any(f => IsUnder(ArchiveUri.IsArchive(k) ? ArchiveUri.Parse(k).ArchivePath : k, f))).ToList();
        db.Remove(gone);
        return new ScanResult(todo.Count - failed.Count + arcAdded, gone.Count, [.. failed], locked.ToDictionary(l => l.Key, l => l.Value.Count));
    }

    private sealed class ArchiveTagFile(string name, Stream stream) : TagLib.File.IFileAbstraction, IDisposable
    {
        public string Name => name;
        public Stream ReadStream { get { stream.Position = 0; return stream; } }
        public Stream WriteStream => throw new NotSupportedException();
        public void CloseStream(Stream s) { }
        public void Dispose() => stream.Dispose();
    }

    /// <summary>The root of a drive keeps its separator when trimmed, so it must not get a second one.</summary>
    internal static bool IsUnder(string path, string folder)
    {
        var start = Path.TrimEndingDirectorySeparator(folder);
        if (!Path.EndsInDirectorySeparator(start)) start += Path.DirectorySeparatorChar;
        return path.StartsWith(start, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Includes the CUE sheet, so editing the sheet refreshes its tracks.</summary>
    private static (long, long) Fingerprint(string path, string? cue)
    {
        var f = new FileInfo(path);
        var modified = new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeMilliseconds();
        if (cue != null) modified = Math.Max(modified, new DateTimeOffset(File.GetLastWriteTimeUtc(cue)).ToUnixTimeMilliseconds());
        return (f.Length, modified);
    }

    private static Dictionary<string, (string Path, CueSheet Sheet)> MapCues(List<string> cues, HashSet<string> audio)
    {
        var map = new Dictionary<string, (string, CueSheet)>(StringComparer.OrdinalIgnoreCase);
        foreach (var cue in cues)
        {
            CueSheet sheet;
            try { sheet = CueSheet.Parse(TextFile.Read(cue)); }
            catch (IOException) { continue; }
            foreach (var group in sheet.Tracks.GroupBy(t => t.File))
            {
                if (group.Count() < 2) continue; // one track per file: the file's own tags are better
                var folder = Path.GetDirectoryName(cue)!;
                var target = Path.Combine(folder, Path.GetFileName(group.Key.Replace('/', '\\')));
                // Sheets often still say .wav after the album was converted, so fall back to matching names.
                if (!audio.Contains(target))
                    target = AudioFiles.Extensions.Select(e => Path.ChangeExtension(target, e)).FirstOrDefault(audio.Contains)
                             ?? AudioFiles.Extensions.Select(e => Path.ChangeExtension(cue, e)).FirstOrDefault(audio.Contains);
                if (target != null) map.TryAdd(target, (cue, sheet with { Tracks = group.ToList() }));
            }
        }
        return map;
    }

    private static List<Track> Load(string path, (string Path, CueSheet Sheet) cue)
    {
        var file = TagService.Read(path);
        file = file with { ModifiedAt = Fingerprint(path, cue.Path).Item2 };
        if (cue.Sheet is null) return [file];
        return cue.Sheet.Tracks.Select(c => file with
        {
            Title = c.Title.Length > 0 ? c.Title : $"Track {c.Number:00}",
            Artist = c.Artist.Length > 0 ? c.Artist : file.Artist,
            Album = cue.Sheet.Album.Length > 0 ? cue.Sheet.Album : file.Album,
            AlbumArtist = cue.Sheet.AlbumArtist.Length > 0 ? cue.Sheet.AlbumArtist : file.AlbumArtist,
            Genre = cue.Sheet.Genre.Length > 0 ? cue.Sheet.Genre : file.Genre,
            Year = cue.Sheet.Year > 0 ? cue.Sheet.Year : file.Year,
            TrackNo = c.Number,
            CueStartMs = (long)c.Start.TotalMilliseconds,
            CueEndMs = (long)(c.End?.TotalMilliseconds ?? file.DurationMs),
            DurationMs = (long)(c.End?.TotalMilliseconds ?? file.DurationMs) - (long)c.Start.TotalMilliseconds,
            // Whole-file gain is the album's gain once the file is split.
            TrackGain = null, TrackPeak = null, AlbumGain = file.AlbumGain ?? file.TrackGain, AlbumPeak = file.AlbumPeak ?? file.TrackPeak,
        }).ToList();
    }
}
