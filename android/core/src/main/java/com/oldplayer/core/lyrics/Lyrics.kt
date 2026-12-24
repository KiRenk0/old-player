package com.oldplayer.core.lyrics

import org.xml.sax.InputSource
import java.io.StringReader
import javax.xml.parsers.DocumentBuilderFactory
import org.w3c.dom.Element
import org.w3c.dom.Node
import kotlin.math.max

data class LyricWord(val startMs: Int, val endMs: Int, val text: String)

data class LyricLine(val startMs: Int, val endMs: Int, val text: String, val words: List<LyricWord>, val translation: String?) {
    val hasWords get() = words.size > 1

    /** How much of the line has been sung, 0..1, measured in characters. */
    fun progress(ms: Int): Double {
        if (ms <= startMs) return 0.0
        if (ms >= endMs || !hasWords) return 1.0
        var done = 0.0
        for (w in words) {
            if (ms >= w.endMs) { done += w.text.length; continue }
            if (ms > w.startMs) done += w.text.length * (ms - w.startMs) / max(1, w.endMs - w.startMs).toDouble()
            break
        }
        return done / max(1, words.sumOf { it.text.length })
    }
}

data class LyricDocument(val lines: List<LyricLine>, val synced: Boolean) {
    /** Index of the line being sung, or -1 before the first. */
    fun indexAt(ms: Int): Int {
        var lo = 0; var hi = lines.size - 1; var found = -1
        while (lo <= hi) {
            val mid = (lo + hi) / 2
            if (lines[mid].startMs <= ms) { found = mid; lo = mid + 1 } else hi = mid - 1
        }
        return found
    }

    companion object { val EMPTY = LyricDocument(emptyList(), false) }
}

/** LRC, enhanced LRC, SPL, TTML and SRT. Must agree with the C# parser on shared/lyrics-testdata. */
object LyricParser {
    private const val LAST_LINE_MS = 8000
    private val STAMP = Regex("""[\[<](\d{1,3}):(\d{1,2})(?:[.:](\d{1,6}))?[\]>]""")
    private val OFFSET = Regex("""^\s*\[offset:\s*([+-]?\d+)\s*]""", setOf(RegexOption.IGNORE_CASE, RegexOption.MULTILINE))
    private val META = Regex("""^\s*\[[a-zA-Z#]+:.*]\s*$""")
    private val SRT = Regex("""(\d+):(\d{2}):(\d{2})[,.](\d{1,3})\s*-->\s*(\d+):(\d{2}):(\d{2})[,.](\d{1,3})""")
    private val MARKUP = Regex("<[^>]+>")

    private class Draft(var start: Int, var end: Int? = null, var text: String = "", val words: MutableList<LyricWord> = ArrayList(), var translation: String? = null)

    fun parse(source: String): LyricDocument {
        val text = source.replace("\r\n", "\n").replace('\r', '\n').trim('\uFEFF', '\n', ' ')
        return when {
            text.isEmpty() -> LyricDocument.EMPTY
            text.startsWith('<') && "<tt" in text -> parseTtml(text)
            SRT.containsMatchIn(text) -> parseSrt(text)
            STAMP.containsMatchIn(text) -> parseLrc(text)
            else -> LyricDocument(text.split('\n').map { LyricLine(0, 0, it.trim(), emptyList(), null) }, false)
        }
    }

    private fun time(m: MatchResult) = (m.groupValues[1].toInt() * 60 + m.groupValues[2].toInt()) * 1000 +
        Math.rint("0.${m.groupValues[3].ifEmpty { "0" }}".toDouble() * 1000).toInt()

    private fun parseLrc(text: String): LyricDocument {
        val offset = OFFSET.find(text)?.groupValues?.get(1)?.toIntOrNull() ?: 0
        val drafts = ArrayList<Draft>()
        var previous = emptyList<Draft>()
        for (raw in text.split('\n')) {
            val line = raw.trim()
            if (line.isEmpty()) { previous = emptyList(); continue }
            val stamps = STAMP.findAll(line).toList()
            if (stamps.isEmpty()) {
                // SPL: a line with no time right after a timed one is its translation.
                if (!META.matches(line)) for (d in previous) d.translation = d.translation?.let { "$it\n$line" } ?: line
                continue
            }
            if (stamps[0].range.first != 0) continue

            // Stamps packed at the front are repeats of the whole line; later ones time the words.
            val lead = ArrayList<Int>()
            var cursor = 0
            var next = 0
            while (next < stamps.size && stamps[next].range.first == cursor && (next == 0 || line[cursor] == '[')) {
                lead.add(time(stamps[next]))
                cursor = stamps[next].range.last + 1
                next++
            }
            previous = lead.map { start ->
                val d = Draft(start)
                val shift = start - lead.last() // word times are written for the last leading stamp
                var at = cursor
                var time = start
                for (i in next until stamps.size) {
                    val stamp = time(stamps[i]) + shift
                    val piece = line.substring(at, stamps[i].range.first)
                    if (piece.isNotEmpty()) d.words.add(LyricWord(time, max(time, stamp), piece))
                    time = stamp
                    at = stamps[i].range.last + 1
                }
                val tail = line.substring(at)
                if (tail.isNotEmpty()) d.words.add(LyricWord(time, -1, tail)) // closed by the next line
                else if (next < stamps.size) d.end = time
                d.text = d.words.joinToString("") { it.text }.trim()
                d
            }
            drafts.addAll(previous)
        }
        return finish(drafts, -offset)
    }

    private fun finish(drafts: List<Draft>, shift: Int): LyricDocument {
        // A second line with the same time is a translation of the first. The sort is stable, so file order survives.
        val merged = ArrayList<Draft>()
        for (d in drafts.sortedBy { it.start }) {
            val last = merged.lastOrNull()
            if (last != null && last.start == d.start && last.text.isNotEmpty()) {
                if (d.text.isNotEmpty()) last.translation = last.translation?.let { "$it\n${d.text}" } ?: d.text
                continue
            }
            merged.add(d)
        }
        val lines = merged.mapIndexedNotNull { i, d ->
            val end = d.end ?: merged.getOrNull(i + 1)?.start ?: (d.start + LAST_LINE_MS)
            if (d.text.isEmpty()) return@mapIndexedNotNull null // blank timed lines only mark where the previous one ends
            val words = if (d.words.size > 1 || d.end != null)
                d.words.map { LyricWord(max(0, it.startMs + shift), max(0, (if (it.endMs < 0) end else it.endMs) + shift), it.text) } else emptyList()
            LyricLine(max(0, d.start + shift), max(0, end + shift), d.text, words, d.translation)
        }
        return LyricDocument(lines, lines.isNotEmpty())
    }

    private fun parseSrt(text: String): LyricDocument {
        val drafts = ArrayList<Draft>()
        for (block in text.split("\n\n")) {
            val lines = block.trim().split('\n')
            val at = lines.indexOfFirst { SRT.containsMatchIn(it) }
            if (at < 0) continue
            val g = SRT.find(lines[at])!!.groupValues
            fun ms(i: Int) = ((g[i].toInt() * 60 + g[i + 1].toInt()) * 60 + g[i + 2].toInt()) * 1000 + g[i + 3].padEnd(3, '0').toInt()
            val body = lines.drop(at + 1).map { MARKUP.replace(it, "").trim() }.filter { it.isNotEmpty() }
            if (body.isEmpty()) continue
            drafts.add(Draft(ms(1), ms(5), body[0], mutableListOf(LyricWord(ms(1), ms(5), body[0])), body.drop(1).joinToString("\n").ifEmpty { null }))
        }
        return finish(drafts, 0)
    }

    private fun parseTtml(text: String): LyricDocument {
        val xml = try {
            DocumentBuilderFactory.newInstance().apply { isNamespaceAware = true; isExpandEntityReferences = false }
                .newDocumentBuilder().apply { setErrorHandler(null); setEntityResolver { _, _ -> InputSource(StringReader("")) } }
                .parse(InputSource(StringReader(text)))
        } catch (_: Exception) { return LyricDocument.EMPTY }
        val drafts = ArrayList<Draft>()
        val paragraphs = xml.getElementsByTagNameNS("*", "p")
        for (n in 0 until paragraphs.length) {
            val p = paragraphs.item(n) as Element
            val d = Draft(0)
            var node: Node? = p.firstChild
            while (node != null) {
                val value = node.textContent ?: ""
                if (node.nodeType == Node.TEXT_NODE || node.nodeType == Node.CDATA_SECTION_NODE) {
                    // Spaces between spans separate words; indentation does not.
                    if (d.words.isNotEmpty() && value.isNotEmpty() && '\n' !in value) d.words[d.words.lastIndex] = d.words.last().let { it.copy(text = it.text + value) }
                    else if (value.isNotBlank()) d.text += value.trim()
                } else if (node is Element) {
                    val role = attribute(node, "role")
                    val begin = clock(attribute(node, "begin"))
                    val end = clock(attribute(node, "end"))
                    if (role == "x-translation") d.translation = value.trim()
                    else if (role != "x-roman" && role != "x-bg" && begin != null && end != null) d.words.add(LyricWord(begin, end, value))
                }
                node = node.nextSibling
            }
            d.start = clock(attribute(p, "begin")) ?: d.words.firstOrNull()?.startMs ?: continue
            d.end = clock(attribute(p, "end")) ?: d.words.lastOrNull()?.endMs
            if (d.words.isNotEmpty()) d.text = d.words.joinToString("") { it.text }.trim()
            drafts.add(d)
        }
        return finish(drafts, 0)
    }

    private fun attribute(e: Element, local: String): String? {
        for (i in 0 until e.attributes.length) e.attributes.item(i).let { if ((it.localName ?: it.nodeName) == local) return it.nodeValue }
        return null
    }

    /** TTML clock: "12.5", "12.5s", "1:02.5" or "1:02:03.5". */
    private fun clock(s: String?): Int? {
        if (s.isNullOrBlank()) return null
        var total = 0.0
        for (part in s.trimEnd('s').split(':')) total = total * 60 + (part.toDoubleOrNull() ?: return null)
        return Math.rint(total * 1000).toInt()
    }
}
