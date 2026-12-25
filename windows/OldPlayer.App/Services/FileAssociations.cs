using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Services;

/// <summary>Per-user HKCU registration for Windows "Open with" and Default apps (no administrator rights needed).</summary>
public static class FileAssociations
{
    private const string AppKey = @"Software\Classes\Applications\OldPlayer.exe";
    private const string ProgId = "OldPlayer.Audio";
    private const string ProgIdKey = @"Software\Classes\" + ProgId;
    private const string CapsKey = @"Software\OldPlayer\Capabilities";
    private const string RegisteredKey = @"Software\RegisteredApplications";
    private const string RegisteredName = "OldPlayer";

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);

    private static void NotifyShell() => SHChangeNotify(0x08000000, 0x0000, 0, 0);

    public static bool IsRegistered()
    {
        try
        {
            using var reg = Registry.CurrentUser.OpenSubKey(RegisteredKey);
            using var cmd = Registry.CurrentUser.OpenSubKey(AppKey + @"\shell\open\command");
            return reg?.GetValue(RegisteredName) is string && cmd?.GetValue(null) is string;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    public static void Register(string? exePath = null)
    {
        var exe = exePath ?? Environment.ProcessPath ?? throw new InvalidOperationException(Tr("无法确定程序路径", "Cannot determine program path"));
        var command = $"\"{exe}\" \"%1\"";
        var icon = $"\"{exe}\",0";

        using (var app = Registry.CurrentUser.CreateSubKey(AppKey))
        {
            app.SetValue("FriendlyAppName", "Old Player");
            using (var iconKey = app.CreateSubKey("DefaultIcon")) iconKey.SetValue(null, icon);
            using (var cmdKey = app.CreateSubKey(@"shell\open\command")) cmdKey.SetValue(null, command);
            using (var types = app.CreateSubKey("SupportedTypes"))
                foreach (var ext in AudioFiles.Extensions) types.SetValue(ext, "");
        }

        using (var prog = Registry.CurrentUser.CreateSubKey(ProgIdKey))
        {
            prog.SetValue(null, "Old Player Audio");
            using (var iconKey = prog.CreateSubKey("DefaultIcon")) iconKey.SetValue(null, icon);
            using (var cmdKey = prog.CreateSubKey(@"shell\open\command")) cmdKey.SetValue(null, command);
        }

        using (var caps = Registry.CurrentUser.CreateSubKey(CapsKey))
        {
            caps.SetValue("ApplicationName", "Old Player");
            caps.SetValue("ApplicationDescription", "Old Player");
            using (var assoc = caps.CreateSubKey("FileAssociations"))
                foreach (var ext in AudioFiles.Extensions) assoc.SetValue(ext, ProgId);
        }

        using (var reg = Registry.CurrentUser.CreateSubKey(RegisteredKey))
            reg.SetValue(RegisteredName, CapsKey);

        NotifyShell();
    }

    public static void Unregister()
    {
        Registry.CurrentUser.DeleteSubKeyTree(AppKey, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(ProgIdKey, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\OldPlayer", throwOnMissingSubKey: false);
        using (var reg = Registry.CurrentUser.OpenSubKey(RegisteredKey, writable: true))
            reg?.DeleteValue(RegisteredName, throwOnMissingValue: false);
        NotifyShell();
    }

    /// <summary>Updates registered paths silently if the portable player was moved after opting in.</summary>
    public static void RefreshIfRegistered()
    {
        try
        {
            if (!IsRegistered() || Environment.ProcessPath is not { Length: > 0 } exe) return;
            var expected = $"\"{exe}\" \"%1\"";
            using var cmd = Registry.CurrentUser.OpenSubKey(AppKey + @"\shell\open\command");
            if (string.Equals(cmd?.GetValue(null) as string, expected, StringComparison.OrdinalIgnoreCase)) return;
            Register(exe);
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException or InvalidOperationException) { }
    }
}
