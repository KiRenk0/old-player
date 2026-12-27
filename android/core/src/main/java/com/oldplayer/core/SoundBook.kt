package com.oldplayer.core

import android.media.AudioDeviceCallback
import android.media.AudioDeviceInfo
import android.media.AudioManager
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.ParcelFileDescriptor
import com.oldplayer.core.audio.*
import com.oldplayer.core.library.Bookmark
import com.oldplayer.core.library.Track
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.*
import kotlinx.coroutines.launch
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.io.InputStream

/** Effects and their presets, the device they belong to, repeated passages and bookmarks. */
class SoundBook internal constructor(private val music: Music) {
    /** [id] is empty until the system has told. */
    data class Device(val id: String, val name: String)

    private val settings = music.settings
    private val player get() = music.player
    private val audio = music.context.getSystemService(AudioManager::class.java)
    private val impulses = File(music.context.filesDir, "impulses")
    /** Counts up when effects or presets change, but not for every step of a slider. */
    val changes = MutableStateFlow(0)
    private val _device = MutableStateFlow(Device("", ""))
    val device = _device.asStateFlow()
    private val loopFrom = MutableStateFlow<Double?>(null)

    internal fun start() {
        player.engine.impulse = ::impulse
        player.remember = PlaceMemory.entries.firstOrNull { it.name == settings.rememberPlaces } ?: PlaceMemory.Off
        player.followCursor = settings.followCursor
        player.setEffects(effects)
        music.scope.launch { player.current.drop(1).collect { loopFrom.value = null } }
        // The system switches a moment after a device has come or gone.
        val main = Handler(Looper.getMainLooper())
        val look = Runnable { look() }
        fun soon() { main.removeCallbacks(look); main.postDelayed(look, 600) }
        audio.registerAudioDeviceCallback(object : AudioDeviceCallback() {
            override fun onAudioDevicesAdded(added: Array<out AudioDeviceInfo>) = soon()
            override fun onAudioDevicesRemoved(removed: Array<out AudioDeviceInfo>) = soon()
        }, main)
    }

    // ---- effects and presets -------------------------------------------------------------------

    val effects get() = EffectBook.read(settings.effects)

    /** Heard at once. @param keep false while a slider is on the move. */
    fun setEffects(effects: List<EffectSpec>, keep: Boolean = true) {
        player.setEffects(effects)
        if (!keep) return
        settings.effects = EffectBook.write(effects)
        changes.update { it + 1 }
    }

    val presets get() = SoundPreset.read(settings.soundPresets)
    fun now(name: String = "") = SoundPreset(name, effects, settings.eqOn, settings.eqPreamp.toDouble(), settings.eqGains, settings.peqOn, settings.peqName, settings.peqPreamp.toDouble(), music.loadPeqBands())

    fun keep(name: String) {
        val all = presets.toMutableList()
        val at = all.indexOfFirst { it.name == name }
        if (at >= 0) all[at] = now(name) else all.add(now(name))
        settings.soundPresets = SoundPreset.write(all)
        changes.update { it + 1 }
    }

    fun delete(name: String) {
        settings.soundPresets = SoundPreset.write(presets.filter { it.name != name })
        deviceSounds = deviceSounds.filterValues { it != name }
        changes.update { it + 1 }
    }

    fun use(p: SoundPreset) {
        settings.eqOn = p.eqOn; settings.eqPreamp = p.eqPreamp.toFloat(); settings.eqGains = p.eqGains
        player.engine.setEqualizer(p.eqOn, p.eqPreamp, p.eqGains)
        music.applyPeq(p.peqOn, p.peqName, p.peqPreamp, p.peqBands)
        setEffects(p.effects)
        music.changes.update { it + 1 }
    }

    // ---- devices -------------------------------------------------------------------------------

    private var deviceSounds: Map<String, String>
        get() = try { JSONObject(settings.deviceSounds).let { o -> o.keys().asSequence().associateWith { o.getString(it) } } } catch (_: JSONException) { emptyMap() }
        set(v) { settings.deviceSounds = JSONObject(v).toString() }

    fun presetFor(device: Device) = deviceSounds[device.id]
    fun usePresetFor(device: Device, name: String?) {
        if (device.id.isEmpty()) return
        deviceSounds = if (name == null) deviceSounds - device.id else deviceSounds + (device.id to name)
        presets.firstOrNull { it.name == name }?.let(::use)
        changes.update { it + 1 }
    }

    /** Where music goes now. Before Android 13 the system does not say, but it prefers what was plugged in or paired. */
    private fun route(): AudioDeviceInfo? {
        if (Build.VERSION.SDK_INT >= 33) audio.getAudioDevicesForAttributes(AndroidOutput.ATTRIBUTES).firstOrNull()?.let { return it }
        return audio.getDevices(AudioManager.GET_DEVICES_OUTPUTS).filter { rank(it.type) >= 0 }.minByOrNull { rank(it.type) }
    }

    private fun rank(type: Int) = when (type) {
        AudioDeviceInfo.TYPE_BLUETOOTH_A2DP, BLE_HEADSET, BLE_SPEAKER -> 0
        AudioDeviceInfo.TYPE_WIRED_HEADSET, AudioDeviceInfo.TYPE_WIRED_HEADPHONES, AudioDeviceInfo.TYPE_LINE_ANALOG, AudioDeviceInfo.TYPE_LINE_DIGITAL -> 1
        AudioDeviceInfo.TYPE_USB_DEVICE, AudioDeviceInfo.TYPE_USB_HEADSET, AudioDeviceInfo.TYPE_USB_ACCESSORY, AudioDeviceInfo.TYPE_DOCK -> 2
        AudioDeviceInfo.TYPE_HDMI -> 3
        AudioDeviceInfo.TYPE_BUILTIN_SPEAKER -> 4
        else -> -1
    }

    private fun deviceOf(d: AudioDeviceInfo): Device {
        val own = d.productName?.toString().orEmpty()
        return when (rank(d.type)) {
            0 -> Device("bluetooth:$own", own)
            1 -> Device("wired", t("有线耳机", "Wired headphones"))
            2 -> Device("usb:$own", own.ifEmpty { "USB" })
            3 -> Device("hdmi", "HDMI")
            4 -> Device("speaker", t("手机扬声器", "Phone speaker"))
            else -> Device("type:${d.type}", own)
        }
    }

    /** Only a change of device brings its preset, so that what is changed by hand afterwards stays. */
    fun look() { route()?.let { arrived(deviceOf(it)) } }

    /** Called when music goes to another device. */
    fun arrived(d: Device) {
        _device.value = d
        if (d.id == settings.soundDevice) return
        settings.soundDevice = d.id
        val sound = presetFor(d)?.let { name -> presets.firstOrNull { it.name == name } } ?: return
        if (sound.matches(now())) return
        use(sound)
        music.message(t("已换用“${d.name}”的音效预设“${sound.name}”", "Using “${sound.name}”, the sound preset for ${d.name}"))
    }

    // ---- impulse responses ---------------------------------------------------------------------

    /** Only the name counts: a backup of another machine may bring a whole path. */
    private fun impulseFile(name: String) = File(impulses, name.substringAfterLast('/').substringAfterLast('\\'))
    fun hasImpulse(name: String) = impulseFile(name).isFile

    /** Ten seconds at the most. */
    internal fun impulse(name: String, rate: Int): Array<FloatArray>? {
        val file = impulseFile(name)
        if (!file.isFile) return null
        return try {
            Decoder(ParcelFileDescriptor.open(file, ParcelFileDescriptor.MODE_READ_ONLY), file.name).use { d ->
                val channels = d.info.channels.coerceAtMost(2)
                d.configure(rate, channels)
                val all = FloatArray(rate * 10 * channels)
                var n = 0
                val piece = FloatArray(8192 * channels)
                while (n < all.size) {
                    val got = d.read(piece, minOf(piece.size, all.size - n))
                    if (got <= 0) break
                    piece.copyInto(all, n, 0, got)
                    n += got
                }
                if (n == 0) null else Array(channels) { c -> FloatArray(n / channels) { all[it * channels + c] } }
            }
        } catch (e: IOException) { ErrorLog.write("impulse", "$name: ${e.message}", e); null }
    }

    /** Copies the file, because the right to read it may not last. Returns the name to put into the effect. */
    @Throws(IOException::class)
    fun addImpulse(name: String, from: InputStream): String {
        impulses.mkdirs()
        val clean = name.replace(Regex("[\\\\/:*?\"<>|\\p{Cntrl}]"), "_").takeLast(80).ifBlank { "impulse.wav" }
        val temp = File(impulses, ".new-$clean")
        try {
            temp.outputStream().use { from.copyTo(it) }
            // Another file under a name in use gets a name of its own, or the chain would go on with the old sound.
            val stem = clean.substringBeforeLast('.')
            val end = clean.substringAfterLast('.', "").let { if (it.isEmpty()) "" else ".$it" }
            val file = generateSequence(1) { it + 1 }.map { File(impulses, if (it == 1) clean else "$stem $it$end") }.first { !it.exists() || it.readBytes().contentEquals(temp.readBytes()) }
            if (impulse(temp.name, 48000) == null) throw IOException(t("无法读取这个文件", "This file cannot be read"))
            if (!file.exists() && !temp.renameTo(file)) throw IOException(t("无法保存这个文件", "This file cannot be kept"))
            return file.name
        } finally { temp.delete() }
    }

    // ---- how it plays --------------------------------------------------------------------------

    fun setPlaces(m: PlaceMemory) { settings.rememberPlaces = m.name; player.remember = m }
    fun setFollowCursor(on: Boolean) { settings.followCursor = on; player.followCursor = on }

    /** From the file to the device, one line each. */
    fun path(): List<String> {
        val p = player.engine.path ?: return listOf(t("现在没有播放", "Nothing is playing"))
        val s = p.source
        val source = listOfNotNull(s.codec.uppercase(), "${(s.sampleRate / 100.0).let { if (it % 10 == 0.0) (it / 10).toInt().toString() else (it / 10).toString() }} kHz",
            if (s.bitDepth > 0) "${s.bitDepth} bit" else null, t("${s.channels} 声道", if (s.channels == 1) "1 channel" else "${s.channels} channels")).joinToString(" · ")
        return listOf(t("文件：", "File: ") + source) + p.steps + listOf(
            if (p.untouched) t("播放器未做任何处理", "Not changed by the player") else if (p.resampled) t("采样率有变化", "The sample rate is changed") else t("采样率不变", "The sample rate is kept"),
            t("输出：", "Output: ") + p.output)
    }

    // ---- a passage again and again -------------------------------------------------------------

    private fun time(seconds: Double) = Track.formatTime((seconds * 1000).toLong())
    val loopText: Flow<String> = combine(player.loop, loopFrom) { l, from -> if (l != null) "${time(l.first)} – ${time(l.second)}" else from?.let { "${time(it)} – …" } ?: "" }

    fun markLoopStart() {
        if (player.state.value == PlaybackState.Stopped) return
        player.clearLoop()
        val at = player.position
        loopFrom.value = at
        music.message(t("循环从 ${time(at)} 开始，到结尾处再设终点", "Repeats from ${time(at)}; now set the end"))
    }

    fun markLoopEnd() {
        if (player.state.value == PlaybackState.Stopped) return
        val from = loopFrom.value ?: player.loop.value?.first ?: 0.0
        val to = player.position
        if (to - from < 0.5) { music.message(t("终点要在起点之后至少半秒", "The end must be at least half a second after the start")); return }
        loopFrom.value = null
        player.setLoop(from, to)
        music.message(t("循环播放 ${time(from)} – ${time(to)}", "Repeating ${time(from)} – ${time(to)}"))
    }

    fun clearLoop() { loopFrom.value = null; player.clearLoop() }

    // ---- bookmarks -----------------------------------------------------------------------------

    fun addBookmark() {
        val track = player.current.value?.track?.takeIf { it.id > 0 } ?: return
        val at = player.position
        music.scope.launch(Dispatchers.IO) {
            music.db.addBookmark(track.id, (at * 1000).toLong(), "")
            music.changes.update { it + 1 }
            music.message(t("已在 ${time(at)} 加书签", "Bookmark at ${time(at)}"))
        }
    }

    fun rename(b: Bookmark, name: String) = music.scope.launch(Dispatchers.IO) {
        music.db.addBookmark(b.trackId, b.positionMs, name, b.createdAt)
        music.db.deleteBookmark(b.id)
        music.changes.update { it + 1 }
    }
    fun delete(b: Bookmark) = music.scope.launch(Dispatchers.IO) { music.db.deleteBookmark(b.id); music.changes.update { it + 1 } }

    fun open(b: Bookmark) {
        if (player.current.value?.track?.id == b.trackId && player.state.value != PlaybackState.Stopped) player.seek(b.positionMs / 1000.0)
        else music.tracks.value?.firstOrNull { it.id == b.trackId }?.let { player.playAll(listOf(it), 0, b.positionMs / 1000.0) }
    }

    private companion object { const val BLE_HEADSET = 26; const val BLE_SPEAKER = 27 } // named only since Android 12
}
