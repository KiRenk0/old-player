package com.oldplayer.core.audio

import com.oldplayer.core.t
import java.io.IOException
import java.security.MessageDigest
import java.util.Locale
import kotlin.math.abs
import kotlin.math.pow

enum class CheckVerdict { Good, Damaged, Short, Unreadable }

/** [proven]: the file carries a checksum of its music and the music matches it. */
data class CheckResult(val verdict: CheckVerdict, val detail: String = "", val proven: Boolean = false)

/** Reads a song from end to end, looking for damage. The same as FileCheck.cs. */
object FileCheck {
    /** Null when [goOn] said no. */
    fun run(open: () -> PcmSource, progress: (Double) -> Unit = {}, goOn: () -> Boolean = { true }): CheckResult? {
        val source = try { open() } catch (e: IOException) { return CheckResult(CheckVerdict.Unreadable, e.message.orEmpty()) }
        source.use { d ->
            val info = d.info
            val sum = d.streamInfo?.takeIf { it.size == 34 }?.copyOfRange(18, 34)
            val hash = if (sum != null && sum.any { it.toInt() != 0 } && info.bitDepth in 1..24) MessageDigest.getInstance("MD5") else null
            val buffer = FloatArray(16384 * d.outputChannels)
            val width = (info.bitDepth + 7) / 8
            val raw = if (hash != null) ByteArray(buffer.size * width) else ByteArray(0)
            val scale = (1L shl maxOf(0, info.bitDepth - 1)).toDouble()
            var frames = 0L
            try {
                while (true) {
                    if (!goOn()) return null
                    val n = d.read(buffer)
                    if (n <= 0) break
                    frames += n / d.outputChannels
                    if (info.seconds > 0) progress(minOf(1.0, frames / d.outputRate.toDouble() / info.seconds))
                    if (hash == null) continue
                    for (i in 0 until n) {
                        val v = Math.rint(buffer[i] * scale).toInt()
                        for (b in 0 until width) raw[i * width + b] = (v shr (8 * b)).toByte()
                    }
                    hash.update(raw, 0, n * width)
                }
            } catch (e: IOException) { return CheckResult(CheckVerdict.Damaged, e.message.orEmpty()) }
            val seconds = frames / d.outputRate.toDouble()
            return when {
                d.damage > 0 -> CheckResult(CheckVerdict.Damaged, t("${d.damage} 处无法解码", "${d.damage} ${if (d.damage == 1) "place" else "places"} did not decode"))
                frames == 0L -> CheckResult(CheckVerdict.Unreadable, t("没有声音数据", "There is no sound in it"))
                // Some containers round their length; a second is more than any of them is off by.
                info.seconds - seconds > 1 -> "%.1f".format(Locale.ROOT, info.seconds).let { all -> "%.1f".format(Locale.ROOT, seconds).let { CheckResult(CheckVerdict.Short, t("应有 $all 秒，实际只有 $it 秒", "$it of $all seconds are there")) } }
                hash == null -> CheckResult(CheckVerdict.Good)
                hash.digest().contentEquals(sum) -> CheckResult(CheckVerdict.Good, t("与文件内的 MD5 一致", "Matches the MD5 in the file"), true)
                else -> CheckResult(CheckVerdict.Damaged, t("与文件内的 MD5 不一致", "Does not match the MD5 in the file"))
            }
        }
    }
}

/** Reopens and seeks to one CUE part each time the comparison or listening test needs it. */
class Passage(private val source: PcmSource, private val startMs: Long, private val endMs: Long?) : PcmSource by source {
    override val info = source.info.copy(seconds = ((endMs?.toDouble() ?: (source.info.seconds * 1000)) - startMs).coerceAtLeast(0.0) / 1000)
    private var left = 0L
    init { try { seek(0.0) } catch (e: IOException) { source.close(); throw e } }
    override fun configure(rate: Int, channels: Int) { source.configure(rate, channels); seek(0.0) }
    override fun seek(seconds: Double) {
        val position = startMs / 1000.0 + seconds
        if (position > 0) source.seek(position)
        left = if (endMs == null) Long.MAX_VALUE else Math.round((info.seconds - seconds).coerceAtLeast(0.0) * source.outputRate)
    }
    override fun read(target: FloatArray, samples: Int): Int {
        val count = minOf(left, (samples / source.outputChannels).toLong()).toInt() * source.outputChannels
        if (count == 0) return 0
        val n = source.read(target, count)
        left -= n / source.outputChannels
        return n
    }
}

/**
 * How two songs differ, sample by sample. [offset] is how many frames later (or earlier, below zero) the second one starts,
 * [firstAt] where the first difference is in seconds, [peak] the largest one; 1 is full scale.
 */
data class CompareResult(val framesA: Long, val framesB: Long, val offset: Int, val compared: Long, val different: Long, val firstAt: Double?, val peak: Double, val problem: String? = null) {
    /** Every sample of both is the same. */
    val same get() = problem == null && compared > 0 && different == 0L && offset == 0 && framesA == framesB
    /** The music is the same, but one has something before or after it. */
    val sameMusic get() = problem == null && different == 0L && compared > 0
}

/** Compares what two files sound like, not their bytes. Up to 24 bits are compared. The same as in FileCheck.cs. */
object BitCompare {
    private const val MARKER = 256 // frames that have to agree for an offset to be believed

    /** Null when [goOn] said no. */
    fun run(openA: () -> PcmSource, openB: () -> PcmSource, progress: (Double) -> Unit = {}, goOn: () -> Boolean = { true }): CompareResult? {
        val offset = openA().use { a -> openB().use { b ->
            if (a.info.sampleRate != b.info.sampleRate || a.info.channels != b.info.channels)
                return CompareResult(0, 0, 0, 0, 0, null, 0.0, t("采样率或声道数不同，不能逐位比较", "Different sample rates or channels cannot be compared bit by bit"))
            if (listOf(a, b).any { it.info.isDsd || it.info.bitDepth > 24 && !it.info.codec.startsWith("pcm_f32") })
                return CompareResult(0, 0, 0, 0, 0, null, 0.0, t("不能逐位比较 DSD 或超过 24 位的整数音频", "Cannot compare DSD or integer PCM above 24 bits exactly"))
            findOffset(start(a, 6), start(b, 6), a.outputChannels, a.outputRate) ?: 0
        } }
        openA().use { one -> openB().use { two ->
            val channels = one.outputChannels
            var lengthA = skip(one, maxOf(0, -offset))
            var lengthB = skip(two, maxOf(0, offset))
            val p = FloatArray(8192 * channels)
            val q = FloatArray(8192 * channels)
            var compared = 0L; var different = 0L; var first: Double? = null; var peak = 0.0
            val total = maxOf(1.0, one.info.seconds * one.outputRate)
            while (true) {
                if (!goOn()) return null
                val n = full(one, p)
                val m = full(two, q)
                for (i in 0 until minOf(n, m)) {
                    val d = abs(p[i].toDouble() - q[i])
                    if (d == 0.0) continue
                    different++
                    if (first == null) first = (lengthA + i / channels) / one.outputRate.toDouble()
                    peak = maxOf(peak, d)
                }
                lengthA += n / channels
                lengthB += m / channels
                compared += minOf(n, m)
                progress(minOf(1.0, lengthA / total))
                if (n == 0 && m == 0) return CompareResult(lengthA, lengthB, offset, compared, different, first, peak,
                    if (one.damage + two.damage > 0 || compared == 0L) t("音频不完整或损坏", "Audio is incomplete or damaged") else null)
            }
        } }
    }

    /** How many frames later the same music starts in [b]; null when it is not found within [most] frames. */
    fun findOffset(a: FloatArray, b: FloatArray, channels: Int, most: Int): Int? {
        val framesA = a.size / channels
        val framesB = b.size / channels
        val size = MARKER * channels
        fun equal(from: Int, at: Int): Boolean { for (i in 0 until size) if (a[from * channels + i] != b[at * channels + i]) return false; return true }
        // A stretch that is not silence and not the same sample over and over. The first may reach into something only one of them has.
        var tries = 0
        for (from in 0..framesA - MARKER step MARKER) {
            if (tries >= 20) break
            val seen = HashSet<Float>()
            for (i in 0 until size) { seen.add(a[from * channels + i]); if (seen.size > 16) break }
            if (seen.size < 17) continue
            tries++
            for (d in 0..most) {
                if (from + d + MARKER <= framesB && equal(from, from + d)) return d
                if (d > 0 && from >= d && from - d + MARKER <= framesB && equal(from, from - d)) return -d
            }
        }
        return null
    }

    private fun start(d: PcmSource, seconds: Int): FloatArray {
        val buffer = FloatArray(minOf(d.outputRate * seconds, 1_048_576 / d.outputChannels) * d.outputChannels)
        val size = full(d, buffer)
        return if (size == buffer.size) buffer else buffer.copyOf(size)
    }

    private fun skip(d: PcmSource, frames: Int): Long {
        val buffer = FloatArray(4096 * d.outputChannels)
        var done = 0
        while (done < frames) { val n = d.read(buffer, minOf(4096, frames - done) * d.outputChannels); if (n <= 0) break; done += n / d.outputChannels }
        return done.toLong()
    }

    /** Floats read; fewer than there is room for only at the end. */
    private fun full(d: PcmSource, buffer: FloatArray): Int {
        var done = d.read(buffer)
        if (done <= 0) return 0
        if (done == buffer.size) return done
        val more = FloatArray(minOf(buffer.size - done, 8192 * d.outputChannels))
        while (done < buffer.size) { val n = d.read(more, minOf(more.size, buffer.size - done)); if (n <= 0) break; more.copyInto(buffer, done, 0, n); done += n }
        return done
    }
}

/** A blind test: is there a difference anybody can hear? X is one of the two, drawn afresh for every round. */
class AbxTest(private val draw: () -> Boolean) {
    var rounds = 0; private set
    var right = 0; private set
    /** Whether X is A in this round. For whoever plays the music, not for whoever listens. */
    var xIsA = draw(); private set

    fun answer(saysA: Boolean) {
        rounds++
        if (saysA == xIsA) right++
        xIsA = draw()
    }

    val chance get() = chanceOf(right, rounds)

    companion object {
        /** How likely somebody who only guesses gets this many right, or more. */
        fun chanceOf(right: Int, rounds: Int): Double {
            var sum = 0.0
            var term = 0.5.pow(rounds) // C(n, 0) / 2^n
            for (k in 0..rounds) {
                if (k >= right) sum += term
                term *= (rounds - k) / (k + 1.0)
            }
            return minOf(1.0, sum)
        }
    }
}
