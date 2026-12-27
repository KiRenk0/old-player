using System.IO;
using System.Text.Json;
using OldPlayer.Core;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;
using OldPlayer.Core.Lyrics;
using OldPlayer.Core.Sources;

namespace OldPlayer.App.Services;

/// <summary>A column the listener chose: one of the known ones, or a pattern with a heading of its own. Width 0 is the usual one.</summary>
public sealed record SongColumn(string Id, string Pattern = "", string Title = "", double Width = 0);

public sealed class Settings
{
    /// <summary>"zh", "en", or empty for the language of Windows.</summary>
    public string Language { get; set; } = "";
    public string Skin { get; set; } = "wmp11";
    public string Viz { get; set; } = "alchemy";
    public bool VizLowRes { get; set; }
    public List<string> Folders { get; set; } = [];
    /// <summary>How names are split and what is hidden.</summary>
    public LibraryRules Library { get; set; } = LibraryRules.None;
    /// <summary>Columns of the song list; empty for the usual ones.</summary>
    public List<SongColumn> SongColumns { get; set; } = [];
    /// <summary>See <see cref="ViewModels.MainViewModel.SongGrouping"/>.</summary>
    public string SongGrouping { get; set; } = "";
    public bool SongCheckBoxes { get; set; }
    public bool FiltersOpen { get; set; }
    public List<Facet> FilterFacets { get; set; } = [Facet.Genre, Facet.Artist, Facet.Album];
    public bool PlaylistTabs { get; set; }
    public List<long> ClosedPlaylistFolders { get; set; } = [];
    /// <summary>The saved queue in use, or 0 for one without a name.</summary>
    public long QueueSlot { get; set; }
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
    /// <summary>The chain as <see cref="EffectBook.Write"/> has it, so that a later version's effects do no harm. Empty for the usual one.</summary>
    public string Effects { get; set; } = "";
    public string SoundPresets { get; set; } = "";
    /// <summary>Names of the presets that come with an output device, by its id.</summary>
    public Dictionary<string, string> DeviceSounds { get; set; } = [];
    /// <summary>The device that was opened last.</summary>
    public string SoundDevice { get; set; } = "";
    /// <summary>As <see cref="ConvertPreset.Write"/> has them, and the name of the one used last.</summary>
    public string ConvertPresets { get; set; } = "";
    public string ConvertPreset { get; set; } = "";
    public string ConvertFolder { get; set; } = "";
    /// <summary>Tag scripts by name, as <see cref="TagScript.Write"/> has them.</summary>
    public Dictionary<string, string> TagScripts { get; set; } = [];
    public string MovePattern { get; set; } = "%album artist%/[%album%/][%discnumber%-][%tracknumber% ]%title%";
    public string MoveFolder { get; set; } = "";
    /// <summary>Writes measured loudness into the files as well, for other players.</summary>
    public bool GainInFiles { get; set; }
    /// <summary>Samples the CD drive reads too early (or too late, below zero).</summary>
    public int CdOffset { get; set; }
    public PlaceMemory RememberPlaces { get; set; }
    public bool FollowCursor { get; set; }
    public string SyncUrl { get; set; } = "";
    public string SyncUser { get; set; } = "";
    public string SyncProtectedPassword { get; set; } = "";
    public long LastSyncAt { get; set; }

    public bool OnlineLyrics { get; set; } // off by default: it sends song names to lrclib.net
    public bool OnlineCovers { get; set; } // off by default: it sends album/artist to MusicBrainz & Cover Art Archive
    public bool TagLookup { get; set; } // off by default: it sends song names to musicbrainz.org, or a fingerprint to acoustid.org
    /// <summary>The user's own key from acoustid.org.</summary>
    public string AcoustIdKey { get; set; } = "";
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
    // Earlier builds stored both switches inside LyricLook.
    public LyricLook LyricLook { get; set; } = new();
    public bool TaskbarLyrics { get; set; }
    /// <summary>Beside the clock rather than at the left end.</summary>
    public bool TaskbarLyricsRight { get; set; }
    private bool? _showReading, _showTranslation;
    public bool ShowReading { get => _showReading ?? LyricLook.Roman; set => _showReading = value; }
    public bool ShowTranslation { get => _showTranslation ?? LyricLook.Translation; set => _showTranslation = value; }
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

    // Stage 5 UI features: all off / classic defaults so all 8 skins remain untouched.
    public string MeterMode { get; set; } = "Off";
    public bool WaveformSeek { get; set; }
    public string WmpLayout { get; set; } = "";
    public LookPrefs Look { get; set; } = new();
    public bool TaskbarPlayer { get; set; }
    public bool TaskbarPlayerRight { get; set; }

    // Stage 6 Networking & Connect: strictly off by default.
    public string RadioStationsJson { get; set; } = "";
    public string PodcastFeedsJson { get; set; } = "";
    public bool UpnpRendererEnabled { get; set; }
    public bool LanRemoteEnabled { get; set; }
    public bool LanShareLibrary { get; set; }
    public int LanRemotePort { get; set; } = 19840;
    public bool ListenBrainzEnabled { get; set; }
    public string ListenBrainzUser { get; set; } = "";
    public string ListenBrainzProtectedToken { get; set; } = "";
    public bool DiscordPresenceEnabled { get; set; }

    // Stage 7: custom VST3 plugin search folders.
    public List<string> Vst3Folders { get; set; } = [];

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
