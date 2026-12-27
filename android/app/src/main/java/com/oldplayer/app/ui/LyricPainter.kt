package com.oldplayer.app.ui

import android.graphics.*
import android.icu.text.BreakIterator
import android.text.Layout
import android.text.StaticLayout
import android.text.TextPaint
import com.oldplayer.core.lyrics.*
import kotlin.math.max
import kotlin.math.roundToInt

/**
 * Draws lyrics the way Apple Music shows them: large lines at the left (the second voice of a duet at the right), the one being
 * sung bright, the others dim and blurred. [LyricMotion] moves the lines and [LyricFlow] the words; this class measures and
 * draws, on the screen as well as into recordings. Words light up one by one when the lyrics time them, or while singing;
 * otherwise the line does.
 */
class LyricPainter(
    private val document: LyricDocument, private val width: Float, private val em: Float, private val color: Int, private val side: Float,
    /** Without blur, glow and soft ends, for recordings, which are drawn without the graphics chip. */
    private val plain: Boolean = false, private val look: LyricLook = LyricLook(),
) {
    private class Word(val text: String, val letters: List<String>, val letterX: FloatArray, val letterWidth: FloatArray)

    /** One run of words: a line, or what the backing singers sing under it. */
    private class Run(val tokens: List<KaraokeToken>, val words: List<Word>, val placed: List<PlacedWord>, val size: Float, val rowHeight: Float, val timed: Boolean) {
        val height get() = if (placed.isEmpty()) size * 0.6f else (placed.last().row + 1) * rowHeight
    }

    private class Row(val line: LyricLine, val main: Run, val whole: StaticLayout?, val roman: StaticLayout?, val translation: StaticLayout?, val backing: Run?) { var height = 0f }

    val motion = LyricMotion()
    private val room = max(40f, width - 2 * side)
    private val paint = TextPaint(Paint.ANTI_ALIAS_FLAG or Paint.SUBPIXEL_TEXT_FLAG).apply { typeface = LyricCard.typeface(look) }
    private val wholePaint = TextPaint(paint).apply { textSize = em }
    private val smallPaint = TextPaint(paint).apply { textSize = em * SMALL }
    private val romanPaint = TextPaint(paint).apply { textSize = em * SPOKEN }
    private fun align(line: LyricLine) = if (line.right) 1.0 else if (look.centered) 0.5 else 0.0
    private val ends = Paint().apply { xfermode = PorterDuffXfermode(PorterDuff.Mode.DST_IN) }
    private var endsHeight = 0f
    private val hazes = HashMap<Int, BlurMaskFilter>()
    private val rows = document.lines.map(::build)

    init { motion.lay(document, rows.map { it.height.toDouble() }) }

    /** Words are on their way through the line being sung, so every frame looks different. */
    fun sweeping(byWord: Boolean): Boolean {
        val row = rows.getOrNull(motion.current)?.takeIf { document.synced } ?: return false
        return (byWord || row.main.timed) && motion.now < max(row.line.effectiveEndMs, row.line.background?.endMs ?: 0) + 1500
    }

    fun lineAt(y: Float) = if (document.synced) rows.indices.firstOrNull { y >= motion.y(it) && y < motion.y(it) + rows[it].height }?.let { document.lines[it] } else null

    private fun build(line: LyricLine): Row {
        fun layout(text: String, p: TextPaint) = StaticLayout.Builder.obtain(text, 0, text.length, p, room.toInt())
            .setAlignment(if (line.right) Layout.Alignment.ALIGN_OPPOSITE else if (look.centered) Layout.Alignment.ALIGN_CENTER else Layout.Alignment.ALIGN_NORMAL).setIncludePad(false).build()
        // Letters that join, and texts without times, are left to the system.
        val whole = if (!document.synced || joined(line.text)) layout(line.text, wholePaint) else null
        val row = Row(line, words(line, em, align(line)), whole, line.roman?.takeIf { look.roman && it.isNotEmpty() }?.let { layout(it, romanPaint) }, line.translation?.takeIf { look.translation && it.isNotEmpty() }?.let { layout(it, smallPaint) },
            line.background?.takeIf { !joined(it.text) }?.let { words(it, em * SMALL, align(line)) })
        row.height = (whole?.height?.toFloat()?.coerceAtLeast(em * 0.6f) ?: row.main.height) + (row.roman?.let { it.height + em * SPOKEN_GAP } ?: 0f) + (row.translation?.let { it.height + em * GAP } ?: 0f) +
            (row.backing?.let { it.height + em * GAP } ?: 0f) + em * (if (document.synced) 0.72f else 0.3f) * look.spacing.coerceIn(0.3f, 4f)
        return row
    }

    private fun joined(text: String) = text.any { it in '\u0590'..'\u08FF' || it in '\uFB1D'..'\uFEFC' || it in '\u0900'..'\u0DFF' }

    private fun words(line: LyricLine, size: Float, align: Double): Run {
        val tokens = line.karaokeWords()
        paint.textSize = size
        val full = DoubleArray(tokens.size)
        val bare = DoubleArray(tokens.size)
        val words = tokens.mapIndexed { i, token ->
            val text = token.text.trimEnd()
            full[i] = paint.measureText(token.text).toDouble()
            bare[i] = paint.measureText(text).toDouble()
            // The letters apart, for a word that is held for long.
            val letters = if (line.hasWords && token.endMs - token.startMs >= 1000) letters(text).takeIf { it.size <= 7 }.orEmpty() else emptyList()
            var before = 0
            val x = FloatArray(letters.size) { k -> paint.measureText(text, 0, before).also { before += letters[k].length } }
            Word(token.text, letters, x, FloatArray(letters.size) { paint.measureText(letters[it]) })
        }
        return Run(tokens, words, LyricFlow.place(full, bare, room.toDouble(), align), size, size * 1.28f, line.hasWords)
    }

    private fun letters(text: String): List<String> {
        val at = BreakIterator.getCharacterInstance().apply { setText(text) }
        val out = ArrayList<String>()
        var from = at.first()
        while (true) {
            val to = at.next()
            if (to == BreakIterator.DONE) return out
            out.add(text.substring(from, to))
            from = to
        }
    }

    /** Draws a window [height] high whose top left corner is at the canvas's origin. */
    fun draw(c: Canvas, height: Float, byWord: Boolean) {
        val layer = if (plain) c.save() else c.saveLayer(0f, 0f, width, height, null)
        rows.forEachIndexed { i, row ->
            val y = motion.y(i).toFloat()
            if (y > height + em || y + row.height < -em) return@forEachIndexed
            val active = motion.active(i).toFloat()
            val dim = motion.opacity(i).toFloat()
            // Recordings have no soft ends, so lines go out before they reach the edge.
            val left = if (plain) (minOf(y + row.height * 0.5f, height - y - row.height * 0.5f) / (em * 1.6f)).coerceIn(0f, 1f) else 1f
            c.save()
            c.translate(side, y)
            val scale = motion.scale(i).toFloat()
            c.scale(scale, scale, room * align(row.line).toFloat(), row.height / 2)
            haze(if (plain || !look.blur) 0f else (motion.blur(i) * em).toFloat())
            draw(c, row, active, (dim + (UNSUNG - dim) * active) * left, (dim + (1 - dim) * active) * left, byWord)
            c.restore()
        }
        haze(0f)
        dots(c)
        if (!plain) {
            // Lines come and go softly at the top and the bottom.
            if (endsHeight != height) {
                endsHeight = height
                ends.shader = LinearGradient(0f, 0f, 0f, height, intArrayOf(0, Color.BLACK, Color.BLACK, 0), floatArrayOf(0f, 0.12f, 0.8f, 1f), Shader.TileMode.CLAMP)
            }
            c.drawRect(0f, 0f, width, height, ends)
        }
        c.restoreToCount(layer)
    }

    private fun haze(radius: Float) {
        val step = (radius * 2).roundToInt()
        val filter = if (step < 1) null else hazes.getOrPut(step) { BlurMaskFilter(step / 2f, BlurMaskFilter.Blur.NORMAL) }
        for (p in arrayOf(paint, wholePaint, smallPaint, romanPaint)) if (p.maskFilter !== filter) p.maskFilter = filter
    }

    private fun shade(alpha: Float) = (color and 0xFFFFFF) or ((alpha.coerceIn(0f, 1f) * 255).roundToInt() shl 24)

    private fun draw(c: Canvas, row: Row, active: Float, unsung: Float, sung: Float, byWord: Boolean) {
        var y: Float
        if (row.whole != null) {
            wholePaint.color = shade(sung)
            row.whole.draw(c)
            y = row.whole.height.toFloat()
        } else {
            draw(c, row.main, 0f, active, unsung, sung, byWord)
            y = row.main.height
        }
        row.roman?.let {
            y += em * SPOKEN_GAP
            romanPaint.color = shade(if (active > 0.004f) unsung + (sung - unsung) * 0.6f else sung * 0.85f)
            c.save()
            c.translate(0f, y)
            it.draw(c)
            c.restore()
            y += it.height
        }
        row.translation?.let {
            y += em * GAP
            smallPaint.color = shade(if (active > 0.004f) unsung + (sung - unsung) * 0.45f else sung * 0.8f)
            c.save()
            c.translate(0f, y)
            it.draw(c)
            c.restore()
            y += it.height
        }
        row.backing?.let { draw(c, it, y + em * GAP, active, unsung * 0.8f, sung * 0.8f, byWord) }
    }

    private fun draw(c: Canvas, run: Run, top: Float, active: Float, unsung: Float, sung: Float, always: Boolean) {
        val byWord = active > 0.004f && (run.timed || always)
        val now = motion.now
        val soft = run.size * 0.4f
        val edge = if (byWord) LyricFlow.edge(run.tokens, run.placed, now, soft.toDouble()) else null
        val light = shade(sung)
        val dark = shade(unsung)
        paint.textSize = run.size
        val base = (run.rowHeight - paint.descent() - paint.ascent()) / 2
        run.words.forEachIndexed { i, word ->
            val at = run.placed[i]
            val x = at.x.toFloat()
            val y = top + at.row * run.rowHeight + base
            if (edge == null) {
                paint.color = light
                c.drawText(word.text, x, y, paint)
                return@forEachIndexed
            }
            // Dark, light, or the edge of the light runs through it.
            fun ink(from: Float, wide: Float) {
                paint.shader = null
                if (at.row < edge.row || at.row == edge.row && from + wide <= edge.x - soft) paint.color = light
                else if (at.row > edge.row || from >= edge.x + soft) paint.color = dark
                else {
                    paint.color = Color.BLACK
                    paint.shader = LinearGradient(edge.x.toFloat() - soft, 0f, edge.x.toFloat() + soft, 0f, light, dark, Shader.TileMode.CLAMP)
                }
            }
            val last = i == run.words.lastIndex
            if (word.letters.isEmpty()) {
                val pose = LyricFlow.pose(run.tokens[i], last, 0, 99, now)
                ink(x, at.width.toFloat())
                c.drawText(word.text, x, y - pose.rise.toFloat() * run.size * active, paint)
            } else word.letters.forEachIndexed { k, letter ->
                val pose = LyricFlow.pose(run.tokens[i], last, k, word.letters.size, now)
                val from = x + word.letterX[k]
                val up = y - pose.rise.toFloat() * run.size * active
                val scale = 1 + (pose.scale.toFloat() - 1) * active
                c.save()
                c.scale(scale, scale, from + word.letterWidth[k] / 2, up - run.size * 0.3f)
                val glow = pose.glow.toFloat() * active
                if (glow > 0.01f && !plain && look.glow) {
                    paint.shader = null
                    paint.color = shade(sung * glow)
                    haze(run.size * 0.25f)
                    c.drawText(letter, from, up, paint)
                    haze(0f)
                }
                ink(from, word.letterWidth[k])
                c.drawText(letter, from, up, paint)
                c.restore()
            }
        }
        paint.shader = null
    }

    private fun dots(c: Canvas) {
        val d = motion.dots
        if (d.scale <= 0) return
        val r = em * 0.17f
        val gap = em * 0.52f
        val left = if (look.centered) width / 2 - gap - r else side
        c.save()
        c.scale(d.scale.toFloat(), d.scale.toFloat(), left + gap + r, d.y.toFloat())
        for (i in 0 until 3) {
            paint.color = shade(0.25f + 0.75f * (d.progress.toFloat() * 3 - i).coerceIn(0f, 1f))
            c.drawCircle(left + r + i * gap, d.y.toFloat(), r, paint)
        }
        c.restore()
    }

    private companion object {
        const val UNSUNG = 0.36f
        const val SMALL = 0.62f
        const val SPOKEN = 0.55f
        const val SPOKEN_GAP = 0.08f
        const val GAP = 0.12f
    }
}
