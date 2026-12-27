package com.oldplayer.core.lyrics

import kotlin.math.*

/** Where a word stands: visual row, distance from the left, width without the space after it. */
data class PlacedWord(val row: Int, val x: Double, val width: Double)

/** Up to where a line is sung. Everything in rows above is; in this row the light fades out around [x]. */
data class SungEdge(val row: Int, val x: Double)

/** How a letter of a word moves while it is sung, in parts of the letter size. */
data class LetterPose(val rise: Double, val scale: Double, val glow: Double)

/** Lays words out in rows. The views measure and draw them; the rest is the same everywhere. */
object LyricFlow {
    fun place(full: DoubleArray, bare: DoubleArray, width: Double, right: Boolean) = place(full, bare, width, if (right) 1.0 else 0.0)

    /** [full]: widths with the spaces after the words; [bare]: without. [align]: 0 at the left, 0.5 in the middle, 1 at the right. */
    fun place(full: DoubleArray, bare: DoubleArray, width: Double, align: Double): List<PlacedWord> {
        val placed = ArrayList<PlacedWord>(full.size)
        var x = 0.0
        var row = 0
        var begin = 0
        for (i in 0..full.size) {
            if (i == full.size || i > begin && x + bare[i] > width) {
                if (align > 0 && i > begin) {
                    val shift = (width - placed[i - 1].x - placed[i - 1].width) * align
                    for (k in begin until i) placed[k] = placed[k].copy(x = placed[k].x + shift)
                }
                if (i == full.size) break
                x = 0.0
                begin = i
                row++
            }
            placed.add(PlacedWord(row, x, bare[i]))
            x += full[i]
        }
        return placed
    }

    /** [soft]: half the width of the fade. */
    fun edge(words: List<KaraokeToken>, placed: List<PlacedWord>, ms: Double, soft: Double): SungEdge {
        var i = -1
        while (i + 1 < words.size && words[i + 1].startMs <= ms) i++
        if (i < 0) return SungEdge(0, Double.NEGATIVE_INFINITY)
        var from = i
        var to = i
        while (from > 0 && placed[from - 1].row == placed[i].row) from--
        while (to + 1 < words.size && placed[to + 1].row == placed[i].row) to++
        val left = placed[from].x
        val right = placed[to].x + placed[to].width
        val x = placed[i].x + placed[i].width * ((ms - words[i].startMs) / max(1, words[i].endMs - words[i].startMs)).coerceIn(0.0, 1.0)
        // Begins quite dark and ends quite light, without a jump on the way.
        return SungEdge(placed[i].row, x + soft * (2 * (x - left) / max(1.0, right - left) - 1))
    }

    /** Every word rises a little as it is sung and stays there. One that is held for long also swells and glows, letter after letter. */
    fun pose(word: KaraokeToken, last: Boolean, letter: Int, letters: Int, ms: Double): LetterPose {
        if (ms <= word.startMs) return LetterPose(0.0, 1.0, 0.0)
        var length = (word.endMs - word.startMs).toDouble()
        val rise = 1 - (1 - min(1.0, (ms - word.startMs) / max(700.0, length))).pow(3)
        if (length < 1000 || letters > 7) return LetterPose(0.05 * rise, 1.0, 0.0)
        val d = length / 2000
        val amount = min(1.2, (if (d > 1) sqrt(d) else d * d * d) * (if (last) 0.96 else 0.6))
        if (last) length *= 1.2
        val t = ((ms - word.startMs - length / 2.5 / letters * letter) / length).coerceIn(0.0, 1.0)
        var bell = 1 - abs(2 * t - 1)
        bell = bell * bell * (3 - 2 * bell)
        return LetterPose(0.05 * rise + 0.025 * bell * amount, 1 + 0.1 * bell * amount, min(0.8, bell * amount))
    }
}

/**
 * Moves the lines the way Apple Music does: the line being sung glides to its place on a spring and the lines below follow one
 * after the other; the further a line is from being sung, the dimmer and more blurred it is; a long rest shows three dots.
 * The same class is in the C# and Swift cores.
 */
class LyricMotion {
    private class Row {
        var top = 0.0; var height = 0.0; var y = 0.0; var speed = 0.0; var target = 0.0; var wait = 0.0
        var active = 0.0; var opacity = 0.0; var blur = 0.0
    }

    /** The three dots: where they are, how large (0: none), and how far the rest is over. */
    data class Dots(val y: Double, val scale: Double, val progress: Double)

    private var rows = emptyList<Row>()
    private var document = LyricDocument.EMPTY
    private var fresh = true
    private var focusKey = Int.MIN_VALUE
    private var browse = 0.0
    private var slot = 0.0
    private var clock = Double.NaN

    val count get() = rows.size

    /** The line being sung, -1 before the first. */
    var current = -1
        private set

    /** The position smoothed to the frame, in ms. */
    val now get() = if (clock.isNaN()) 0.0 else clock
    fun y(i: Int) = rows[i].y
    fun height(i: Int) = rows[i].height

    /** 1 while the line is sung, 0 otherwise, with a short way in between. */
    fun active(i: Int) = rows[i].active
    fun opacity(i: Int) = rows[i].opacity

    /** Radius in parts of the letter size. */
    fun blur(i: Int) = rows[i].blur
    fun scale(i: Int) = SMALL_SCALE + (1 - SMALL_SCALE) * rows[i].active

    var dots = NO_DOTS
        private set

    fun lay(document: LyricDocument, heights: List<Double>) {
        val same = document === this.document && heights.size == rows.size
        this.document = document
        if (!same) {
            rows = List(heights.size) { Row() }
            browse = 0.0
            clock = Double.NaN
            slot = 0.0
        }
        var y = 0.0
        rows.forEachIndexed { i, r ->
            r.top = y
            r.height = heights[i]
            y += heights[i]
        }
        fresh = true
    }

    /** Scrolls by hand. Call before [step] with browsing. */
    fun browse(by: Double) { browse += by }

    /**
     * [ms]: where the song is. [speed]: how fast it goes on, 0 when paused. [em]: letter size.
     * True while anything still moves.
     */
    fun step(dt: Double, ms: Double, speed: Double, view: Double, em: Double, browsing: Boolean): Boolean {
        // The sound card reports the position in steps; the eye would see them.
        if (clock.isNaN() || abs(ms - clock) > 150) clock = ms
        else clock += dt * 1000 * speed + (ms - clock) * min(1.0, dt * (if (speed > 0) 4 else 20))

        if (rows.isEmpty()) return false
        if (!document.synced) {
            val most = max(0.0, rows.last().top + rows.last().height - view + em)
            browse = browse.coerceIn(0.0, most)
            for (r in rows) { r.y = r.top - browse + em * 0.5; r.opacity = 1.0; r.active = 1.0; r.blur = 0.0 }
            dots = NO_DOTS
            return false
        }

        val now = clock
        current = document.indexAt(now.toInt())
        val rest = document.countdownState(now.toInt())
        val focus = if (rest.active) rest.nextLineIndex else max(0, current)
        // The dots leave shortly before the next line comes.
        val waiting = rest.active && rest.remainingMs > 350
        val goal = if (waiting) em * 1.5 else 0.0
        slot = if (fresh) goal else slot + (goal - slot) * (1 - exp(-dt * 9))
        val anchor = view * ANCHOR_PART

        browse = if (!browsing) 0.0 else browse.coerceIn(-rows[focus].top, rows.last().top - rows[focus].top)

        // Lines on screen set out one after the other, from the top.
        val key = focus * 2 + (if (waiting) 1 else 0)
        if (key != focusKey) {
            focusKey = key
            var wait = 0.0
            var by = STAGGER_SECONDS
            rows.forEachIndexed { i, r ->
                r.wait = wait
                if (r.y + r.height < 0) return@forEachIndexed
                wait = min(0.6, wait + by)
                if (i >= focus) by /= 1.05
            }
        }

        var moving = abs(goal - slot) > 0.2
        val ease = if (fresh) 1.0 else 1 - exp(-dt * 7)
        val steps = max(1, ceil(dt * 120).toInt())
        rows.forEachIndexed { i, r ->
            val target = anchor + r.top - rows[focus].top + (if (i >= focus) slot else 0.0) - browse
            if (fresh) { r.y = target; r.speed = 0.0; r.target = target; r.wait = 0.0 }
            else if (browsing) {
                r.y += (target - r.y) * (1 - exp(-dt * 22))
                r.speed = 0.0; r.target = target; r.wait = 0.0
            } else {
                r.wait -= dt
                if (r.wait <= 0) r.target = target
                repeat(steps) {
                    r.speed += (STIFFNESS * (r.target - r.y) - DAMPING * r.speed) * dt / steps
                    r.y += r.speed * dt / steps
                }
            }
            val sung = if (i == current && !rest.active) 1.0 else 0.0
            val far = abs(i - focus)
            val opacity = if (browsing) 0.55 else max(0.12, 0.4 - 0.05 * max(0, far - 1))
            val blur = if (browsing || sung > 0) 0.0 else min(0.16, 0.03 * max(far, 1))
            r.active += (sung - r.active) * ease
            r.opacity += (opacity - r.opacity) * ease
            r.blur += (blur - r.blur) * ease
            moving = moving || r.wait > 0 || abs(target - r.y) > 0.2 || abs(r.speed) > 1 || abs(sung - r.active) > 0.01 || abs(opacity - r.opacity) > 0.005
        }

        if (rest.active && slot > 0.5) {
            // Breathing, then a last breath before the voice comes in.
            val gone = document.lines[rest.nextLineIndex].startMs - now
            val been = gone * rest.progress / max(0.001, 1 - rest.progress)
            var scale = min(1.0, been / 500) * (1 + 0.08 * sin(been / 1000 * PI * 0.7))
            if (gone < 1000) scale *= if (gone > 600) 1 + 0.2 * (1000 - gone) / 400 else 1.2 * max(0.0, (gone - 200) / 400)
            dots = Dots(rows[rest.nextLineIndex].y - slot + em * 0.75, max(0.0, scale), rest.progress)
            moving = true
        } else dots = NO_DOTS
        fresh = false
        return moving
    }

    companion object {
        private const val STIFFNESS = 100.0
        private const val DAMPING = 16.7
        private const val STAGGER_SECONDS = 0.05
        private const val ANCHOR_PART = 0.3
        const val SMALL_SCALE = 0.97
        private val NO_DOTS = Dots(0.0, 0.0, 0.0)
    }
}
