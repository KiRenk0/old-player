using System.IO.Compression;
using System.Text;

namespace OldPlayer.Core.Library;

/// <summary>Safe URI scheme for audio tracks stored inside archive files: <c>arc://&lt;base64url-archive-path&gt;!&lt;entry-path&gt;</c>.</summary>
public static class ArchiveUri
{
    public const string Prefix = "arc://";

    public static bool IsArchive(string? uri) =>
        !string.IsNullOrEmpty(uri) && uri.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    public static bool IsSafeEntry(string? entry)
    {
        if (string.IsNullOrWhiteSpace(entry)) return false;
        var norm = entry.Replace('\\', '/');
        if (norm.StartsWith('/') || norm.Contains(':') || norm.Contains('\0')) return false;
        var parts = norm.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        foreach (var p in parts)
        {
            if (p == ".." || p.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    public static string Make(string archivePath, string entryPath)
    {
        if (!IsSafeEntry(entryPath)) throw new ArgumentException($"Unsafe archive entry path: {entryPath}", nameof(entryPath));
        var normEntry = entryPath.Replace('\\', '/').TrimStart('/');
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(archivePath))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{Prefix}{encoded}!{normEntry}";
    }

    public static (string ArchivePath, string EntryPath) Parse(string uri)
    {
        if (!IsArchive(uri)) throw new ArgumentException($"Not an archive URI: {uri}", nameof(uri));
        var body = uri[Prefix.Length..];
        var bang = body.IndexOf('!');
        if (bang <= 0 || bang + 1 >= body.Length) throw new FormatException($"Malformed archive URI: {uri}");
        var enc = body[..bang].Replace('-', '+').Replace('_', '/');
        var pad = (4 - enc.Length % 4) % 4;
        var archivePath = Encoding.UTF8.GetString(Convert.FromBase64String(enc + new string('=', pad)));
        var entryPath = body[(bang + 1)..].Replace('\\', '/');
        if (!IsSafeEntry(entryPath)) throw new FormatException($"Unsafe archive entry in URI: {entryPath}");
        return (archivePath, entryPath);
    }
}

public sealed record ArchiveEntry(string Path, long Size);

/// <summary>
/// Read-only archive reader supporting <c>.zip</c>, <c>.tar</c>, <c>.tar.gz</c>, and <c>.tgz</c> without extracting whole archives.
/// Rejects path-traversal entries and hidden macOS metadata.
/// </summary>
public static class ArchiveReader
{
    private const long MaxMemoryBytes = 24L * 1024 * 1024;

    public static bool IsArchiveFile(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        var lower = path.ToLowerInvariant();
        return lower.EndsWith(".zip", StringComparison.Ordinal)
            || lower.EndsWith(".tar", StringComparison.Ordinal)
            || lower.EndsWith(".tgz", StringComparison.Ordinal)
            || lower.EndsWith(".tar.gz", StringComparison.Ordinal);
    }

    public static bool IsTar(string path)
    {
        var lower = path.ToLowerInvariant();
        return lower.EndsWith(".tar", StringComparison.Ordinal)
            || lower.EndsWith(".tgz", StringComparison.Ordinal)
            || lower.EndsWith(".tar.gz", StringComparison.Ordinal);
    }

    public static bool IsGzipTar(string path)
    {
        var lower = path.ToLowerInvariant();
        return lower.EndsWith(".tgz", StringComparison.Ordinal)
            || lower.EndsWith(".tar.gz", StringComparison.Ordinal);
    }

    public static List<ArchiveEntry> ListAudio(string archivePath) =>
        ListEntries(archivePath)
            .Where(e => AudioFiles.IsAudio(e.Path) && !Path.GetFileName(e.Path).StartsWith('.'))
            .OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static List<ArchiveEntry> ListEntries(string archivePath)
    {
        if (!File.Exists(archivePath)) return [];
        if (IsTar(archivePath))
        {
            using var fs = File.OpenRead(archivePath);
            using Stream s = IsGzipTar(archivePath) ? new GZipStream(fs, CompressionMode.Decompress) : fs;
            return ListTarEntries(s);
        }
        using var zip = ZipFile.OpenRead(archivePath);
        var list = new List<ArchiveEntry>();
        foreach (var e in zip.Entries)
        {
            var norm = e.FullName.Replace('\\', '/');
            if (norm.EndsWith('/') || !ArchiveUri.IsSafeEntry(norm)) continue;
            list.Add(new ArchiveEntry(norm, e.Length));
        }
        return list;
    }

    public static Stream OpenSeekableStream(string archivePath, string entryPath)
    {
        if (!ArchiveUri.IsSafeEntry(entryPath))
            throw new InvalidDataException($"Unsafe archive entry: {entryPath}");
        var want = entryPath.Replace('\\', '/').TrimStart('/');
        if (IsTar(archivePath))
        {
            using var fs = File.OpenRead(archivePath);
            using Stream s = IsGzipTar(archivePath) ? new GZipStream(fs, CompressionMode.Decompress) : fs;
            return ReadTarEntryToSeekable(s, want);
        }
        using var zip = ZipFile.OpenRead(archivePath);
        var entry = zip.Entries.FirstOrDefault(e =>
            string.Equals(e.FullName.Replace('\\', '/').TrimStart('/'), want, StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException($"Entry not found in archive: {want}", archivePath);
        using var src = entry.Open();
        return CopyToSeekable(src, entry.Length);
    }

    public static byte[]? ReadBytes(string archivePath, string entryPath)
    {
        try
        {
            using var s = OpenSeekableStream(archivePath, entryPath);
            if (s.Length > MaxMemoryBytes) return null;
            using var ms = new MemoryStream((int)s.Length);
            s.CopyTo(ms);
            return ms.ToArray();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or FileNotFoundException)
        {
            return null;
        }
    }

    public static byte[]? FindBeside(string archivePath, string entryPath, IEnumerable<string> fileNames)
    {
        var norm = entryPath.Replace('\\', '/');
        var slash = norm.LastIndexOf('/');
        var dir = slash >= 0 ? norm[..(slash + 1)] : "";
        var all = ListEntries(archivePath);
        foreach (var name in fileNames)
        {
            var candidate = dir + name;
            var hit = all.FirstOrDefault(e => string.Equals(e.Path, candidate, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return ReadBytes(archivePath, hit.Path);
        }
        return null;
    }

    private static Stream CopyToSeekable(Stream src, long hintSize)
    {
        if (hintSize is >= 0 and <= MaxMemoryBytes)
        {
            var ms = new MemoryStream(hintSize > 0 ? (int)hintSize : 4096);
            src.CopyTo(ms);
            if (ms.Length <= MaxMemoryBytes)
            {
                ms.Position = 0;
                return ms;
            }
            var dir = Path.Combine(Path.GetTempPath(), "oldplayer-arc");
            Directory.CreateDirectory(dir);
            var tmp = new FileStream(Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp"),
                FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 65536, FileOptions.DeleteOnClose);
            ms.Position = 0;
            ms.CopyTo(tmp);
            ms.Dispose();
            tmp.Position = 0;
            return tmp;
        }
        var tempDir = Path.Combine(Path.GetTempPath(), "oldplayer-arc");
        Directory.CreateDirectory(tempDir);
        var fs = new FileStream(Path.Combine(tempDir, Guid.NewGuid().ToString("N") + ".tmp"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 65536, FileOptions.DeleteOnClose);
        src.CopyTo(fs);
        fs.Position = 0;
        return fs;
    }

    // ---- pure-BCL POSIX / USTAR TAR reader -----------------------------------------------------

    private static List<ArchiveEntry> ListTarEntries(Stream stream)
    {
        var list = new List<ArchiveEntry>();
        var header = new byte[512];
        while (ReadExact(stream, header, 512) == 512)
        {
            if (IsAllZero(header)) break;
            var (name, size, typeFlag) = ParseTarHeader(header);
            var padded = (size + 511) & ~511L;
            if ((typeFlag == '0' || typeFlag == '\0') && ArchiveUri.IsSafeEntry(name) && !name.EndsWith('/'))
                list.Add(new ArchiveEntry(name, size));
            SkipBytes(stream, padded);
        }
        return list;
    }

    private static Stream ReadTarEntryToSeekable(Stream stream, string wanted)
    {
        var header = new byte[512];
        while (ReadExact(stream, header, 512) == 512)
        {
            if (IsAllZero(header)) break;
            var (name, size, typeFlag) = ParseTarHeader(header);
            var padded = (size + 511) & ~511L;
            if ((typeFlag == '0' || typeFlag == '\0') && string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase))
            {
                using var bounded = new BoundedReadStream(stream, size);
                return CopyToSeekable(bounded, size);
            }
            SkipBytes(stream, padded);
        }
        throw new FileNotFoundException($"Entry not found in tar archive: {wanted}");
    }

    private static (string Name, long Size, char TypeFlag) ParseTarHeader(byte[] h)
    {
        var rawName = ReadNullString(h, 0, 100);
        var prefix = ReadNullString(h, 345, 155);
        var name = (prefix.Length > 0 ? $"{prefix}/{rawName}" : rawName).Replace('\\', '/').TrimStart('/');
        var sizeStr = ReadNullString(h, 124, 12).Trim();
        long size = 0;
        if (sizeStr.Length > 0)
        {
            try { size = Convert.ToInt64(sizeStr, 8); }
            catch (FormatException) { size = 0; }
        }
        var typeFlag = (char)h[156];
        return (name, Math.Max(0, size), typeFlag);
    }

    private static string ReadNullString(byte[] buf, int offset, int length)
    {
        var end = offset;
        var limit = offset + length;
        while (end < limit && buf[end] != 0) end++;
        return Encoding.UTF8.GetString(buf, offset, end - offset);
    }

    private static bool IsAllZero(byte[] buf)
    {
        foreach (var b in buf) if (b != 0) return false;
        return true;
    }

    private static int ReadExact(Stream s, byte[] buf, int count)
    {
        var total = 0;
        while (total < count)
        {
            var n = s.Read(buf, total, count - total);
            if (n <= 0) break;
            total += n;
        }
        return total;
    }

    private static void SkipBytes(Stream s, long bytes)
    {
        if (bytes <= 0) return;
        if (s.CanSeek) { s.Seek(bytes, SeekOrigin.Current); return; }
        var scratch = new byte[8192];
        while (bytes > 0)
        {
            var n = s.Read(scratch, 0, (int)Math.Min(scratch.Length, bytes));
            if (n <= 0) break;
            bytes -= n;
        }
    }

    private sealed class BoundedReadStream(Stream inner, long remaining) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (remaining <= 0) return 0;
            var n = inner.Read(buffer, offset, (int)Math.Min(count, remaining));
            if (n > 0) remaining -= n;
            return n;
        }
    }
}
