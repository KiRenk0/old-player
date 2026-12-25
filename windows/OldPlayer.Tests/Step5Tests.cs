using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using OldPlayer.Core.Library;
using OldPlayer.Core.Plugins;
using OldPlayer.Core.Sources;
using OldPlayer.Core.Visuals;

namespace OldPlayer.Tests;

public sealed class Step5Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"op-s5-{Guid.NewGuid():N}");
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact]
    public void LocalStats_SummarizesRangesUniqueCountsActiveDaysAndGenres()
    {
        var anchor = new DateTimeOffset(new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Local));
        var tracks = new List<Track>
        {
            new() { Id = 1, Uri = "a.flac", Title = "Alpha", Artist = "Band A", Album = "One", Genre = "Rock" },
            new() { Id = 2, Uri = "b.flac", Title = "Beta", Artist = "Band B", Album = "Two", Genre = "Jazz" },
            new() { Id = 3, Uri = "c.flac", Title = "Gamma", Artist = "Band A", Album = "One", Genre = "Rock" },
        };
        var history = new List<HistoryRow>
        {
            new(1, anchor.AddDays(-2).ToUnixTimeMilliseconds(), 180_000),
            new(1, anchor.AddDays(-2).AddHours(1).ToUnixTimeMilliseconds(), 180_000),
            new(3, anchor.AddDays(-1).ToUnixTimeMilliseconds(), 200_000),
            new(2, anchor.AddDays(-20).ToUnixTimeMilliseconds(), 240_000),
            new(2, anchor.AddDays(-120).ToUnixTimeMilliseconds(), 300_000),
            new(2, anchor.AddYears(-2).ToUnixTimeMilliseconds(), 400_000),
        };

        var d7 = LocalStats.Summarize(tracks, history, StatsRange.Days7, anchor);
        Assert.Equal(3, d7.PeriodPlays);
        Assert.Equal(2, d7.UniqueTracks);
        Assert.Equal(1, d7.UniqueArtists);
        Assert.Equal(2, d7.ActiveDays);
        Assert.Equal(6, d7.AllTimePlays);
        Assert.Equal("Band A", d7.TopArtists[0].Label);
        Assert.Equal(3, d7.TopArtists[0].Plays);
        Assert.Equal("Rock", d7.TopGenres[0].Label);

        var d30 = LocalStats.Summarize(tracks, history, StatsRange.Days30, anchor);
        Assert.Equal(4, d30.PeriodPlays);
        Assert.Equal(3, d30.UniqueTracks);
        Assert.Equal(2, d30.UniqueArtists);
        Assert.Equal(3, d30.ActiveDays);

        var year = LocalStats.Summarize(tracks, history, StatsRange.ThisYear, anchor);
        Assert.Equal(5, year.PeriodPlays);

        var all = LocalStats.Summarize(tracks, history, StatsRange.All, anchor);
        Assert.Equal(6, all.PeriodPlays);
        Assert.Equal(all.AllTimeMs, all.PeriodMs);
        // Both have 3 plays; Band B has more listening time (940s vs 560s).
        Assert.Equal("Band B", all.TopArtists[0].Label);
        Assert.Equal("Band A", all.TopArtists[1].Label);
    }

    [Fact]
    public void LastFmClient_SignIsDeterministicAndSkipsFormat()
    {
        var p = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["method"] = "auth.getMobileSession",
            ["api_key"] = "key123",
            ["username"] = "alice",
            ["password"] = "secret",
            ["format"] = "json",
        };
        const string expectedInput = "api_keykey123methodauth.getMobileSessionpasswordsecretusernamealiceMYSECRET";
        var expected = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(expectedInput)));
        Assert.Equal(expected, LastFmClient.Sign(p, "MYSECRET"));
    }

    [Fact]
    public async Task LastFm_AuthNowPlayingOfflineQueueAuthErrorAndStatsWork()
    {
        using var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        var port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();

        var url = $"http://127.0.0.1:{port}/2.0/";
        using var http = new HttpListener();
        http.Prefixes.Add($"http://127.0.0.1:{port}/");
        http.Start();

        var mode = "ok";
        var calls = new List<string>();
        var cts = new CancellationTokenSource();
        var server = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await http.GetContextAsync(); }
                catch { break; }
                string body;
                var code = 200;
                if (ctx.Request.HttpMethod == "POST")
                {
                    using var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    var form = await sr.ReadToEndAsync();
                    calls.Add(form);
                    if (form.Contains("method=auth.getMobileSession"))
                        body = """{"session":{"name":"Alice","key":"SK-999"}}""";
                    else if (form.Contains("method=track.updateNowPlaying"))
                        body = """{"nowplaying":{"track":{"#text":"Alpha"}}}""";
                    else if (form.Contains("method=track.scrobble"))
                    {
                        if (mode == "fail500") { code = 500; body = "not json"; }
                        else if (mode == "auth9") body = """{"error":9,"message":"Invalid session key"}""";
                        else body = """{"scrobbles":{"@attr":{"accepted":1,"ignored":0}}}""";
                    }
                    else body = "{}";
                }
                else
                {
                    var q = ctx.Request.RawUrl ?? "";
                    calls.Add(q);
                    if (q.Contains("user.getInfo"))
                        body = """{"user":{"name":"Alice","playcount":"1234"}}""";
                    else if (q.Contains("user.getTopArtists"))
                        // Single object instead of array (common Last.fm quirk)
                        body = """{"topartists":{"artist":{"name":"Solo Artist","playcount":"42"}}}""";
                    else if (q.Contains("user.getTopTracks"))
                        body = """{"toptracks":{"track":[{"name":"Song One","artist":{"name":"Solo Artist"},"playcount":"10","duration":"200"}]}}""";
                    else if (q.Contains("user.getTopAlbums"))
                        body = """{"topalbums":{"album":[{"name":"Album One","artist":{"#text":"Solo Artist"},"playcount":"8"}]}}""";
                    else if (q.Contains("user.getRecentTracks"))
                        body = """{"recenttracks":{"track":[{"name":"Song One","artist":{"#text":"Solo Artist"},"album":{"#text":"Album One"},"@attr":{"nowplaying":"true"}},{"name":"Song Two","artist":{"#text":"Other"},"album":{"#text":"Alb 2"},"date":{"uts":"1700000000"}}]}}""";
                    else body = "{}";
                }
                var bytes = Encoding.UTF8.GetBytes(body);
                ctx.Response.StatusCode = code;
                ctx.Response.ContentType = "application/json";
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes);
                ctx.Response.Close();
            }
        });

        try
        {
            var client = new LastFmClient(baseUrl: url);
            var (sk, name) = await client.AuthenticateAsync("k", "s", "alice", "pw");
            Assert.Equal("SK-999", sk);
            Assert.Equal("Alice", name);

            var cfg = new LastFmConfig(true, true, "k", "s", name, sk);
            var track = new Track { Id = 1, Uri = "a.flac", Title = "Alpha", Artist = "Band", Album = "Rec", DurationMs = 180_000, TrackNo = 2 };
            var scrobbler = new LastFmScrobbler(Path.Combine(_dir, "lfm.json"), client);
            await scrobbler.OnTrackStartedAsync(cfg, track);
            Assert.Contains(calls, c => c.Contains("method=track.updateNowPlaying"));

            // Short tracks (< 30s) must be skipped.
            var shortRes = await scrobbler.EnqueueAndFlushAsync(cfg, track with { DurationMs = 15_000 }, 1_700_000_000_000);
            Assert.Equal(0, shortRes.Remaining);

            // Server 500 keeps queue on disk.
            mode = "fail500";
            var failRes = await scrobbler.EnqueueAndFlushAsync(cfg, track, 1_700_000_000_000);
            Assert.Equal(1, failRes.Remaining);
            Assert.NotNull(failRes.Error);

            // Auth error code 9 preserves queue.
            mode = "auth9";
            var authRes = await scrobbler.FlushAsync(cfg);
            Assert.Equal(1, authRes.Remaining);
            Assert.Contains("Invalid session key", authRes.Error);

            // Recovery flushes queued item cleanly.
            mode = "ok";
            var okRes = await scrobbler.FlushAsync(cfg);
            Assert.Equal(1, okRes.Submitted);
            Assert.Equal(0, okRes.Remaining);
            Assert.Null(okRes.Error);

            // Fetch stats handles single-object JSON and nowplaying attr.
            var stats = await client.FetchStatsAsync("k", "Alice", "1month", 5);
            Assert.Equal("Alice", stats.User);
            Assert.Equal(1234, stats.TotalScrobbles);
            Assert.Single(stats.TopArtists);
            Assert.Equal("Solo Artist", stats.TopArtists[0].Label);
            Assert.Equal(42, stats.TopArtists[0].Plays);
            Assert.Equal("Solo Artist - Song One", stats.TopTracks[0].Label);
            Assert.Equal("Solo Artist - Album One", stats.TopAlbums[0].Label);
            Assert.True(stats.RecentTracks[0].NowPlaying);
            Assert.Equal(1700000000, stats.RecentTracks[1].PlayedAtSec);
        }
        finally
        {
            cts.Cancel();
            http.Close();
            await server;
        }
    }

    [Fact]
    public void VizQuality_ScalesLowResAndPreservesHdAndTiny()
    {
        Assert.Equal((1920, 1080), VizQuality.RenderSize(1920, 1080, false));
        Assert.Equal((356, 200), VizQuality.RenderSize(1920, 1080, true));
        Assert.Equal((298, 200), VizQuality.RenderSize(790, 530, true));
        Assert.Equal((144, 108), VizQuality.RenderSize(320, 240, true));
        Assert.Equal((40, 30), VizQuality.RenderSize(40, 30, true));
    }

    [Fact]
    public void Wmp9ThemeAndBackupVizLowResRoundTrip()
    {
        var manifest = PluginManifest.Parse("""{"api":1,"id":"wmp9-theme","name":"银色主题","version":"1.0","themes":[{"id":"classic","name":"经典银","base":"wmp9","accent":"#2a5eb8"}]}""");
        Assert.Equal("wmp9", Assert.Single(manifest.Themes).Base);

        using var db = new LibraryDb(":memory:");
        var json = Backup.ExportJson(db, new BackupSettings(Skin: "wmp9", VizLowRes: true));
        var parsed = Backup.Parse(json);
        Assert.Equal("wmp9", parsed.Settings.Skin);
        Assert.True(parsed.Settings.VizLowRes);
    }
}
