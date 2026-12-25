using OldPlayer.Core.Audio;
using OldPlayer.Core.Cast;
using OldPlayer.Core.Library;
using OldPlayer.Core.Sources;

namespace OldPlayer.Tests;

public class Step3Tests
{
    [Fact]
    public void YearReport_AggregatesMonthlyAndTopStats()
    {
        using var db = new LibraryDb(":memory:");
        db.Upsert([
            new Track { Uri = @"C:\m\a.flac", Title = "Alpha", Artist = "Artist1", Album = "Alb1", Genre = "Rock", DurationMs = 180_000 },
            new Track { Uri = @"C:\m\b.flac", Title = "Beta", Artist = "Artist2", Album = "Alb2", Genre = "Jazz", DurationMs = 180_000 },
        ]);
        var all = db.AllTracks();
        var t1 = all.First(t => t.Title == "Alpha");
        var t2 = all.First(t => t.Title == "Beta");
        var jan = new DateTimeOffset(new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Local)).ToUnixTimeMilliseconds();
        var mar = new DateTimeOffset(new DateTime(2026, 3, 20, 12, 0, 0, DateTimeKind.Local)).ToUnixTimeMilliseconds();
        db.ImportHistory([
            new HistoryRow(t1.Id, jan, 180_000),
            new HistoryRow(t1.Id, jan + 10_000, 180_000),
            new HistoryRow(t2.Id, mar, 120_000),
        ]);

        var report = YearReport.Build(db, 2026);
        Assert.Equal(3, report.TotalPlays);
        Assert.Equal(480_000L, report.TotalMs);
        Assert.Equal(2, report.UniqueTracks);
        Assert.Equal(2, report.UniqueArtists);
        Assert.Equal(2, report.MonthlyPlays[0]);
        Assert.Equal(1, report.MonthlyPlays[2]);
        Assert.Equal("Artist1", report.TopArtists[0].Label);
        Assert.Equal("Rock", report.TopGenre);
        Assert.Contains(2026, report.AvailableYears);
    }

    [Fact]
    public void AutoEqParser_AndParametricEq_WorkCorrectly()
    {
        var txt = """
            Preamp: -6.2 dB
            Filter 1: ON LSC Fc 105 Hz Gain 4.5 dB Q 0.70
            Filter 2: ON PK Fc 1000 Hz Gain -3.0 dB Q 1.41
            Filter 3: OFF HSC Fc 10000 Hz Gain 2.0 dB Q 0.70
            """;
        var profile = AutoEqParser.Parse(txt, "HD600");
        Assert.Equal("HD600", profile.Name);
        Assert.Equal(-6.2, profile.PreampDb, 3);
        Assert.Equal(3, profile.Bands.Count);
        Assert.Equal(FilterKind.LowShelf, profile.Bands[0].Kind);
        Assert.True(profile.Bands[0].Enabled);
        Assert.Equal(FilterKind.Peaking, profile.Bands[1].Kind);
        Assert.Equal(FilterKind.HighShelf, profile.Bands[2].Kind);
        Assert.False(profile.Bands[2].Enabled);

        // Verify peaking +12 dB at 1 kHz boosts a 1 kHz sine wave.
        const int rate = 48000;
        var eq = new ParametricEqualizer(rate, 1);
        eq.Set(true, 0, [new ParametricBand(FilterKind.Peaking, 1000, 12, 1.41)]);
        var buf = new float[rate / 10];
        for (var i = 0; i < buf.Length; i++) buf[i] = 0.1f * (float)Math.Sin(2 * Math.PI * 1000 * i / rate);
        eq.Process(buf);
        var rms = Math.Sqrt(buf.Skip(buf.Length / 2).Average(x => (double)x * x));
        Assert.True(rms > 0.2, $"Expected boosted RMS > 0.2, got {rms}");
    }

    [Fact]
    public void CastProtocol_MediaServerRangeDlnaAndCastV2Protobuf()
    {
        Assert.Equal((10L, 19L), CastMediaServer.ParseRange("bytes=10-19", 100));
        Assert.Equal((90L, 99L), CastMediaServer.ParseRange("bytes=-10", 100));
        Assert.Equal((50L, 99L), CastMediaServer.ParseRange("bytes=50-", 100));
        Assert.Null(CastMediaServer.ParseRange("bytes=200-300", 100));

        var xml = """
            <root><device><friendlyName>Living Room</friendlyName><UDN>uuid:123</UDN>
              <serviceList><service>
                <serviceType>urn:schemas-upnp-org:service:AVTransport:1</serviceType>
                <controlURL>/ctrl</controlURL>
              </service></serviceList>
            </device></root>
            """;
        var dev = DlnaCaster.ParseDeviceXml("http://192.168.1.5:8080/desc.xml", xml);
        Assert.NotNull(dev);
        Assert.Equal("Living Room", dev.Name);
        Assert.Equal("http://192.168.1.5:8080/ctrl", dev.ControlUrl);

        var encoded = ChromecastCaster.EncodeMessage("sender-0", "receiver-0", "urn:x-cast:com.google.cast.receiver", """{"type":"PING"}""");
        var (ns, payload) = ChromecastCaster.DecodeMessage(encoded);
        Assert.Equal("urn:x-cast:com.google.cast.receiver", ns);
        Assert.Equal("""{"type":"PING"}""", payload);
    }

    [Fact]
    public async Task WebDavSync_MergesRemoteAndLocalDeterministically()
    {
        using var localDb = new LibraryDb(":memory:");
        localDb.Upsert([new Track { Uri = @"C:\m\song.flac", Title = "Song", Artist = "Artist", Album = "Alb", DurationMs = 180_000 }]);
        var t = localDb.AllTracks().Single();
        localDb.SetRating(t.Id, 4);
        localDb.RecordPlay(t.Id, 180_000);
        var p1 = localDb.CreatePlaylist("Mix");
        localDb.SetPlaylist(p1, [t.Id]);

        using var remoteDb = new LibraryDb(":memory:");
        remoteDb.Upsert([new Track { Uri = "/phone/song.flac", Title = "Song", Artist = "Artist", Album = "Alb", DurationMs = 180_000 }]);
        var rt = remoteDb.AllTracks().Single();
        remoteDb.SetLyricOffset(rt.Id, -400);
        remoteDb.RecordPlay(rt.Id, 180_000);
        remoteDb.RecordPlay(rt.Id, 180_000);
        remoteDb.CreateSmartPlaylist("Favs", new SmartSpec(true, [new("rating", ">=", "4")]).ToJson());
        var remoteJson = WebDavSync.Serialize(WebDavSync.ExportLocal(remoteDb));

        string? uploaded = null;
        var summary = await WebDavSync.SyncAsync(
            localDb, "https://dav.example.com/sync", "u", "p", CancellationToken.None,
            (_, _) => Task.FromResult<string?>(remoteJson),
            (_, body, _) => { uploaded = body; return Task.CompletedTask; });

        Assert.NotNull(uploaded);
        Assert.Equal(1, summary.TracksMerged);
        Assert.Equal(1, summary.SmartPlaylistsMerged);
        var after = localDb.AllTracks().Single();
        Assert.Equal(4, after.Rating);
        Assert.Equal(2, after.PlayCount); // max(1, 2)
        Assert.Equal(-400, after.LyricOffsetMs);
    }
}
