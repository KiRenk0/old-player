package com.oldplayer.core

import com.oldplayer.core.audio.*
import org.junit.After
import org.junit.Assert.*
import org.junit.Test
import java.io.IOException
import java.util.concurrent.CopyOnWriteArrayList
import kotlin.concurrent.thread

class EngineTest {
    /** Counts upwards from [first], one step a frame, so any seam shows. */
    private class Ramp(private val frames: Int, private val first: Int = 0, rate: Int = 48000) : PcmSource {
        override val info = SourceInfo("ramp", "test", rate, 1, 16, 0, frames / rate.toDouble())
        override var outputRate = rate
        override var outputChannels = 1
        private var at = 0
        override fun configure(rate: Int, channels: Int) { outputRate = rate; outputChannels = channels }
        override fun read(target: FloatArray, samples: Int): Int {
            val n = minOf(samples / outputChannels, frames - at)
            for (f in 0 until n) for (c in 0 until outputChannels) target[f * outputChannels + c] = (first + at + f + 1) / 1e6f
            at += n
            return n * outputChannels
        }
        override fun seek(seconds: Double) { at = (seconds * info.sampleRate).toInt() }
        override fun close() {}
    }

    /** A sound card that takes everything as fast as it comes and remembers it. */
    private class Card(private val r: OutputRequest, private val fill: (FloatArray, Int) -> Unit, private val heard: MutableList<Float>) : Output {
        override val sampleRate = if (r.sampleRate == 0) 48000 else r.sampleRate
        override val channels = r.channels
        override val latencyFrames = 0L
        override val description = "card"
        override val followsSource = r.mode != OutputMode.Standard
        override val exact = false
        override fun satisfies(r: OutputRequest) = r == this.r
        @Volatile private var run = false
        @Volatile private var closed = false
        private val worker = thread(isDaemon = true) {
            val b = FloatArray(480 * channels)
            while (!closed) { if (run) { fill(b, b.size); synchronized(heard) { for (i in b.indices step channels) if (b[i] != 0f) heard.add(b[i]) } }; Thread.sleep(1) }
        }
        override fun play() { run = true }
        override fun pause() { run = false }
        override fun close() { closed = true; if (Thread.currentThread() !== worker) worker.join() }
    }

    private val heard = ArrayList<Float>()
    private val rates = CopyOnWriteArrayList<Int>()
    private val failures = CopyOnWriteArrayList<Any?>()
    private val started = CopyOnWriteArrayList<Any>()
    @Volatile private var finished = false
    private lateinit var engine: PlaybackEngine

    /** Half of everything is the voice, so whatever is put together from two different places shows. */
    private class Half(rate: Int) : VoiceCutter {
        override val hop = 1024 * rate / 44100
        override val window = 4 * hop
        override fun reset() {}
        override fun run(mix: FloatArray, first: Int, count: Int, voice: FloatArray) { for (i in 0 until count * hop * 2) voice[i] = mix[first * hop * 2 + i] / 2 }
        override fun close() {}
    }

    /** A sine that never pauses, forty and more seconds long. */
    private class Tone(private val frames: Int, private val step: Double) : PcmSource {
        override val info = SourceInfo("tone", "test", 48000, 2, 16, 0, frames / 48000.0)
        override var outputRate = 48000
        override var outputChannels = 2
        private var at = 0
        override fun configure(rate: Int, channels: Int) {}
        override fun read(target: FloatArray, samples: Int): Int {
            val n = minOf(samples / 2, frames - at)
            for (f in 0 until n) for (c in 0..1) target[f * 2 + c] = value(at + f, step)
            at += n
            return n * 2
        }
        override fun seek(seconds: Double) { at = (seconds * 48000).toInt() }
        override fun close() {}
        companion object { fun value(i: Int, step: Double) = (0.2 + 0.1 * Math.sin(i * step)).toFloat() }
    }

    @Test fun aTransitionIsPlayedToTheSample() {
        val length = 45 * 48000
        val cut = 30 * 48000L
        val resume = 5 * 48000L
        var joined: Boolean? = null
        val mixer = Mixer { first, second, rate, j, _ ->
            joined = j
            // What is handed over must be what the engine itself reads.
            assertEquals(length.toLong(), first.from + first.samples.size / 2)
            assertEquals(Tone.value(first.from.toInt(), 0.01), first.samples[0], 1e-6f)
            assertEquals(0L, second.from)
            assertEquals(Tone.value(77, 0.03), second.samples[154], 1e-6f)
            Transition(cut, FloatArray(4 * rate) { 0.4f }, resume, (0 until 2 * rate step 2048).map { MixPlace(it, it >= rate, if (it >= rate) resume - 2 * rate + it else cut + it) })
        }
        val rest = mutableListOf(PlayItem("b", mix = MixInfo("x", 2)) { Tone(length, 0.03) })
        engine = PlaybackEngine({ _ -> rest.removeFirstOrNull() }, ::Half, mixer) { r, fill, _ -> Card(r, fill, heard) }
        engine.onFinished = { finished = true }
        engine.onItemStarted = { i, _ -> started.add(i.tag) }
        engine.apply(EngineSettings(smartMix = true))
        engine.play(PlayItem("a", mix = MixInfo("x", 1)) { Tone(length, 0.01) })
        val end = System.nanoTime() + 60_000_000_000
        while (!finished && System.nanoTime() < end) Thread.sleep(5)
        assertTrue("finished", finished)
        assertEquals(true, joined)
        val all = synchronized(heard) { heard.toFloatArray() }
        assertEquals(cut + 2 * 48000 + length - resume, all.size.toLong())
        for (i in 0 until cut.toInt() step 911) assertEquals(Tone.value(i, 0.01), all[i], 1e-4f)
        for (i in 200 until 2 * 48000 step 911) assertEquals(0.4f, all[cut.toInt() + i], 1e-4f)
        for (i in 0 until (length - resume).toInt() step 911) assertEquals(Tone.value(resume.toInt() + i, 0.03), all[cut.toInt() + 2 * 48000 + i], 1e-4f)
        assertEquals(listOf<Any>("a", "b"), started.toList())
    }

    private fun run(settings: EngineSettings, first: PlayItem, vararg others: PlayItem, voice: Float? = null) {
        val rest = others.toMutableList()
        engine = PlaybackEngine({ _ -> rest.removeFirstOrNull() }, ::Half) { r, fill, _ -> Card(r, fill, heard).also { rates.add(it.sampleRate) } }
        engine.onFinished = { finished = true }
        engine.onFailed = { i, _ -> failures.add(i?.tag) }
        engine.onItemStarted = { i, _ -> started.add(i.tag) }
        engine.apply(settings)
        voice?.let { engine.setSing(true, it) }
        engine.play(first)
        val end = System.nanoTime() + 20_000_000_000
        while (!finished && System.nanoTime() < end) Thread.sleep(5)
        assertTrue("finished", finished)
    }

    @After fun close() = engine.close()
    private fun steps() = synchronized(heard) { heard.map { Math.round(it * 1e6f) } }

    @Test fun twoHalvesPlayAsOne() {
        run(EngineSettings(), PlayItem("a") { Ramp(100_000) }, PlayItem("b") { Ramp(100_000, 100_000) })
        assertEquals((1..200_000).toList(), steps())
        assertEquals(listOf<Any>("a", "b"), started)
        assertEquals(1, rates.size)
    }

    @Test fun theVoiceStaysInStepWithTheMusic() {
        run(EngineSettings(), PlayItem("a") { Ramp(300_000) }, PlayItem("b") { Ramp(300_000, 300_000) }, voice = 0f)
        val all = synchronized(heard) { heard.map { it * 2e6f } }
        assertEquals(600_000, all.size)
        all.forEachIndexed { i, v -> assertEquals("frame $i", i + 1f, v, 0.2f) }
        assertEquals(SingState.On, engine.singState)
    }

    @Test fun aVoiceAtFullVolumeChangesNothing() {
        run(EngineSettings(), PlayItem("a") { Ramp(200_000) }, voice = 1f)
        assertEquals((1..200_000).toList(), steps())
    }

    @Test fun aCuePartIsCutExactly() {
        run(EngineSettings(), PlayItem("a", 0.5, 1.0) { Ramp(100_000) })
        assertEquals((24_001..48_000).toList(), steps())
    }

    @Test fun anotherRateReopensTheDevice() {
        run(EngineSettings(OutputMode.Source), PlayItem("a") { Ramp(30_000) }, PlayItem("b") { Ramp(30_000, 30_000, 44100) })
        assertEquals(listOf(48000, 44100), rates)
        assertEquals((1..60_000).toList(), steps())
    }

    @Test fun crossfadeOverlaps() {
        run(EngineSettings(crossfadeSeconds = 0.5), PlayItem("a") { Ramp(96_000) }, PlayItem("b") { Ramp(96_000) })
        assertTrue("${steps().size}", steps().size in 168_000..170_100) // starts on a block boundary
    }

    @Test fun aBrokenFileIsSkipped() {
        run(EngineSettings(), PlayItem("a") { Ramp(20_000) }, PlayItem("bad") { throw IOException("no") }, PlayItem("b") { Ramp(20_000, 20_000) })
        assertEquals((1..40_000).toList(), steps())
        assertEquals(listOf<Any?>("bad"), failures)
    }

    @Test fun restoreResumesFromSavedPositionAndClampsNearEnd() {
        val db = com.oldplayer.core.library.LibraryDb(android.content.ContextWrapper(null))
        val p = Player(db, { _, _ -> Ramp(480_000) }) { r, fill, _ -> Card(r, fill, heard) }
        try {
            engine = p.engine
            val t = com.oldplayer.core.library.Track(id = 1, uri = "a", title = "A", durationMs = 10_000)
            p.restore(listOf(t), 0, 5.0)
            assertEquals(5.0, p.position, 0.001)

            val started = java.util.concurrent.CountDownLatch(1)
            p.onStarted = { started.countDown() }
            p.play()
            assertTrue(started.await(5, java.util.concurrent.TimeUnit.SECONDS))
            assertTrue("pos=${p.position}", p.position >= 4.5)

            p.stop()
            val end = System.nanoTime() + 5_000_000_000
            while (p.engine.state != PlaybackState.Stopped && System.nanoTime() < end) Thread.sleep(5)
            assertEquals(0.0, p.position, 0.001)

            p.clearQueue()
            p.restore(listOf(t), 0, 9.5)
            assertEquals(0.0, p.position, 0.001)
        } finally {
            p.close()
        }
    }

    @Test fun sleepAfterTrackStopsGaplessAdvance() {
        val db = com.oldplayer.core.library.LibraryDb(android.content.ContextWrapper(null))
        val p = Player(db, { _, _ -> Ramp(96_000) }) { r, fill, _ -> Card(r, fill, heard) }
        try {
            engine = p.engine
            val names = CopyOnWriteArrayList<String>()
            val done = java.util.concurrent.CountDownLatch(1)
            p.onStarted = { names.add(it.title) }
            val prevFinished = p.engine.onFinished
            p.engine.onFinished = { prevFinished(); done.countDown() }
            p.setSleepTimer(null, afterTrack = true)
            assertTrue(p.sleep.value.afterTrack)
            p.playAll(listOf(
                com.oldplayer.core.library.Track(id = 1, uri = "a", title = "One", durationMs = 2000),
                com.oldplayer.core.library.Track(id = 2, uri = "b", title = "Two", durationMs = 2000),
            ))
            assertTrue(done.await(10, java.util.concurrent.TimeUnit.SECONDS))
            Thread.sleep(50)
            assertFalse(p.sleep.value.afterTrack)
            assertEquals(listOf("One"), names)
        } finally {
            p.close()
        }
    }

    @Test fun timedSleepTimerPausesAndClearQueueEmpties() {
        val db = com.oldplayer.core.library.LibraryDb(android.content.ContextWrapper(null))
        val p = Player(db, { _, _ -> Ramp(480_000) }) { r, fill, _ -> Card(r, fill, heard) }
        try {
            engine = p.engine
            val started = java.util.concurrent.CountDownLatch(1)
            p.onStarted = { started.countDown() }
            p.playAll(listOf(com.oldplayer.core.library.Track(id = 1, uri = "a", title = "One", durationMs = 10_000)))
            assertTrue(started.await(5, java.util.concurrent.TimeUnit.SECONDS))

            p.setSleepTimer(150L)
            assertTrue(p.sleep.value.active)
            val end = System.nanoTime() + 5_000_000_000
            while (p.engine.state != PlaybackState.Paused && System.nanoTime() < end) Thread.sleep(10)
            assertEquals(PlaybackState.Paused, p.engine.state)
            assertFalse(p.sleep.value.active)

            p.clearQueue()
            assertTrue(p.queue.value.isEmpty())
            assertNull(p.current.value)
        } finally {
            p.close()
        }
    }

    @Test fun anotherQueuePlaysOnOnlyWhenSomethingPlayed() {
        val db = com.oldplayer.core.library.LibraryDb(android.content.ContextWrapper(null))
        val p = Player(db, { _, _ -> Ramp(480_000) }) { r, fill, _ -> Card(r, fill, heard) }
        try {
            engine = p.engine
            val names = java.util.concurrent.LinkedBlockingQueue<String>()
            p.onStarted = { names.add(it.title) }
            fun next() = names.poll(5, java.util.concurrent.TimeUnit.SECONDS)
            val songs = (1L..3L).map { com.oldplayer.core.library.Track(id = it, uri = "$it", title = "$it", durationMs = 600_000) }
            // Nothing plays: the place is kept, and nothing starts.
            p.switchQueue(songs, 1, 1.5)
            assertNull(names.poll(200, java.util.concurrent.TimeUnit.MILLISECONDS))
            assertEquals(1.5, p.position, 0.001)
            assertEquals("2", p.current.value?.track?.title)
            p.toggle()
            assertEquals("2", next())
            p.switchQueue(listOf(songs[2], songs[0]), 0, 0.0) // at once, before the engine says that it plays
            assertEquals("3", next())
            assertEquals(2, p.queue.value.size)
            p.switchQueue(emptyList(), 0, 0.0)
            assertNull(p.current.value)
        } finally {
            p.close()
        }
        assertEquals(listOf(false, true, true, false), listOf(1999L, 2000L, 30_000L, 30_001L).map { com.oldplayer.core.library.LibraryDb.countsAsSkip(it, 300_000) })
        assertFalse(com.oldplayer.core.library.LibraryDb.countsAsSkip(5000, 10_000)) // half of it was heard
    }
}
