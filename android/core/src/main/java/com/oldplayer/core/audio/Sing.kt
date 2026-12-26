package com.oldplayer.core.audio

import android.content.res.AssetManager
import java.io.Closeable
import kotlin.concurrent.thread
import kotlin.math.max
import kotlin.math.min

/** Preparing: on, but the voice is not separated yet. TooSlow: this phone cannot keep up, so singing went off again. */
enum class SingState { Off, Preparing, On, TooSlow, Failed }

/** Takes the voice out of stereo music, 64 overlapping looks of [window] frames at a time, each [hop] after the one before. */
interface VoiceCutter : Closeable {
    val hop: Int
    val window: Int
    /** After a jump. The first three hops that follow come out incomplete. */
    fun reset()
    /** [mix]: 63 * hop + window interleaved stereo frames. Writes count * hop frames, beginning where look [first] begins. */
    fun run(mix: FloatArray, first: Int, count: Int, voice: FloatArray)
}

/** shared/sing/voice.h with the network out of shared/sing/voice.bin. */
class NativeVoiceCutter(assets: AssetManager, rate: Int) : VoiceCutter {
    private var handle = Native.voiceOpen(assets, "sing/voice.bin", rate)
    override val hop = Native.voiceHop(handle)
    override val window = 4 * hop
    override fun reset() = Native.voiceReset(handle)
    override fun run(mix: FloatArray, first: Int, count: Int, voice: FloatArray) {
        require(mix.size >= (63 * hop + window) * 2 && voice.size >= count * hop * 2 && first >= 0 && count >= 0 && first + count <= 64)
        Native.voiceRun(handle, mix, first, count, voice)
    }
    override fun close() {
        if (handle != 0L) Native.voiceClose(handle)
        handle = 0
    }
}

/** What the ring buffer of the engine holds; frame numbers are absolute. A new epoch means a new start. */
internal class RingState(val epoch: Int, val read: Long, val written: Long, val drained: Boolean)

/**
 * Runs a [VoiceCutter] along the ring buffer, ahead of what is being heard, and keeps the voice in a second ring in which
 * every frame has the same number as in the first. The device thread then plays mix - (1 - gain) * voice. So the volume of
 * the voice acts at once, and with the voice at 100 % the music is untouched, bit for bit.
 * A port of windows/OldPlayer.Core/Audio/Sing.cs; keep the two in step.
 */
internal class SingStage(
    private val ringLock: Object, private val ring: () -> RingState, private val copyMix: (Long, FloatArray) -> Unit,
    private val cutter: (Int) -> VoiceCutter, private val report: (SingState) -> Unit,
) {
    private companion object {
        // Of the 64 looks, 32 are used; what lies before and after them helps the network to judge.
        const val LOOKS = 64
        const val KEEP = 32
        const val BEFORE = 20
        const val AFTER = 12
        const val LEAST_KEEP = 8
        const val LEAST_AFTER = 4
        const val FADE_SECONDS = 0.06

        fun now() = System.nanoTime() / 1_000_000
        /** Louder and softer as the ear hears it, like the volume control. */
        fun gainFor(level: Float) = if (level >= 0.999f) 1f else level * level
    }

    private val starting = Any()
    private var worker: Thread? = null
    /** The voice is wanted at another volume than its own. */
    @Volatile var wanted = false; private set
    @Volatile private var level = 1f
    @Volatile var state = SingState.Off; private set

    // Guarded by ringLock.
    private var voice = FloatArray(0)
    private var rate = 0
    private var capacity = 0
    private var epoch = 0
    private var from = 0L
    private var to = 0L // frames [from, to) of the voice are there

    // Used by the device thread only.
    private var heard = FloatArray(0)
    private var gain = 1f
    private var left = 0L
    private var holdEpoch = -1
    private var holdSince = 0L
    private var takenFrom = 0
    private var takenTo = 0

    fun set(on: Boolean, level: Float) {
        this.level = level.coerceIn(0f, 1f)
        if (on == wanted) return
        wanted = on
        if (!on) { change(SingState.Off); wake(); return }
        change(SingState.Preparing)
        start()
    }

    /** Tells the format of the ring; call whenever it changes, with nothing playing. */
    fun configure(sampleRate: Int, capacityFrames: Int) {
        synchronized(ringLock) { rate = sampleRate; capacity = capacityFrames; from = 0; to = 0 }
        if (wanted) start()
    }

    private fun wake() = synchronized(ringLock) { ringLock.notifyAll() }

    private fun start() = synchronized(starting) {
        if (worker != null || synchronized(ringLock) { rate } == 0) wake()
        else worker = thread(name = "voice", isDaemon = true) { work() }
    }

    private fun change(s: SingState) {
        if (state == s) return
        state = s
        report(s)
    }

    private fun work() {
        android.os.Process.setThreadPriority(android.os.Process.THREAD_PRIORITY_AUDIO)
        var cut: VoiceCutter? = null
        try {
            var mix = FloatArray(0)
            var out = FloatArray(0)
            var rate = 0
            var epoch = -1
            var slow = 0
            var next = 0L // the look to go on with
            var going = false
            var cost = 0.2 // seconds for one run
            var waiting = now()
            var off = 0L
            while (true) {
                if (wanted) off = 0
                else {
                    // Leaves the music a moment to come back before the voice is gone, then frees 80 MB.
                    if (off == 0L) off = now()
                    if (now() - off > 1500) synchronized(starting) {
                        if (!wanted) {
                            worker = null
                            synchronized(ringLock) { from = 0; to = 0; voice = FloatArray(0) }
                            return
                        }
                    }
                }

                val wantedRate = synchronized(ringLock) { this.rate }
                if (rate != wantedRate) {
                    cut?.close()
                    cut = null
                    cut = cutter(wantedRate)
                    rate = wantedRate
                    mix = FloatArray(((LOOKS - 1) * cut.hop + cut.window) * 2)
                    out = FloatArray(LOOKS * cut.hop * 2)
                    epoch = -1
                }
                val c = cut!!
                val s: RingState
                synchronized(ringLock) {
                    s = ring()
                    if (voice.size != capacity * 2) { voice = FloatArray(capacity * 2); from = 0; to = 0 }
                    if (epoch != s.epoch || this.epoch != s.epoch) { epoch = s.epoch; this.epoch = s.epoch; from = 0; to = 0; going = false }
                }
                if (rate != synchronized(ringLock) { this.rate }) continue
                val hop = c.hop
                if (going && next * hop <= s.read && s.written > s.read) going = false // fell behind what is heard
                if (!going) {
                    // Aim at what will be heard once this run is done. The first three hops come out incomplete.
                    val at = if (s.read == 0L) 0 else min(s.written, s.read + (cost * rate).toLong())
                    next = at / hop - 3
                    c.reset()
                }

                val last = if (s.drained) next + LOOKS else Math.floorDiv(s.written - c.window, hop.toLong()) // newest complete look
                val urgent = if (going) next * hop - s.read < rate * 0.35 else now() - waiting > 200
                val full = last >= next + KEEP + AFTER - 1
                var count = when {
                    s.drained && next * hop >= s.written || s.written == 0L -> 0
                    full -> KEEP
                    urgent -> (last - LEAST_AFTER - next + 1).toInt()
                    else -> 0
                }
                if (count < if (s.drained) 1 else LEAST_KEEP) {
                    if (s.written == 0L) waiting = now()
                    // Paused, or far enough ahead: writing and switching wake this up.
                    synchronized(ringLock) { ringLock.wait(if (urgent) 10 else 100) }
                    continue
                }
                count = min(count, LOOKS - LEAST_AFTER)
                val start = if (count == KEEP && full) next - BEFORE else min(next, last - LOOKS + 1)

                val same = synchronized(ringLock) { (ring().epoch == epoch).also { if (it) copyMix(start * hop, mix) } }
                if (!same) continue
                val begun = System.nanoTime()
                c.run(mix, (next - start).toInt(), count, out)
                cost = (System.nanoTime() - begun) / 1e9

                val kept = synchronized(ringLock) {
                    if (ring().epoch != epoch) return@synchronized false
                    if (!going) from = max(0, (next + 3) * hop)
                    var at = next * hop
                    var i = 0
                    if (at < 0) { i = (-at).toInt(); at = 0 }
                    while (i < count * hop) {
                        val into = (at % capacity).toInt()
                        val n = min(count * hop - i, capacity - into)
                        out.copyInto(voice, into * 2, i * 2, (i + n) * 2)
                        i += n
                        at += n
                    }
                    next += count
                    to = next * hop
                    going = true
                    true
                }
                if (!kept) continue
                waiting = now()
                if (wanted) change(SingState.On)
                slow = if (count >= KEEP && cost > 0.9 * count * hop / rate) slow + 1 else 0
                if (slow >= 6) {
                    wanted = false
                    change(SingState.TooSlow)
                }
            }
        } catch (e: Throwable) { // also a library or memory that is not there
            com.oldplayer.core.ErrorLog.write("sing", e.message ?: "", e)
            wanted = false
            synchronized(starting) { worker = null }
            change(SingState.Failed)
        } finally {
            cut?.close()
        }
    }

    // ---- device thread -------------------------------------------------------------------------

    /** At the very start, waits a moment for the voice so that a song does not begin with a burst of it. Under ringLock. */
    fun hold(s: RingState): Boolean {
        if (!wanted || s.read != 0L || level >= 0.999f || s.drained && s.written == 0L) return false
        if (epoch == s.epoch && to > rate / 10) return false
        if (holdEpoch != s.epoch) { holdEpoch = s.epoch; holdSince = now() }
        if (now() - holdSince > 900) return false
        gain = gainFor(level) // begin with the voice where it should be
        return true
    }

    /** Takes the voice for what is about to be heard. Under ringLock. */
    fun take(s: RingState, frames: Int) {
        takenFrom = 0
        takenTo = 0
        if (voice.isEmpty() || epoch != s.epoch || !wanted && gain >= 1) return
        val a = (from - s.read).coerceIn(0, frames.toLong()).toInt()
        val b = (to - s.read).coerceIn(0, frames.toLong()).toInt()
        if (b <= a) return
        if (heard.size < frames * 2) heard = FloatArray(frames * 2)
        val at = ((s.read + a) % capacity).toInt() * 2
        val count = (b - a) * 2
        val head = min(count, voice.size - at)
        voice.copyInto(heard, a * 2, at, at + head)
        voice.copyInto(heard, a * 2 + head, 0, count - head)
        // The voice has to be back at its own volume before it runs out.
        left = if (s.drained && to >= s.written) Long.MAX_VALUE else to - s.read
        takenFrom = a
        takenTo = b
    }

    fun mix(audio: FloatArray, count: Int) {
        val target = if (wanted) gainFor(level) else 1f
        val fade = (FADE_SECONDS * rate).toLong()
        val step = 1f / fade
        if (takenTo <= takenFrom) { gain = min(1f, gain + step * count / 2); return }
        for (f in takenFrom until takenTo) {
            val goal = if (left - f <= fade) 1f else target
            gain = if (gain < goal) min(goal, gain + step) else max(goal, gain - step)
            if (gain == 1f) continue
            val cut = 1 - gain
            audio[2 * f] -= cut * heard[2 * f]
            audio[2 * f + 1] -= cut * heard[2 * f + 1]
        }
    }
}
