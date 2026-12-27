package com.oldplayer.core.lyrics

import java.util.Locale
import kotlin.math.max

/** Writes lyrics as LRC, so that [LyricParser] and other players read the same again. shared/testdata/lyric-edit.json checks all ports. */
object LyricWriter {
    private const val LAST_LINE_MS = 8000

    /**
     * [words]: with the times of the words (enhanced LRC) where there are any.
     * [head]: tags for the top, such as "ti" to title. Empty ones are left out.
     */
    fun lrc(d: LyricDocument, words: Boolean, head: List<Pair<String, String>> = emptyList()): String {
        if (!d.synced) return d.lines.joinToString("\n") { it.text } + "\n"
        val s = StringBuilder()
        for ((name, value) in head) if (value.isNotBlank()) s.append("[$name:${value.replace('\n', ' ').replace(']', ')').trim()}]\n")
        // Without a translation in another script beside it, nobody could tell a transliteration from one.
        if (d.lines.any { l -> l.roman != null && (l.translation == null || l.translation.split('\n').any { !LyricParser.foreign(it) }) }) s.append("[roman:yes]\n")
        val duet = d.lines.any { it.right }
        // Two lines with one time would read as a line and its translation.
        val starts = IntArray(d.lines.size)
        for (i in starts.indices) starts[i] = if (i == 0) round(d.lines[i].startMs) else max(round(d.lines[i].startMs), starts[i - 1] + 1)
        d.lines.forEachIndexed { i, l ->
            val start = stamp(starts[i] * 10, '[', ']')
            s.append(start)
            if (duet) s.append(if (l.right) "v2:" else "v1:")
            val timed = words && l.words.isNotEmpty()
            if (timed) words(s, l) else s.append(l.text)
            s.append('\n')
            l.background?.let { b ->
                s.append("[bg:")
                if (words && b.words.isNotEmpty()) words(s, b) else s.append(stamp(b.startMs, '<', '>')).append(b.text).append(stamp(b.endMs, '<', '>'))
                s.append("]\n")
            }
            for (extra in listOfNotNull(l.translation, l.roman)) for (line in extra.split('\n')) s.append(start).append(line).append('\n')
            // A stamp without words says where the singing ends.
            if (!timed && round(l.endMs) > starts[i] && if (i + 1 < starts.size) round(l.endMs) < starts[i + 1] else l.endMs != l.startMs + LAST_LINE_MS) s.append(stamp(l.endMs, '[', ']')).append('\n')
        }
        return s.toString()
    }

    private fun words(s: StringBuilder, l: LyricLine) {
        var at: Int? = null
        for (w in l.words) {
            at?.let { if (round(it) != round(w.startMs)) s.append(stamp(it, '<', '>')) }
            s.append(stamp(w.startMs, '<', '>')).append(w.text)
            at = w.endMs
        }
        val end = at ?: return
        s.append(stamp(end, '<', '>'))
        if (round(l.endMs) > round(end)) s.append(stamp(l.endMs, '<', '>'))
    }

    private fun round(ms: Int) = (max(0, ms) + 5) / 10
    private fun stamp(ms: Int, open: Char, close: Char): String { val t = round(ms); return String.format(Locale.ROOT, "%c%02d:%02d.%02d%c", open, t / 6000, t / 100 % 60, t % 100, close) }
}
