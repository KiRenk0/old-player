package com.oldplayer.core.audio

import android.content.res.AssetManager
import com.oldplayer.core.ErrorLog
import java.io.Closeable
import java.io.IOException
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.concurrent.thread
import kotlin.math.min
import kotlin.math.roundToLong

/** What a transition has to know about an item: whose album it is on and its place there. */
data class MixInfo(val album: String, val number: Int) {
    /** Whether [next] comes right after this one on the same album. */
    fun runsInto(next: MixInfo) = album.isNotEmpty() && album == next.album && next.number == number + 1
}

/** A piece of a song: stereo samples and the frame of the song they begin with. */
class MixPiece(val samples: FloatArray, val from: Long)

/** Where the item that is heard stands when frame [at] of a transition sounds. */
class MixPlace(val at: Int, val second: Boolean, val itemFrame: Long)

/** Play the first song up to frame [cut], then [samples] (stereo), then the second song from frame [resume] on. */
class Transition(val cut: Long, val samples: FloatArray, val resume: Long, val places: List<MixPlace>, val onBeat: Boolean = false, val beats: Int = 0)

/** Works out the way from one song into the next. [stop] turns true when nobody waits for it any more. */
fun interface Mixer { fun make(first: MixPiece, second: MixPiece, rate: Int, joined: Boolean, stop: AtomicBoolean): Transition? }

/** shared/mix/smartmix.h: joins songs by beat, key and voice. See SmartMix.cs for how. */
class NativeMixer(private val assets: AssetManager) : Mixer {
    override fun make(first: MixPiece, second: MixPiece, rate: Int, joined: Boolean, stop: AtomicBoolean): Transition? {
        val stopper = Native.mixStopper()
        val watch = thread(name = "mix-watch", isDaemon = true) {
            try { while (!stop.get()) Thread.sleep(50); Native.mixStop(stopper) } catch (_: InterruptedException) { }
        }
        try {
            val made = Native.mixMake(assets, first.samples, first.from, second.samples, second.from, rate, joined, stopper) ?: return null
            val facts = made[1] as LongArray
            return Transition(facts[0], made[0] as FloatArray, facts[1], (4 until facts.size step 3).map { MixPlace(facts[it].toInt(), facts[it + 1] != 0L, facts[it + 2]) }, facts[2] != 0L, facts[3].toInt())
        } finally {
            watch.interrupt()
            watch.join()
            Native.mixFree(stopper)
        }
    }
}

/** Runs a [Mixer] while the first song is playing. Reads both files itself, on a thread of its own. */
internal class MixPlanner(private val mixer: Mixer, private val first: PlayItem, private val from: Double, private val firstGain: Float, private val second: PlayItem, private val secondGain: Float, private val rate: Int) : Closeable {
    private val stop = AtomicBoolean()
    @Volatile var done = false; private set
    @Volatile var result: Transition? = null; private set
    @Volatile var tookMs = 0L; private set

    init {
        thread(name = "mix", isDaemon = true, priority = Thread.MIN_PRIORITY + 1) {
            val began = System.nanoTime()
            try {
                // Read the same way as the engine did, the first item gives the very same samples.
                val tail = read(first, from, firstGain, TAIL_SECONDS, true)
                val head = read(second, 0.0, secondGain, HEAD_SECONDS, false)
                if (!stop.get()) result = mixer.make(tail, head, rate, first.mix!!.runsInto(second.mix!!), stop)
            } catch (_: ReadCancelled) {
            } catch (e: IOException) { ErrorLog.write("mix", e.message ?: "$e", e)
            } catch (e: OutOfMemoryError) { ErrorLog.write("mix", "memory", e) }
            tookMs = (System.nanoTime() - began) / 1_000_000
            done = true
        }
    }

    /** The first or the last seconds of an item, counted as the engine counts them. */
    private fun read(item: PlayItem, from: Double, gain: Float, seconds: Double, last: Boolean): MixPiece = item.open().use { source ->
        source.configure(rate, 2)
        if (item.start + from > 0) source.seek(item.start + from)
        val at = (from * rate).toLong()
        val limit = item.end?.let { ((it - item.start) * rate).roundToLong() } ?: Long.MAX_VALUE
        val keep = (seconds * rate).toInt()
        val ring = FloatArray(keep * 2)
        val block = FloatArray(8192 * 2)
        var got = 0L
        while (at + got < limit && (last || got < keep)) {
            if (stop.get()) throw ReadCancelled()
            val frames = source.read(block, 2 * min(8192L, min(limit - at - got, if (last) Long.MAX_VALUE else keep - got)).toInt()) / 2
            if (frames <= 0) break
            val to = (got % keep).toInt()
            val part = min(frames, keep - to)
            block.copyInto(ring, 2 * to, 0, 2 * part)
            block.copyInto(ring, 0, 2 * part, 2 * frames)
            got += frames
        }
        val count = min(got, keep.toLong()).toInt()
        val samples = FloatArray(count * 2)
        val begin = ((got - count) % keep).toInt()
        val head = min(count, keep - begin)
        ring.copyInto(samples, 0, 2 * begin, 2 * (begin + head))
        ring.copyInto(samples, 2 * head, 0, 2 * (count - head))
        if (gain != 1f) for (i in samples.indices) samples[i] *= gain
        MixPiece(samples, at + got - count)
    }

    override fun close() = stop.set(true)

    private companion object {
        const val TAIL_SECONDS = 45.0
        const val HEAD_SECONDS = 45.0
    }
}
