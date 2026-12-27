package com.oldplayer.core.audio

import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import com.oldplayer.core.t
import java.io.Closeable
import java.io.IOException
import kotlin.concurrent.thread
import kotlin.math.pow

/**
 * Plays the same passage of two songs at once and lets one of them be heard, for comparing them by ear. Reads both into
 * memory, so making one blocks. The same as TwoSongs.cs.
 */
class TwoSongs(a: PcmSource, b: PcmSource, startA: Double, startB: Double, seconds: Int, even: Boolean) : Closeable {
    val rate = a.outputRate.coerceIn(44100, 48000)
    private val a: FloatArray
    private val b: FloatArray
    private val length: Int
    private var mix = 0f // 0 is a, 1 is b
    private var at = 0
    @Volatile var playsB = false
    @Volatile private var on = true
    private var player: Thread? = null

    init {
        this.a = passage(a, startA, seconds)
        this.b = passage(b, startB, seconds)
        length = minOf(this.a.size, this.b.size)
        if (length == 0) throw IOException(t("这个位置没有声音", "There is no sound at this place"))
        // The louder one always seems the better one. Only ever turned down, so nothing clips.
        val la = loudness(this.a)
        val lb = loudness(this.b)
        if (even && la != null && lb != null) {
            val (louder, gain) = if (la > lb) this.a to 10.0.pow((lb - la) / 20).toFloat() else this.b to 10.0.pow((la - lb) / 20).toFloat()
            for (i in louder.indices) louder[i] *= gain
        }
    }

    private fun passage(d: PcmSource, start: Double, seconds: Int): FloatArray {
        d.configure(rate, 2)
        if (start > 0) d.seek(start)
        val all = FloatArray(rate * 2 * seconds)
        val piece = FloatArray(16384)
        var done = 0
        while (done < all.size) { val n = d.read(piece, minOf(piece.size, all.size - done)); if (n <= 0) break; piece.copyInto(all, done, 0, n); done += n }
        return all.copyOf(done)
    }

    private fun loudness(x: FloatArray) = LoudnessMeter.integrated(listOf(LoudnessMeter(rate, 2).also { it.add(x, x.size) }))

    /** Goes round and round. Changing over takes a few milliseconds, so that there is no click to tell them apart by. */
    fun fill(buffer: FloatArray) {
        val step = 1f / (0.005f * rate)
        for (i in 0 until buffer.size - 1 step 2) {
            mix = if (playsB) minOf(1f, mix + step) else maxOf(0f, mix - step)
            buffer[i] = a[at] * (1 - mix) + b[at] * mix
            buffer[i + 1] = a[at + 1] * (1 - mix) + b[at + 1] * mix
            at += 2
            if (at + 1 >= length) at = 0
        }
    }

    fun play(limit: Float, failed: (String) -> Unit) {
        if (player != null) return
        player = thread(name = "two songs") {
            val message = t("无法打开试听设备", "Cannot open the audio output")
            try {
                val format = AudioFormat.Builder().setSampleRate(rate).setEncoding(AudioFormat.ENCODING_PCM_FLOAT).setChannelMask(AudioFormat.CHANNEL_OUT_STEREO).build()
                val size = AudioTrack.getMinBufferSize(rate, AudioFormat.CHANNEL_OUT_STEREO, AudioFormat.ENCODING_PCM_FLOAT).coerceAtLeast(4096)
                val track = AudioTrack(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build(), format, size, AudioTrack.MODE_STREAM, 0)
                try {
                    track.setVolume((limit * limit).coerceIn(0f, 1f))
                    track.play()
                    val buffer = FloatArray(rate / 50 * 2)
                    while (on) { fill(buffer); if (track.write(buffer, 0, buffer.size, AudioTrack.WRITE_BLOCKING) < 0) { failed(message); break } }
                } finally { track.release() }
            } catch (_: IllegalArgumentException) { failed(message) } catch (_: IllegalStateException) { failed(message) }
        }
    }

    override fun close() { on = false }
}
