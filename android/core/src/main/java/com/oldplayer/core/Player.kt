package com.oldplayer.core

import android.os.SystemClock
import com.oldplayer.core.audio.*
import com.oldplayer.core.library.LibraryDb
import com.oldplayer.core.library.Track
import kotlinx.coroutines.flow.*
import java.io.Closeable
import java.io.IOException
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

enum class RepeatMode { Off, All, One }

/** Which songs go on where they were left: none, those of twenty minutes and more, or all. */
enum class PlaceMemory { Off, Long, All }

data class SleepState(val endAtMs: Long? = null, val afterTrack: Boolean = false) {
    val active get() = afterTrack || endAtMs != null
}

/** Identity object for one slot in the queue; the same track may appear twice. */
class QueueEntry(@Volatile var track: Track) { val key = nextKey.incrementAndGet(); private companion object { val nextKey = java.util.concurrent.atomic.AtomicLong() } }

/** Queue and transport. A port of windows/OldPlayer.Core/Player.cs. May be called from any thread; nothing here blocks. */
class Player(
    private val library: LibraryDb, private val open: (Track, cancelled: AtomicBoolean) -> PcmSource,
    cutter: (Int) -> VoiceCutter = { throw UnsupportedOperationException("no voice model") }, mixer: com.oldplayer.core.audio.Mixer? = null, output: OutputFactory,
) : Closeable {
    private val lock = Any()
    private val entries = ArrayList<QueueEntry>()
    private var order = ArrayList<QueueEntry>() // play order; equals the queue unless shuffled
    private var failures = 0
    private var resumeFrom = 0.0
    private var sleepFuture: ScheduledFuture<*>? = null
    private var listeningTo: Track? = null
    private var listenedMs = 0L
    private var listeningSince = 0L
    private var startedAt = 0L // by the clock on the wall

    private val _current = MutableStateFlow<QueueEntry?>(null)
    private val _queue = MutableStateFlow<List<QueueEntry>>(emptyList())
    private val _state = MutableStateFlow(PlaybackState.Stopped)
    private val _shuffle = MutableStateFlow(false)
    private val _repeat = MutableStateFlow(RepeatMode.Off)
    private val _sleep = MutableStateFlow(SleepState())
    private val _playing = MutableStateFlow<Pair<Track, SourceInfo>?>(null)
    private val _output = MutableStateFlow("")
    private val _messages = MutableSharedFlow<String>(extraBufferCapacity = 8)
    val current = _current.asStateFlow()
    val queue = _queue.asStateFlow()
    val state = _state.asStateFlow()
    val shuffle = _shuffle.asStateFlow()
    val repeat = _repeat.asStateFlow()
    val sleep = _sleep.asStateFlow()
    val position: Double get() = if (engine.state != PlaybackState.Stopped) engine.position else synchronized(lock) { resumeFrom }
    /** What is really being heard, with the facts of its stream. Follows [current] with a small delay. */
    val playing = _playing.asStateFlow()
    val output = _output.asStateFlow()
    val messages = _messages.asSharedFlow()
    /** Raised after a seek, for whoever shows a position without asking all the time. */
    val seeks = MutableStateFlow(0)
    /** A song has begun, on whatever thread that happened. */
    var onStarted: (Track) -> Unit = {}
    /** A song was heard for long enough to count: when it began and for how many milliseconds it was heard. */
    var onPlayed: (Track, startedAt: Long, listenedMs: Long) -> Unit = { _, _, _ -> }

    val engine = PlaybackEngine(::nextItem, cutter, mixer, output)

    init {
        engine.onItemStarted = ::itemStarted
        engine.onStateChanged = { s ->
            if (s != PlaybackState.Stopped) synchronized(lock) { resumeFrom = 0.0 }
            clock(s == PlaybackState.Playing)
            _output.value = engine.outputDescription
            _state.value = s
        }
        engine.onFinished = {
            recordListening()
            _loop.value = null
            _current.value?.track?.takeIf(::remembers)?.let { setPlace(it, 0) }
            synchronized(lock) { if (_sleep.value.afterTrack) _sleep.value = SleepState() }
        }
        engine.onFailed = ::failed
    }

    // ---- queue ---------------------------------------------------------------------------------

    private fun publish() { _queue.value = entries.toList() }

    /** @param from where to begin, in seconds; by default at the beginning, or where the song was left if it remembers that. */
    fun playAll(tracks: List<Track>, index: Int = 0, from: Double = 0.0) {
        keepPlace()
        val first = synchronized(lock) { resumeFrom = 0.0; fillQueue(tracks, index); failures = 0; _current.value }
        if (first != null) start(first, from)
    }

    /** Restores the queue from the last session without starting it. */
    fun restore(tracks: List<Track>, index: Int, positionSec: Double = 0.0) {
        synchronized(lock) {
            if (entries.isNotEmpty()) return
            fillQueue(tracks, index)
            resumeAt(positionSec)
        }
        seeks.update { it + 1 }
    }

    /** Takes up another queue where it was left. It plays on when something was playing. */
    fun switchQueue(tracks: List<Track>, index: Int, positionSec: Double) {
        val playing = synchronized(lock) { opening || engine.state == PlaybackState.Playing } // a song still being opened is on its way
        keepPlace()
        recordListening()
        if (!playing) replace { engine.stop() }
        val (e, from) = synchronized(lock) {
            fillQueue(tracks, index)
            resumeAt(positionSec)
            failures = 0
            if (!playing || _current.value == null) _playing.value = null
            _current.value to resumeFrom
        }
        if (playing) { if (e != null) start(e, from) else replace { engine.stop() } }
        seeks.update { it + 1 }
    }

    /** The end of a song is no place to go on from. */
    private fun resumeAt(seconds: Double) {
        val length = (_current.value?.track?.durationMs ?: 0L) / 1000.0
        resumeFrom = if (seconds <= 0.0 || (length > 0 && seconds >= length - 1.0)) 0.0 else seconds
    }

    private fun fillQueue(tracks: List<Track>, index: Int) {
        entries.clear()
        tracks.mapTo(entries) { QueueEntry(it) }
        _current.value = entries.getOrNull(index)
        reorder()
        publish()
    }

    fun enqueue(tracks: List<Track>, next: Boolean) {
        synchronized(lock) {
            val added = tracks.map { QueueEntry(it) }
            val now = _current.value
            entries.addAll(if (next && now != null) entries.indexOf(now) + 1 else entries.size, added)
            if (_shuffle.value) order.addAll(if (next && now != null) order.indexOf(now) + 1 else order.size, added) else reorder()
            publish()
        }
        engine.invalidateNext()
    }

    fun removeFromQueue(e: QueueEntry) {
        synchronized(lock) {
            if (e === _current.value) return // the playing slot stays so "next" keeps its place
            entries.remove(e)
            order.remove(e)
            publish()
        }
        engine.invalidateNext()
    }

    fun moveInQueue(from: Int, to: Int) {
        synchronized(lock) {
            if (from !in entries.indices || to !in entries.indices || from == to) return
            entries.add(to, entries.removeAt(from))
            if (!_shuffle.value) reorder()
            publish()
        }
        engine.invalidateNext()
    }

    fun clearQueue() {
        keepPlace()
        recordListening()
        synchronized(lock) {
            entries.clear()
            order.clear()
            _current.value = null
            _playing.value = null
            resumeFrom = 0.0
            sleepFuture?.cancel(false)
            sleepFuture = null
            _sleep.value = SleepState()
            publish()
        }
        engine.invalidateNext()
        replace { engine.stop() }
        seeks.update { it + 1 }
    }

    fun setShuffle(on: Boolean) {
        synchronized(lock) { _shuffle.value = on; reorder() }
        engine.invalidateNext()
    }

    fun setRepeat(mode: RepeatMode) { _repeat.value = mode; engine.invalidateNext() }

    /** Rows changed in the library (tags, gain); keep the queue showing the new ones. */
    fun refresh(updated: Map<Long, Track>) = synchronized(lock) {
        for (e in entries) updated[e.track.id]?.let { e.track = it }
        publish()
        _playing.value?.let { (t, i) -> updated[t.id]?.let { _playing.value = it to i } }
    }

    private fun reorder() {
        order = ArrayList(entries)
        if (!_shuffle.value) return
        order.shuffle()
        val now = _current.value ?: return
        order.remove(now)
        order.add(0, now)
    }

    fun neighbour(step: Int, wrap: Boolean): QueueEntry? = synchronized(lock) {
        if (order.isEmpty()) return null
        val now = _current.value
        val i = if (now == null) (if (step > 0) 0 else order.size - 1) else order.indexOf(now) + step
        order.getOrNull(i) ?: if (wrap) order[(i + order.size) % order.size] else null
    }

    // ---- places in songs, and playback that follows the cursor ---------------------------------

    @Volatile var remember = PlaceMemory.Off
    private fun remembers(t: Track) = t.id > 0 && remember != PlaceMemory.Off && (remember == PlaceMemory.All || t.durationMs >= 20 * 60_000)

    /** The first and the last ten seconds are no place to go on from. */
    private fun keepPlace() {
        val e = _current.value ?: return
        if (engine.state == PlaybackState.Stopped || engine.currentItem?.tag !== e || !remembers(e.track)) return
        val ms = (position * 1000).toLong()
        val place = if (ms > 10_000 && ms < e.track.durationMs - 10_000) ms else 0
        setPlace(e.track, place)
    }

    /** The newest places, because writing them down takes its turn. */
    private val places = java.util.concurrent.ConcurrentHashMap<Long, Long>()
    private fun setPlace(t: Track, ms: Long) { places[t.id] = ms; waiting.execute { library.setResume(t.id, ms) } }

    /** Seconds. May read the database, so only on the workers. */
    private fun placeOf(t: Track) = if (remembers(t)) (places[t.id] ?: library.resumeOf(t.id)) / 1000.0 else 0.0

    private var cursor: Track? = null
    private var cursorAfter: QueueEntry? = null // the song the marked one was given out for; short songs are asked for several at a time, and it must come only once
    /** Whether the song marked in the list is the next to be played, whatever the queue says. */
    var followCursor = false
        set(v) { synchronized(lock) { field = v; cursor = null; cursorAfter = null }; engine.invalidateNext() }

    /** Tells which song is marked. Only once it has been played does the queue go on from there. */
    fun setCursor(track: Track?) {
        synchronized(lock) {
            if (!followCursor || cursor?.id == track?.id) return
            cursor = track
            cursorAfter = null
        }
        engine.invalidateNext()
    }

    /** The marked song's slot, made right after [before] when it is not in the queue. Under lock. */
    private fun cursorEntry(before: QueueEntry?): QueueEntry? {
        val t = cursor?.takeIf { followCursor && it.id != before?.track?.id && (cursorAfter == null || cursorAfter === before) } ?: return null
        cursorAfter = before
        entries.firstOrNull { it.track.id == t.id && it.track.uri == t.uri }?.let { return it }
        val e = QueueEntry(t)
        entries.add(if (before == null) entries.size else entries.indexOf(before) + 1, e)
        order.add(if (before == null) order.size else order.indexOf(before) + 1, e)
        publish()
        return e
    }

    private fun nextItem(after: PlayItem): PlayItem? = synchronized(lock) {
        if (_sleep.value.afterTrack) return null
        val before = after.tag as QueueEntry
        if (_repeat.value == RepeatMode.One) return item(before)
        cursorEntry(before)?.let { return item(it) }
        val from = (if (before in order) before else _current.value) ?: return null
        var i = order.indexOf(from) + 1
        if (i >= order.size) { if (_repeat.value != RepeatMode.All) return null; i = 0 }
        item(order[i])
    }

    private fun item(e: QueueEntry): PlayItem {
        val t = e.track
        return PlayItem(e, t.cueStartMs / 1000.0, t.cueEndMs?.let { it / 1000.0 }, t.gain, { before -> continues((before.tag as QueueEntry).track, e.track) }, inAlbum(e), placeOf(t),
            if (t.isNetwork) null else MixInfo(if (t.album.isEmpty()) "" else t.albumKey, t.discNo * 1000 + t.trackNo)) { open(t, reading) }
    }

    /** Whether [b] comes right after [a] on their album. */
    private fun continues(a: Track, b: Track) = a.albumKey == b.albumKey && a.album.isNotEmpty() && a.trackNo > 0 &&
        if (a.discNo == b.discNo) b.trackNo == a.trackNo + 1 else b.discNo == a.discNo + 1 && b.trackNo == 1

    private fun inAlbum(e: QueueEntry) = synchronized(lock) {
        val i = order.indexOf(e)
        i > 0 && continues(order[i - 1].track, e.track) || i >= 0 && i + 1 < order.size && continues(e.track, order[i + 1].track)
    }

    // ---- transport -----------------------------------------------------------------------------

    // Opening a file or a device can take seconds, over a network especially. All of that runs here, one after the
    // other, so no screen ever waits for it.
    private val orders = Executors.newSingleThreadScheduledExecutor { Thread(it, "player-orders").apply { isDaemon = true } }
    @Volatile private var reading = AtomicBoolean() // setting it frees whoever waits for the network
    private var newest = 0
    private var newestSeek = 0
    private var startsWaiting = 0
    private var opening = false // the newest order is a song that has not begun yet

    private fun order(act: () -> Unit) { orders.execute { try { act() } catch (e: Exception) { _messages.tryEmit(e.message ?: e.toString()) } } }

    /** Replaces whatever was playing or still waiting to play. */
    private fun replace(opens: Boolean = false, act: () -> Unit) {
        val mine: Int
        synchronized(lock) {
            reading.set(true)
            reading = AtomicBoolean()
            mine = ++newest
            startsWaiting++
            opening = opens
        }
        order { try { if (mine == synchronized(lock) { newest }) act() } finally { synchronized(lock) { startsWaiting--; if (mine == newest) opening = false } } }
    }

    private fun start(e: QueueEntry, from: Double = 0.0) {
        keepPlace()
        recordListening()
        synchronized(lock) { cursorAfter = null }
        _current.value = e
        replace(true) {
            val slow = if (e.track.isNetwork) waiting.schedule({ _messages.tryEmit(t("正在连接“${e.track.displayTitle}”…", "Connecting to “${e.track.displayTitle}”…")) }, 1, TimeUnit.SECONDS) else null
            try { item(e).let { engine.play(it, if (from == 0.0) it.from else from) } } finally { slow?.cancel(false) }
            seeks.update { it + 1 }
        }
    }
    private val waiting = Executors.newSingleThreadScheduledExecutor { Thread(it, "player-waiting").apply { isDaemon = true } }

    fun playEntry(e: QueueEntry) { synchronized(lock) { resumeFrom = 0.0 }; start(e) }

    fun play() = order {
        when (engine.state) {
            PlaybackState.Paused -> engine.resume()
            PlaybackState.Stopped -> {
                val (e, from) = synchronized(lock) { (_current.value ?: order.firstOrNull()) to resumeFrom }
                if (e != null) start(e, from)
            }
            else -> {}
        }
    }
    fun pause() = order { engine.pause() }
    fun toggle() { if (state.value == PlaybackState.Playing) pause() else play() }
    fun next() {
        val e = synchronized(lock) { cursorEntry(_current.value) } ?: neighbour(1, true) ?: return
        synchronized(lock) { resumeFrom = 0.0 }
        keepPlace()
        recordListening(true)
        start(e)
    }
    /** Restarts the track first, like the iPod did, and goes back only near its beginning. */
    fun previous() { if (position > 3) seek(0.0) else neighbour(-1, true)?.let { synchronized(lock) { resumeFrom = 0.0 }; start(it) } }
    fun stop() { keepPlace(); recordListening(); synchronized(lock) { resumeFrom = 0.0 }; replace { engine.stop() } }
    fun seek(seconds: Double) {
        if (engine.state == PlaybackState.Stopped) {
            synchronized(lock) {
                val cur = _current.value?.track ?: return
                val durSec = cur.durationMs / 1000.0
                resumeFrom = if (durSec > 0) seconds.coerceIn(0.0, durSec) else maxOf(0.0, seconds)
            }
            seeks.update { it + 1 }
            return
        }
        val mine: Int
        synchronized(lock) {
            // The engine reopens the song at the new place. A song still being opened must not be cut off, though.
            if (startsWaiting == 0) { reading.set(true); reading = AtomicBoolean() }
            mine = ++newestSeek
        }
        order { if (mine == synchronized(lock) { newestSeek }) { engine.seek(seconds); seeks.update { it + 1 } } }
    }
    fun setEffects(effects: List<EffectSpec>) = order { engine.setEffects(effects) }

    private val _loop = MutableStateFlow<Pair<Double, Double>?>(null)
    /** The part of the current song that is repeated, in seconds. */
    val loop = _loop.asStateFlow()
    fun setLoop(from: Double, to: Double) = order { engine.setLoop(from, to); _loop.value = engine.loopRange; seeks.update { it + 1 } }
    fun clearLoop() { engine.clearLoop(); _loop.value = null }

    fun apply(settings: EngineSettings) = order { engine.apply(settings); _output.value = engine.outputDescription }

    fun setSleepTimer(durationMs: Long?, afterTrack: Boolean = false) {
        synchronized(lock) {
            sleepFuture?.cancel(false)
            sleepFuture = null
            _sleep.value = when {
                afterTrack -> SleepState(null, true)
                durationMs != null && durationMs > 0 -> {
                    sleepFuture = waiting.schedule({ onSleepExpired() }, durationMs, TimeUnit.MILLISECONDS)
                    SleepState(System.currentTimeMillis() + durationMs, false)
                }
                else -> SleepState()
            }
        }
        engine.invalidateNext()
    }

    fun cancelSleepTimer() = setSleepTimer(null, false)

    private fun onSleepExpired() {
        synchronized(lock) {
            if (_sleep.value.endAtMs == null) return
            sleepFuture = null
            _sleep.value = SleepState()
        }
        pause()
    }

    // ---- engine events -------------------------------------------------------------------------

    private fun itemStarted(item: PlayItem, info: SourceInfo) {
        val e = item.tag as QueueEntry
        recordListening()
        var heard: QueueEntry? = null
        synchronized(lock) {
            if (_current.value !== e) heard = _current.value // the one before it came to its end
            if (cursor?.id == e.track.id) { cursor = null; cursorAfter = null }
            _current.value = e
            failures = 0
            listeningTo = e.track
            listenedMs = 0
            startedAt = System.currentTimeMillis()
            listeningSince = if (engine.state == PlaybackState.Playing) SystemClock.elapsedRealtime() else 0
        }
        heard?.track?.takeIf(::remembers)?.let { setPlace(it, 0) }
        _loop.value = engine.loopRange
        _playing.value = e.track to info
        _output.value = engine.outputDescription
        seeks.update { it + 1 }
        onStarted(e.track)
    }

    private fun clock(run: Boolean) = synchronized(lock) {
        val now = SystemClock.elapsedRealtime()
        if (listeningSince != 0L) listenedMs += now - listeningSince
        listeningSince = if (run) now else 0
    }

    private fun recordListening(passedOver: Boolean = false) {
        val (track, began, ms) = synchronized(lock) {
            clock(false)
            val t = listeningTo
            listeningTo = null
            Triple(t, startedAt, listenedMs).also { listenedMs = 0 }
        }
        if (track == null || track.id <= 0) return
        if (!LibraryDb.countsAsPlay(ms, track.durationMs)) {
            if (passedOver && LibraryDb.countsAsSkip(ms, track.durationMs)) waiting.execute { library.recordSkip(track.id) }
            return
        }
        waiting.execute { library.recordPlay(track.id, ms); onPlayed(track, began, ms) }
    }

    private fun failed(item: PlayItem?, e: Exception) {
        val entry = item?.tag as? QueueEntry
        val why = e.message ?: e.toString()
        _messages.tryEmit(if (entry == null) why else t("无法播放“${entry.track.displayTitle}”：$why", "Cannot play “${entry.track.displayTitle}”: $why"))
        // Only trouble with this one file moves on. A device problem would fail for every track, so stop there.
        if (e !is DecoderException && e !is IOException || engine.state != PlaybackState.Stopped) return
        val next = synchronized(lock) { if (++failures >= minOf(10, order.size)) null else neighbour(1, _repeat.value == RepeatMode.All) }
        if (next != null) start(next)
    }

    override fun close() {
        keepPlace()
        recordListening()
        synchronized(lock) { sleepFuture?.cancel(false); sleepFuture = null }
        reading.set(true)
        orders.shutdown()
        orders.awaitTermination(3, TimeUnit.SECONDS)
        engine.close()
    }
}
