using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using OldPlayer.Core.Cast;
using OldPlayer.Core.Library;
using OldPlayer.Core.Sources;

namespace OldPlayer.Tests;

public class NetworkConnectTests
{
    private static JsonDocument LoadData()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "shared", "testdata", "network-connect.json")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "shared", "testdata", "network-connect.json")));
    }

    [Fact]
    public void Radio_playlists_and_icy_match_shared_data()
    {
        using var doc = LoadData();
        var s = doc.RootElement.GetProperty("radioPlaylists");
        var pls = RadioPlaylistParser.ParsePls(s.GetProperty("pls").GetString()!);
        var expPls = s.GetProperty("expectedPls").EnumerateArray().ToList();
        Assert.Equal(expPls.Count, pls.Count);
        for (var i = 0; i < expPls.Count; i++)
        {
            Assert.Equal(expPls[i].GetProperty("name").GetString(), pls[i].Name);
            Assert.Equal(expPls[i].GetProperty("url").GetString(), pls[i].Url);
        }

        var m3u = RadioPlaylistParser.ParseM3u(s.GetProperty("m3u").GetString()!);
        var expM3u = s.GetProperty("expectedM3u").EnumerateArray().ToList();
        Assert.Equal(expM3u.Count, m3u.Count);
        for (var i = 0; i < expM3u.Count; i++)
        {
            Assert.Equal(expM3u[i].GetProperty("name").GetString(), m3u[i].Name);
            Assert.Equal(expM3u[i].GetProperty("url").GetString(), m3u[i].Url);
        }

        var icy = RadioPlaylistParser.ParseIcy(s.GetProperty("icyMeta").GetString()!);
        Assert.NotNull(icy);
        Assert.Equal(s.GetProperty("expectedIcy").GetProperty("artist").GetString(), icy!.Artist);
        Assert.Equal(s.GetProperty("expectedIcy").GetProperty("title").GetString(), icy.Title);
    }

    [Fact]
    public void Podcast_rss_matches_shared_data()
    {
        using var doc = LoadData();
        var s = doc.RootElement.GetProperty("podcastFeeds");
        var feed = PodcastParser.Parse(s.GetProperty("rss").GetString()!, "https://pod.example.com/rss");
        Assert.Equal(s.GetProperty("expectedTitle").GetString(), feed.Title);
        Assert.Equal(s.GetProperty("expectedImage").GetString(), feed.ImageUrl);
        var exp = s.GetProperty("expectedEpisodes").EnumerateArray().ToList();
        Assert.Equal(exp.Count, feed.Items.Count);
        for (var i = 0; i < exp.Count; i++)
        {
            Assert.Equal(exp[i].GetProperty("title").GetString(), feed.Items[i].Title);
            Assert.Equal(exp[i].GetProperty("url").GetString(), feed.Items[i].AudioUrl);
            Assert.Equal(exp[i].GetProperty("durationSec").GetInt32(), feed.Items[i].DurationSeconds);
        }
    }

    [Fact]
    public void Jellyfin_items_and_ftp_lists_match_shared_data()
    {
        using var doc = LoadData();
        var jf = doc.RootElement.GetProperty("jellyfinItems");
        var tracks = ExtraSourceParsers.ParseJellyfinItems(jf.GetProperty("json").GetRawText(), "jf1");
        var expT = jf.GetProperty("expected").EnumerateArray().First();
        Assert.Single(tracks);
        Assert.Equal(expT.GetProperty("title").GetString(), tracks[0].Title);
        Assert.Equal(expT.GetProperty("artist").GetString(), tracks[0].Artist);
        Assert.Equal(expT.GetProperty("album").GetString(), tracks[0].Album);
        Assert.Equal(expT.GetProperty("trackNo").GetInt32(), tracks[0].TrackNo);
        Assert.Equal(expT.GetProperty("discNo").GetInt32(), tracks[0].DiscNo);
        Assert.Equal(expT.GetProperty("year").GetInt32(), tracks[0].Year);
        Assert.Equal(expT.GetProperty("durationMs").GetInt64(), tracks[0].DurationMs);
        Assert.Equal(expT.GetProperty("codec").GetString(), tracks[0].Codec);

        var ftp = doc.RootElement.GetProperty("ftpList");
        var unix = ExtraSourceParsers.ParseFtpUnixList(ftp.GetProperty("unix").GetString()!);
        var mlsd = ExtraSourceParsers.ParseFtpMlsd(ftp.GetProperty("mlsd").GetString()!);
        Assert.Equal(2, unix.Count);
        Assert.True(unix[0].IsFolder);
        Assert.Equal("track 01.flac", unix[1].Name);
        Assert.Equal(1048576, unix[1].Size);
        Assert.Equal(2, mlsd.Count);
        Assert.Equal("song.mp3", mlsd[1].Name);
        Assert.Equal(2048, mlsd[1].Size);
    }

    [Fact]
    public void Upnp_didl_matches_shared_data()
    {
        using var doc = LoadData();
        var s = doc.RootElement.GetProperty("upnpDidl");
        var res = UpnpMediaServerBrowser.ParseDidl(s.GetProperty("didl").GetString()!);
        Assert.Single(res.Containers);
        Assert.Equal("10", res.Containers[0].Id);
        Assert.Equal("Albums", res.Containers[0].Title);
        Assert.Single(res.Items);
        Assert.Equal("Blue Hour", res.Items[0].Title);
        Assert.Equal("The Lanterns", res.Items[0].Artist);
        Assert.Equal(243000, res.Items[0].DurationMs);
    }

    [Fact]
    public void ListenBrainz_and_discord_ipc_match_shared_data()
    {
        using var doc = LoadData();
        var lb = doc.RootElement.GetProperty("listenBrainz");
        var single = ListenBrainzClient.BuildPayloadJson("single", lb.GetProperty("artist").GetString()!, lb.GetProperty("title").GetString()!, lb.GetProperty("album").GetString()!, lb.GetProperty("durationMs").GetInt64(), lb.GetProperty("listenedAtSec").GetInt64());
        var now = ListenBrainzClient.BuildPayloadJson("playing_now", lb.GetProperty("artist").GetString()!, lb.GetProperty("title").GetString()!, lb.GetProperty("album").GetString()!, lb.GetProperty("durationMs").GetInt64());
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(lb.GetProperty("expectedSingle")), single);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(lb.GetProperty("expectedPlayingNow")), now);

        var ipc = doc.RootElement.GetProperty("discordIpc");
        var payload = System.Text.Json.JsonSerializer.Serialize(ipc.GetProperty("payload"));
        var frame = DiscordPresence.EncodeFrame(ipc.GetProperty("opcode").GetInt32(), payload);
        var expFrame = ipc.GetProperty("expectedFrame").EnumerateArray().Select(x => (byte)x.GetInt32()).ToArray();
        Assert.Equal(expFrame, frame);
        var (op, decoded) = DiscordPresence.DecodeFrame(frame);
        Assert.Equal(1, op);
        Assert.Equal(payload, decoded);
    }

    [Fact]
    public async Task Lan_remote_pairing_control_and_library_share_permissions_work_end_to_end()
    {
        var tmpFile = Path.Combine(Path.GetTempPath(), $"op-lan-{Guid.NewGuid():N}.bin");
        await File.WriteAllBytesAsync(tmpFile, Encoding.ASCII.GetBytes("0123456789ABCDEF"));
        var auth = new LanAuth("482910") { ShareLibrary = false };
        var commands = new List<string>();
        using var server = new LanRemoteServer(
            auth,
            () => new LanStatus("Night Ferry", "Northstar", "Harbour", true, 1000, 5000, 0.8f),
            commands.Add,
            () => [new Track { Id = 1, Title = "Night Ferry", Artist = "Northstar", Album = "Harbour", DurationMs = 5000, Codec = "FLAC", Uri = tmpFile }],
            id => id == 1 ? tmpFile : null);
        server.Start(0, loopbackOnly: true);
        try
        {
            using var http = new HttpClient();
            var root = $"http://127.0.0.1:{server.Port}";
            var bad = await http.GetAsync($"{root}/api/pair?code=000000");
            Assert.Equal(HttpStatusCode.Forbidden, bad.StatusCode);

            using var client = new LanLinkClient(root);
            var token = await client.PairAsync("482910", CancellationToken.None);
            Assert.NotEmpty(token);
            await client.ControlAsync("next", CancellationToken.None);
            Assert.Equal(["next"], commands);

            http.DefaultRequestHeaders.Add("X-OldPlayer-Token", token);
            var denied = await http.GetAsync($"{root}/api/library");
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

            auth.ShareLibrary = true;
            var allowed = await http.GetStringAsync($"{root}/api/library");
            Assert.Contains("Night Ferry", allowed);

            using var req = new HttpRequestMessage(HttpMethod.Get, $"{root}/api/stream/1");
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(2, 5);
            using var ranged = await http.SendAsync(req);
            Assert.Equal(HttpStatusCode.PartialContent, ranged.StatusCode);
            Assert.Equal("2345", await ranged.Content.ReadAsStringAsync());
        }
        finally
        {
            server.Stop();
            if (File.Exists(tmpFile)) File.Delete(tmpFile);
        }
    }
}
