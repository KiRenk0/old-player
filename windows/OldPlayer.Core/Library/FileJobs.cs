using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace OldPlayer.Core.Library;

public sealed record FileStep(string From, string To, string? Problem = null);
public sealed record FileDone(string From, string To, bool Copied, string Digest);

/// <summary>Only the files in the preview belong to this job. Pictures, lyrics and directories stay in place.</summary>
public static class FileJobs
{
    public static IReadOnlyList<FileStep> Plan(IEnumerable<Track> songs, string pattern, string folder, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        var format = TitleFormat.Parse(pattern);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var steps = new List<FileStep>();
        foreach (var t in songs.Where(t => !t.IsNetwork && !Audio.CdDrive.IsCd(t.Uri)).DistinctBy(t => t.Uri, StringComparer.OrdinalIgnoreCase))
        {
            if (t.IsCue) { steps.Add(new FileStep(t.Uri, t.Uri, Tr("请手动移动整轨文件和 CUE", "Move the whole recording and CUE sheet together by hand"))); continue; }
            var name = FileNames.Build(t, format);
            var to = Path.GetFullPath(Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar)) + Path.GetExtension(t.Uri));
            if (string.Equals(to, Path.GetFullPath(t.Uri), StringComparison.OrdinalIgnoreCase)) continue;
            steps.Add(new FileStep(t.Uri, to, name.Length == 0 ? Tr("文件名为空", "The name is empty") : !taken.Add(to) ? Tr("与另一首重名", "Same name as another song")
                : exists(to) || Directory.Exists(to) ? Tr("目标已存在", "The file already exists") : null));
        }
        return steps;
    }

    public static List<FileDone> Apply(FileStep step, bool copy, CancellationToken cancel = default) =>
        step.Problem == null ? [One(step.From, step.To, copy, cancel)] : [];

    private static string Digest(Stream input, CancellationToken cancel, Stream? output = null)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        for (int n; (n = input.Read(buffer)) > 0;)
        {
            cancel.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, n);
            output?.Write(buffer, 0, n);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    // MoveFileEx without MOVEFILE_COPY_ALLOWED never silently copies and deletes across a mount point.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool MoveFileEx(string from, string to, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, nint security, uint creation, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, ref byte dispose, uint size);

    private static IOException LastError(int error) => new(new Win32Exception(error).Message);
    private static IOException Changed() => new(Tr("文件已变动，操作已停止", "The file has changed. Operation stopped."));

    private static FileDone One(string from, string to, bool copy, CancellationToken cancel, string? expected = null)
    {
        cancel.ThrowIfCancellationRequested();
        if ((File.GetAttributes(from) & FileAttributes.ReparsePoint) != 0) throw new IOException(Tr("不能移动或复制链接", "Cannot move or copy a link"));
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        if (!copy)
        {
            using var locked = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var sum = Digest(locked, cancel);
            if (expected != null && expected != sum) throw Changed();
            cancel.ThrowIfCancellationRequested();
            FileStamp.Read(locked.SafeFileHandle).RequireUnchanged(from);
            if (MoveFileEx(from, to, 0)) return new FileDone(from, to, false, sum);
            var error = Marshal.GetLastWin32Error();
            if (error != 17) throw LastError(error); // ERROR_NOT_SAME_DEVICE
            expected = sum;
        }

        return CopyVerified(from, to, copy, cancel, expected);
    }

    internal static FileDone CopyVerified(string from, string to, bool copy, CancellationToken cancel, string? expected)
    {
        // Hold the source against edits and renames through verification. Delete by the same handle, never by a reused path.
        using var source = CreateFile(from, copy ? 0x80000000u : 0x80010000u, FileShare.Read, 0, 3, 0, 0);
        if (source.IsInvalid) throw LastError(Marshal.GetLastWin32Error());
        using var input = new FileStream(source, FileAccess.Read);
        var temp = Path.Combine(Path.GetDirectoryName(to)!, $".{Guid.NewGuid():N}.part");
        try
        {
            using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete);
            var sent = Digest(input, cancel, output);
            if (expected != null && expected != sent) throw Changed();
            output.Flush(true);
            output.Position = 0;
            if (Digest(output, cancel) != sent) throw new IOException(Tr("副本校验失败，已保留原文件", "Copy verification failed. Original kept."));
            File.SetLastWriteTimeUtc(output.SafeFileHandle, File.GetLastWriteTimeUtc(source));
            cancel.ThrowIfCancellationRequested();
            File.Move(temp, to, false);
            if (!copy)
            {
                // Verify that the file published above is still at its destination and hold it there until disposition.
                using var published = new FileStream(to, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (!FileStamp.Read(output.SafeFileHandle).SameFile(FileStamp.Read(published.SafeFileHandle))) throw Changed();
                byte dispose = 1; // FileDispositionInfo
                if (!SetFileInformationByHandle(source, 4, ref dispose, 1))
                    throw new IOException(Tr($"原文件未删除，已保留副本 {to}", $"The original could not be removed. Copy kept at {to}"));
            }
            return new FileDone(from, to, copy, sent);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static void Undo(FileDone done, Action<string> discard)
    {
        if (!done.Copied) { One(done.To, done.From, false, default, done.Digest); return; }
        if (!File.Exists(done.To)) return;
        // Size and modification time alone miss same-length edits. Keep the copy if the original has since disappeared.
        using var original = File.OpenRead(done.From);
        if (Digest(original, default) != done.Digest) throw Changed();
        using var copy = new FileStream(done.To, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (Digest(copy, default) != done.Digest) throw Changed();
        FileStamp.Read(copy.SafeFileHandle).RequireUnchanged(done.To);
        discard(done.To);
    }

    public static bool HasRecycleBin(string path)
    {
        try { return Path.GetPathRoot(Path.GetFullPath(path)) is { Length: > 0 } root && !root.StartsWith(@"\\", StringComparison.Ordinal) && new DriveInfo(root).DriveType == DriveType.Fixed; }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return false; }
    }

    public static void Recycle(string path)
    {
        if (!HasRecycleBin(path)) throw new IOException(Tr("此位置不支持回收站，已保留文件", "No recycle bin here. File kept."));
        RecycleBin.Send(Path.GetFullPath(path));
    }
}
