using System.Text.Json;
using OldPlayer.Core;
using OldPlayer.Core.Library;
using OldPlayer.Core.Visuals;

namespace OldPlayer.Tests;

public class UiFeaturesTests
{
    private static JsonDocument LoadData()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "shared", "testdata", "ui-features.json")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "shared", "testdata", "ui-features.json")));
    }

    [Fact]
    public void Waveform_matches_shared_data()
    {
        using var doc = LoadData();
        foreach (var c in doc.RootElement.GetProperty("waveform").EnumerateArray())
        {
            var channels = c.GetProperty("channels").GetInt32();
            var buckets = c.GetProperty("buckets").GetInt32();
            var samples = c.GetProperty("samples").EnumerateArray().Select(x => (float)x.GetDouble()).ToArray();
            var expected = c.GetProperty("expected").EnumerateArray().Select(x => (float)x.GetDouble()).ToArray();
            var actual = WaveformPeaks.FromSamples(samples, channels, buckets);
            Assert.Equal(expected.Length, actual.Length);
            for (var i = 0; i < expected.Length; i++) Assert.InRange(MathF.Abs(expected[i] - actual[i]), 0f, 1e-4f);

            var builder = new WaveformBuilder(samples.Length / channels, buckets);
            builder.Add(samples, channels);
            var built = builder.Build();
            for (var i = 0; i < expected.Length; i++) Assert.InRange(MathF.Abs(expected[i] - built[i]), 0f, 1e-4f);
        }
    }

    [Fact]
    public void Vu_peak_matches_shared_data()
    {
        using var doc = LoadData();
        var section = doc.RootElement.GetProperty("vuPeak");
        var dt = section.GetProperty("dt").GetDouble();
        var analyser = new MeterAnalyser();
        var steps = section.GetProperty("steps").EnumerateArray().ToList();
        var expected = section.GetProperty("expected").EnumerateArray().ToList();
        for (var i = 0; i < steps.Count; i++)
        {
            var left = steps[i].GetProperty("left").EnumerateArray().Select(x => (float)x.GetDouble()).ToArray();
            var right = steps[i].GetProperty("right").EnumerateArray().Select(x => (float)x.GetDouble()).ToArray();
            var frame = analyser.Step(left, right, 44100, dt);
            var exp = expected[i];
            Assert.InRange(Math.Abs(exp.GetProperty("vuLeft").GetDouble() - frame.VuLeft), 0, 1e-3);
            Assert.InRange(Math.Abs(exp.GetProperty("vuRight").GetDouble() - frame.VuRight), 0, 1e-3);
            Assert.InRange(Math.Abs(exp.GetProperty("peakLeft").GetDouble() - frame.PeakLeft), 0, 1e-3);
            Assert.InRange(Math.Abs(exp.GetProperty("peakRight").GetDouble() - frame.PeakRight), 0, 1e-3);
            Assert.InRange(Math.Abs(exp.GetProperty("holdLeft").GetDouble() - frame.HoldLeft), 0, 1e-3);
            Assert.Equal(exp.GetProperty("clipLeft").GetBoolean(), frame.ClipLeft);
        }
    }

    [Fact]
    public void Cover_accent_matches_shared_data()
    {
        using var doc = LoadData();
        foreach (var c in doc.RootElement.GetProperty("coverAccent").EnumerateArray())
        {
            var w = c.GetProperty("width").GetInt32();
            var h = c.GetProperty("height").GetInt32();
            var rgba = c.GetProperty("rgba").EnumerateArray().Select(x => (byte)x.GetInt32()).ToArray();
            var exp = c.GetProperty("expected");
            var actual = CoverAccent.Extract(rgba, w, h);
            Assert.Equal(exp.GetProperty("accentHex").GetString(), actual.AccentHex);
            Assert.Equal(exp.GetProperty("onDarkHex").GetString(), actual.OnDarkHex);
            Assert.Equal(exp.GetProperty("onLightHex").GetString(), actual.OnLightHex);
            Assert.Equal(exp.GetProperty("isDark").GetBoolean(), actual.IsDark);
        }
    }

    [Fact]
    public void Wmp_layout_matches_shared_data()
    {
        using var doc = LoadData();
        var s = doc.RootElement.GetProperty("wmpLayout");
        Assert.True(WmpLayout.Parse(s.GetProperty("brokenJson").GetString()).IsDefault);
        Assert.True(WmpLayout.Default.Toggle("main", false).Get("main").Visible);

        var layout = WmpLayout.Default;
        foreach (var op in s.GetProperty("sequence").EnumerateArray())
        {
            layout = op.GetProperty("op").GetString() switch
            {
                "toggle" => layout.Toggle(op.GetProperty("id").GetString()!, op.GetProperty("visible").GetBoolean()),
                "dock" => layout.SetDock(op.GetProperty("id").GetString()!, op.GetProperty("dock").GetString()!),
                "move" => layout.Move(op.GetProperty("id").GetString()!, op.GetProperty("delta").GetInt32()),
                _ => layout,
            };
        }
        var roundTrip = WmpLayout.Parse(layout.Write());
        Assert.Equal(s.GetProperty("expectedOrder").EnumerateArray().Select(x => x.GetString()), roundTrip.Panels.Select(p => p.Id));
        foreach (var kv in s.GetProperty("expectedVisible").EnumerateObject())
            Assert.Equal(kv.Value.GetBoolean(), roundTrip.Get(kv.Name).Visible);
        foreach (var kv in s.GetProperty("expectedDock").EnumerateObject())
            Assert.Equal(kv.Value.GetString(), roundTrip.Get(kv.Name).Dock);
    }

    [Fact]
    public void Song_menu_matches_shared_data()
    {
        using var doc = LoadData();
        var s = doc.RootElement.GetProperty("songMenu");
        var cfg = new SongMenuConfig(
            [.. s.GetProperty("order").EnumerateArray().Select(x => x.GetString()!)],
            [.. s.GetProperty("hidden").EnumerateArray().Select(x => x.GetString()!)]);
        var all = s.GetProperty("all").EnumerateArray().Select(x => x.GetString()!).ToList();
        var exp = s.GetProperty("expected").EnumerateArray().Select(x => x.GetString()!).ToList();
        Assert.Equal(exp, SongMenuConfig.Parse(cfg.Write()).Resolve(all));
    }

    [Fact]
    public void Headset_taps_match_shared_data()
    {
        using var doc = LoadData();
        foreach (var c in doc.RootElement.GetProperty("headsetTaps").EnumerateArray())
        {
            var detector = new HeadsetTapDetector();
            var actual = new List<string>();
            foreach (var ev in c.GetProperty("events").EnumerateArray())
            {
                var at = ev.GetProperty("atMs").GetInt64();
                var tap = ev.GetProperty("type").GetString() switch
                {
                    "down" => detector.Down(at),
                    "up" => detector.Up(at),
                    "tick" => detector.Tick(at),
                    _ => null,
                };
                if (tap is { } t) actual.Add(t switch
                {
                    HeadsetTap.Single => "single",
                    HeadsetTap.Double => "double",
                    HeadsetTap.Triple => "triple",
                    _ => "longPress",
                });
            }
            var exp = c.GetProperty("expected").EnumerateArray().Select(x => x.GetString()!).ToList();
            Assert.Equal(exp, actual);
        }
    }

    [Fact]
    public void Command_search_matches_shared_data()
    {
        using var doc = LoadData();
        var s = doc.RootElement.GetProperty("commandSearch");
        var entries = s.GetProperty("entries").EnumerateArray().Select(e => new CommandEntry(
            e.GetProperty("id").GetString()!, e.GetProperty("titleZh").GetString()!, e.GetProperty("titleEn").GetString()!,
            e.GetProperty("categoryZh").GetString()!, e.GetProperty("categoryEn").GetString()!, e.GetProperty("keywords").GetString()!)).ToList();
        foreach (var q in s.GetProperty("queries").EnumerateArray())
        {
            var exp = q.GetProperty("expected").EnumerateArray().Select(x => x.GetString()!).ToList();
            var actual = CommandSearch.Rank(entries, q.GetProperty("query").GetString()).Select(x => x.Id).ToList();
            Assert.Equal(exp, actual);
        }
    }

    [Fact]
    public void Backup_round_trips_stage5_settings_and_accepts_old_backups()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"op-stage5-{Guid.NewGuid():N}.db");
        try
        {
            string exported;
            using (var db = new LibraryDb(dbPath))
            {
                var settings = new BackupSettings(
                    MeterMode: "All", WaveformSeek: true, WmpLayout: WmpLayout.Default.Toggle("meters", true).Write(),
                    CoverColor: true, CustomFont: "Segoe UI", DarkMode: true, LowSpecMode: true,
                    SongMenu: new SongMenuConfig(["fav"], ["tag"]).Write(),
                    HeadsetButtons: new HeadsetButtons(Single: HeadsetAction.PlayPause, Double: HeadsetAction.ToggleFavorite).Write());
                exported = Backup.ExportJson(db, settings);
            }
            var parsed = Backup.Parse(exported);
            Assert.Equal("All", parsed.Settings.MeterMode);
            Assert.True(parsed.Settings.WaveformSeek);
            Assert.True(parsed.Settings.CoverColor);
            Assert.Equal("Segoe UI", parsed.Settings.CustomFont);
            Assert.True(parsed.Settings.DarkMode);
            Assert.True(parsed.Settings.LowSpecMode);
            Assert.Equal(["fav"], SongMenuConfig.Parse(parsed.Settings.SongMenu).Order);
            Assert.Equal(HeadsetAction.ToggleFavorite, HeadsetButtons.Parse(parsed.Settings.HeadsetButtons).Double);

            var old = Backup.Parse("{\"format\":\"oldplayer-backup\",\"version\":1,\"exportedAt\":0,\"settings\":{\"skin\":\"wmp11\"},\"tracks\":[],\"playlists\":[],\"smartPlaylists\":[],\"history\":[]}");
            Assert.Null(old.Settings.MeterMode);
            Assert.Null(old.Settings.WaveformSeek);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { if (File.Exists(dbPath)) File.Delete(dbPath); } catch { } }
    }
}
