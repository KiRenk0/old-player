package com.oldplayer.core.audio

import android.os.ParcelFileDescriptor
import com.oldplayer.core.Lang
import java.io.Closeable
import java.io.IOException

/** Native messages come as two lines, Chinese and English. */
class DecoderException(message: String) : IOException(message.split('\n', limit = 2).let { if (Lang.english) it.last() else it[0] })

/** Seekable bytes for the decoder, for sources that are not files. Called from native code by name. */
interface ByteSource : Closeable {
    /** Returns the number of bytes read, 0 or less at the end. */
    fun read(buffer: ByteArray, size: Int): Int
    /** [whence] as in C: 0 from the start, 1 from here, 2 from the end. Returns the new position. */
    fun seek(offset: Long, whence: Int): Long
    fun length(): Long
}

data class SourceInfo(
    val codec: String, val container: String, val sampleRate: Int, val channels: Int, val bitDepth: Int, val bitRate: Long,
    val seconds: Double, val isDsd: Boolean = false, val isLossless: Boolean = false,
)

/** What the engine plays from. Tests use a made-up one. */
interface PcmSource : Closeable {
    val info: SourceInfo
    val outputRate: Int
    val outputChannels: Int
    fun configure(rate: Int, channels: Int)
    /** Fills the start of [target] with whole frames, at most [samples] floats. Returns floats written, 0 at the end. */
    fun read(target: FloatArray, samples: Int = target.size): Int
    fun seek(seconds: Double)
    /** Pieces that did not decode. */
    val damage: Int get() = 0
    /** What a FLAC file says about itself, the checksum of its music at the end; null for other formats. */
    val streamInfo: ByteArray? get() = null
}

/** Where converted music goes. Tests on the PC use a made-up one. */
interface PcmSink : Closeable {
    fun write(samples: FloatArray, count: Int)
    /** Writes what is left. Without this the file is not usable. */
    fun finish()
}

/** Writes interleaved float into a music file through FFmpeg. The same as AudioEncoder.cs. */
class AudioEncoder(path: String, spec: EncodeSpec) : PcmSink {
    private var handle = Native.encoderOpen(path, spec.format.name, spec.rate, spec.channels, spec.bits, spec.quality)
    override fun write(samples: FloatArray, count: Int) = Native.encoderWrite(handle, samples, count)
    override fun finish() = Native.encoderFinish(handle)
    override fun close() { if (handle != 0L) Native.encoderClose(handle); handle = 0 }
}

internal object Native {
    init { System.loadLibrary("oldplayer") }
    external fun open(fd: Int, stream: ByteSource?, name: String, strict: Boolean): Long
    external fun close(handle: Long)
    external fun facts(handle: Long): LongArray
    external fun names(handle: Long): String
    external fun configure(handle: Long, rate: Int, channels: Int)
    external fun read(handle: Long, target: FloatArray, samples: Int): Int
    external fun seek(handle: Long, seconds: Double)
    external fun tags(handle: Long): Array<ByteArray>
    external fun picture(handle: Long): ByteArray?
    external fun damage(handle: Long): Int
    external fun streamInfo(handle: Long): ByteArray?
    external fun fingerprint(handle: Long, start: Double): String
    external fun encoderOpen(path: String, format: String, rate: Int, channels: Int, bits: Int, quality: String): Long
    external fun encoderWrite(handle: Long, samples: FloatArray, count: Int)
    external fun encoderFinish(handle: Long)
    external fun encoderClose(handle: Long)
    external fun voiceOpen(assets: android.content.res.AssetManager, name: String, rate: Int): Long
    external fun voiceHop(handle: Long): Int
    external fun voiceReset(handle: Long)
    external fun voiceRun(handle: Long, mix: FloatArray, first: Int, count: Int, voice: FloatArray)
    external fun voiceClose(handle: Long)
    external fun mixStopper(): Long
    external fun mixStop(stopper: Long)
    external fun mixFree(stopper: Long)
    external fun mixMake(assets: android.content.res.AssetManager, first: FloatArray, firstFrom: Long, second: FloatArray, secondFrom: Long, rate: Int, joined: Boolean, stopper: Long): Array<Any>?
}

/** FFmpeg on one file or stream. Not thread safe; owned by whoever opened it. */
class Decoder private constructor(private var handle: Long, private val stream: ByteSource?) : PcmSource {
    /** Takes over [file]. With [strict] every checksum is looked at, to find damage rather than to play over it. */
    constructor(file: ParcelFileDescriptor, name: String, strict: Boolean = false) : this(Native.open(file.detachFd(), null, name, strict), null)

    override val info: SourceInfo
    override var outputRate = 0; private set
    override var outputChannels = 0; private set

    init {
        val f = Native.facts(handle)
        val (codec, container) = Native.names(handle).split('\n')
        info = SourceInfo(codec, container, f[0].toInt(), f[1].toInt(), f[2].toInt(), f[3], f[6] / 1e6, f[4] != 0L, f[5] != 0L)
        outputRate = if (info.isDsd) 176400 else info.sampleRate
        outputChannels = info.channels
    }

    override fun configure(rate: Int, channels: Int) {
        Native.configure(handle, rate, channels)
        outputRate = rate
        outputChannels = channels
    }

    override fun read(target: FloatArray, samples: Int) = Native.read(handle, target, minOf(samples, target.size))
    override fun seek(seconds: Double) = Native.seek(handle, seconds)

    /** Lower-case names; the first of several equal ones wins. */
    fun tags(): Map<String, String> {
        val raw = Native.tags(handle)
        val map = LinkedHashMap<String, String>()
        for (i in raw.indices step 2) {
            val value = String(raw[i + 1], Charsets.UTF_8).trim { it <= ' ' }
            if (value.isNotEmpty()) map.putIfAbsent(String(raw[i], Charsets.UTF_8).lowercase(), value)
        }
        return map
    }

    fun picture(): ByteArray? = Native.picture(handle)

    /** Pieces that did not decode. */
    override val damage: Int get() = Native.damage(handle)
    override val streamInfo: ByteArray? get() = Native.streamInfo(handle)
    /** What the song sounds like, in a form AcoustID knows. The decoder is of no use for anything else afterwards. */
    fun fingerprint(start: Double): String = Native.fingerprint(handle, start)

    override fun close() {
        if (handle == 0L) return
        Native.close(handle)
        handle = 0
        stream?.close()
    }

    companion object {
        /** Takes over [stream], also when opening fails. */
        fun open(stream: ByteSource, name: String): Decoder {
            val handle = try { Native.open(-1, stream, name, false) } catch (e: Throwable) { stream.close(); throw e }
            return Decoder(handle, stream)
        }
    }
}
