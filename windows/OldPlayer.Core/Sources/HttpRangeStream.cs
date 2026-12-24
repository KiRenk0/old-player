using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace OldPlayer.Core.Sources;

/// <summary>
/// Seekable view of an HTTP resource, read in blocks by range request. Playback keeps the blocks on disk, so seeking
/// back or replaying costs nothing, and fetches a little ahead. Tag scanning keeps them in memory only.
/// </summary>
public sealed partial class HttpRangeStream : Stream
{
    private const int Block = 256 * 1024;
    private const int Attempts = 3;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private readonly HttpClient _http;
    private readonly Func<HttpRequestMessage> _request;
    private readonly CancellationTokenSource _life;
    private readonly int _ahead;
    private readonly Dictionary<long, Task> _blocks = []; // here already, or on the way
    private readonly Dictionary<long, byte[]> _memory = [];
    private readonly string _file = "", _stamp;
    private readonly SafeFileHandle? _disk;
    private long _position;

    /// <param name="cacheFolder">Null keeps everything in memory.</param>
    /// <param name="ahead">How many blocks to fetch before they are asked for.</param>
    public HttpRangeStream(HttpClient http, Func<HttpRequestMessage> request, string cacheKey, string? cacheFolder, int ahead = 0,
        CancellationToken cancel = default)
    {
        (_http, _request, _ahead) = (http, request, ahead);
        _life = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        try
        {
            var (stamp, have) = ("", Array.Empty<long>());
            if (cacheFolder != null)
            {
                Directory.CreateDirectory(cacheFolder);
                _file = Path.Combine(cacheFolder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cacheKey)))[..32]);
                _disk = File.OpenHandle(_file + ".dat", FileMode.OpenOrCreate, FileAccess.ReadWrite,
                    FileShare.ReadWrite | FileShare.Delete, FileOptions.RandomAccess);
                MakeSparse(_disk);
                (stamp, have) = ReadMap(_file);
            }
            (Length, _stamp) = Task.Run(() => FirstAsync(stamp, have)).GetAwaiter().GetResult();
            if (_disk != null) File.SetLastAccessTimeUtc(_file + ".dat", DateTime.UtcNow);
        }
        catch
        {
            _disk?.Dispose();
            _life.Dispose();
            throw;
        }
    }

    public override long Length { get; }
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Position { get => _position; set => _position = value; }

    /// <summary>The first answer tells length and version, and brings the first block along unless it is cached.</summary>
    private async Task<(long, string)> FirstAsync(string knownStamp, long[] have)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var limit = Limit();
            try
            {
                using var request = _request();
                request.Headers.Range = new RangeHeaderValue(0, have.Contains(0) ? 0 : Block - 1);
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                Http.Check(response);
                // Subsonic reports errors as a normal answer with a text body.
                if (response.Content.Headers.ContentType?.MediaType is "application/json" or "application/xml" or "text/xml" or "text/html")
                    throw new FileNotFoundException(Tr("服务器没有返回这首歌的内容", "The server did not send this song"));
                var whole = response.StatusCode != HttpStatusCode.PartialContent;
                var length = whole ? response.Content.Headers.ContentLength ?? -1
                    : response.Content.Headers.ContentRange?.Length ?? throw new IOException(Tr("服务器没有说明文件长度", "The server did not tell the file's length"));
                var stamp = $"{length}|{response.Headers.ETag?.Tag ?? response.Content.Headers.LastModified?.ToString("O", CultureInfo.InvariantCulture)}";
                if (stamp == knownStamp) foreach (var b in have) _blocks[b] = Task.CompletedTask;
                if (!whole)
                {
                    if (!_blocks.ContainsKey(0) && !have.Contains(0))
                    {
                        await StoreAsync(0, await ReadAsync(response, (int)Math.Min(Block, length), limit.Token), limit.Token);
                        _blocks[0] = Task.CompletedTask;
                    }
                    return (length, stamp);
                }

                // The server ignores ranges, so take the whole file once and serve seeks from the cache.
                if (length > 0 && _blocks.Count == (length + Block - 1) / Block) return (length, stamp);
                limit.CancelAfter(Timeout.InfiniteTimeSpan);
                await using var body = await response.Content.ReadAsStreamAsync(limit.Token);
                long total = 0;
                for (var b = 0L; ; b++)
                {
                    var data = new byte[Block];
                    limit.CancelAfter(Patience);
                    var n = await body.ReadAtLeastAsync(data, Block, false, limit.Token);
                    if (n > 0) { await StoreAsync(b, data[..n], limit.Token); _blocks[b] = Task.CompletedTask; }
                    total += n;
                    if (n < Block) break;
                }
                if (length >= 0 && total != length) throw new IOException(Tr("文件没有下载完整", "The file was not downloaded completely"));
                return (total, stamp);
            }
            catch (Exception e) when (WorthRetry(e, attempt)) { await Task.Delay(300 * attempt, _life.Token); }
            catch (OperationCanceledException) when (!_life.IsCancellationRequested) { throw new IOException(Tr("网络连接超时", "The network connection timed out")); }
        }
    }

    private CancellationTokenSource Limit()
    {
        var limit = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        limit.CancelAfter(Patience);
        return limit;
    }

    private bool WorthRetry(Exception e, int attempt) => attempt < Attempts && !_life.IsCancellationRequested
        && e is (HttpRequestException or OperationCanceledException or IOException) and not FileNotFoundException;

    private static async Task<byte[]> ReadAsync(HttpResponseMessage response, int count, CancellationToken cancel)
    {
        var data = new byte[count];
        await using var body = await response.Content.ReadAsStreamAsync(cancel);
        await body.ReadExactlyAsync(data, cancel);
        return data;
    }

    private async ValueTask StoreAsync(long block, byte[] data, CancellationToken cancel)
    {
        if (_disk != null) await RandomAccess.WriteAsync(_disk, data, block * Block, cancel);
        else lock (_memory) _memory[block] = data;
    }

    private Task Need(long block)
    {
        lock (_blocks)
        {
            if (_blocks.TryGetValue(block, out var t) && !t.IsFaulted && !t.IsCanceled) return t;
            return _blocks[block] = Task.Run(() => FetchAsync(block));
        }
    }

    private async Task FetchAsync(long block)
    {
        var from = block * Block;
        var to = Math.Min(Length, from + Block) - 1;
        for (var attempt = 1; ; attempt++)
        {
            using var limit = Limit();
            try
            {
                using var request = _request();
                request.Headers.Range = new RangeHeaderValue(from, to);
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                Http.Check(response);
                if (response.StatusCode != HttpStatusCode.PartialContent || response.Content.Headers.ContentRange?.From != from)
                    throw new IOException(Tr("服务器没有按要求返回文件片段", "The server did not send the requested part of the file"));
                await StoreAsync(block, await ReadAsync(response, (int)(to - from + 1), limit.Token), limit.Token);
                return;
            }
            catch (Exception e) when (WorthRetry(e, attempt)) { await Task.Delay(300 * attempt, _life.Token); }
            catch (OperationCanceledException) when (!_life.IsCancellationRequested) { throw new IOException(Tr("网络连接超时", "The network connection timed out")); }
        }
    }

    public override int Read(Span<byte> buffer)
    {
        if (_position < 0 || _position >= Length || buffer.Length == 0) return 0;
        _life.Token.ThrowIfCancellationRequested();
        var block = _position / Block;
        var wanted = Need(block);
        for (var i = 1; i <= _ahead && (block + i) * Block < Length; i++) _ = Need(block + i);
        wanted.GetAwaiter().GetResult();

        var n = (int)Math.Min(buffer.Length, Math.Min((block + 1) * Block, Length) - _position);
        if (_disk != null) n = RandomAccess.Read(_disk, buffer[..n], _position);
        else
        {
            byte[] data;
            lock (_memory) data = _memory[block];
            data.AsSpan((int)(_position - block * Block), n).CopyTo(buffer);
        }
        _position += n;
        return n;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override long Seek(long offset, SeekOrigin origin) => _position = origin switch
    {
        SeekOrigin.Begin => offset, SeekOrigin.Current => _position + offset, _ => Length + offset,
    };
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_life.IsCancellationRequested) _life.Cancel();
        if (disposing && _disk is { IsClosed: false })
        {
            List<long> have;
            lock (_blocks) have = [.. _blocks.Where(b => b.Value.IsCompletedSuccessfully).Select(b => b.Key)];
            try
            {
                var (stamp, others) = ReadMap(_file); // a cover may have been read from the same file meanwhile
                File.WriteAllLines(_file + ".map", have.Union(stamp == _stamp ? others : []).Order()
                    .Select(b => b.ToString(CultureInfo.InvariantCulture)).Prepend(_stamp));
            }
            catch (IOException) { /* only costs fetching it again */ }
            _disk.Dispose();
        }
        base.Dispose(disposing);
    }

    // ---- cache files ---------------------------------------------------------------------------

    /// <summary>First line is the version of the file on the server, then one block number a line.</summary>
    private static (string Stamp, long[] Have) ReadMap(string file)
    {
        try
        {
            var lines = File.ReadAllLines(file + ".map");
            if (lines.Length > 0) return (lines[0], [.. lines.Skip(1).Select(l => long.Parse(l, CultureInfo.InvariantCulture))]);
        }
        catch (Exception e) when (e is IOException or FormatException) { }
        return ("", []);
    }

    /// <summary>Without this, writing near the end of a song would fill everything before it with zeros.</summary>
    private static void MakeSparse(SafeFileHandle file) => DeviceIoControl(file, 0x900C4, 0, 0, 0, 0, out _, 0);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle file, uint code, nint input, int inputSize, nint output, int outputSize, out int returned, nint overlapped);

    /// <summary>Deletes the least recently used files until the folder fits.</summary>
    public static void Trim(string folder, long maxBytes)
    {
        if (!Directory.Exists(folder)) return;
        long total = 0;
        foreach (var f in new DirectoryInfo(folder).GetFiles("*.dat").OrderByDescending(f => f.LastAccessTimeUtc))
        {
            total += Math.Min(f.Length, (long)ReadMap(Path.ChangeExtension(f.FullName, null)).Have.Length * Block);
            if (total <= maxBytes) continue;
            try
            {
                f.Delete();
                File.Delete(Path.ChangeExtension(f.FullName, ".map"));
            }
            catch (IOException) { /* playing right now */ }
        }
    }
}

internal static class Http
{
    /// <summary>Turns a refusal into words the user can act on.</summary>
    public static void Check(HttpResponseMessage r)
    {
        if (r.IsSuccessStatusCode) return;
        throw r.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new UnauthorizedAccessException(Tr("用户名或密码不正确，或没有访问权限", "Wrong user name or password, or no permission")),
            HttpStatusCode.NotFound or HttpStatusCode.Gone => new FileNotFoundException(Tr("服务器上找不到这个地址或文件", "The server does not have this address or file")),
            HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented => new NotSupportedException(Tr("这个地址不提供这种服务", "This address does not offer this service")),
            HttpStatusCode.RequestedRangeNotSatisfiable => new FileNotFoundException(Tr("服务器上的文件是空的", "The file on the server is empty")),
            var code => new HttpRequestException(Tr($"服务器返回错误 {(int)code}", $"The server returned error {(int)code}")),
        };
    }
}
