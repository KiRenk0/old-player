package com.oldplayer.core.audio

import com.oldplayer.core.t
import java.io.Closeable
import java.io.InterruptedIOException
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread
import kotlin.math.*

enum class PlaybackState { Stopped, Playing, Paused }

/** Standard mixes at the device's rate, Source opens the device at the song's rate, BitPerfect also skips every change to the samples. */
enum class OutputMode { Standard, Source, BitPerfect, UsbDirect }

/** Thrown by a [ByteSource] whose reading was called off because something else is about to play. */
class ReadCancelled : InterruptedIOException("cancelled")

/** One thing to play. Start and end (seconds) cut a CUE track out of a longer file. */
class PlayItem(
    val tag: Any, val start: Double = 0.0, val end: Double? = null, val gain: ReplayGain = ReplayGain(),
    /** Whether it continues the item given, as the next song of an album does. A smart crossfade leaves such a join alone. */
    val follows: (PlayItem) -> Boolean = { false },
    /** Whether it stands among songs of its album; see [ReplayGainMode.Auto]. */
    val inAlbum: Boolean = false,
    /** Where to begin when it comes after another one, for songs that remember their place. */
    val from: Double = 0.0,
    /** Lets a [Mixer] join it to its neighbours; null where reading a file twice costs too much. */
    val mix: MixInfo? = null,
    val open: () -> PcmSource,
)

data class EngineSettings(
    val output: OutputMode = OutputMode.Standard, val crossfadeSeconds: Double = 0.0,
    val replayGain: ReplayGainMode = ReplayGainMode.Off, val replayGainPreampDb: Double = 0.0,
    val playbackSpeed: Double = 1.0,
    /** From -12 to 12. Does not change the speed. */
    val pitchSemitones: Double = 0.0,
    /** Fades out and in when music is paused, stopped, jumped in or replaced; 0 for not at all. */
    val fadeMs: Int = 0,
    /** Does not crossfade between songs of an album that follow each other. */
    val smartCrossfade: Boolean = false,
    val skipSilence: Boolean = false,
    /** The loudest the player gets, from 0 to 1, whatever the volume of the phone. */
    val volumeLimit: Double = 1.0,
    /** Joins songs by beat, key and voice instead of a plain crossfade, see [Mixer]. */
    val smartMix: Boolean = false,
)

/** What happens to the sound between the file and the device. */
class SignalPath(val source: SourceInfo, val outputRate: Int, val outputChannels: Int, val output: String, val resampled: Boolean, val untouched: Boolean, val steps: List<String>)

data class OutputRequest(val mode: OutputMode, val sampleRate: Int, val channels: Int, val bits: Int)

interface Output : Closeable {
    val sampleRate: Int
    val channels: Int
    /** Frames taken from the engine that have not reached the listener yet. */
    val latencyFrames: Long
    val description: String
    /** The device follows the song's format instead of the other way round. */
    val followsSource: Boolean
    val exact: Boolean
    fun satisfies(r: OutputRequest): Boolean
    fun play()
    fun pause()
}

/** Creates an output; [fill] must fill the whole buffer, [broken] reports a lost device. */
typealias OutputFactory = (request: OutputRequest, fill: (FloatArray, Int) -> Unit, broken: (Exception) -> Unit) -> Output

/**
 * Decode thread -> ring buffer -> device thread. The next item is opened early and appended to the same ring, so
 * consecutive tracks join with no gap. Position and visuals follow what has actually been heard. A port of
 * windows/OldPlayer.Core/Audio/PlaybackEngine.cs; keep the two in step.
 */
/** [next] is told after which item the new one will be heard. Items are asked for well before they are heard, short ones several at a time. */
class PlaybackEngine(
    private val next: (PlayItem) -> PlayItem?,
    /** Makes what takes the voice out, for a sample rate. */
    cutter: (Int) -> VoiceCutter = { throw UnsupportedOperationException("no voice model") },
    private val mixer: Mixer? = null,
    private val createOutput: OutputFactory,
) : Closeable {
    private class Voice(val item: PlayItem, val source: PcmSource) : Closeable {
        var framesRead = 0L // output frames since the item's start
        var frameLimit = Long.MAX_VALUE
        var gain = 1f
        var startedAt = 0.0
        val length get() = (item.end ?: source.info.seconds) - item.start

        fun read(buffer: FloatArray, frames: Int = buffer.size / source.outputChannels): Int {
            val channels = source.outputChannels
            val wanted = min(frames.toLong(), frameLimit - framesRead).toInt()
            if (wanted <= 0) return 0
            val got = source.read(buffer, wanted * channels)
            framesRead += got / channels
            if (gain != 1f) for (i in 0 until got) buffer[i] *= gain
            return got / channels
        }

        override fun close() = source.close()
    }

    /** From ring frame [atFrame] on, [item] is what the listener hears. */
    private class Segment(val atFrame: Long, val itemFrame: Long, val item: PlayItem, val info: SourceInfo, val length: Double, val speed: Double = 1.0)

    private val control = Any() // serialises play, seek, stop and settings
    private val ringLock = Object() // guards ring indices and segments; held only briefly
    private val events = Executors.newSingleThreadScheduledExecutor { Thread(it, "player-events").apply { isDaemon = true } }

    private var settings = EngineSettings()
    @Volatile private var output: Output? = null
    private var decoding: Thread? = null
    @Volatile private var stopping = false

    private var ring = FloatArray(0)
    private var ringChannels = 2
    private var written = 0L
    private var read = 0L // absolute frames
    private val segments = ArrayDeque<Segment>()
    @Volatile private var audible: Segment? = null
    private var drained = false // the decoder is done, nothing more will be written
    private var reopenWith: PlayItem? = null // the next item needs another device format
    private var endRaised = false

    private var eq: Equalizer? = null
    private var peq: ParametricEqualizer? = null
    @Volatile private var chain: EffectChain? = null
    @Volatile var effects = EffectBook.usual; private set
    private class Loop(val item: PlayItem, val from: Double, val to: Double)
    @Volatile private var loop: Loop? = null
    private var fade = 1f // moves towards fadeTarget, one step a frame
    @Volatile private var fadeTarget = 1f
    @Volatile private var silent = java.util.concurrent.CountDownLatch(0)
    /** Reads an impulse response at a sample rate; null when it cannot be read. */
    var impulse: (file: String, rate: Int) -> Array<FloatArray>? = { _, _ -> null }
    private val sing = SingStage(ringLock, ::ringNow, ::copyMix, cutter) { s -> runCatching { events.execute { onSingState(s) } } }
    private var epoch = 0 // counts the starts, so that the voice of an old one is never used
    private var limiter: Limiter? = null
    private var eqEnabled = false
    private var eqPreamp = 0.0
    private var eqGains = DoubleArray(Equalizer.BANDS)
    private var peqEnabled = false
    private var peqPreamp = 0.0
    private var peqBands: List<ParametricBand> = emptyList()
    @Volatile private var nextInvalidated = false
    @Volatile private var bypass = false
    private var breaks = 0
    private var lastBreak = 0L

    val tap = AudioTap()
    @Volatile var state = PlaybackState.Stopped; private set
    @Volatile var outputDescription = ""; private set

    /** All of these arrive on one worker thread, in order. */
    var onItemStarted: (PlayItem, SourceInfo) -> Unit = { _, _ -> }
    var onStateChanged: (PlaybackState) -> Unit = {}
    var onFinished: () -> Unit = {}
    var onFailed: (PlayItem?, Exception) -> Unit = { _, _ -> }
    var onSingState: (SingState) -> Unit = {}

    fun setEqualizer(enabled: Boolean, preampDb: Double, gains: DoubleArray) {
        eqEnabled = enabled
        eqPreamp = preampDb
        eqGains = gains.copyOf()
        eq?.set(enabled, preampDb, eqGains)
    }

    fun setParametricEq(enabled: Boolean, preampDb: Double, bands: List<ParametricBand>) {
        peqEnabled = enabled
        peqPreamp = preampDb
        peqBands = bands.toList()
        peq?.set(enabled, preampDb, peqBands)
    }

    /** Sing: separates the voice from the music while it plays. [vocalLevel] 1 leaves it alone, 0 takes it out. */
    fun setSing(enabled: Boolean, vocalLevel: Float) {
        sing.set(enabled, vocalLevel)
        wake()
    }

    val singState get() = sing.state
    /** What the last transition was made of, for tests on a device. */
    @Volatile var lastMix = ""; private set

    /** False where the samples must not be touched (bit-perfect) or are not stereo. */
    val canSing get() = !bypass && output.let { it == null || it.channels == 2 }

    val isDspBypass: Boolean get() = bypass

    /** The order of the effects. May read a file, so not from the screen's thread. */
    fun setEffects(list: List<EffectSpec>): Unit = synchronized(control) {
        effects = EffectBook.tidy(list)
        chain?.set(effects)
    }

    // ---- repeating a part ----------------------------------------------------------------------

    /** The part that is repeated, in seconds, when it is one of the item being heard. */
    val loopRange: Pair<Double, Double>? get() = loop?.takeIf { it.item === audible?.item }?.let { it.from to it.to }

    /** Plays a part of the current item over and over, without a gap. Nothing happens when the part is shorter than a twentieth of a second. */
    fun setLoop(from: Double, to: Double): Unit = synchronized(control) {
        val s = audible ?: return
        if (to - from < 0.05 || s.length > 0 && from > s.length - 0.05) return
        loop = Loop(s.item, from, to)
        val at = position
        // Music beyond the end has been decoded already, so begin anew.
        startLocked(s.item, if (at >= from && at < to - 0.02) at else from, state == PlaybackState.Paused)
    }

    fun clearLoop() { loop = null; wake() }

    // ---- what happens to the sound -------------------------------------------------------------

    val path: SignalPath? get() {
        val s = audible ?: return null
        val o = output ?: return null
        val rate = if (s.info.isDsd) 176400 else s.info.sampleRate
        fun khz(r: Int) = (if (r % 1000 == 0) "${r / 1000}" else "${r / 100 / 10.0}") + " kHz"
        fun signed(v: Double) = String.format(java.util.Locale.ROOT, "%+.1f", v)
        val steps = ArrayList<String>()
        if (s.info.isDsd) steps += t("DSD 转 PCM ${khz(rate)}", "DSD to PCM ${khz(rate)}")
        if (rate != o.sampleRate) steps += t("重采样 ${khz(rate)} → ${khz(o.sampleRate)}", "Resampled ${khz(rate)} → ${khz(o.sampleRate)}")
        if (s.info.channels != o.channels) steps += t("声道 ${s.info.channels} → ${o.channels}", "Channels ${s.info.channels} → ${o.channels}")
        if (!bypass) {
            val gain = 20 * log10(gainOf(s.item).toDouble())
            if (abs(gain) > 0.005) steps += t("响度平衡 ${signed(gain)} dB", "Levelling ${signed(gain)} dB")
            if (settings.skipSilence) steps += t("跳过静音", "Silence left out")
            if (abs(s.speed - 1) > 1e-4) steps += t("速度 ${s.speed}x", "Speed ${s.speed}x")
            if (Tempo.ratioOf(settings.pitchSemitones) != 1.0) steps += t("音高 ${signed(settings.pitchSemitones)} 半音", "Pitch ${signed(settings.pitchSemitones)} semitones")
            if (sing.state != SingState.Off) steps += t("人声分离", "Voice separation")
            for (e in effects) if (when (e.kind) { EffectKind.Equalizer -> eqEnabled; EffectKind.Parametric -> peqEnabled && peqBands.isNotEmpty(); EffectKind.Convolution -> e.on && e.file.isNotEmpty(); else -> e.on }) steps += e.kind.title
            val limit = loudest()
            if (limit < 1f) steps += t("音量上限 ${signed(20 * log10(limit.toDouble().coerceAtLeast(1e-5)))} dB", "Volume limit ${signed(20 * log10(limit.toDouble().coerceAtLeast(1e-5)))} dB")
        }
        return SignalPath(s.info, o.sampleRate, o.channels, o.description, rate != o.sampleRate, steps.isEmpty(), steps)
    }

    /** The curve matches perceived loudness. */
    private fun loudest() = settings.volumeLimit.coerceIn(0.0, 1.0).toFloat().let { it * it }

    private fun gainOf(item: PlayItem) = item.gain.linear(
        if (settings.replayGain != ReplayGainMode.Auto) settings.replayGain else if (item.inAlbum) ReplayGainMode.Album else ReplayGainMode.Track, settings.replayGainPreampDb)

    // ---- fades ---------------------------------------------------------------------------------

    /** Waits until nothing is heard any more. Under [control], which only the player's worker takes for long. */
    private fun fadeOutLocked() {
        val o = output ?: return
        if (settings.fadeMs <= 0 || bypass || endRaised) return
        val quiet = java.util.concurrent.CountDownLatch(1)
        silent = quiet
        fadeTarget = 0f
        if (quiet.await(settings.fadeMs + 500L, TimeUnit.MILLISECONDS)) Thread.sleep(o.latencyFrames * 1000 / o.sampleRate)
    }

    fun apply(wanted: EngineSettings): Unit = synchronized(control) {
        val reopen = wanted.output != settings.output
        if (wanted.smartMix != settings.smartMix) invalidateNext()
        settings = wanted
        val now = audible
        if (reopen && now != null && state != PlaybackState.Stopped) startLocked(now.item, position, state == PlaybackState.Paused)
    }

    /** Seconds into the item being heard. */
    val position: Double get() {
        synchronized(ringLock) {
            val s = audible ?: return 0.0
            val o = output ?: return 0.0
            val frame = max(0, heard(o) - s.atFrame) * s.speed + s.itemFrame
            val limit = if (s.length > 0) s.length else Double.MAX_VALUE
            return min(limit, frame / o.sampleRate.toDouble())
        }
    }

    val duration: Double get() = audible?.length ?: 0.0
    val currentItem: PlayItem? get() = audible?.item

    private fun heard(o: Output) = max(0, read - o.latencyFrames)

    fun play(item: PlayItem, from: Double = 0.0): Unit = synchronized(control) { startLocked(item, from, false) }

    fun pause(): Unit = synchronized(control) {
        if (state != PlaybackState.Playing) return
        changeState(PlaybackState.Paused) // first, so the button does not wait for the fade
        fadeOutLocked()
        output?.pause()
    }

    fun resume(): Unit = synchronized(control) {
        if (state != PlaybackState.Paused) return
        fadeTarget = 1f
        output?.play()
        changeState(PlaybackState.Playing)
    }

    fun stop(): Unit = synchronized(control) {
        if (state == PlaybackState.Playing) fadeOutLocked()
        teardown()
        closeOutput()
        loop = null
        audible = null
        changeState(PlaybackState.Stopped)
    }

    fun seek(seconds: Double): Unit = synchronized(control) {
        val s = audible ?: return
        startLocked(s.item, seconds.coerceIn(0.0, if (s.length > 0) s.length else max(seconds, 0.0)), state == PlaybackState.Paused)
    }

    /** Call after the queue changes so an already opened next item is thrown away. */
    fun invalidateNext() {
        nextInvalidated = true
        wake()
    }

    private fun wake() = synchronized(ringLock) { ringLock.notifyAll() }

    private fun startLocked(item: PlayItem, from: Double, paused: Boolean) {
        var voice: Voice? = null
        try {
            voice = Voice(item, item.open()) // may take a while over a network; the old song goes on until the new one is there
            // A smart transition slips into the new song by itself.
            if (slipInto(voice, from, paused)) return
            if (state == PlaybackState.Playing) fadeOutLocked()
            teardown()
            ensureOutput(voice.source)
            prepare(voice, from)
            if (loop?.item !== item) loop = null
            chain!!.reset()
            // A song begins as it is; in the middle of one the fade has to come in again.
            fade = if (from > 0 && settings.fadeMs > 0) 0f else 1f
            fadeTarget = 1f
            val info = voice.source.info
            val o = output!!
            val first = voice
            synchronized(ringLock) {
                ringChannels = o.channels
                // Five seconds: two ahead of what is heard, three when singing, and the past the separation looks back at.
                val size = o.sampleRate * 5 * o.channels
                if (ring.size != size) ring = FloatArray(size)
                epoch++
                written = 0
                read = 0
                drained = false
                endRaised = false
                reopenWith = null
                segments.clear()
                val changed = audible?.item !== item
                val initSpeed = if (bypass) 1.0 else settings.playbackSpeed.coerceIn(0.5, 2.0)
                audible = Segment(0, (from * o.sampleRate).toLong(), item, info, first.length, initSpeed)
                if (changed) events.execute { onItemStarted(item, info) }
            }
            tap.reset(o.sampleRate, o.channels)
            sing.configure(o.sampleRate, ring.size / o.channels)
            stopping = false
            nextInvalidated = false
            decoding = thread(name = "decode", isDaemon = true) { decodeLoop(first, o) }
            voice = null // now owned by the thread
            if (paused) changeState(PlaybackState.Paused)
            else {
                o.play()
                changeState(PlaybackState.Playing)
            }
        } catch (e: Exception) {
            voice?.close()
            teardown()
            closeOutput()
            audible = null
            changeState(PlaybackState.Stopped)
            if (e !is ReadCancelled) events.execute { onFailed(item, e) }
        }
    }

    /**
     * Another song was asked for while one is playing: the sound goes on, the old song fades away under the beginning of the new
     * one. False when that is not possible here; then the new song starts the plain way.
     */
    private fun slipInto(voice: Voice, from: Double, paused: Boolean): Boolean {
        val o = output ?: return false
        val old = audible ?: return false
        if (!settings.smartMix || paused || state != PlaybackState.Playing || bypass || o.channels != 2 || !compatible(voice, o) || old.item === voice.item || sing.wanted || abs(settings.playbackSpeed - 1) > 1e-4 || settings.pitchSemitones != 0.0) return false
        stopping = true // the decoder of the old song stops, what it has already written goes on sounding
        wake()
        decoding?.let { if (it !== Thread.currentThread()) it.join() }
        decoding = null
        loop = null
        prepare(voice, from)
        val rate = o.sampleRate
        val head = FloatArray((SLIP_SECONDS * rate).toInt() * 2)
        val got = voice.read(head)
        val info = voice.source.info
        synchronized(ringLock) {
            val left = min(written - read, got.toLong()).toInt()
            for (f in 0 until got) {
                val up = sin(min(1.0, f / (0.12 * rate)) * PI / 2).toFloat()
                val down = if (f < left) cos(min(1.0, f / left.toDouble()) * PI / 2).toFloat().let { it * it } else 0f
                val at = ((read + f) % (ring.size / 2)).toInt() * 2
                for (c in 0..1) head[2 * f + c] = head[2 * f + c] * up + if (down > 0) ring[at + c] * down else 0f
            }
            epoch++
            read = 0
            written = got.toLong()
            head.copyInto(ring, 0, 0, got * 2)
            drained = false
            endRaised = false
            reopenWith = null
            segments.clear()
            audible = Segment(0, (from * rate).toLong(), voice.item, info, voice.length)
        }
        events.execute { onItemStarted(voice.item, info) }
        stopping = false
        nextInvalidated = false
        decoding = thread(name = "decode", isDaemon = true) { decodeLoop(voice, o) }
        return true
    }

    private fun request(source: PcmSource) = when (settings.output) {
        OutputMode.Standard -> OutputRequest(OutputMode.Standard, 0, 2, 0)
        else -> OutputRequest(settings.output, nativeRate(source), if (settings.output == OutputMode.BitPerfect) source.info.channels else 2, source.info.bitDepth)
    }

    private fun nativeRate(source: PcmSource) = if (source.info.isDsd) 176400 else source.info.sampleRate

    private fun ensureOutput(source: PcmSource) {
        val wanted = request(source)
        if (output?.satisfies(wanted) == true) return
        closeOutput()
        val o = createOutput(wanted, ::fill, ::broken)
        output = o
        outputDescription = o.description
        val first = Equalizer(o.sampleRate, o.channels).apply { set(eqEnabled, eqPreamp, eqGains) }
        val second = ParametricEqualizer(o.sampleRate, o.channels).apply { set(peqEnabled, peqPreamp, peqBands) }
        eq = first
        peq = second
        chain = EffectChain(o.sampleRate, o.channels, first, second) { file, rate -> impulse(file, rate) }.apply { set(effects) }
        limiter = Limiter(o.sampleRate, o.channels)
        bypass = o.exact
    }

    private fun prepare(voice: Voice, from: Double) {
        val o = output!!
        voice.source.configure(o.sampleRate, o.channels)
        val start = voice.item.start + from
        if (start > 0) voice.source.seek(start)
        voice.item.end?.let { voice.frameLimit = Math.round((it - voice.item.start) * o.sampleRate) }
        voice.framesRead = (from * o.sampleRate).toLong()
        voice.startedAt = from
        voice.gain = if (bypass) 1f else gainOf(voice.item)
    }

    // ---- decode thread -------------------------------------------------------------------------

    private fun decodeLoop(first: Voice, o: Output) {
        android.os.Process.setThreadPriority(android.os.Process.THREAD_PRIORITY_AUDIO)
        var current = first
        var next: Voice? = null
        val channels = o.channels
        val rate = o.sampleRate
        val block = FloatArray(2048 * channels)
        val mix = FloatArray(block.size)
        val stretcher = Tempo(rate, channels)
        val silence = SilenceGate(rate, channels)
        var activeSpeed = if (bypass) 1.0 else settings.playbackSpeed.coerceIn(0.5, 2.0)
        var activePitch = if (bypass) 1.0 else Tempo.ratioOf(settings.pitchSemitones)
        stretcher.set(activeSpeed, activePitch)
        var nextAsked = false
        var quiet = false
        var fadeTotal = 0L
        var fadeDone = 0L // fadeTotal is non-zero while crossfading into `next`
        var planner: MixPlanner? = null
        var join: Transition? = null // worked out: how to get into `next`, which stands ready behind it
        fun rewind(part: Loop) {
            current.source.seek(current.item.start + part.from)
            current.framesRead = (part.from * rate).toLong()
            current.startedAt = part.from
            addSegment(current, activeSpeed)
        }
        try {
            while (!stopping) {
                if (nextInvalidated && fadeTotal == 0L) {
                    nextInvalidated = false
                    next?.close()
                    next = null
                    nextAsked = false
                    planner?.close()
                    planner = null
                    join = null
                }
                val wantedSpeed = if (bypass) 1.0 else settings.playbackSpeed.coerceIn(0.5, 2.0)
                val wantedPitch = if (bypass) 1.0 else Tempo.ratioOf(settings.pitchSemitones)
                if (abs(wantedSpeed - activeSpeed) > 1e-4 || wantedPitch != activePitch) {
                    if (!stretcher.isBypass) {
                        val (data, count) = stretcher.flush()
                        if (count > 0) writeWaiting(data, count)
                    }
                    activeSpeed = wantedSpeed
                    activePitch = wantedPitch
                    stretcher.set(activeSpeed, activePitch)
                    synchronized(ringLock) { segments.addLast(Segment(written, current.framesRead, current.item, current.source.info, current.length, activeSpeed)) }
                }
                if (!waitForRoom(block.size / channels)) continue

                val part = loop?.takeIf { it.item === current.item && fadeTotal == 0L }
                val loopEnd = if (part == null) Long.MAX_VALUE else (part.to * rate).toLong()
                if (part != null && current.framesRead >= loopEnd) { rewind(part); continue }

                val remaining = if (part == null && current.length > 0) (current.length * rate).toLong() - current.framesRead else Long.MAX_VALUE
                val smart = mixer != null && settings.smartMix && !bypass && channels == 2 && current.item.mix != null
                var fade = if (bypass || smart) 0L else (settings.crossfadeSeconds * rate).toLong()

                // A transition takes some seconds to work out and may begin well before the end.
                if (!nextAsked && remaining < if (smart) rate * 110L else fade + rate * 5L) {
                    nextAsked = true
                    next = openNext(current.item)
                    val coming = next
                    if (smart && coming?.item?.mix != null && coming.startedAt == 0.0 && compatible(coming, o) && coming.item.tag != current.item.tag && min(current.length, coming.length) > 40)
                        planner = MixPlanner(mixer!!, current.item, current.startedAt, current.gain, coming.item, coming.gain, rate)
                }
                if (planner?.done == true) {
                    lastMix = planner.result.let { j -> "took=${planner.tookMs} rate=$rate " + (j?.run { "cut=$cut frames=${samples.size / 2} resume=$resume beat=$onBeat/$beats" } ?: "none") } + " at=${current.framesRead}"
                    // Null when it is too late, or the listener has jumped past it.
                    join = planner.result?.takeIf { it.cut > current.framesRead }
                    planner = null
                    // The second song goes on behind the transition; reading up to there leaves it on the very sample.
                    join?.let { j -> while (next!!.framesRead < j.resume && !stopping) if (next!!.read(mix, min(mix.size / channels.toLong(), j.resume - next!!.framesRead).toInt()) == 0) break }
                }
                val joining = join
                if (joining != null && current.framesRead >= joining.cut) {
                    playJoin(joining, current, next!!, stretcher, activeSpeed)
                    current.close()
                    current = next!!
                    next = null
                    join = null
                    nextAsked = false
                    silence.reset()
                    continue
                }
                if (settings.smartCrossfade && fadeTotal == 0L && next?.let { it.item.follows(current.item) } == true) fade = 0
                if (fadeTotal == 0L && fade > 0 && next != null && remaining <= fade && compatible(next, o)) {
                    fadeTotal = max(1, min(fade, remaining))
                    fadeDone = 0
                    addSegment(next, activeSpeed)
                }

                val stop = min(loopEnd, joining?.cut ?: Long.MAX_VALUE)
                val frames = current.read(block, min((block.size / channels).toLong(), stop - current.framesRead).toInt())
                if (frames == 0 && part != null) { rewind(part); continue }
                if (fadeTotal > 0) {
                    // Keep reading the new track even if the old one ended slightly early.
                    val coming = next!!
                    val count = if (frames > 0) frames else min((block.size / channels).toLong(), fadeTotal - fadeDone).toInt()
                    if (frames == 0) block.fill(0f)
                    val got = if (count > 0) coming.read(mix, count) else 0
                    for (f in 0 until count) {
                        val t = min(1.0, (fadeDone + f) / fadeTotal.toDouble()) * PI / 2
                        val down = cos(t).toFloat()
                        val up = sin(t).toFloat()
                        for (c in 0 until channels) {
                            val i = f * channels + c
                            block[i] = block[i] * down + if (f < got) mix[i] * up else 0f
                        }
                    }
                    fadeDone += count
                    if (count > 0) writeStretched(stretcher, block, count * channels)
                    if (fadeDone < fadeTotal && count > 0) continue
                    current.close()
                    current = coming
                    next = null
                    fadeTotal = 0
                    nextAsked = false
                    continue
                }
                if (frames > 0) {
                    if (!settings.skipSilence || bypass) {
                        silence.reset()
                        writeStretched(stretcher, block, frames * channels)
                        continue
                    }
                    val skipped = silence.skipping
                    silence.look(block, frames)
                    val keep = silence.keep
                    val on = silence.resume
                    if (keep > 0) writeStretched(stretcher, block, keep * channels)
                    if (on < frames) {
                        if (skipped || on > keep) synchronized(ringLock) { segments.addLast(Segment(written, current.framesRead - frames + on, current.item, current.source.info, current.length, activeSpeed)) }
                        block.copyInto(block, 0, on * channels, frames * channels)
                        writeStretched(stretcher, block, (frames - on) * channels)
                    }
                    continue
                }

                // End of this item.
                if (!stretcher.isBypass) {
                    val (data, count) = stretcher.flush()
                    if (count > 0) writeWaiting(data, count)
                }
                if (!nextAsked) next = openNext(current.item)
                val coming = next ?: break
                if (!compatible(coming, o)) {
                    synchronized(ringLock) { reopenWith = coming.item }
                    break
                }
                addSegment(coming, activeSpeed)
                current.close()
                current = coming
                next = null
                nextAsked = false
                silence.reset()
            }
        } catch (_: ReadCancelled) {
            quiet = true // something new is about to start
        } catch (e: Exception) {
            val item = current.item
            events.execute { onFailed(item, e) }
        } finally {
            current.close()
            next?.close()
            planner?.close()
            if (!quiet) synchronized(ringLock) { drained = true }
        }
    }

    private fun playJoin(join: Transition, first: Voice, second: Voice, stretcher: Tempo, speed: Double) {
        val piece = FloatArray(2048 * 2)
        var place = 0
        var at = 0
        while (at < join.samples.size / 2 && !stopping) {
            if (!waitForRoom(piece.size / 2)) continue
            // The tempo changes on the way, so the place is told anew all the time.
            while (place < join.places.size && join.places[place].at <= at) join.places[place++].let { p ->
                val v = if (p.second) second else first
                synchronized(ringLock) { segments.addLast(Segment(written, p.itemFrame, v.item, v.source.info, v.length, speed)) }
            }
            val count = min(piece.size, join.samples.size - 2 * at)
            join.samples.copyInto(piece, 0, 2 * at, 2 * at + count)
            writeStretched(stretcher, piece, count)
            at += count / 2
        }
        synchronized(ringLock) { segments.addLast(Segment(written, second.framesRead, second.item, second.source.info, second.length, speed)) }
    }

    /** Skips items that will not open, reporting each one, so a bad file never stops the queue. */
    private fun openNext(after: PlayItem): Voice? {
        var last = after
        repeat(50) {
            if (stopping) return null
            val item = next(last) ?: return null
            last = item
            try {
                val voice = Voice(item, item.open())
                if (compatible(voice, output!!)) prepare(voice, item.from)
                return voice
            } catch (e: ReadCancelled) {
                throw e
            } catch (e: Exception) {
                events.execute { onFailed(item, e) }
            }
        }
        return null
    }

    private fun compatible(v: Voice, o: Output) = o.satisfies(request(v.source))

    private fun writeStretched(stretcher: Tempo, samples: FloatArray, count: Int) {
        if (stretcher.isBypass) { write(samples, count); return }
        val (data, outCount) = stretcher.process(samples, count)
        if (outCount > 0) writeWaiting(data, outCount)
    }

    private fun writeWaiting(samples: FloatArray, count: Int) {
        var offset = 0
        while (offset < count && !stopping) {
            val take: Int
            synchronized(ringLock) {
                val free = max(0, aheadFrames - (written - read).toInt())
                if (free == 0) { ringLock.wait(20); take = 0 }
                else {
                    take = min((count - offset) / ringChannels, free) * ringChannels
                    val at = (written * ringChannels % ring.size).toInt()
                    val head = min(take, ring.size - at)
                    samples.copyInto(ring, at, offset, offset + head)
                    samples.copyInto(ring, 0, offset + head, offset + take)
                    written += take / ringChannels
                }
            }
            offset += take
        }
    }

    private fun addSegment(v: Voice, speed: Double) = synchronized(ringLock) { segments.addLast(Segment(written, v.framesRead, v.item, v.source.info, v.length, speed)) }

    private val singing get() = sing.wanted && canSing

    /** How far decoding may run ahead of what is heard. The voice takes about a second of future to tell apart. */
    private val aheadFrames get() = ring.size / ringChannels / 5 * if (singing) 3 else 2

    /** The device side only wakes this thread when a good part has been heard, so a phone can sleep in between. */
    private fun waitForRoom(frames: Int): Boolean = synchronized(ringLock) {
        if (written - read + frames <= aheadFrames) return true
        if (sing.wanted) ringLock.notifyAll() // enough is there for the separation to go on
        ringLock.wait(500)
        false
    }

    private fun ringNow() = RingState(epoch, read, written, drained)

    /** For the voice separation, under ringLock. Silence where there is nothing, or nothing any more. */
    private fun copyMix(from: Long, stereo: FloatArray) {
        val capacity = ring.size / 2
        val start = max(from, max(0, written - capacity))
        val end = min(from + stereo.size / 2, written)
        stereo.fill(0f)
        if (end <= start) return
        val to = ((start - from) * 2).toInt()
        val at = (start % capacity).toInt() * 2
        val count = ((end - start) * 2).toInt()
        val head = min(count, ring.size - at)
        ring.copyInto(stereo, to, at, at + head)
        ring.copyInto(stereo, to + head, 0, count - head)
    }

    private fun write(samples: FloatArray, count: Int) = synchronized(ringLock) {
        val at = (written * ringChannels % ring.size).toInt()
        val head = min(count, ring.size - at)
        samples.copyInto(ring, at, 0, head)
        samples.copyInto(ring, 0, head, count)
        written += count / ringChannels
    }

    // ---- device thread -------------------------------------------------------------------------

    /** Always fills the whole buffer; silence when starved so the device keeps running. */
    private fun fill(buffer: FloatArray, size: Int) {
        val frames: Int
        val channels: Int
        val sings: Boolean
        synchronized(ringLock) {
            channels = ringChannels
            sings = !bypass && channels == 2
            val now = ringNow()
            val held = fadeTarget == 0f && fade == 0f // faded out: the music waits here
            frames = if (held || sings && sing.hold(now)) 0 else min((size / channels).toLong(), written - read).toInt()
            if (sings && frames > 0) sing.take(now, frames)
            if (frames > 0) {
                val at = (read * channels % ring.size).toInt()
                val count = frames * channels
                val head = min(count, ring.size - at)
                ring.copyInto(buffer, 0, at, at + head)
                ring.copyInto(buffer, head, 0, count - head)
                read += frames
            }
            if (written - read < aheadFrames * (if (singing) 0.8 else 0.5)) ringLock.notifyAll()
        }
        val count = frames * channels
        buffer.fill(0f, count, size)
        if (count > 0) {
            if (sings) sing.mix(buffer, count)
            if (!bypass) chain?.process(buffer, count)
            tap.write(buffer, count)
            if (!bypass) {
                val limit = loudest()
                if (limit < 1f) for (i in 0 until count) buffer[i] *= limit
                limiter?.process(buffer, count)
                if (fadeTarget < 1f || fade < 1f) fade(buffer, frames, channels)
            }
        }
        if (fadeTarget == 0f && (fade == 0f || frames == 0)) { fade = 0f; silent.countDown() }
        checkProgress()
    }

    private fun fade(buffer: FloatArray, frames: Int, channels: Int) {
        val target = fadeTarget
        val step = if (settings.fadeMs > 0) 1000f / (settings.fadeMs * output!!.sampleRate.toLong()) else 1f
        for (f in 0 until frames) {
            fade = if (fade < target) min(target, fade + step) else max(target, fade - step)
            val gain = fade * fade * (3 - 2 * fade)
            for (c in 0 until channels) buffer[f * channels + c] *= gain
        }
    }

    private fun checkProgress() {
        var started: Segment? = null
        var finished = false
        var reopen: PlayItem? = null
        val o = output ?: return
        synchronized(ringLock) {
            val heard = heard(o)
            while (segments.isNotEmpty() && segments.first().atFrame <= heard) {
                val nextSeg = segments.removeFirst()
                val prevItem = audible?.item
                audible = nextSeg
                if (prevItem !== nextSeg.item) started = nextSeg
            }
            if (drained && !endRaised && read >= written) {
                endRaised = true
                finished = true
                reopen = reopenWith
            }
        }
        started?.let { s -> events.execute { onItemStarted(s.item, s.info) } }
        if (!finished) return
        // Let the device play out what it holds.
        events.schedule({
            synchronized(control) {
                if (!endRaised) return@synchronized // something else was started meanwhile
                val following = reopen
                if (following != null) startLocked(following, following.from, false)
                else {
                    stop()
                    onFinished()
                }
            }
        }, o.latencyFrames * 1000 / o.sampleRate + 20, TimeUnit.MILLISECONDS)
    }

    /** Copies the audio being heard right now for the visuals. */
    fun snapshot(left: FloatArray, right: FloatArray): Boolean {
        val o = output ?: return false
        return state == PlaybackState.Playing && tap.snapshot(o.latencyFrames, left, right)
    }

    /** For recording: what has been heard since [ear] listened last. Stereo. Returns frames. */
    fun heard(ear: AudioTap.Ear, stereo: FloatArray): Int = output?.let { tap.heard(ear, it.latencyFrames, stereo) } ?: 0

    // ---- lifecycle -----------------------------------------------------------------------------

    /** Headphones changed or the sound server restarted. Open the device again where we were, unless that keeps failing. */
    private fun broken(e: Exception) = events.execute {
        synchronized(control) {
            val s = audible ?: return@synchronized
            val now = System.nanoTime()
            breaks = if (now - lastBreak < 10_000_000_000) breaks + 1 else 1
            lastBreak = now
            val (at, paused) = position to (state == PlaybackState.Paused)
            closeOutputAfterTeardown()
            if (breaks <= 3) startLocked(s.item, at, paused)
            else {
                stop()
                onFailed(s.item, e)
            }
        }
    }

    private fun closeOutputAfterTeardown() {
        teardown()
        closeOutput()
    }

    private fun teardown() {
        output?.pause()
        stopping = true
        wake()
        val t = decoding
        if (t != null && t !== Thread.currentThread()) t.join()
        decoding = null
    }

    private fun closeOutput() {
        output?.close()
        output = null
        outputDescription = ""
    }

    private fun changeState(s: PlaybackState) {
        if (state == s) return
        state = s
        events.execute { onStateChanged(s) }
    }

    private companion object { const val SLIP_SECONDS = 0.9 }

    override fun close() {
        sing.set(false, 1f)
        stop()
        events.shutdown()
    }
}
