package com.oldplayer.core.audio

import com.oldplayer.core.t
import android.content.Context
import android.media.*
import android.os.Build
import android.os.Process
import androidx.annotation.RequiresApi
import java.io.IOException
import kotlin.concurrent.thread
import kotlin.math.*

/** AudioTrack fed by its own thread. */
class AndroidOutput(private val audio: AudioManager, private val request: OutputRequest, private val fill: (FloatArray, Int) -> Unit, private val broken: (Exception) -> Unit) : Output {
    override val sampleRate: Int
    override val channels: Int
    override val description: String
    override val exact: Boolean
    override val followsSource = request.mode != OutputMode.Standard

    private val track: AudioTrack
    private val encoding: Int
    private val usb: AudioDeviceInfo?
    private val lock = Object()
    @Volatile private var closed = false
    private var playing = false
    private val feeder: Thread

    // Where the listener is, measured now and then and carried forward by the clock.
    @Volatile private var filled = 0L
    private val stamp = AudioTimestamp()
    private var anchorFrame = -1L
    private var anchorTime = 0L
    private var nextPoll = 0L
    private var headWraps = 0L
    private var lastHead = 0L
    private var held = 0L

    init {
        var rate = request.sampleRate
        if (request.mode == OutputMode.Standard) rate = audio.getProperty(AudioManager.PROPERTY_OUTPUT_SAMPLE_RATE)?.toIntOrNull() ?: 48000
        var chosen: AudioDeviceInfo? = null
        var format = AudioFormat.ENCODING_PCM_FLOAT
        if (request.mode == OutputMode.BitPerfect && Build.VERSION.SDK_INT >= 34) {
            chosen = audio.getDevices(AudioManager.GET_DEVICES_OUTPUTS).firstOrNull { it.type == AudioDeviceInfo.TYPE_USB_DEVICE || it.type == AudioDeviceInfo.TYPE_USB_HEADSET }
            format = chosen?.let { claimExact(it, rate) } ?: run { chosen = null; AudioFormat.ENCODING_PCM_FLOAT }
        }
        usb = chosen
        encoding = format
        exact = usb != null
        sampleRate = rate
        channels = if (exact) request.channels else 2

        val mask = if (channels == 1) AudioFormat.CHANNEL_OUT_MONO else if (channels == 2) AudioFormat.CHANNEL_OUT_STEREO else (1 shl channels) - 1 shl 2
        val frameBytes = channels * when (encoding) { AudioFormat.ENCODING_PCM_16BIT -> 2; AudioFormat.ENCODING_PCM_24BIT_PACKED -> 3; else -> 4 }
        val least = AudioTrack.getMinBufferSize(rate, mask, encoding)
        if (least <= 0) throw IOException(t("设备不支持 ${rate / 1000.0} kHz", "The device does not support ${rate / 1000.0} kHz"))
        track = AudioTrack.Builder()
            .setAudioAttributes(ATTRIBUTES)
            .setAudioFormat(AudioFormat.Builder().setSampleRate(rate).setChannelMask(mask).setEncoding(encoding).build())
            .setBufferSizeInBytes(max(least * 2, rate * frameBytes / 4)) // a quarter of a second
            .setTransferMode(AudioTrack.MODE_STREAM)
            .build()
        if (track.state != AudioTrack.STATE_INITIALIZED) { track.release(); throw IOException(t("无法打开音频设备", "Cannot open the audio device")) }
        usb?.let { track.preferredDevice = it }
        description = when {
            exact -> t("USB 比特完美", "USB bit-perfect") + " · ${khz(rate)} / ${if (encoding == AudioFormat.ENCODING_PCM_16BIT) 16 else if (encoding == AudioFormat.ENCODING_PCM_24BIT_PACKED) 24 else 32} bit"
            request.mode == OutputMode.BitPerfect -> t("系统混音 · ${khz(rate)}（没有可用的 USB 比特完美设备）", "System mixer · ${khz(rate)} (no USB device for bit-perfect output)")
            request.mode == OutputMode.Source -> t("跟随歌曲 · ${khz(rate)}", "Song's rate · ${khz(rate)}")
            else -> t("系统混音 · ${khz(rate)}", "System mixer · ${khz(rate)}")
        }
        feeder = thread(name = "audio-out", isDaemon = true) { feed() }
    }

    private fun khz(rate: Int) = "${(rate / 100.0).roundToInt() / 10.0} kHz".replace(".0 ", " ")

    /** Asks the system to pass samples to the USB device unchanged. Null when it or the format does not support that. */
    @RequiresApi(34)
    private fun claimExact(device: AudioDeviceInfo, rate: Int): Int? {
        val wanted = if (request.bits in 1..16) listOf(AudioFormat.ENCODING_PCM_16BIT, AudioFormat.ENCODING_PCM_24BIT_PACKED, AudioFormat.ENCODING_PCM_32BIT)
            else listOf(AudioFormat.ENCODING_PCM_24BIT_PACKED, AudioFormat.ENCODING_PCM_32BIT)
        val offers = audio.getSupportedMixerAttributes(device).filter {
            it.mixerBehavior == AudioMixerAttributes.MIXER_BEHAVIOR_BIT_PERFECT && it.format.sampleRate == rate && it.format.channelCount == request.channels
        }
        for (e in wanted) {
            val offer = offers.firstOrNull { it.format.encoding == e } ?: continue
            if (audio.setPreferredMixerAttributes(ATTRIBUTES, device, offer)) return e
        }
        return null
    }

    override fun satisfies(r: OutputRequest) = r == request && (request.mode != OutputMode.BitPerfect || usb == null || audio.getDevices(AudioManager.GET_DEVICES_OUTPUTS).any { it.id == usb.id })

    private fun feed() {
        Process.setThreadPriority(Process.THREAD_PRIORITY_AUDIO)
        val buffer = FloatArray(sampleRate / 50 * channels) // 20 ms
        val bytes = if (encoding == AudioFormat.ENCODING_PCM_FLOAT) null else ByteArray(buffer.size * if (encoding == AudioFormat.ENCODING_PCM_16BIT) 2 else if (encoding == AudioFormat.ENCODING_PCM_24BIT_PACKED) 3 else 4)
        while (true) {
            synchronized(lock) {
                while (!playing && !closed) lock.wait()
                if (closed) return
            }
            filled += buffer.size / channels // before the call: the engine counts them as taken from here on
            fill(buffer, buffer.size)
            var done = 0
            if (bytes != null) pack(buffer, bytes)
            val total = bytes?.size ?: buffer.size
            while (done < total && !closed) {
                val n = if (bytes != null) track.write(bytes, done, total - done, AudioTrack.WRITE_BLOCKING) else track.write(buffer, done, total - done, AudioTrack.WRITE_BLOCKING)
                if (n < 0) {
                    if (!closed) broken(IOException(if (n == AudioTrack.ERROR_DEAD_OBJECT) t("音频设备已断开", "The audio device was disconnected") else t("音频输出错误 $n", "Audio output error $n")))
                    return
                }
                done += n
                // Nothing is accepted while paused; the rest goes out after resuming.
                if (n == 0) synchronized(lock) { if (!playing && !closed) lock.wait() }
            }
        }
    }

    /** Scaling by a power of two is exact, so matching bit depths reproduce the source integers. */
    private fun pack(from: FloatArray, to: ByteArray) {
        val size = to.size / from.size
        val scale = (1L shl (size * 8 - 1)).toDouble()
        for (i in from.indices) {
            val v = Math.round(from[i] * scale).coerceIn(-scale.toLong(), scale.toLong() - 1)
            for (b in 0 until size) to[i * size + b] = (v shr (8 * b)).toByte()
        }
    }

    override val latencyFrames: Long get() = synchronized(stamp) { max(0, filled - if (playing) head() else held) }

    private fun head(): Long {
        val now = System.nanoTime()
        if (now >= nextPoll) {
            // The first measurements after starting are often missing, so ask more often then.
            if (track.getTimestamp(stamp) && stamp.framePosition > 0) {
                anchorFrame = stamp.framePosition
                anchorTime = stamp.nanoTime
                nextPoll = now + 500_000_000
            } else {
                anchorFrame = -1
                nextPoll = now + 20_000_000
            }
        }
        val played = if (anchorFrame >= 0) anchorFrame + (now - anchorTime) * sampleRate / 1_000_000_000 else {
            val h = track.playbackHeadPosition.toLong() and 0xFFFFFFFFL
            if (h < lastHead) headWraps += 1L shl 32
            lastHead = h
            headWraps + h
        }
        held = played.coerceIn(held, max(held, filled))
        return held
    }

    override fun play() {
        synchronized(lock) {
            if (closed) return
            synchronized(stamp) { playing = true; anchorFrame = -1; nextPoll = 0 }
            track.play()
            lock.notifyAll()
        }
    }

    override fun pause() {
        synchronized(lock) {
            if (closed || !playing) return
            synchronized(stamp) { head(); playing = false }
            track.pause()
        }
    }

    override fun close() {
        synchronized(lock) {
            if (closed) return
            closed = true
            lock.notifyAll()
        }
        try { track.pause(); track.flush() } catch (_: IllegalStateException) { }
        if (Thread.currentThread() !== feeder) feeder.join(1000)
        track.release()
        if (usb != null && Build.VERSION.SDK_INT >= 34) audio.clearPreferredMixerAttributes(ATTRIBUTES, usb)
    }

    companion object {
        val ATTRIBUTES: AudioAttributes = AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build()
        fun factory(context: Context): OutputFactory {
            val audio = context.getSystemService(AudioManager::class.java)
            return { request, fill, broken ->
                if (request.mode == OutputMode.UsbDirect) {
                    try { UsbDirectOutput(context, request, fill, broken) }
                    catch (_: IOException) { AndroidOutput(audio, request.copy(mode = OutputMode.BitPerfect), fill, broken) }
                } else {
                    AndroidOutput(audio, request, fill, broken)
                }
            }
        }
    }
}
