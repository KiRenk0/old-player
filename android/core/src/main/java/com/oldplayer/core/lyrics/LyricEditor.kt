package com.oldplayer.core.lyrics

import kotlin.math.max

/** A line being edited. Times are null, and those of words negative, until they are set. */
data class EditLine(
    val text: String, val start: Int? = null, val end: Int? = null, val words: List<LyricWord> = emptyList(),
    val translation: String = "", val roman: String = "", val right: Boolean = false, val background: LyricLine? = null,
) {
    internal fun moved(by: Int): EditLine {
        fun at(ms: Int) = if (ms < 0) -1 else max(0, ms + by)
        return copy(start = start?.plus(by), end = end?.plus(by), words = words.map { LyricWord(at(it.startMs), at(it.endMs), it.text) },
            background = background?.let { b -> b.copy(startMs = at(b.startMs), endMs = at(b.endMs), words = b.words.map { LyricWord(at(it.startMs), at(it.endMs), it.text) }) })
    }
}

/**
 * Times lyrics by tapping along with the song, line by line or word by word, and changes their text. Every change can be undone.
 * The same class is in the C# and Swift cores; shared/testdata/lyric-edit.json checks all three.
 */
class LyricEditor(d: LyricDocument) {
    private class Before(val lines: List<EditLine>, val line: Int, val word: Int)

    var lines: List<EditLine> = read(d); private set
    private val before = ArrayList<Before>()
    /** The line the next tap is for; as many as there are lines when all are done. */
    var line = 0; private set
    /** The word the next tap is for; 0 at the beginning of a line. */
    var word = 0; private set
    /** Whether each word is tapped, not only each line. */
    var byWord = false; private set
    val canUndo get() = before.isNotEmpty()
    val missing get() = lines.count { it.start == null }
    /** Half-timed lyrics would lose the other half. */
    val canSave get() = lines.isNotEmpty() && (missing == 0 || missing == lines.size) && word == 0

    private fun read(d: LyricDocument) = d.lines.filter { it.text.isNotEmpty() }
        .map { EditLine(it.text, it.startMs.takeIf { d.synced }, it.endMs.takeIf { d.synced }, it.words, it.translation ?: "", it.roman ?: "", it.right, it.background) }

    private fun remember() { before.add(Before(lines, line, word)) }
    private fun put(i: Int, l: EditLine) { lines = lines.toMutableList().also { it[i] = l } }
    private fun flat(text: String) = text.replace("\r\n", " ").replace('\n', ' ').replace('\r', ' ').trim()

    fun undo(): Boolean {
        val was = before.removeLastOrNull() ?: return false
        lines = was.lines; line = was.line; word = was.word
        return true
    }

    fun setByWord(on: Boolean) {
        if (on == byWord) return
        byWord = on
        if (word > 0) select(line)
    }

    /** Goes on from this line. */
    fun select(to: Int) {
        if (word > 0) { remember(); put(line, lines[line].copy(words = emptyList())) } // the line that was begun
        line = to.coerceIn(0, lines.size)
        word = 0
    }

    /** The line or word begins now. */
    fun tap(at: Int) {
        if (line >= lines.size) return
        val ms = max(0, at)
        remember()
        val l = lines[line]
        if (!byWord) { put(line++, l.copy(start = ms, end = null, words = emptyList())); return }
        val words = (if (word == 0) LyricLine(0, 0, l.text, emptyList(), null).karaokeWords().map { LyricWord(-1, -1, it.text) } else l.words).toMutableList()
        val from = if (word > 0) max(ms, words[word - 1].startMs) else ms
        if (word > 0) words[word - 1] = words[word - 1].copy(endMs = from)
        words[word] = words[word].copy(startMs = from)
        put(line, l.copy(start = if (word == 0) ms else l.start, end = null, words = words))
        if (++word == words.size) { line++; word = 0 }
    }

    /** The line before the cursor ends now, when a rest follows. */
    fun stop(ms: Int) {
        if (word > 0 || line == 0) return
        val l = lines[line - 1]
        if (ms <= (l.start ?: return)) return
        remember()
        put(line - 1, l.copy(end = ms, words = l.words.mapIndexed { i, w -> if (i == l.words.lastIndex) w.copy(endMs = max(ms, w.startMs)) else w }))
    }

    /** Moves one line with everything in it. */
    fun move(i: Int, by: Int) {
        val start = lines.getOrNull(i)?.start ?: return
        remember()
        put(i, lines[i].moved(max(by, -start)))
    }

    fun moveAll(by: Int) {
        val first = lines.mapNotNull { it.start }.minOrNull() ?: return
        if (by == 0) return
        remember()
        lines = lines.map { it.moved(max(by, -first)) }
    }

    /** Another text keeps the times of the line, but not those of its words. */
    fun setText(i: Int, to: String) {
        val text = flat(to)
        if (text.isEmpty() || text == lines[i].text) return
        remember()
        put(i, lines[i].copy(text = text, words = emptyList()))
        if (i == line) word = 0
    }

    fun setExtras(i: Int, translation: String, roman: String, right: Boolean) {
        remember()
        put(i, lines[i].copy(translation = translation.replace("\r\n", "\n").trim(), roman = roman.replace("\r\n", "\n").trim(), right = right))
    }

    fun insert(at: Int, what: String) {
        val text = flat(what)
        if (text.isEmpty()) return
        remember()
        val to = at.coerceIn(0, lines.size)
        lines = lines.toMutableList().also { it.add(to, EditLine(text)) }
        if (to < line) line++
    }

    fun remove(i: Int) {
        remember()
        lines = lines.toMutableList().also { it.removeAt(i) }
        if (i < line) line-- else if (i == line) word = 0
    }

    /** Begins anew with other lyrics in any format. */
    fun replace(text: String) {
        remember()
        lines = read(LyricParser.parse(text))
        line = 0; word = 0
    }

    /** Takes all times away. */
    fun clear() {
        remember()
        lines = lines.map { it.copy(start = null, end = null, words = emptyList(), background = null) }
        line = 0; word = 0
    }

    /** The lines that have times, or the bare text when none has. */
    fun document(): LyricDocument {
        val timed = lines.filter { it.start != null }.sortedBy { it.start }
        if (timed.isEmpty()) return LyricDocument(lines.map { LyricLine(0, 0, it.text, emptyList(), null) }, false)
        return LyricDocument(timed.mapIndexed { i, l ->
            val start = l.start!!
            val end = l.end ?: timed.getOrNull(i + 1)?.start ?: (start + LAST_LINE_MS)
            val whole = l.words.isNotEmpty() && l.words.all { it.startMs >= 0 } && (l.words.size > 1 || l.end != null)
            LyricLine(start, end, l.text, if (whole) l.words.map { if (it.endMs < 0) it.copy(endMs = max(it.startMs, end)) else it } else emptyList(),
                l.translation.ifEmpty { null }, l.right, l.background, l.roman.ifEmpty { null })
        }, true)
    }

    private companion object { const val LAST_LINE_MS = 8000 }
}
