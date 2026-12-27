package com.oldplayer.core.audio

import kotlin.math.*

/** A growing list of samples that is used again and again. */
class SampleList {
    var data = FloatArray(8192); private set
    var size = 0; private set
    fun clear() { size = 0 }
    private fun ensure(extra: Int) { if (size + extra > data.size) data = data.copyOf(max(data.size * 2, size + extra)) }
    fun add(v: Float) { ensure(1); data[size++] = v }
    fun addAll(from: FloatArray, count: Int) { ensure(count); from.copyInto(data, size, 0, count); size += count }
}

/**
 * Speed and pitch, each without the other. The stretcher changes the length by speed / pitch, then reading that faster or
 * slower brings the pitch and the rest of the length. The same as Tempo.cs.
 */
class Tempo(rate: Int, channels: Int) {
    private val stretcher = TimeStretcher(rate, channels)
    private val reader = PitchReader(channels)
    private val out = SampleList()
    private var pitch = 1.0

    val isBypass get() = stretcher.isBypass && pitch == 1.0

    fun set(speed: Double, newPitch: Double) {
        pitch = newPitch
        stretcher.setSpeed(speed / newPitch)
        reader.set(newPitch)
    }

    /** The result is good until the next call. */
    fun process(samples: FloatArray, count: Int): Pair<FloatArray, Int> {
        val (data, n) = stretcher.process(samples, count)
        if (pitch == 1.0) return data to n
        out.clear()
        reader.read(data, n, out)
        return out.data to out.size
    }

    /** What is still inside. Afterwards it is as new. */
    fun flush(): Pair<FloatArray, Int> {
        val (data, n) = stretcher.flush()
        if (pitch == 1.0) return data to n
        out.clear()
        reader.read(data, n, out)
        reader.flush(out)
        return out.data to out.size
    }

    companion object { fun ratioOf(semitones: Double) = if (abs(semitones) < 0.005) 1.0 else 2.0.pow(semitones.coerceIn(-12.0, 12.0) / 12) }
}

/** Reads music faster or slower with a windowed sinc of 32 points, which keeps what lies above the new limit from folding back. */
class PitchReader(private val channels: Int) {
    private var table = FloatArray(0)
    private var held = FloatArray(POINTS / 2 * channels) // silence before the first frame, so that it comes out at once
    private var frames = POINTS / 2
    private var at = POINTS / 2.0
    private var ratio = 1.0

    fun set(value: Double) {
        if (value == ratio && table.isNotEmpty()) return
        ratio = value
        table = FloatArray((STEPS + 1) * POINTS)
        val cut = min(1.0, 1 / value) * 0.96
        val row = DoubleArray(POINTS)
        for (s in 0..STEPS) {
            for (i in 0 until POINTS) {
                val x = i - (POINTS / 2 - 1) - s / STEPS.toDouble()
                val w = if (abs(x) >= POINTS / 2) 0.0 else 0.42 + 0.5 * cos(2 * PI * x / POINTS) + 0.08 * cos(4 * PI * x / POINTS)
                row[i] = w * if (x == 0.0) cut else sin(PI * x * cut) / (PI * x)
            }
            val sum = row.sum()
            for (i in 0 until POINTS) table[s * POINTS + i] = (row[i] / sum).toFloat()
        }
    }

    fun read(samples: FloatArray, count: Int, output: SampleList) {
        val add = count / channels
        if (held.size < (frames + add) * channels) held = held.copyOf((frames + add) * channels * 2)
        samples.copyInto(held, frames * channels, 0, add * channels)
        frames += add
        while (at.toInt() + POINTS / 2 < frames) {
            val whole = at.toInt()
            val place = (at - whole) * STEPS
            val step = place.toInt()
            val part = (place - step).toFloat()
            for (c in 0 until channels) {
                var sum = 0f
                for (i in 0 until POINTS) {
                    val a = table[step * POINTS + i]
                    sum += (a + (table[(step + 1) * POINTS + i] - a) * part) * held[(whole - (POINTS / 2 - 1) + i) * channels + c]
                }
                output.add(sum)
            }
            at += ratio
        }
        val drop = min(at.toInt() - POINTS / 2, frames)
        if (drop <= 0) return
        held.copyInto(held, 0, drop * channels, frames * channels)
        frames -= drop
        at -= drop
    }

    fun flush(output: SampleList) {
        read(FloatArray(POINTS / 2 * channels), POINTS / 2 * channels, output)
        held.fill(0f)
        frames = POINTS / 2
        at = POINTS / 2.0
    }

    private companion object { const val POINTS = 32; const val STEPS = 256 }
}

/** Shortens long silences. What is quieter than -60 dB for more than half a second is left out until the music goes on. */
class SilenceGate(rate: Int, private val channels: Int) {
    private val keepFrames = rate / 2
    private var run = 0L
    /** True while a silence is being left out. */
    val skipping get() = run > keepFrames
    /** Of the frames last looked at, those from [keep] up to [resume] are to be dropped. A block is far shorter than half a second, so there is only one such stretch. */
    var keep = 0; private set
    var resume = 0; private set

    fun look(samples: FloatArray, frames: Int) {
        keep = -1
        resume = -1
        var at = 0
        while (at < frames) {
            val n = min(PIECE, frames - at)
            var loud = false
            for (i in at * channels until (at + n) * channels) if (abs(samples[i]) > QUIET) { loud = true; break }
            if (loud) { if (skipping && keep >= 0) resume = at; run = 0 }
            else { run += n; if (skipping && keep < 0) keep = at }
            at += PIECE
        }
        if (keep < 0) { keep = frames; resume = frames } else if (resume < 0) resume = frames
    }

    fun reset() { run = 0 }

    private companion object { const val QUIET = 0.001f; const val PIECE = 64 }
}
