package com.oldplayer.core

import android.content.Context
import android.content.SharedPreferences
import androidx.core.content.edit
import com.oldplayer.core.audio.EngineSettings
import com.oldplayer.core.audio.OutputMode
import com.oldplayer.core.audio.ReplayGainMode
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

    private var outputMode by text(OutputMode.Standard.name)
    private var crossfade by decimal(0f)
    private var gainMode by text(ReplayGainMode.Off.name)
    private var gainPreamp by decimal(0f)
    private var speed by decimal(1f)
    private var smartMix by flag(false)
    var engine: EngineSettings
        get() = EngineSettings(OutputMode.entries.firstOrNull { it.name == outputMode } ?: OutputMode.Standard, crossfade.toDouble(),
            ReplayGainMode.entries.firstOrNull { it.name == gainMode } ?: ReplayGainMode.Off, gainPreamp.toDouble(), speed.toDouble().coerceIn(0.5, 2.0), smartMix)
        set(v) { smartMix = v.smartMix; outputMode = v.output.name; crossfade = v.crossfadeSeconds.toFloat(); gainMode = v.replayGain.name; gainPreamp = v.replayGainPreampDb.toFloat(); speed = v.playbackSpeed.toFloat().coerceIn(0.5f, 2f) }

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
    /** Sends played song metadata to ws.audioscrobbler.com, so it stays off until asked for. */
    var lastFmEnabled by flag(false)
    var lastFmNowPlaying by flag(true)
    var lastFmApiKey by text("")
    var lastFmApiSecret by text("")
    var lastFmUsername by text("")
    var lastFmSessionKey by text("")
    var lyricOffsetMs by number(0)
    var singVocalLevel by decimal(0.15f)
    var showReading by flag(true)
    var showTranslation by flag(true)
    /** Pinyin under Chinese lyrics: "on", "off", or empty for only when the player speaks English. */
    var chineseReading by text("")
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
}
