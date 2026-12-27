using System.Security.Cryptography;

namespace OldPlayer.Core.Library;

/// <summary>One file on its way. A Problem means it stays where it is.</summary>
public sealed record FileStep(string From, string To, string? Problem = null);

/// <summary>What was done, newest first, so that it can be taken back.</summary>
public sealed record FileDone(string From, string To, bool Copied, long Size, DateTime ModifiedUtc);

/// <summary>Moves and copies songs into folders named after their tags. Plan first, show it, then apply.</summary>
public static class FileJobs
{
    private static readonly string[] Pictures = ["cover", "folder", "front", "album", "back"];
    private static readonly string[] PictureEndings = [".jpg", ".jpeg", ".png", ".webp", ".bmp"];

    /// <param name="exists">Whether a path is taken; the disk is asked when null.</param>
    public static IReadOnlyList<FileStep> Plan(IEnumerable<Track> songs, string pattern, string folder, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        var format = TitleFormat.Parse(pattern);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var steps = new List<FileStep>();
        foreach (var t in songs.Where(t => !t.IsNetwork).DistinctBy(t => t.Uri, StringComparer.OrdinalIgnoreCase))
        {
            // The parts of a CUE sheet are one file, and the sheet names it; moving it would break both.
            if (t.IsCue) { steps.Add(new FileStep(t.Uri, t.Uri, Tr("整轨文件和它的 CUE 要一起手动移动", "A file with a CUE sheet has to be moved by hand, together with it"))); continue; }
            var name = FileNames.Build(t, format);
            var to = Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar)) + Path.GetExtension(t.Uri);
            if (string.Equals(to, t.Uri, StringComparison.Ordinal)) continue;
            steps.Add(new FileStep(t.Uri, to, name.Length == 0 ? Tr("文件名为空", "The name is empty") : !taken.Add(to) ? Tr("与另一首重名", "Same name as another song")
                : exists(to) && !string.Equals(to, t.Uri, StringComparison.OrdinalIgnoreCase) ? Tr("目标已存在", "The file already exists") : null));
        }
        return steps;
    }

    /// <summary>Does one step, and brings along what belongs to the song: lyrics of the same name and the folder's pictures.</summary>
    public static List<FileDone> Apply(FileStep step, bool copy, CancellationToken cancel = default)
    {
        var done = new List<FileDone>();
        if (step.Problem != null) return done;
        Directory.CreateDirectory(Path.GetDirectoryName(step.To)!);
        done.Add(One(step.From, step.To, copy, cancel));
        var (oldFolder, newFolder) = (Path.GetDirectoryName(step.From)!, Path.GetDirectoryName(step.To)!);
        // From here on nothing is worth failing for: the song itself has arrived.
        void Companion(string from, string to, bool leave)
        {
            if (!File.Exists(from) || File.Exists(to)) return;
            try { done.Insert(0, One(from, to, leave, cancel)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        foreach (var ending in new[] { ".lrc", ".txt" }) Companion(Path.ChangeExtension(step.From, ending), Path.ChangeExtension(step.To, ending), copy);
        if (string.Equals(oldFolder, newFolder, StringComparison.OrdinalIgnoreCase)) return done;
        // Songs that stay behind keep their pictures.
        var stay = copy || Directory.EnumerateFiles(oldFolder).Any(AudioFiles.IsAudio);
        foreach (var name in Pictures) foreach (var ending in PictureEndings) Companion(Path.Combine(oldFolder, name + ending), Path.Combine(newFolder, name + ending), stay);
        return done;
    }

    /// <summary>Between drives the copy is read back and compared before the original goes.</summary>
    private static FileDone One(string from, string to, bool copy, CancellationToken cancel)
    {
        var info = new FileInfo(from);
        var (size, modified) = (info.Length, info.LastWriteTimeUtc);
        var onlyCase = string.Equals(from, to, StringComparison.OrdinalIgnoreCase);
        if (!copy && (onlyCase || string.Equals(Path.GetPathRoot(Path.GetFullPath(from)), Path.GetPathRoot(Path.GetFullPath(to)), StringComparison.OrdinalIgnoreCase)))
        {
            File.Move(from, to, false);
            return new FileDone(from, to, false, size, modified);
        }
        var temp = Path.Combine(Path.GetDirectoryName(to)!, $".{Guid.NewGuid():N}.part");
        try
        {
            byte[] sent;
            using (var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[1 << 20];
                for (int n; (n = input.Read(buffer)) > 0;)
                {
                    cancel.ThrowIfCancellationRequested();
                    hash.AppendData(buffer, 0, n);
                    output.Write(buffer, 0, n);
                }
                output.Flush(true);
                sent = hash.GetHashAndReset();
            }
            using (var check = File.OpenRead(temp))
                if (!SHA256.HashData(check).AsSpan().SequenceEqual(sent)) throw new IOException(Tr("复制后的内容与原文件不一致，原文件没有改动", "The copy differs from the original, which was left alone"));
            File.SetLastWriteTimeUtc(temp, modified);
            File.Move(temp, to, false);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        if (!copy) File.Delete(from);
        return new FileDone(from, to, copy, size, modified);
    }

    /// <summary>Takes one thing back. A copy that was changed since then is somebody's work and stays.</summary>
    /// <param name="discard">Gets rid of a copy, into the recycle bin where there is one.</param>
    public static void Undo(FileDone done, Action<string> discard)
    {
        if (!done.Copied)
        {
            if (File.Exists(done.From) && !string.Equals(done.From, done.To, StringComparison.OrdinalIgnoreCase)) throw new IOException(Tr("原来的位置已经有文件了", "There is a file in the old place again"));
            Directory.CreateDirectory(Path.GetDirectoryName(done.From)!);
            One(done.To, done.From, false, default);
            return;
        }
        var info = new FileInfo(done.To);
        if (!info.Exists) return;
        if (info.Length != done.Size || Math.Abs((info.LastWriteTimeUtc - done.ModifiedUtc).TotalSeconds) > 2) throw new IOException(Tr("副本后来被改动过，已保留", "The copy was changed since and is kept"));
        discard(done.To);
    }

    /// <summary>Removes folders that a move left empty, upwards, but never one the library is made of.</summary>
    public static void RemoveEmpty(IEnumerable<string> folders, IReadOnlyCollection<string> keep)
    {
        var kept = keep.Select(k => Path.TrimEndingDirectorySeparator(Path.GetFullPath(k))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var start in folders.Distinct(StringComparer.OrdinalIgnoreCase))
            for (var f = start; f != null && Directory.Exists(f) && Path.GetDirectoryName(f) != null && !kept.Contains(Path.TrimEndingDirectorySeparator(Path.GetFullPath(f))); f = Path.GetDirectoryName(f))
            {
                // Only what lies inside one of the library's folders is ours to tidy.
                if (!kept.Any(k => Path.GetFullPath(f).StartsWith(k + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))) break;
                try { if (Directory.EnumerateFileSystemEntries(f).Any()) break; Directory.Delete(f); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { break; }
            }
    }

    /// <summary>Whether deleting from here can be undone in the recycle bin.</summary>
    public static bool HasRecycleBin(string path)
    {
        try { return Path.GetPathRoot(Path.GetFullPath(path)) is { Length: > 0 } root && !root.StartsWith(@"\\", StringComparison.Ordinal) && new DriveInfo(root).DriveType == DriveType.Fixed; }
        catch (ArgumentException) { return false; }
    }

    public static void Recycle(string path) =>
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin, Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
}
