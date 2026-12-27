using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using OldPlayer.Core.Library;

namespace OldPlayer.Core.Audio;

/// <summary>A track on a CD. Sectors are 1/75 of a second and counted from the start of the music.</summary>
public sealed record CdTrack(int No, int First, int Sectors, bool IsAudio)
{
    public TimeSpan Length => TimeSpan.FromSeconds(Sectors / 75.0);
}

public sealed record CdContents(IReadOnlyList<CdTrack> Tracks, int LeadOut)
{
    /// <summary>Sectors between the music and the data on discs that have both.</summary>
    private const int SessionGap = 11400;

    /// <summary>What MusicBrainz knows a disc by: a hash of where its tracks begin.</summary>
    public string DiscId
    {
        get
        {
            var audio = Tracks.Where(t => t.IsAudio).ToList();
            if (audio.Count == 0) return "";
            var data = Tracks.FirstOrDefault(t => !t.IsAudio && t.No > audio[^1].No);
            var end = data is null ? LeadOut : data.First - SessionGap;
            var text = new StringBuilder($"{audio[0].No:X2}{audio[^1].No:X2}{end + 150:X8}");
            for (var no = 1; no <= 99; no++) text.Append($"{(audio.Find(t => t.No == no) is { } t ? t.First + 150 : 0):X8}");
            return Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(text.ToString()))).Replace('+', '.').Replace('/', '_').Replace('=', '-');
        }
    }
}

public interface ICdReader
{
    CdContents Contents { get; }
    /// <summary>Whole sectors of 2352 bytes.</summary>
    void Read(int sector, int count, Span<byte> target);
}

/// <summary>An audio CD in a drive of this computer.</summary>
public sealed class CdDrive : ICdReader, IDisposable
{
    public const int SectorSize = 2352;
    private const uint ReadToc = 0x24000, RawRead = 0x2403E;
    private readonly SafeFileHandle _drive;
    private readonly Lock _lock = new();
    public CdContents Contents { get; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint how, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern unsafe bool DeviceIoControl(SafeFileHandle device, uint code, void* input, int inputSize, void* output, int outputSize, out int returned, nint overlapped);

    public static IReadOnlyList<char> Letters => [.. DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.CDRom).Select(d => d.Name[0])];

    public unsafe CdDrive(char letter)
    {
        _drive = CreateFile($@"\\.\{letter}:", 0x80000000, 3, 0, 3, 0, 0);
        if (_drive.IsInvalid) throw new IOException(Tr($"无法打开光驱 {letter}:", $"Cannot open the drive {letter}:"), new Win32Exception());
        var toc = new byte[804];
        bool ok;
        fixed (byte* p = toc) ok = DeviceIoControl(_drive, ReadToc, null, 0, p, toc.Length, out _, 0);
        if (!ok) { _drive.Dispose(); throw new IOException(Tr("光驱里没有 CD", "There is no CD in the drive")); }
        try { Contents = ReadContents(toc); } catch { _drive.Dispose(); throw; }
        if (!Contents.Tracks.Any(t => t.IsAudio)) { _drive.Dispose(); throw new IOException(Tr("这不是音乐 CD", "This is not a music CD")); }
    }

    /// <summary>Two bytes of length, first and last number, then eight bytes a track: control bits, number and the place in minutes, seconds and frames.</summary>
    internal static CdContents ReadContents(byte[] toc)
    {
        if (toc.Length < 4 || toc[2] is < 1 or > 99 || toc[3] < toc[2] || toc[3] > 99 || toc.Length < 4 + (toc[3] - toc[2] + 2) * 8)
            throw new InvalidDataException(Tr("CD 目录无效", "Invalid CD table of contents"));
        var count = toc[3] - toc[2] + 1;
        int Place(int i) => (toc[4 + i * 8 + 5] * 60 + toc[4 + i * 8 + 6]) * 75 + toc[4 + i * 8 + 7] - 150;
        return new CdContents([.. Enumerable.Range(0, count).Select(i => new CdTrack(toc[4 + i * 8 + 2], Place(i), Place(i + 1) - Place(i), (toc[4 + i * 8 + 1] & 4) == 0))], Place(count));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawReadInfo { public long Offset; public int Count; public int Mode; }

    public unsafe void Read(int sector, int count, Span<byte> target)
    {
        if (sector < 0 || count <= 0 || count > target.Length / SectorSize || (long)sector + count > Contents.LeadOut)
            throw new IOException(Tr("CD 读取范围无效", "Invalid CD read range"));
        var info = new RawReadInfo { Offset = sector * 2048L, Count = count, Mode = 2 }; // the offset is counted in data sectors, whatever is read
        lock (_lock)
            fixed (byte* p = target)
                if (!DeviceIoControl(_drive, RawRead, &info, sizeof(RawReadInfo), p, count * SectorSize, out var got, 0) || got < count * SectorSize)
                    throw new IOException(Tr("CD 读取出错", "The CD could not be read"), new Win32Exception());
    }

    public void Dispose() => _drive.Dispose();

    // ---- as songs ------------------------------------------------------------------------------

    public static bool IsCd(string uri) => uri.StartsWith("cd://", StringComparison.Ordinal);

    public static IReadOnlyList<Track> Songs(char letter, CdContents contents) =>
        [.. contents.Tracks.Where(t => t.IsAudio).Select(t => new Track
        {
            Uri = $"cd://{letter}/{t.No:00}", Title = Tr($"音轨 {t.No}", $"Track {t.No}"), TrackNo = t.No, DurationMs = (long)t.Length.TotalMilliseconds,
            Codec = "CD", SampleRate = 44100, BitDepth = 16, Channels = 2, BitRate = 1411, Size = t.Sectors * (long)SectorSize,
        })];

    /// <summary>Opens a song from a CD. The drive is closed along with it.</summary>
    /// <param name="report">Reads with care when given; for files, not for playing.</param>
    public static FFmpegDecoder Open(string uri, RipReport? report = null, int offset = 0)
    {
        var drive = new CdDrive(uri[5]);
        try
        {
            var no = int.Parse(uri[7..], System.Globalization.CultureInfo.InvariantCulture);
            var track = drive.Contents.Tracks.FirstOrDefault(t => t.No == no && t.IsAudio) ?? throw new IOException(Tr("CD 上没有这一轨", "This track is not on the CD"));
            return new FFmpegDecoder(new CdStream(drive, track, report, offset, drive), "track.wav");
        }
        catch { drive.Dispose(); throw; }
    }
}

/// <summary>How careful reading went.</summary>
public sealed class RipReport
{
    /// <summary>Places that had to be read again, and those where no two readings agreed.</summary>
    public int Repeated, Doubtful;
}

/// <summary>
/// A track of a CD as a WAV file. With a report every piece is read until two readings agree; a CD has no way to tell
/// that a piece was read wrong, but wrong pieces rarely come out the same twice.
/// </summary>
public sealed class CdStream : Stream
{
    private const int Header = 44, Piece = 26, MostTries = 12; // 26 sectors is as much as every drive hands over at once
    private readonly ICdReader _disc;
    private readonly CdTrack _track;
    private readonly RipReport? _report;
    private readonly IDisposable? _owned;
    private readonly long _shift;
    private readonly byte[] _header = new byte[Header];
    private readonly byte[] _piece = new byte[Piece * CdDrive.SectorSize];
    private long _pieceAt = long.MinValue, _at;

    /// <param name="offset">Samples the drive is off by; read that much later.</param>
    public CdStream(ICdReader disc, CdTrack track, RipReport? report = null, int offset = 0, IDisposable? owned = null)
    {
        (_disc, _track, _report, _owned, _shift) = (disc, track, report, owned, offset * 4L);
        var size = track.Sectors * (long)CdDrive.SectorSize;
        "RIFF"u8.CopyTo(_header);
        BinaryPrimitives.WriteUInt32LittleEndian(_header.AsSpan(4), (uint)(size + 36));
        "WAVEfmt "u8.CopyTo(_header.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(_header.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(_header.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(_header.AsSpan(22), 2);
        BinaryPrimitives.WriteInt32LittleEndian(_header.AsSpan(24), 44100);
        BinaryPrimitives.WriteInt32LittleEndian(_header.AsSpan(28), 176400);
        BinaryPrimitives.WriteInt16LittleEndian(_header.AsSpan(32), 4);
        BinaryPrimitives.WriteInt16LittleEndian(_header.AsSpan(34), 16);
        "data"u8.CopyTo(_header.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(_header.AsSpan(40), (uint)size);
        Length = Header + size;
    }

    public override long Length { get; }
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Position { get => _at; set => _at = value; }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override int Read(Span<byte> buffer)
    {
        if (_at >= Length || buffer.Length == 0) return 0;
        int n;
        if (_at < Header)
        {
            n = (int)Math.Min(buffer.Length, Header - _at);
            _header.AsSpan((int)_at, n).CopyTo(buffer);
        }
        else
        {
            var on = _track.First * (long)CdDrive.SectorSize + _at - Header + _shift; // the place on the disc
            var start = Math.DivRem(on, _piece.Length, out var within);
            if (within < 0) { start--; within += _piece.Length; }
            if (_pieceAt != start) { Fetch((int)(start * Piece)); _pieceAt = start; }
            n = (int)Math.Min(Math.Min(buffer.Length, Length - _at), _piece.Length - within);
            _piece.AsSpan((int)within, n).CopyTo(buffer);
        }
        _at += n;
        return n;
    }

    /// <summary>What lies before or behind the music is silence.</summary>
    private void Fetch(int sector)
    {
        _pieceAt = long.MinValue;
        Array.Clear(_piece);
        var from = Math.Max(0, sector);
        var to = Math.Min(sector + Piece, _disc.Contents.LeadOut);
        if (to <= from) return;
        var target = _piece.AsSpan((from - sector) * CdDrive.SectorSize, (to - from) * CdDrive.SectorSize);
        if (_report is null) { _disc.Read(from, to - from, target); return; }

        var readings = new List<byte[]>();
        for (var tries = 0; tries < MostTries; tries++)
        {
            var now = new byte[target.Length];
            try { _disc.Read(from, to - from, now); }
            catch (IOException) when (tries < MostTries - 1) { continue; }
            if (readings.Any(r => r.AsSpan().SequenceEqual(now)))
            {
                now.CopyTo(target);
                if (tries > 1) _report.Repeated++;
                return;
            }
            readings.Add(now);
            Distract(from);
        }
        _report.Repeated++;
        _report.Doubtful++;
        throw new IOException(Tr("CD 重复读取结果不一致，已停止抓取此轨", "CD readings disagree. This track was not saved."));
    }

    /// <summary>Drives remember what they read last. Reading far away makes them look at the disc again.</summary>
    private void Distract(int sector)
    {
        var away = sector > _disc.Contents.LeadOut / 2 ? Math.Max(0, sector - 3000) : Math.Min(sector + 3000, _disc.Contents.LeadOut - Piece);
        if (away < 0) return;
        try { for (var i = 0; i < 4; i++) if (away + (i + 1) * Piece <= _disc.Contents.LeadOut) _disc.Read(away + i * Piece, Piece, new byte[Piece * CdDrive.SectorSize]); }
        catch (IOException) { }
    }

    public override long Seek(long offset, SeekOrigin origin) => _at = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _at + offset, _ => Length + offset };
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (disposing) _owned?.Dispose(); base.Dispose(disposing); }
}
