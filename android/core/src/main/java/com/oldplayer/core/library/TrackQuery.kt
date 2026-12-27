package com.oldplayer.core.library

import com.oldplayer.core.t
import java.time.LocalDateTime
import java.time.YearMonth
import java.time.ZoneId
import kotlin.math.abs

/**
 * A search with conditions, such as `artist IS Queen AND NOT %rating% LESS 4 SORT BY %date%`. Keywords are in capitals. Text
 * that names no field is an ordinary search and is left to the caller. The same language as TrackQuery.cs.
 */
class TrackQuery private constructor(private val test: (Track, Long) -> Boolean, private val sort: TitleFormat?, private val descending: Boolean, private val scene: FormatScene) {
    val sorts get() = sort != null
    fun matches(t: Track, nowMs: Long = System.currentTimeMillis()) = test(t, nowMs)

    /** The matching songs, in the order the search asks for or else as they came. */
    fun apply(tracks: List<Track>, nowMs: Long = System.currentTimeMillis()): List<Track> {
        val hits = tracks.filter { test(it, nowMs) }
        return if (sort == null) hits else sort(hits, sort, descending, scene)
    }

    /** [error] is set for a search that is not finished or makes no sense; both are null for an ordinary search. */
    class Parsed(val query: TrackQuery?, val error: String?)
    class Found(val tracks: List<Track>, val sorted: Boolean)

    private class Key(val track: Track, val group: Int, val number: Double, val text: String)
    private enum class Kind { WORD, QUOTED, FIELD, OPEN, CLOSE }
    private data class Token(val kind: Kind, val text: String)

    companion object {
        /** Numbers come before text, and songs without a value come last whichever way it runs. */
        fun sort(tracks: List<Track>, by: TitleFormat, descending: Boolean, scene: FormatScene = FormatScene.PLAIN): List<Track> {
            val keyed = tracks.map { t ->
                val text = by.find(t, scene)
                val number = text?.let { number(it, true) }
                Key(t, if (text == null) 2 else if (number == null) 1 else 0, number ?: 0.0, text?.lowercase() ?: "")
            }
            val order = if (descending) compareBy<Key> { it.group == 2 }.thenByDescending { it.group }.thenByDescending { it.number }.thenByDescending { it.text }
                else compareBy<Key> { it.group }.thenBy { it.number }.thenBy { it.text }
            return keyed.sortedWith(order).map { it.track }
        }

        /** Names of the extra tags that occur, so that they can be searched without percent signs. */
        fun namesIn(tracks: List<Track>): Set<String> = HashSet<String>().apply { for (t in tracks) for (i in t.tags.items) add(i.key.lowercase()) }

        fun parse(text: String, tagNames: Set<String> = emptySet(), scene: FormatScene = FormatScene.PLAIN): Parsed {
            val reader = Reader(text, tagNames, scene)
            if (!reader.isQuery) return Parsed(null, null)
            return try { Parsed(reader.all(), null) } catch (e: PatternException) { Parsed(null, e.message) }
        }

        /** For places that always hold a search: ordinary words look in every field, and one that makes no sense finds nothing. */
        fun find(text: String, tracks: List<Track>, nowMs: Long = System.currentTimeMillis(), scene: FormatScene = FormatScene.PLAIN): Found {
            if (text.isBlank()) return Found(tracks, false)
            val parsed = parse(text, namesIn(tracks), scene)
            parsed.query?.let { return Found(it.apply(tracks, nowMs), it.sorts) }
            return Found(if (parsed.error != null) emptyList() else tracks.filter { anywhere(it, text.trim()) }, false)
        }

        private fun has(text: String?, part: String) = text != null && text.contains(part, true)
        private fun same(a: String, b: String) = a.trim().equals(b, true)
        fun anywhere(t: Track, part: String) = has(t.title, part) || has(t.artist, part) || has(t.album, part) || has(t.albumArtist, part) || has(t.genre, part) || has(t.composer, part) ||
            t.tags.items.any { has(it.value, part) }

        private val digits = '0'..'9'

        /** Reads "12", "-3.5" and "4:05" (as seconds). Unless the whole text must be a number, whatever follows is ignored. */
        internal fun number(text: String, whole: Boolean): Double? {
            val s = text.trim(' ')
            var i = if (s.startsWith('-')) 1 else 0
            val from = i
            var n = 0.0
            while (i < s.length && s[i] in digits) n = n * 10 + (s[i++] - '0')
            if (i == from) return null
            while (i + 2 < s.length && s[i] == ':' && s[i + 1] in digits && s[i + 2] in digits) { n = n * 60 + (s[i + 1] - '0') * 10 + (s[i + 2] - '0'); i += 3 }
            if (i + 1 < s.length && s[i] == '.' && s[i + 1] in digits) {
                i++
                var place = 0.1
                while (i < s.length && s[i] in digits) { n += (s[i++] - '0') * place; place /= 10 }
            }
            return if (whole && i < s.length) null else if (s.startsWith('-')) -n else n
        }

        /** The stretch of time meant by "2010", "2010-05", "2010-05-03" or a day with a time, up to but not including the second moment. */
        internal fun span(text: String, zone: ZoneId): Pair<Long, Long>? {
            val parts = text.trim().split('-', ' ', ':', 'T')
            if (parts.size > 6 || parts[0].length != 4) return null
            val n = intArrayOf(1, 1, 1, 0, 0, 0)
            for ((i, p) in parts.withIndex()) {
                if (p.isEmpty() || p.length > 4 || !p.all { it in digits }) return null
                n[i] = p.toInt()
            }
            if (n[0] !in 1..9998 || n[1] !in 1..12 || n[2] < 1 || n[2] > YearMonth.of(n[0], n[1]).lengthOfMonth() || n[3] > 23 || n[4] > 59 || n[5] > 59) return null
            val from = LocalDateTime.of(n[0], n[1], n[2], n[3], n[4], n[5])
            val to = when (parts.size) { 1 -> from.plusYears(1); 2 -> from.plusMonths(1); 3 -> from.plusDays(1); 4 -> from.plusHours(1); 5 -> from.plusMinutes(1); else -> from.plusSeconds(1) }
            return from.atZone(zone).toInstant().toEpochMilli() to to.atZone(zone).toInstant().toEpochMilli()
        }

        private val operators = setOf("HAS", "IS", "GREATER", "LESS", "EQUAL", "PRESENT", "MISSING", "BEFORE", "AFTER", "SINCE", "DURING")
        private val units = mapOf("SECOND" to 1000L, "MINUTE" to 60_000L, "HOUR" to 3_600_000L, "DAY" to 86_400_000L, "WEEK" to 7 * 86_400_000L, "MONTH" to 30 * 86_400_000L, "YEAR" to 365 * 86_400_000L)
    }

    // ---- reading -------------------------------------------------------------------------------

    private class Getter(val get: (Track) -> String?, val time: String?, val zeroWhenMissing: Boolean)

    private class Reader(s: String, private val tagNames: Set<String>, private val scene: FormatScene) {
        private val tokens = ArrayList<Token>()
        private val zone = scene.zone ?: ZoneId.systemDefault()
        private var at = 0
        val isQuery: Boolean

        init {
            var i = 0
            while (i < s.length) {
                val c = s[i]
                if (c.isWhitespace()) { i++; continue }
                if (c == '(' || c == ')') { tokens.add(Token(if (c == '(') Kind.OPEN else Kind.CLOSE, c.toString())); i++; continue }
                if (c == '"' || c == '%') {
                    val end = s.indexOf(c, i + 1)
                    if (end > 0) { tokens.add(Token(if (c == '"') Kind.QUOTED else Kind.FIELD, s.substring(i + 1, end))); i = end + 1; continue }
                }
                val from = i
                while (i < s.length && !s[i].isWhitespace() && s[i] != '(' && s[i] != ')') i++
                tokens.add(Token(Kind.WORD, s.substring(from, i)))
            }
            isQuery = looks()
        }

        private fun isWord(i: Int, word: String) = i < tokens.size && tokens[i] == Token(Kind.WORD, word)
        private fun isOperator(i: Int) = i < tokens.size && tokens[i].kind == Kind.WORD && tokens[i].text in operators
        private fun sortAt(i: Int) = if (!isWord(i, "SORT")) 0 else if (isWord(i + 1, "BY")) 2 else if ((isWord(i + 1, "ASCENDING") || isWord(i + 1, "DESCENDING")) && isWord(i + 2, "BY")) 3 else 0
        private fun ends(i: Int) = i >= tokens.size || tokens[i].kind == Kind.OPEN || tokens[i].kind == Kind.CLOSE || isWord(i, "AND") || isWord(i, "OR") || isWord(i, "NOT") || sortAt(i) > 0
        private fun words(from: Int, to: Int) = tokens.subList(from, to).joinToString(" ") { it.text }
        private fun namesField(from: Int, to: Int): Boolean {
            if (to <= from) return false
            if (to - from == 1 && (tokens[from].kind == Kind.FIELD || tokens[from].kind == Kind.QUOTED || isWord(from, "*"))) return true
            return tokens.subList(from, to).all { it.kind == Kind.WORD } && words(from, to).lowercase().let { TitleFields.isKnown(it) || it in tagNames }
        }

        private fun looks(): Boolean {
            var start = 0
            for (i in tokens.indices) {
                if (sortAt(i) > 0 && i + sortAt(i) < tokens.size) return true
                if (ends(i)) start = i + 1 else if (isOperator(i) && namesField(start, i)) return true
            }
            return false
        }

        fun all(): TrackQuery {
            val test: (Track, Long) -> Boolean = if (tokens.isEmpty() || sortAt(0) > 0) { _, _ -> true } else or()
            var sort: TitleFormat? = null
            var descending = false
            val skip = sortAt(at)
            if (skip > 0) {
                descending = isWord(at + 1, "DESCENDING")
                at += skip
                sort = pattern(at, tokens.size)
                at = tokens.size
            }
            if (at < tokens.size) throw PatternException(t("看不懂“${tokens[at].text}”", "“${tokens[at].text}” makes no sense here"))
            return TrackQuery(test, sort, descending, scene)
        }

        private fun or(): (Track, Long) -> Boolean {
            var left = and()
            while (isWord(at, "OR")) { at++; val a = left; val b = and(); left = { t, now -> a(t, now) || b(t, now) } }
            return left
        }

        private fun and(): (Track, Long) -> Boolean {
            var left = not()
            while (isWord(at, "AND")) { at++; val a = left; val b = not(); left = { t, now -> a(t, now) && b(t, now) } }
            return left
        }

        private fun not(): (Track, Long) -> Boolean {
            if (isWord(at, "NOT")) { at++; val inner = not(); return { t, now -> !inner(t, now) } }
            if (at < tokens.size && tokens[at].kind == Kind.OPEN) {
                at++
                val inner = or()
                if (at >= tokens.size || tokens[at].kind != Kind.CLOSE) throw PatternException(t("缺少“)”", "Missing “)”"))
                at++
                return inner
            }
            return term()
        }

        private fun term(): (Track, Long) -> Boolean {
            val from = at
            while (!ends(at) && !isOperator(at)) at++
            if (!isOperator(at) || at == from) {
                while (!ends(at)) at++
                if (at == from) throw PatternException(t("缺少条件", "A condition is missing"))
                val words = words(from, at)
                return if (words == "ALL") { _, _ -> true } else { t, _ -> anywhere(t, words) }
            }
            val to = at
            val op = tokens[at++].text
            val field = getter(from, to)
            val get = field.get
            if (op == "PRESENT") return { t, _ -> get(t) != null }
            if (op == "MISSING") return { t, _ -> get(t) == null }

            val start = at
            while (!ends(at)) at++
            if (start == at) throw PatternException(t("$op 后面缺少内容", "Something is missing after $op"))
            val value = words(start, at)
            when (op) {
                "HAS" -> return if (isWord(from, "*") && to - from == 1) { t, _ -> anywhere(t, value) } else { t, _ -> has(get(t), value) }
                "IS" -> return { t, _ -> get(t)?.let { v -> same(v, value) || v.split(" / ").any { same(it, value) } } ?: false }
                "GREATER", "LESS", "EQUAL" -> {
                    val than = number(value, true) ?: throw PatternException(t("“$value”不是数字", "“$value” is not a number"))
                    return { t, _ ->
                        val v = get(t)
                        val n = if (v != null) number(v, false) else if (field.zeroWhenMissing) 0.0 else null
                        n != null && if (op == "GREATER") n > than else if (op == "LESS") n < than else abs(n - than) < 1e-6
                    }
                }
            }
            val moment: (Track) -> Long? = { t -> if (field.time != null) TitleFields.timeOf(t, field.time) else get(t)?.let { span(it, zone)?.first } }
            if (op == "DURING" && isWord(start, "LAST")) return last(start + 1, moment)
            val (begin, end) = span(value, zone) ?: throw PatternException(t("“$value”不是日期，应当像 2024-05-31 这样写", "“$value” is not a date; write it like 2024-05-31"))
            return when (op) {
                "BEFORE" -> { t, _ -> moment(t)?.let { it < begin } ?: false }
                "AFTER" -> { t, _ -> moment(t)?.let { it >= end } ?: false }
                "SINCE" -> { t, _ -> moment(t)?.let { it >= begin } ?: false }
                else -> { t, _ -> moment(t)?.let { it in begin until end } ?: false }
            }
        }

        private fun last(from: Int, moment: (Track) -> Long?): (Track, Long) -> Boolean {
            val words = tokens.subList(from, at).map { it.text }
            val count = if (words.size == 2) number(words[0], true) else if (words.size == 1) 1.0 else null
            val unit = words.lastOrNull()?.let { units[it.trimEnd('S')] }
            if (count == null || unit == null) throw PatternException(t("LAST 后面应当像 2 WEEKS 这样写", "Write LAST like LAST 2 WEEKS"))
            val length = (count * unit).toLong()
            return { t, now -> moment(t)?.let { it >= now - length } ?: false }
        }

        /** A bare name asks for the stored tag, percent signs and quotes for what a pattern would show. */
        private fun getter(from: Int, to: Int): Getter {
            val name = words(from, to).trim().lowercase()
            if (tokens[from].kind == Kind.QUOTED && to - from == 1 && !TitleFields.isKnown(name)) {
                val pattern = pattern(from, to)
                // Text a function chose, as in $if(%x%,new,old), counts as there although it is not itself a field.
                val computes = '$' in words(from, to)
                return Getter({ t -> pattern.find(t, scene) ?: if (computes) pattern.apply(t, scene).takeIf { it != "" && it != "?" } else null }, null, false)
            }
            return Getter(if (tokens[from].kind == Kind.FIELD) { t -> TitleFields.find(t, name, scene) } else { t -> TitleFields.raw(t, name, scene.zone) },
                name.takeIf { TitleFields.isTime(it) }, name in setOf("play_count", "skip_count", "rating"))
        }

        private fun pattern(from: Int, to: Int): TitleFormat {
            if (from >= to) throw PatternException(t("缺少排序依据", "What to sort by is missing"))
            val text = words(from, to)
            if (tokens[from].kind == Kind.QUOTED) return TitleFormat.parse(if (TitleFormat.isPattern(text)) text else "%$text%")
            if (tokens.subList(from, to).all { it.kind == Kind.WORD }) return TitleFormat.parse("%$text%")
            return TitleFormat.parse(tokens.subList(from, to).joinToString(" ") { if (it.kind == Kind.FIELD) "%${it.text}%" else it.text })
        }
    }
}
