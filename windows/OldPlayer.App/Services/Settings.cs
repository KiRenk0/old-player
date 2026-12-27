using System.IO;
using System.Text.Json;
using OldPlayer.Core;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Sources;

namespace OldPlayer.App.Services;

public sealed class Settings
{
    /// <summary>"zh", "en", or empty for the language of Windows.</summary>
    public string Language { get; set; } = "";
    public string Skin { get; set; } = "wmp11";
    public string Viz { get; set; } = "alchemy";
    public bool VizLowRes { get; set; }
    public List<string> Folders { get; set; } = [];
    public List<SourceConfig> Sources { get; set; } = [];
    public long CacheLimitMb { get; set; } = 2048;

    public float Volume { get; set; } = 0.8f;
    public bool Shuffle { get; set; }
    public RepeatMode Repeat { get; set; }
    public EngineSettings Engine { get; set; } = new();
    public bool EqEnabled { get; set; }
    public double EqPreamp { get; set; }
    public double[] EqGains { get; set; } = new double[10];
    public bool ParametricEqEnabled { get; set; }
    public string ParametricEqName { get; set; } = "";
    public double ParametricEqPreamp { get; set; }
    public List<ParametricBand> ParametricEqBands { get; set; } = [];
    public string SyncUrl { get; set; } = "";
    public string SyncUser { get; set; } = "";
    public string SyncProtectedPassword { get; set; } = "";
    public long LastSyncAt { get; set; }

    public bool OnlineLyrics { get; set; } // off by default: it sends song names to lrclib.net
    public bool OnlineCovers { get; set; } // off by default: it sends album/artist to MusicBrainz & Cover Art Archive
    public bool AutoCheckUpdates { get; set; } // off by default: queries api.github.com for latest version
    public string IgnoredUpdateVersion { get; set; } = "";
    public bool LastFmEnabled { get; set; } // off by default: sends plays to ws.audioscrobbler.com
    public bool LastFmNowPlaying { get; set; } = true;
    public string LastFmApiKey { get; set; } = "";
    public string LastFmProtectedApiSecret { get; set; } = "";
    public string LastFmUsername { get; set; } = "";
    public string LastFmProtectedSessionKey { get; set; } = "";
    public int LyricOffsetMs { get; set; }
    public float SingVocalLevel { get; set; } = 0.15f;
    public bool ShowReading { get; set; } = true;
    public bool ShowTranslation { get; set; } = true;
    /// <summary>Pinyin under Chinese lyrics. Unless chosen, only for people who use the player in English.</summary>
    public bool? ChineseReading { get; set; }
    public bool DesktopLyrics { get; set; }
    public bool DesktopLyricsLocked { get; set; }
    public double DesktopLyricsSize { get; set; } = 34;
    public double[]? DesktopLyricsPlace { get; set; }
    /// <summary>Left, top, width, height, maximised; one entry for each kind of window.</summary>
    public Dictionary<string, double[]> WindowPlaces { get; set; } = [];
    public double[]? MiniPlace { get; set; }
    public bool CloseToTray { get; set; }
    public double IpodScale { get; set; } = 1;
    public bool WheelClicks { get; set; } = true;
    public bool GlobalHotkeysEnabled { get; set; }
    public Dictionary<string, string> GlobalHotkeys { get; set; } = [];

    public List<long> QueueIds { get; set; } = [];
    public int QueueIndex { get; set; } = -1;
    public long QueuePositionMs { get; set; }

    // ---- storage -------------------------------------------------------------------------------

    /// <summary>
    /// "data" beside the program when that folder is writable, so the portable build leaves nothing on the system
    /// drive; otherwise the user's local application data.
    /// </summary>
    public static string DataFolder { get; } = FindDataFolder();

    private static string FindDataFolder()
    {
        // Installer builds place a ".installed" marker beside the exe so user data lives in %LocalAppData%\OldPlayer.
        var installed = File.Exists(Path.Combine(AppContext.BaseDirectory, ".installed"));
        if (!installed)
        {
            var beside = Path.Combine(AppContext.BaseDirectory, "data");
            try
            {
                Directory.CreateDirectory(beside);
                var probe = Path.Combine(beside, ".write-test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return beside;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OldPlayer");
        Directory.CreateDirectory(local);
        return local;
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static string FilePath => Path.Combine(DataFolder, "settings.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings(); }
        catch (FileNotFoundException) { return new Settings(); }
        catch (JsonException)
        {
            File.Copy(FilePath, FilePath + ".broken", true); // keep it for the curious, start fresh
            return new Settings();
        }
    }

    public void Save()
    {
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
        File.Move(temp, FilePath, true);
    }
}
