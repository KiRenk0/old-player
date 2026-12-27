package com.oldplayer.core

import android.content.Context
import android.content.SharedPreferences
import androidx.core.content.edit
import com.oldplayer.core.audio.EngineSettings
import com.oldplayer.core.audio.OutputMode
import com.oldplayer.core.audio.ReplayGainMode
import com.oldplayer.core.library.Facet
import com.oldplayer.core.library.LibraryRules
import com.oldplayer.core.lyrics.LyricLook
import kotlin.properties.ReadWriteProperty
import kotlin.reflect.KProperty

class Settings(context: Context) {
    val store: SharedPreferences = context.getSharedPreferences("settings", Context.MODE_PRIVATE)

    private class Item<T>(val read: SharedPreferences.(String) -> T, val write: SharedPreferences.Editor.(String, T) -> Unit) : ReadWriteProperty<Settings, T> {
        override fun getValue(thisRef: Settings, property: KProperty<*>) = thisRef.store.read(property.name)
        override fun setValue(thisRef: Settings, property: KProperty<*>, value: T) = thisRef.store.edit { write(property.name, value) }
    }
    private fun text(default: String) = Item({ getString(it, default)!! }) { k, v -> putString(k, v) }
    private fun number(default: Int) = Item({ getInt(it, default) }) { k, v -> putInt(k, v) }
    private fun longNumber(default: Long) = Item({ getLong(it, default) }) { k, v -> putLong(k, v) }
    private fun decimal(default: Float) = Item({ getFloat(it, default) }) { k, v -> putFloat(k, v) }
    private fun flag(default: Boolean) = Item({ getBoolean(it, default) }) { k, v -> putBoolean(k, v) }

    var skin by text("iphone")
    var viz by text("")
    var vizLowRes by flag(false)
    /** See [Lang.choose]. */
    var language by text("")
    /** Folders the user picked, one uri a line. */
    private var folderList by text("")
    var folders: List<String>
        get() = folderList.lines().filter { it.isNotEmpty() }
        set(v) { folderList = v.joinToString("\n") }
    var useIndex by flag(true)

    private var artistSeparators by text("")
    private var artistExceptions by text("")
    private var splitGenres by flag(false)
    private var excludedFolders by text("")
    private var shortestSeconds by number(0)
    /** How names are split and what is hidden. */
    var rules: LibraryRules
        get() {
            fun list(s: String) = s.lines().filter { it.isNotEmpty() }
            return LibraryRules(list(artistSeparators), list(artistExceptions), splitGenres, list(excludedFolders), shortestSeconds)
        }
        set(v) {
            artistSeparators = v.artistSeparators.joinToString("\n"); artistExceptions = v.artistExceptions.joinToString("\n")
            splitGenres = v.splitGenres; excludedFolders = v.excludedFolders.joinToString("\n"); shortestSeconds = v.shortestSeconds
        }

    /** Text that heads each group of a song list, in title formatting; empty for none. */
    var songGrouping by text("")
    /** What stands below the title of a song, in title formatting; empty for artist and album. */
    var songLine by text("")
    var filtersOpen by flag(false)
    private var filterNames by text("Genre,Artist,Album")
    var filterFacets: List<Facet>
        get() = filterNames.split(',').mapNotNull { n -> Facet.entries.firstOrNull { it.name == n } }.distinct().take(4).ifEmpty { listOf(Facet.Genre) }
        set(v) { filterNames = v.joinToString(",") { it.name } }
    /** Whether an open playlist shows the others as tabs above it. */
    var playlistTabs by flag(false)
    /** The set aside queue in use; 0 for one without a name. */
    var queueSlot by longNumber(0L)

    private var outputMode by text(OutputMode.Standard.name)
    private var crossfade by decimal(0f)
    private var gainMode by text(ReplayGainMode.Off.name)
    private var gainPreamp by decimal(0f)
    private var speed by decimal(1f)
    private var pitch by decimal(0f)
    private var fadeMs by number(0)
    private var smartCrossfade by flag(false)
    private var skipSilence by flag(false)
    private var volumePercent by number(100)
    private var smartMix by flag(false)
    var engine: EngineSettings
        get() = EngineSettings(OutputMode.entries.firstOrNull { it.name == outputMode } ?: OutputMode.Standard, crossfade.toDouble(),
            ReplayGainMode.entries.firstOrNull { it.name == gainMode } ?: ReplayGainMode.Off, gainPreamp.toDouble(), (Math.round(speed * 100) / 100.0).coerceIn(0.5, 2.0),
            pitch.toDouble().coerceIn(-12.0, 12.0), fadeMs.coerceIn(0, 5000), smartCrossfade, skipSilence, volumePercent.coerceIn(10, 100) / 100.0, smartMix)
        set(v) { smartMix = v.smartMix; outputMode = v.output.name; crossfade = v.crossfadeSeconds.toFloat(); gainMode = v.replayGain.name; gainPreamp = v.replayGainPreampDb.toFloat(); speed = v.playbackSpeed.toFloat().coerceIn(0.5f, 2f)
            pitch = v.pitchSemitones.toFloat(); fadeMs = v.fadeMs; smartCrossfade = v.smartCrossfade; skipSilence = v.skipSilence; volumePercent = Math.round(v.volumeLimit * 100).toInt() }

    /** The chain as EffectBook writes it, and the presets as SoundPreset does. */
    var effects by text("")
    var soundPresets by text("")
    /** Names of the presets that come with an output device, by its id. */
    var deviceSounds by text("{}")
    var soundDevice by text("")
    var rememberPlaces by text(PlaceMemory.Off.name)
    /** Whether the song marked in a list is played next. */
    var followCursor by flag(false)

    var eqOn by flag(false)
    var eqPreamp by decimal(0f)
    private var eqBands by text("")
    var eqGains: DoubleArray
        get() = eqBands.split(',').mapNotNull { it.toDoubleOrNull() }.takeIf { it.size == 10 }?.toDoubleArray() ?: DoubleArray(10)
        set(v) { eqBands = v.joinToString(",") }

    var peqOn by flag(false)
    var peqName by text("")
    var peqPreamp by decimal(0f)
    var peqBandsJson by text("[]")
    var syncUrl by text("")
    var syncUser by text("")
    var syncSecret by text("")
    var lastSyncAt by longNumber(0L)

    /** Sends song names to lrclib.net, so it stays off until asked for. */
    var onlineLyrics by flag(false)
    /** Sends album and artist names to MusicBrainz / Cover Art Archive, so it stays off until asked for. */
    var onlineCovers by flag(false)
    /** Sends names to MusicBrainz or a fingerprint to AcoustID when the user looks tags up, so it stays off until asked for. */
    var tagLookup by flag(false)
    /** The user's own key from acoustid.org. */
    var acoustIdKey by text("")
    /** Writes measured loudness into the files as well, for other players. */
    var gainInFiles by flag(false)
    /** As ConvertPreset.write has them, the name of the one used last, and the folder the user picked. */
    var convertPresets by text("[]")
    var convertPreset by text("")
    var convertFolder by text("")
    private var tagScriptText by text("{}")
    /** Tag scripts by name, as TagScript.write has them. */
    var tagScripts: Map<String, String>
        get() = try { org.json.JSONObject(tagScriptText).let { o -> o.keys().asSequence().associateWith { o.getString(it) } } } catch (_: org.json.JSONException) { emptyMap() }
        set(v) { tagScriptText = org.json.JSONObject(v).toString() }
    var movePattern by text("%album artist%/[%album%/][%discnumber%-][%tracknumber% ]%title%")
    /** Sends played song metadata to ws.audioscrobbler.com, so it stays off until asked for. */
    var lastFmEnabled by flag(false)
    var lastFmNowPlaying by flag(true)
    var lastFmApiKey by text("")
    var lastFmApiSecret by text("")
    var lastFmUsername by text("")
    var lastFmSessionKey by text("")
    var lyricOffsetMs by number(0)
    var singVocalLevel by decimal(0.15f)
    private var lyricScale by number(100)
    private var lyricFont by text("")
    private var lyricCentered by flag(false)
    private var lyricSpacing by number(100)
    private var lyricBlur by flag(true)
    private var lyricGlow by flag(true)
    /** The lines under each line: how it is spoken, and what it means. */
    var showReading by flag(store.getBoolean("lyricRoman", true))
    var showTranslation by flag(store.getBoolean("lyricTranslation", true))
    /** Pinyin under Chinese lyrics: "on", "off", or empty for only when the player speaks English. */
    var chineseReading by text("")
    var lyricLook: LyricLook
        get() = LyricLook(lyricScale.coerceIn(50, 250) / 100f, lyricFont, lyricCentered, lyricSpacing.coerceIn(30, 400) / 100f, lyricBlur, lyricGlow, showTranslation, showReading)
        set(v) {
            lyricScale = Math.round(v.scale * 100); lyricFont = v.font; lyricCentered = v.centered; lyricSpacing = Math.round(v.spacing * 100)
            lyricBlur = v.blur; lyricGlow = v.glow; showTranslation = v.translation; showReading = v.roman
        }
    /** See SessionWords: what headsets, cars and the notification are told. */
    var sessionWords by text("Off")
    var statusLyrics by flag(false)
    /** 0 left, 1 middle, 2 right. */
    var statusLyricsPlace by number(0)
    var floatingLyrics by flag(false)
    /** Touches go through to what is behind. */
    var floatingLocked by flag(false)
    var floatingSize by number(22)
    var floatingY by number(-1)
    var wheelClicks by flag(true)
    /** Auto-enter CarLife / Car Mode UI when Android switches to UI_MODE_TYPE_CAR. */
    var autoCarMode by flag(true)
    /** Off by default: queries api.github.com on launch for the latest version number. */
    var autoCheckUpdates by flag(false)
    var ignoredUpdateVersion by text("")
    var cacheLimitMb by number(1024)
    var shuffle by flag(false)
    var repeat by text(RepeatMode.Off.name)
    var queueIds by text("")
    var queueIndex by number(-1)
    var queuePositionMs by longNumber(0L)
    var sources by text("[]")

    // Stage 5 UI features: all off / classic defaults so skins remain untouched.
    var meterMode by text(MeterMode.Off.name)
    var waveformSeek by flag(false)
    var wmpLayoutJson by text("")
    var coverColor by flag(false)
    var backgroundPath by text("")
    var backgroundOpacity by decimal(0.28f)
    var backgroundBlur by decimal(12f)
    var customFont by text("")
    var darkMode by flag(false)
    var immersiveMode by flag(false)
    var lowSpecMode by flag(false)
    var songMenuJson by text("")
    var headsetButtonsJson by text("")

    var lookPrefs: LookPrefs
        get() = LookPrefs(coverColor, backgroundPath, backgroundOpacity.toDouble(), backgroundBlur.toDouble(), customFont, darkMode, immersiveMode, lowSpecMode)
        set(v) {
            coverColor = v.coverColor; backgroundPath = v.backgroundPath; backgroundOpacity = v.backgroundOpacity.toFloat()
            backgroundBlur = v.backgroundBlur.toFloat(); customFont = v.customFont; darkMode = v.darkMode
            immersiveMode = v.immersiveMode; lowSpecMode = v.lowSpecMode
        }

    // Stage 6 networking & connect: all off by default.
    var radioStationsJson by text("[]")
    var podcastFeedsJson by text("[]")
    var upnpRendererEnabled by flag(false)
    var lanRemoteEnabled by flag(false)
    var lanShareLibrary by flag(false)
    var lanRemotePort by number(0)
    var listenBrainzEnabled by flag(false)
    var listenBrainzUser by text("")
    var listenBrainzToken by text("")
}
