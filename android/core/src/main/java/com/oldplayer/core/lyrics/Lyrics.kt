package com.oldplayer.core.lyrics

import org.xml.sax.InputSource
import java.io.StringReader
import javax.xml.parsers.DocumentBuilderFactory
import org.w3c.dom.Element
import org.w3c.dom.Node
import org.w3c.dom.NodeList
import kotlin.math.max

data class LyricWord(val startMs: Int, val endMs: Int, val text: String)

data class KaraokeToken(val startMs: Int, val endMs: Int, val text: String, val charStart: Int, val charLength: Int)

data class CountdownState(val active: Boolean, val nextLineIndex: Int, val remainingMs: Int, val progress: Double)

/**
 * [right]: sung by the second voice of a duet, which stands on the right. [background]: what the backing singers sing meanwhile.
 * [roman]: how the line is spoken, in Latin letters, where the lyrics themselves tell. [reading]: what is shown of that; [Readings]
 * makes it, from [roman] where there is one.
 */
data class LyricLine(
    val startMs: Int, val endMs: Int, val text: String, val words: List<LyricWord>, val translation: String?,
    val right: Boolean = false, val background: LyricLine? = null, val roman: String? = null, val reading: LyricLine? = null,
) {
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

    val effectiveEndMs: Int
        get() {
            if (hasWords && words.isNotEmpty()) return max(startMs, words.last().endMs)
            val rawDur = endMs - startMs
            if (rawDur <= 0) return startMs
            return startMs + minOf(rawDur, maxOf(1200, minOf(9500, rawDur)))
        }

    private class KaraokeCache(val tokens: List<KaraokeToken>, val charPrefix: IntArray, val totalChars: Int)

    private val karaokeCache: KaraokeCache by lazy(LazyThreadSafetyMode.PUBLICATION) {
        val tokens = buildKaraokeWords()
        val prefix = IntArray(tokens.size + 1)
        for (i in tokens.indices) prefix[i + 1] = prefix[i] + tokens[i].charLength
        KaraokeCache(tokens, prefix, max(1, prefix[tokens.size]))
    }

    /** Word-by-word tokens for karaoke rendering (true timings if present, else deterministic CJK/word split). */
    fun karaokeWords(): List<KaraokeToken> = karaokeCache.tokens

    private fun buildKaraokeWords(): List<KaraokeToken> {
        if (text.isEmpty()) return emptyList()
        if (hasWords) {
            val mapped = ArrayList<KaraokeToken>(words.size)
            var cursor = 0
            for (w in words) {
                if (w.text.isEmpty()) continue
                val idx = text.indexOf(w.text, cursor)
                val start: Int
                val len: Int
                if (idx >= 0) {
                    start = idx
                    len = w.text.length
                    cursor = idx + len
                } else {
                    start = minOf(cursor, text.length)
                    len = minOf(w.text.length, maxOf(0, text.length - start))
                    cursor = start + len
                }
                mapped.add(KaraokeToken(w.startMs, max(w.startMs, w.endMs), w.text, start, len))
            }
            if (mapped.isNotEmpty()) return mapped
        }

        val rawDur = endMs - startMs
        val span = if (rawDur > 0) minOf(rawDur, maxOf(1200, minOf(9500, rawDur))) else 3000
        val effEnd = startMs + span
        val pieces = tokenizeKaraoke(text)
        if (pieces.isEmpty()) return listOf(KaraokeToken(startMs, effEnd, text, 0, text.length))

        val weights = DoubleArray(pieces.size) { tokenWeight(pieces[it].third) }
        val totalWeight = weights.sum().let { if (it > 0) it else 1.0 }
        val tokens = ArrayList<KaraokeToken>(pieces.size)
        var acc = 0.0
        for (i in pieces.indices) {
            val p = pieces[i]
            val t0 = startMs + Math.rint(span * acc / totalWeight).toInt()
            acc += weights[i]
            val t1 = if (i == pieces.lastIndex) effEnd else startMs + Math.rint(span * acc / totalWeight).toInt()
            tokens.add(KaraokeToken(t0, max(t0 + 1, t1), p.third, p.first, p.second))
        }
        return tokens
    }

    /** Smooth 0..1 character progress using [karaokeWords]. */
    fun karaokeProgress(ms: Int): Double {
        if (text.isEmpty() || ms <= startMs) return 0.0
        val cache = karaokeCache
        val tokens = cache.tokens
        if (tokens.isEmpty()) return if (ms >= endMs) 1.0 else 0.0
        if (ms >= tokens.last().endMs) return 1.0
        var lo = 0
        var hi = tokens.lastIndex
        var idx = tokens.size
        while (lo <= hi) {
            val mid = (lo + hi) ushr 1
            if (ms < tokens[mid].endMs) { idx = mid; hi = mid - 1 } else lo = mid + 1
        }
        if (idx >= tokens.size) return 1.0
        var done = cache.charPrefix[idx].toDouble()
        val t = tokens[idx]
        if (ms > t.startMs) done += t.charLength * (ms - t.startMs) / max(1, t.endMs - t.startMs).toDouble()
        return (done / cache.totalChars).coerceIn(0.0, 1.0)
    }

    private fun isCjk(c: Char): Boolean =
        c in '\u4E00'..'\u9FFF' ||
            c in '\u3400'..'\u4DBF' ||
            c in '\u3040'..'\u30FF' ||
            c in '\uAC00'..'\uD7AF' ||
            c in '\u3005'..'\u3007'

    private fun isWordChar(c: Char): Boolean = c.isLetterOrDigit() || c == '\'' || c == '’' || c == '-'

    private fun tokenizeKaraoke(s: String): List<Triple<Int, Int, String>> {
        val list = ArrayList<Triple<Int, Int, String>>()
        var i = 0
        val n = s.length
        while (i < n) {
            val start = i
            val c = s[i]
            if (isCjk(c)) {
                i++
            } else if (isWordChar(c)) {
                i++
                while (i < n && !isCjk(s[i]) && isWordChar(s[i])) i++
            } else {
                i++
                while (i < n && !isCjk(s[i]) && !isWordChar(s[i])) i++
                if (list.isNotEmpty()) {
                    val prev = list.last()
                    list[list.lastIndex] = Triple(prev.first, i - prev.first, s.substring(prev.first, i))
                    continue
                }
            }
            while (i < n && !isCjk(s[i]) && !isWordChar(s[i])) i++
            list.add(Triple(start, i - start, s.substring(start, i)))
        }
        return list
    }

    private fun tokenWeight(s: String): Double {
        var cjk = 0
        var letters = 0
        for (c in s) {
            if (isCjk(c)) cjk++
            else if (c.isLetterOrDigit()) letters++
        }
        if (cjk > 0) return cjk.toDouble()
        if (letters > 0) return (letters * 0.35).coerceIn(0.7, 2.4)
        return 0.25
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

    /** The rest before the first line or between two lines, shown as three dots. */
    fun countdownState(ms: Int): CountdownState {
        if (!synced || lines.isEmpty()) return CountdownState(false, -1, 0, 0.0)
        if (ms < lines[0].startMs && lines[0].startMs >= LEAST_REST_MS) {
            val gap = max(1, lines[0].startMs).toDouble()
            return CountdownState(true, 0, lines[0].startMs - ms, (ms / gap).coerceIn(0.0, 1.0))
        }
        val cur = indexAt(ms)
        if (cur >= 0 && cur + 1 < lines.size) {
            val next = lines[cur + 1]
            val curEnd = lines[cur].effectiveEndMs
            if (ms > curEnd && ms < next.startMs && next.startMs - curEnd >= LEAST_REST_MS) {
                val gap = max(1, next.startMs - curEnd).toDouble()
                return CountdownState(true, cur + 1, next.startMs - ms, ((ms - curEnd) / gap).coerceIn(0.0, 1.0))
            }
        }
        return CountdownState(false, -1, 0, 0.0)
    }

    companion object {
        val EMPTY = LyricDocument(emptyList(), false)
        private const val LEAST_REST_MS = 4000
    }
}

/** LRC, enhanced LRC, SPL, TTML and SRT. Must agree with the C# parser on shared/lyrics-testdata. */
object LyricParser {
    private const val LAST_LINE_MS = 8000
    private val STAMP = Regex("""[\[<](\d{1,3}):(\d{1,2})(?:[.:](\d{1,6}))?[\]>]""")
    private val OFFSET = Regex("""^\s*\[offset:\s*([+-]?\d+)\s*]""", setOf(RegexOption.IGNORE_CASE, RegexOption.MULTILINE))
    private val META = Regex("""^\s*\[[a-zA-Z#]+:.*]\s*$""")
    private val SRT = Regex("""(\d+):(\d{2}):(\d{2})[,.](\d{1,3})\s*-->\s*(\d+):(\d{2}):(\d{2})[,.](\d{1,3})""")
    private val SINGER = Regex("""^\s*v([12]):\s*""", RegexOption.IGNORE_CASE)
    private val BACKING = Regex("""^\s*\[bg:\s*(.*)]\s*$""", RegexOption.IGNORE_CASE)
    private val MARKUP = Regex("<[^>]+>")
    private val ROMAN = Regex("""^\s*\[roman:\s*yes\s*]""", setOf(RegexOption.IGNORE_CASE, RegexOption.MULTILINE))

    private class Draft(
        var start: Int, var end: Int? = null, var text: String = "", val words: MutableList<LyricWord> = ArrayList(), var translation: String? = null,
        var right: Boolean = false, var background: Draft? = null, var roman: String? = null,
    )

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
            val backing = BACKING.find(line)
            if (backing != null) {
                for (d in previous) d.background = backingLine(backing.groupValues[1], d.start - previous.last().start)
                continue
            }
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
            // "v1:" and "v2:" name the singers of a duet.
            val singer = SINGER.find(line.substring(cursor))
            if (singer != null) {
                cursor += singer.value.length
                if (next < stamps.size && stamps[next].range.first < cursor) cursor = stamps[next].range.first
            }
            previous = lead.map { start ->
                val d = Draft(start, right = singer?.groupValues?.get(1) == "2")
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
        return finish(drafts, -offset, ROMAN.containsMatchIn(text))
    }

    /** [bg:<00:12.00>ooh <00:12.50>yeah<00:13.00>] */
    private fun backingLine(line: String, shift: Int): Draft? {
        val stamps = STAMP.findAll(line).toList()
        if (stamps.isEmpty() || stamps[0].range.first != 0) return null
        val d = Draft(time(stamps[0]) + shift)
        for ((i, s) in stamps.withIndex()) {
            val following = stamps.getOrNull(i + 1)
            val piece = line.substring(s.range.last + 1, following?.range?.first ?: line.length)
            if (piece.isNotEmpty()) d.words.add(LyricWord(time(s) + shift, following?.let { time(it) + shift } ?: -1, piece))
            else if (following == null) d.end = time(s) + shift
        }
        return d.takeIf(::unwrap)
    }

    /** Backing vocals are written in brackets, which the smaller letters replace. False when nothing is left. */
    private fun unwrap(d: Draft): Boolean {
        if (d.words.isEmpty()) return false
        d.words[0] = d.words[0].let { it.copy(text = it.text.trimStart('(', '（')) }
        d.words[d.words.lastIndex] = d.words.last().let { it.copy(text = it.text.trimEnd().trimEnd(')', '）')) }
        d.text = d.words.joinToString("") { it.text }.trim()
        return d.text.isNotEmpty()
    }

    /**
     * Of several lines under one in another script, the only one in Latin letters is how it is spoken. A single one is taken for a
     * translation. In a file marked by [LyricWriter] it is always the last one in Latin letters.
     */
    private fun findRoman(d: Draft, marked: Boolean) {
        val lines = d.translation?.split('\n')?.toMutableList() ?: return
        if (d.roman != null || !foreign(d.text)) return
        val at = lines.indexOfLast { latin(it) && !foreign(it) }
        if (at < 0 || !marked && (lines.size == 1 || lines.withIndex().any { it.index != at && !foreign(it.value) })) return
        d.roman = lines.removeAt(at)
        d.translation = lines.joinToString("\n").ifEmpty { null }
    }

    private fun latin(s: String) = s.any { it in 'A'..'Z' || it in 'a'..'z' || it in '\u00C0'..'\u024F' || it in '\u1E00'..'\u1EFF' }
    internal fun foreign(s: String) = s.any { it in '\u0370'..'\u1DFF' || it in '\u3005'..'\u3007' || it in '\u3040'..'\u30FA' || it in '\u30FC'..'\uD7FF' || it in '\uF900'..'\uFAFF' || it in '\uFF66'..'\uFF9D' }

    private fun finish(drafts: List<Draft>, shift: Int, roman: Boolean = false): LyricDocument {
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
            findRoman(d, roman)
            if (d.text.isEmpty()) return@mapIndexedNotNull null // blank timed lines only mark where the previous one ends
            line(d, end, shift)
        }
        return LyricDocument(lines, lines.isNotEmpty())
    }

    private fun line(d: Draft, end: Int, shift: Int): LyricLine {
        val words = if (d.words.size > 1 || d.end != null)
            d.words.map { LyricWord(max(0, it.startMs + shift), max(0, (if (it.endMs < 0) end else it.endMs) + shift), it.text) } else emptyList()
        return LyricLine(max(0, d.start + shift), max(0, end + shift), d.text, words, d.translation, d.right,
            d.background?.let { line(it, it.end ?: max(it.start, end), shift) }, d.roman)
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
        // The first person to sing stands on the left, everyone else on the right; a group sings from the left.
        val agents = elements(xml.getElementsByTagNameNS("*", "agent")).associate { attribute(it, "id") to attribute(it, "type") }
        var first: String? = null
        val drafts = ArrayList<Draft>()
        for (p in elements(xml.getElementsByTagNameNS("*", "p"))) {
            val d = spans(p)
            for (span in elements(p.childNodes)) {
                if (attribute(span, "role") != "x-bg") continue
                val b = spans(span)
                if (b.words.isEmpty()) continue
                b.start = clock(attribute(span, "begin")) ?: b.words.first().startMs
                b.end = clock(attribute(span, "end")) ?: b.words.last().endMs
                if (unwrap(b)) d.background = b
            }
            d.start = clock(attribute(p, "begin")) ?: d.words.firstOrNull()?.startMs ?: continue
            d.end = clock(attribute(p, "end")) ?: d.words.lastOrNull()?.endMs
            if (d.words.isNotEmpty()) d.text = d.words.joinToString("") { it.text }.trim()
            val agent = attribute(p, "agent")
            if (agent != null && agents[agent].let { it != "group" && it != "other" }) {
                if (first == null) first = agent
                d.right = agent != first
            }
            drafts.add(d)
        }
        return finish(drafts, 0)
    }

    private fun elements(nodes: NodeList) = (0 until nodes.length).mapNotNull { nodes.item(it) as? Element }

    /** The timed words right inside [p], with its translation. */
    private fun spans(p: Element): Draft {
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
                else if (role == "x-roman" || role == "x-romanization") d.roman = value.trim().ifEmpty { null }
                else if (role != "x-bg" && begin != null && end != null) d.words.add(LyricWord(begin, end, value))
            }
            node = node.nextSibling
        }
        return d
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
