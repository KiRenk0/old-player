package com.oldplayer.core.audio

import kotlin.math.max
import kotlin.math.min

/** What the camera picture of Selfie Sing can look like: a colour matrix, three rows of red, green, blue and an offset (0..1). */
class SelfieEffect(val id: String, val chinese: String, val english: String, val matrix: FloatArray) {
    companion object {
        val ALL = listOf(
            SelfieEffect("none", "原色", "Original", floatArrayOf(1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f)),
            SelfieEffect("mono", "黑白", "Mono", floatArrayOf(0.35f, 0.69f, 0.13f, -0.08f, 0.35f, 0.69f, 0.13f, -0.08f, 0.35f, 0.69f, 0.13f, -0.08f)),
            SelfieEffect("warm", "暖光", "Warm", floatArrayOf(1.12f, 0.04f, 0f, 0.02f, 0.02f, 1.02f, 0f, 0f, 0f, 0.02f, 0.84f, 0f)),
            SelfieEffect("cool", "冷光", "Cool", floatArrayOf(0.86f, 0.02f, 0.04f, 0f, 0f, 1.0f, 0.04f, 0f, 0f, 0.04f, 1.14f, 0.02f)),
        )
    }
}

/**
 * Puts the song and the voice from the microphone together for a recording. Both come in pieces whenever they do; what goes
 * out follows the clock. Nothing for a while counts as silence, so that both stay in step with the picture.
 * A port of windows/OldPlayer.Core/Audio/Take.cs.
 */
class TakeMixer(val sampleRate: Int) {
    private class Track {
        private var data = FloatArray(1 shl 16)
        private var head = 0
        private var count = 0 // floats
        var total = 0L        // frames that came in, or stand for silence

        fun add(stereo: FloatArray, from: Int, size: Int) {
            if (count + size > data.size) {
                val larger = FloatArray(max(data.size * 2, count + size))
                for (i in 0 until count) larger[i] = data[(head + i) % data.size]
                data = larger
                head = 0
            }
            for (i in 0 until size) data[(head + count + i) % data.size] = stereo[from + i]
            count += size
            total += size / 2
        }

        fun addTo(stereo: FloatArray, gain: Float) {
            val n = min(count, stereo.size)
            for (i in 0 until n) stereo[i] += data[(head + i) % data.size] * gain
            head = (head + n) % data.size
            count -= n
        }

        fun silence(frames: Long) {
            var left = frames
            while (left > 0) { val n = min(left, 4096).toInt(); add(NOTHING, 0, n * 2); left -= n }
        }
    }

    private val limiter = Limiter(sampleRate, 2)
    private val music = Track()
    private val voice = Track()
    private var out = 0L
    var voiceGain = 1.25f

    /** The song as it was heard until now, [elapsed] seconds into the recording. [size] counts floats. */
    fun addMusic(stereo: FloatArray, size: Int, elapsed: Double) = add(music, stereo, size, elapsed)

    /** What the microphone took up. Pass the time the last of it sounded. */
    fun addVoice(stereo: FloatArray, size: Int, elapsed: Double) = add(voice, stereo, size, elapsed)

    @Synchronized private fun add(t: Track, stereo: FloatArray, size: Int, elapsed: Double) {
        // The first piece, and one after a pause, begins where it was heard.
        var begins = (elapsed * sampleRate).toLong() - size / 2
        var from = 0
        if (t.total == 0L && begins < 0) {
            from = min(-begins, (size / 2).toLong()).toInt() * 2
            begins = 0
        }
        if (t.total == 0L || begins - t.total > LATE_SECONDS * sampleRate) t.silence(begins - t.total)
        t.add(stereo, from, size - from)
    }

    /** The next piece, once it can be complete: a little after it sounded. */
    @Synchronized fun take(stereo: FloatArray, elapsed: Double): Boolean {
        val end = out + stereo.size / 2
        if (end > (elapsed - LATE_SECONDS - 0.05) * sampleRate) return false
        stereo.fill(0f)
        for (t in arrayOf(music, voice)) {
            if (t.total < end) t.silence(end - t.total)
            t.addTo(stereo, if (t === voice) voiceGain else 1f)
        }
        out = end
        limiter.process(stereo, stereo.size)
        return true
    }

    private companion object {
        const val LATE_SECONDS = 0.35
        val NOTHING = FloatArray(8192)
    }
}
