using System.ComponentModel;
using System.Runtime.InteropServices;

namespace OldPlayer.Core.Sources;

public sealed record SmbShareEntry(string Name, string UncPath, string Comment);

/// <summary>Enumerates SMB shares and subfolders on Windows via Win32 NetShareEnum and WNetAddConnection2.</summary>
public static class SmbBrowser
{
    private const uint StypeDiskTree = 0;
    private const uint StypeMask = 0xFF;
    private const uint ResourceTypeDisk = 1;

    /// <summary>Extracts server name and optional initial path from user input like "192.168.1.10", "\\NAS\music", or "smb://NAS/music".</summary>
    public static (string Server, string? InitialUnc) NormalizeServer(string input)
    {
        var s = input.Trim();
        if (s.StartsWith("smb://", StringComparison.OrdinalIgnoreCase)) s = s["smb://".Length..];
        s = s.Replace('/', '\\').TrimStart('\\').TrimEnd('\\');
        if (s.Length == 0) return ("", null);
        var slash = s.IndexOf('\\');
        if (slash < 0) return (s, null);
        var server = s[..slash];
        return (server, $@"\\{s}");
    }

    public static bool IsBrowsableShare(string name, uint type) =>
        (type & StypeMask) == StypeDiskTree && !string.IsNullOrWhiteSpace(name) && !name.EndsWith('$');

    public static string CombineUnc(string server, string share, string? subPath = null)
    {
        var root = $@"\\{server.Trim('\\')}\{share.Trim('\\')}";
        return string.IsNullOrWhiteSpace(subPath) ? root : Path.Combine(root, subPath.Trim('\\'));
    }

    /// <summary>Returns parent UNC folder, or null when already at the share root (so UI goes back to the share list).</summary>
    public static string? ParentUnc(string unc)
    {
        var trimmed = unc.Trim().TrimEnd('\\');
        if (!trimmed.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        var rest = trimmed[2..];
        var parts = rest.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 2) return null;
        return @"\\" + string.Join('\\', parts[..^1]);
    }

    public static string ErrorMessage(int code) => code switch
    {
        5 => Tr("拒绝访问，请检查用户名和密码", "Access denied. Check your username and password."),
        53 => Tr("找不到网络路径或服务器", "Network path or server not found."),
        1219 => Tr("已使用其他凭据连接到同一服务器，请先断开或使用相同账户", "Already connected to this server with different credentials."),
        1326 => Tr("用户名或密码不正确", "Incorrect username or password."),
        1312 or 1311 => Tr("无法验证登录凭据", "Could not verify login credentials."),
        _ => Tr($"网络连接失败（错误代码 {code}）", $"Network connection failed (error {code})."),
    };

    public static List<SmbShareEntry> ListShares(string serverInput, string? user = null, string? password = null)
    {
        var (server, _) = NormalizeServer(serverInput);
        if (server.Length == 0) throw new IOException(Tr("请输入服务器地址", "Enter a server name or IP address."));
        var uncServer = $@"\\{server}";
        if (!string.IsNullOrWhiteSpace(user)) Connect(uncServer, user, password ?? "");

        var result = new List<SmbShareEntry>();
        var status = NetShareEnum(uncServer, 1, out var buffer, uint.MaxValue, out var read, out _, IntPtr.Zero);
        if (status != 0) throw new IOException(ErrorMessage(status));
        try
        {
            var size = Marshal.SizeOf<ShareInfo1>();
            for (var i = 0; i < read; i++)
            {
                var info = Marshal.PtrToStructure<ShareInfo1>(buffer + i * size);
                if (IsBrowsableShare(info.NetName, info.Type))
                    result.Add(new SmbShareEntry(info.NetName, $@"{uncServer}\{info.NetName}", info.Remark ?? ""));
            }
        }
        finally
        {
            if (buffer != IntPtr.Zero) NetApiBufferFree(buffer);
        }
        return [.. result.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static List<string> ListFolders(string uncPath)
    {
        try
        {
            return [.. Directory.EnumerateDirectories(uncPath)
                .OrderBy(p => Path.GetFileName(p), StringComparer.CurrentCultureIgnoreCase)];
        }
        catch (UnauthorizedAccessException e) { throw new IOException(ErrorMessage(5), e); }
        catch (IOException e) { throw new IOException(e.Message, e); }
    }

    public static void Connect(string uncPath, string user, string password)
    {
        var resource = new NetResource { Type = ResourceTypeDisk, RemoteName = uncPath };
        var code = WNetAddConnection2(ref resource, password, user, 0);
        // 1219 means already connected in this Windows session; let enumeration proceed.
        if (code != 0 && code != 1219) throw new IOException(ErrorMessage(code), new Win32Exception(code));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShareInfo1
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string NetName;
        public uint Type;
        [MarshalAs(UnmanagedType.LPWStr)] public string Remark;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NetResource
    {
        public uint Scope;
        public uint Type;
        public uint DisplayType;
        public uint Usage;
        public string? LocalName;
        public string RemoteName;
        public string? Comment;
        public string? Provider;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetShareEnum(string serverName, int level, out IntPtr bufPtr, uint prefMaxLen,
        out uint entriesRead, out uint totalEntries, IntPtr resumeHandle);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buffer);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetAddConnection2(ref NetResource netResource, string? password, string? userName, uint flags);
}
