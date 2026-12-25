namespace OldPlayer.Core;

/// <summary>Local-only error log with size cap and user-controlled export. Never sends anything over the network.</summary>
public static class ErrorLog
{
    private const long MaxBytes = 512 * 1024;
    private const int KeepBytes = 256 * 1024;
    private static readonly Lock Gate = new();
    public static string? FilePath { get; private set; }

    public static void Init(string path)
    {
        lock (Gate)
        {
            FilePath = path;
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (dir != null) Directory.CreateDirectory(dir);
        }
    }

    public static void Write(string category, string message, Exception? error = null)
    {
        if (FilePath is not { } path) return;
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{category}] {message}\n";
        if (error != null) line += error + "\n";
        line += "\n";
        lock (Gate)
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes)
                {
                    var bytes = File.ReadAllBytes(path);
                    var start = Math.Max(0, bytes.Length - KeepBytes);
                    while (start < bytes.Length && bytes[start] != (byte)'\n') start++;
                    if (start < bytes.Length) start++;
                    File.WriteAllBytes(path, bytes[start..]);
                }
                File.AppendAllText(path, line);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public static string ReadAll()
    {
        if (FilePath is not { } path) return "";
        lock (Gate)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : ""; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
        }
    }

    public static void Clear()
    {
        if (FilePath is not { } path) return;
        lock (Gate)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
