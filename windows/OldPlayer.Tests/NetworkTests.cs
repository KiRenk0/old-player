using System.Diagnostics;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;
using OldPlayer.Core.Sources;

namespace OldPlayer.Tests;

public sealed class NetworkTests : IDisposable
{
    private static readonly string Tools = Environment.GetEnvironmentVariable("OP_TOOLS_WIN") ?? @"F:\oldplayer-tools";
    private static readonly string Samples = Path.Combine(Tools, "samples");
    private static readonly Dictionary<string, (long, long)> Nothing = [];
    private readonly string _folder = Directory.CreateTempSubdirectory("op-net").FullName;
    private readonly string _music, _cache;

    static NetworkTests() => FFmpegDecoder.Initialize(Path.Combine(Tools, "ffmpeg-win", "bin"));

    public NetworkTests()
    {
        (_music, _cache) = (Path.Combine(_folder, "music"), Path.Combine(_folder, "cache"));
        var album = Directory.CreateDirectory(Path.Combine(_music, "合辑 #1 & 100%", "碟一")).FullName;
        File.Copy(Path.Combine(Samples, "ref.wav"), Path.Combine(album, "第一首 [50%] + ?.wav".Replace("?", "？")));
        File.Copy(Path.Combine(Samples, "lyr", "song.flac"), Path.Combine(album, "song.flac"));
        File.Copy(Path.Combine(Samples, "lyr", "song.lrc"), Path.Combine(album, "song.lrc"));
        File.WriteAllText(Path.Combine(album, "说明.txt"), "不是歌");
    }

    private static SourceConfig Config(TestServer s, SourceKind kind, string? password = null) => new("net", kind, "测试",
        kind == SourceKind.WebDav ? s.Address + "/dav" : s.Address, TestServer.User, SourceConfig.Protect(password ?? TestServer.Password));

    private static async Task<List<(string Uri, Track? Fresh)>> All(IMediaSource s, Dictionary<string, (long, long)> known)
    {
        var all = new List<(string, Track?)>();
        await foreach (var x in s.EnumerateAsync(known, default)) all.Add(x);
        return all;
    }

    private static byte[] Hash(Stream s) { using (s) return System.Security.Cryptography.SHA256.HashData(s); }

    [Theory]
    [InlineData(SourceKind.WebDav)]
    [InlineData(SourceKind.Subsonic)]
    public async Task Lists_plays_and_seeks_like_a_local_file(SourceKind kind)
    {
        using var server = new TestServer(_music);
        using var source = SourceFactory.Create(Config(server, kind), _cache);
        await source.TestAsync(default);
        var songs = await All(source, Nothing);
        Assert.Equal(2, songs.Count);
        var song = songs.Single(s => s.Uri.EndsWith("flac")).Fresh!;
        var local = Path.Combine(_music, "合辑 #1 & 100%", "碟一", "song.flac");
        Assert.True(song.DurationMs > 0);

        var path = SourceUri.Parse(song.Uri).Path;
        Assert.Equal(Hash(File.OpenRead(local)), Hash(source.Open(path)));
        using var there = new FFmpegDecoder(source.Open(path), path);
        using var here = new FFmpegDecoder(local);
        there.Seek(TimeSpan.FromSeconds(2));
        here.Seek(TimeSpan.FromSeconds(2));
        float[] a = new float[4096 * there.OutputChannels], b = new float[a.Length];
        Assert.Equal(here.Read(b), there.Read(a));
        Assert.Equal(b, a);
        Assert.NotNull(await source.LyricsAsync(path, default));
    }

    [Fact]
    public async Task Tags_come_from_the_song_and_a_second_scan_reads_nothing()
    {
        TagService.Write(Path.Combine(_music, "合辑 #1 & 100%", "碟一", "song.flac"), new TagEdit { Title = "远方", Artist = "甲 / 乙", Album = "云" });
        using var server = new TestServer(_music);
        using var source = SourceFactory.Create(Config(server, SourceKind.WebDav), _cache);
        var first = await All(source, Nothing);
        var song = first.Single(s => s.Uri.EndsWith("flac")).Fresh!;
        Assert.Equal(("远方", "甲 / 乙", "云"), (song.Title, song.Artist, song.Album));
        Assert.Equal("碟一", first.Single(s => s.Uri.EndsWith("wav")).Fresh!.Album);
        Assert.False(Directory.Exists(_cache)); // scanning leaves nothing on disk

        server.Requests.Clear();
        var known = first.ToDictionary(s => s.Uri, s => (s.Fresh!.Size, s.Fresh.ModifiedAt));
        Assert.All(await All(source, known), s => Assert.Null(s.Fresh));
        Assert.DoesNotContain(server.Requests, r => r.StartsWith("GET"));
    }

    [Theory]
    [InlineData(SourceKind.WebDav)]
    [InlineData(SourceKind.Subsonic)]
    public async Task A_wrong_password_is_explained(SourceKind kind)
    {
        using var server = new TestServer(_music);
        using var source = SourceFactory.Create(Config(server, kind, "wrong"), _cache);
        var e = await Assert.ThrowsAnyAsync<Exception>(() => source.TestAsync(default));
        Assert.True(e is UnauthorizedAccessException or InvalidOperationException, e.ToString());
    }

    [Fact]
    public void A_server_without_ranges_still_allows_seeking()
    {
        using var server = new TestServer(_music) { IgnoreRanges = true };
        using var source = SourceFactory.Create(Config(server, SourceKind.WebDav), _cache);
        using var s = source.Open("合辑 #1 & 100%/碟一/song.flac");
        var local = File.ReadAllBytes(Path.Combine(_music, "合辑 #1 & 100%", "碟一", "song.flac"));
        s.Position = s.Length - 100;
        var end = new byte[100];
        s.ReadExactly(end);
        Assert.Equal(local[^100..], end);
    }

    [Fact]
    public void Broken_transfers_are_repeated_and_the_cache_follows_changes()
    {
        var file = Path.Combine(_music, "song.flac");
        File.Copy(Path.Combine(Samples, "lyr", "song.flac"), file);
        using var server = new TestServer(_music) { Breaks = 2 };
        using var source = SourceFactory.Create(Config(server, SourceKind.WebDav), _cache);
        Assert.Equal(Hash(File.OpenRead(file)), Hash(source.Open("song.flac")));

        var sent = Interlocked.Read(ref server.BytesSent);
        Assert.Equal(Hash(File.OpenRead(file)), Hash(source.Open("song.flac")));
        Assert.Equal(sent + 1, Interlocked.Read(ref server.BytesSent)); // the check for a new version only

        var data = File.ReadAllBytes(file);
        data[^1000] ^= 0xFF; // same length, other content
        File.WriteAllBytes(file, data);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(5));
        Assert.Equal(Hash(File.OpenRead(file)), Hash(source.Open("song.flac")));
    }

    [Fact]
    public async Task Waiting_for_a_dead_connection_can_be_called_off()
    {
        using var server = new TestServer(_music) { Stall = true };
        using var source = SourceFactory.Create(Config(server, SourceKind.WebDav), _cache);
        using var stop = new CancellationTokenSource(300);
        var clock = Stopwatch.StartNew();
        await Task.Run(() => Assert.ThrowsAny<OperationCanceledException>(() => new FFmpegDecoder(source.Open("合辑 #1 & 100%/碟一/song.flac", stop.Token), "x.flac")));
        Assert.InRange(clock.ElapsedMilliseconds, 200, 3000);
    }

    [Fact]
    public void A_connection_lost_in_mid_song_is_an_error_not_the_end()
    {
        var input = new Dying(File.ReadAllBytes(Path.Combine(Samples, "lyr", "song.flac")));
        using var d = new FFmpegDecoder(input, "x.flac");
        input.Dead = true;
        var block = new float[4096 * d.OutputChannels];
        Assert.Throws<IOException>(() => { while (d.Read(block) > 0) { } });
    }

    private sealed class Dying(byte[] data) : MemoryStream(data)
    {
        public bool Dead;
        public override int Read(Span<byte> buffer) => Dead ? throw new IOException("断开") : base.Read(buffer);
    }

    public void Dispose() => Directory.Delete(_folder, true);
}
