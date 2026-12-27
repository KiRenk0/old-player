using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace OldPlayer.Core.Library;

/// <summary>Windows identity survives changes in spelling, drive aliases, junctions and hard links.</summary>
internal readonly record struct FileStamp(uint Volume, ulong Index, ulong Size, ulong Modified)
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoByHandle
    {
        public uint Attributes, CreatedLow, CreatedHigh, AccessLow, AccessHigh, ModifiedLow, ModifiedHigh;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInfoByHandle result);

    public static FileStamp Read(string path)
    {
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Read(handle);
    }

    public static FileStamp Read(SafeFileHandle handle)
    {
        static ulong Join(uint high, uint low) => ((ulong)high << 32) | low;
        if (!GetFileInformationByHandle(handle, out var info)) throw new IOException(new Win32Exception(Marshal.GetLastWin32Error()).Message);
        return new FileStamp(info.Volume, Join(info.IndexHigh, info.IndexLow), Join(info.SizeHigh, info.SizeLow), Join(info.ModifiedHigh, info.ModifiedLow));
    }

    public bool SameFile(FileStamp other) => Volume == other.Volume && Index == other.Index;

    public void RequireUnchanged(string path)
    {
        if (Read(path) != this) throw new IOException(Tr("文件已变动，请刷新后重试", "The file has changed. Refresh and try again."));
    }
}
