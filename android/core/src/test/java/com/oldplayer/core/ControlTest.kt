package com.oldplayer.core

import com.oldplayer.core.audio.*
import com.oldplayer.core.library.LibraryDb
import com.oldplayer.core.library.Track
import org.junit.After
import org.junit.Assert.*
import org.junit.Test
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread
import kotlin.math.*

/** Fades, repeated parts, silence, pitch and the rest of what steers playback. The same cases as ControlTests.cs. */
class ControlTest {
    private val heard = ArrayList<Float>()
    private var engine: PlaybackEngine? = null
    private var player: Player? = null
    @After fun close() { engine?.close(); player?.close() }

    private inner class Sound(seconds: Double, private val sample: (Int) -> Float) : PcmSource {
        private val frames = (seconds * RATE).toInt()
        private var at = 0
        override val info = SourceInfo("x", "x", RATE, 1, 32, 0, seconds)
        override val outputRate = RATE
        override var outputChannels = 1; private set
        override fun configure(rate: Int, channels: Int) { outputChannels = channels }
        override fun read(target: FloatArray, samples: Int): Int {
            val n = min(samples / outputChannels, frames - at)
            for (f in 0 until n) for (c in 0 until outputChannels) target[f * outputChannels + c] = sample(at + f)
            at += n
            return n * outputChannels
        }
        override fun seek(seconds: Double) { at = (seconds * RATE).roundToInt().coerceIn(0, frames) }
        override fun close() {}
    }

    private inner class Card(r: OutputRequest, private val fill: (FloatArray, Int) -> Unit) : Output {
        override val sampleRate = RATE
        override val channels = r.channels
        override val latencyFrames = 0L
        override val description = "card"
        override val followsSource = false
        override val exact = false
        override fun satisfies(r: OutputRequest) = true
        @Volatile private var run = false
        @Volatile private var closed = false
        private val worker = thread(isDaemon = true) {
            val b = FloatArray(480 * channels)
            while (!closed) { if (run) synchronized(heard) { fill(b, b.size); for (i in b.indices step channels) heard.add(b[i]) }; Thread.sleep(1) }
        }
        override fun play() { run = true }
        override fun pause() { run = false; synchronized(heard) {} }
        override fun close() { closed = true; if (Thread.currentThread() !== worker) worker.join() }
    }

    private fun ramp(frame: Int) = 0.1f + frame / 4e6f
    private fun frameOf(v: Float) = ((v - 0.1f) * 4e6f).roundToInt()
    private fun all() = synchronized(heard) { heard.toFloatArray() }
    private fun item(seconds: Double, follows: Boolean = false, sample: (Int) -> Float) = PlayItem("x", follows = { follows }) { Sound(seconds, sample) }
    private fun engine(settings: EngineSettings, vararg next: PlayItem): PlaybackEngine {
        engine?.close()
        heard.clear()
        val rest = next.toMutableList()
        return PlaybackEngine({ rest.removeFirstOrNull() }) { r, fill, _ -> Card(r, fill) }.also { it.apply(settings); engine = it }
    }
    private fun toTheEnd(settings: EngineSettings, vararg items: PlayItem): FloatArray {
        val done = CountDownLatch(1)
        val e = engine(settings, *items.drop(1).toTypedArray())
        e.onFinished = { done.countDown() }
        e.play(items[0])
        assertTrue("never finished", done.await(30, TimeUnit.SECONDS))
        return all().dropWhile { it == 0f }.toFloatArray()
    }
    private fun until(what: String, ok: () -> Boolean) { repeat(4000) { if (ok()) return; Thread.sleep(3) }; fail(what) }
    private fun smooth(a: FloatArray) {
        val at = (1 until a.size).firstOrNull { abs(a[it] - a[it - 1]) >= 0.001f } ?: return
        fail("a jump at $at of ${a.size}: ${a.copyOfRange(max(0, at - 3), min(a.size, at + 4)).toList()}")
    }

    @Test fun aPartRepeatsWithoutAGapUntilItIsLetGo() {
        val e = engine(EngineSettings())
        e.play(item(4.0, sample = ::ramp))
        e.setLoop(1.0, 1.5)
        until("nothing heard") { all().size > 5 * RATE }
        assertEquals(1.0 to 1.5, e.loopRange)
        assertTrue(e.position in 0.99..1.52)
        val got = all().dropWhile { it == 0f || frameOf(it) < RATE }
        for (i in 0 until 3 * RATE) assertEquals("$i", RATE + i % (RATE / 2), frameOf(got[i]))
        val done = CountDownLatch(1)
        e.onFinished = { done.countDown() }
        e.clearLoop()
        assertTrue(done.await(30, TimeUnit.SECONDS))
        assertEquals(4 * RATE - 1, frameOf(all().last { it != 0f }))
    }

    @Test fun pausingFadesAndTheMusicWaits() {
        val e = engine(EngineSettings(fadeMs = 100))
        e.play(item(30.0) { 0.5f })
        until("nothing heard") { all().size > RATE }
        e.pause()
        val before = all()
        val place = e.position
        assertEquals(0f, before.last(), 0f)
        smooth(before.dropWhile { it == 0f }.toFloatArray()) // a song itself begins at once
        e.resume()
        until("nothing heard again") { all().size > before.size + RATE }
        assertTrue(e.position > place)
        e.seek(10.0)
        until("nothing heard after the jump") { all().size > before.size + 3 * RATE }
        smooth(all().copyOfRange(before.size, before.size + 3 * RATE))
    }

    @Test fun longSilenceIsShortened() {
        val got = toTheEnd(EngineSettings(skipSilence = true), item(5.0) { if (it < RATE || it >= 4 * RATE) ramp(it) else 0f })
        val again = (RATE until got.size).first { got[it] != 0f }
        assertTrue("$again", again - RATE in RATE / 2..RATE / 2 + 200)
        assertEquals(5 * RATE - 1, frameOf(got.last { it != 0f }))
    }

    @Test fun pitchChangesWithoutTheLength() {
        for ((semitones, speed) in listOf(12.0 to 1.0, -12.0 to 1.0, 7.0 to 1.5, 12.0 to 0.5, -12.0 to 2.0)) {
            val all = toTheEnd(EngineSettings(pitchSemitones = semitones, playbackSpeed = speed), item(3.0) { 0.4f * sin(2 * PI * 440 * it / RATE).toFloat() })
            // The card asks ten times as fast as a real one. When the stretching cannot keep up it hears whole blocks of nothing, which are no part of the song.
            val got = all.toList().chunked(480).filter { b -> b.any { it != 0f } }.flatten()
            val seconds = (got.indexOfLast { abs(it) > 1e-4 } + 1) / RATE.toDouble()
            assertEquals(3 / speed, seconds, 0.12)
            val waves = (RATE / 2 until RATE * 3 / 2).count { got[it] < 0 && got[it + 1] >= 0 }
            assertEquals("$semitones at $speed", 1.0, waves / (440 * 2.0.pow(semitones / 12)), 0.015)
        }
    }

    @Test fun songsThatFollowEachOtherAreNotCrossfadedWhenSmart() {
        for (follows in listOf(true, false)) {
            val got = toTheEnd(EngineSettings(crossfadeSeconds = 1.0, smartCrossfade = true), item(2.0) { 0.25f }, item(2.0, follows) { 0.5f })
            assertEquals((if (follows) 4.0 else 3.0) * RATE, got.indexOfLast { it != 0f } + 1.0, 2100.0)
            assertEquals(follows, got.all { it == 0f || it == 0.25f || it == 0.5f })
        }
    }

    @Test fun thePathOfTheSoundIsTold() {
        val e = engine(EngineSettings(volumeLimit = 0.5, pitchSemitones = 2.0))
        assertNull(e.path)
        e.play(item(20.0, sample = ::ramp))
        e.setEffects(listOf(EffectSpec(EffectKind.Echo), EffectSpec(EffectKind.Reverb, false)))
        until("nothing heard") { all().size > RATE / 2 }
        assertEquals("${e.path!!.steps}", 4, e.path!!.steps.size) // channels, pitch, echo, limit
        assertEquals(listOf(EffectKind.Equalizer, EffectKind.Parametric, EffectKind.Echo, EffectKind.Reverb), e.effects.map { it.kind })
    }

    @Test fun theMarkedSongComesNextAndAlbumsKeepTheirGain() {
        val db = LibraryDb(android.content.ContextWrapper(null))
        val p = Player(db, { t, _ -> Sound(if (t.id == 1L) 4.0 else 1.0) { 0.1f } } /* time to mark one, and still short enough to be asked for several at once */) { r, fill, _ -> Card(r, fill) }
        player = p
        val songs = (1..4).map { Track(id = it.toLong(), uri = "$it", title = "$it", album = "A", albumArtist = "B", trackNo = it, discNo = 1, durationMs = 1000, trackGain = -6.0, albumGain = -12.0) }
        val names = CopyOnWriteArrayList<String>()
        p.onStarted = { names.add(it.title) }
        p.apply(EngineSettings(replayGain = ReplayGainMode.Auto))
        p.followCursor = true
        p.playAll(songs.take(3))
        until("nothing began") { names.size == 1 }
        p.setCursor(songs[3]) // not in the queue
        until("stopped early: $names") { names.size == 4 }
        assertEquals(listOf("1", "4", "2", "3"), names)
        assertEquals(listOf("1", "4", "2", "3"), p.queue.value.map { it.track.title })
        val levels = all().filter { it != 0f }.map { (it / 0.1f * 1000).roundToInt() }.distinct()
        assertTrue("$levels", levels.first() == 251 && 501 in levels) // in the album's order at first, then out of it
    }

    private companion object { const val RATE = 48000 }
}
