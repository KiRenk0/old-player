package com.oldplayer.core.library

import com.oldplayer.core.t
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

/** What a pattern may look at besides the song itself. [extra] holds fields only the caller knows, such as the place in a list; they win over the song's. With [names] the text becomes a path: slashes inside fields are not folders. */
class FormatScene(val zone: ZoneId? = null, val extra: Map<String, String> = emptyMap(), val names: Boolean = false) {
    companion object { val PLAIN = FormatScene() }
}

/** A pattern or a search that cannot be understood, with a message for the user. */
class PatternException(message: String) : Exception(message)

/**
 * Builds text from a song: `%field%`, `[shown only if a field inside exists]`, `$function(a,b)` and `'plain text'`. The same
 * language as TitleFormat.cs; shared/testdata/query.json keeps both honest. Characters are counted as code points.
 */
class TitleFormat private constructor(private val root: Node) {
    private class Value(val text: String, val found: Boolean)
    private class Run(val track: Track, val scene: FormatScene) {
        private var kept: HashMap<String, Value>? = null
        fun put(key: String, value: Value) { (kept ?: HashMap<String, Value>().also { kept = it })[key] = value }
        fun get(key: String): Value = kept?.get(key) ?: NOTHING
    }
    private fun interface Node { fun of(run: Run): Value }
    private class Function(val least: Int, val most: Int, val call: (Run, List<Node>) -> Value)

    fun apply(t: Track, scene: FormatScene = FormatScene.PLAIN) = root.of(Run(t, scene)).text

    /** Null when no field of the pattern was found. */
    fun find(t: Track, scene: FormatScene = FormatScene.PLAIN) = root.of(Run(t, scene)).let { if (it.found) it.text else null }

    // ---- reading -------------------------------------------------------------------------------

    private class Reader(text: String) {
        // Line breaks only lay the pattern out, and lines starting with // are remarks.
        private val s = text.replace("\r", "").split('\n').let { lines -> if (lines.size == 1 && !text.startsWith("//")) text else lines.filter { !it.startsWith("//") }.joinToString("") }
        private var at = 0

        fun all(): Node {
            val node = sequence("")
            if (at < s.length) throw PatternException(t("多余的“${s[at]}”", "Unexpected “${s[at]}”"))
            return node
        }

        /** Reads up to one of [ends]. Round brackets inside function arguments may be nested. */
        private fun sequence(ends: String): Node {
            val parts = ArrayList<Node>()
            val plain = StringBuilder()
            var depth = 0
            val inCall = ',' in ends
            fun close() {
                if (plain.isEmpty()) return
                val value = Value(plain.toString(), false)
                parts.add(Node { value })
                plain.clear()
            }
            while (at < s.length) {
                val c = s[at]
                if (depth == 0 && c in ends) break
                at++
                when (c) {
                    '\'' -> if (at < s.length && s[at] == '\'') { plain.append('\''); at++ } else plain.append(until('\''))
                    '%' -> {
                        close()
                        val name = until('%').trim().lowercase()
                        parts.add(Node { run -> TitleFields.find(run.track, name, run.scene)?.let { Value(inName(run, name, it), true) } ?: Value("?", false) })
                    }
                    '[' -> {
                        close()
                        val inner = sequence("]")
                        expect(']')
                        parts.add(Node { run -> inner.of(run).let { if (it.found) it else NOTHING } })
                    }
                    ']' -> throw PatternException(t("多余的“]”", "Unexpected “]”"))
                    '$' -> { close(); parts.add(call()) }
                    else -> {
                        if (inCall && c == '(') depth++
                        if (inCall && c == ')') depth--
                        plain.append(c)
                    }
                }
            }
            close()
            if (parts.size == 1) return parts[0]
            return Node { run ->
                val text = StringBuilder()
                var found = false
                for (p in parts) p.of(run).let { text.append(it.text); found = found or it.found }
                Value(text.toString(), found)
            }
        }

        private fun call(): Node {
            val from = at
            while (at < s.length && (s[at] in 'a'..'z' || s[at] in 'A'..'Z' || s[at] in '0'..'9' || s[at] == '_')) at++
            val name = s.substring(from, at).lowercase()
            val f = functions[name] ?: throw PatternException(t("没有名为 \$$name 的函数", "There is no function \$$name"))
            expect('(')
            val args = ArrayList<Node>()
            if (at < s.length && s[at] == ')') at++
            else while (true) {
                args.add(sequence(",)"))
                if (at >= s.length) throw PatternException(t("缺少“)”", "Missing “)”"))
                if (s[at++] == ')') break
            }
            if (args.size < f.least || args.size > f.most) throw PatternException(t("\$$name 的参数个数不对", "Wrong number of arguments for \$$name"))
            return Node { run -> f.call(run, args) }
        }

        private fun until(end: Char): String {
            val to = s.indexOf(end, at)
            if (to < 0) throw PatternException(t("缺少“$end”", "Missing “$end”"))
            return s.substring(at, to).also { at = to + 1 }
        }

        private fun expect(c: Char) {
            if (at >= s.length || s[at] != c) throw PatternException(t("缺少“$c”", "Missing “$c”"))
            at++
        }
    }

    companion object {
        /** Whether text uses this language at all, rather than the older {title} marks. */
        fun isPattern(text: String) = '%' in text || '$' in text

        fun parse(text: String): TitleFormat = TitleFormat(Reader(text).all())
        fun parseOrNull(text: String): TitleFormat? = try { parse(text) } catch (_: PatternException) { null }

        // ---- functions -------------------------------------------------------------------------

        private const val MANY = 64
        private const val LONGEST_TEXT = 10_000
        private val NOTHING = Value("", false)
        private val functions: Map<String, Function> = build()

        private fun build(): Map<String, Function> {
            val all = HashMap<String, Function>()
            fun add(name: String, least: Int, most: Int, f: (Run, List<Node>) -> Value) { all[name] = Function(least, most, f) }
            // Text in, text out; whether a field was found follows the first argument.
            fun text(name: String, least: Int, most: Int, f: (List<String>) -> String) = add(name, least, most) { run, a ->
                val values = a.map { it.of(run) }
                Value(f(values.map { it.text }), values.isNotEmpty() && values[0].found)
            }
            fun number(name: String, f: (Long, Long) -> Long) = add(name, 2, MANY) { run, a ->
                val values = a.map { it.of(run) }
                Value(values.drop(1).fold(int(values[0].text)) { x, v -> f(x, int(v.text)) }.toString(), values.any { it.found })
            }
            fun test(name: String, least: Int, most: Int, f: (List<Value>) -> Boolean) = add(name, least, most) { run, a -> Value("", f(a.map { it.of(run) })) }
            fun List<Node>.orNothing(i: Int, run: Run) = getOrNull(i)?.of(run) ?: NOTHING

            // choosing
            add("if", 2, 3) { run, a -> if (a[0].of(run).found) a[1].of(run) else a.orNothing(2, run) }
            add("if2", 2, 2) { run, a -> a[0].of(run).let { if (it.found) it else a[1].of(run) } }
            add("if3", 1, MANY) { run, a -> a.dropLast(1).firstNotNullOfOrNull { n -> n.of(run).takeIf { it.found } } ?: a.last().of(run) }
            add("ifequal", 3, 4) { run, a -> if (int(a[0].of(run).text) == int(a[1].of(run).text)) a[2].of(run) else a.orNothing(3, run) }
            add("ifgreater", 3, 4) { run, a -> if (int(a[0].of(run).text) > int(a[1].of(run).text)) a[2].of(run) else a.orNothing(3, run) }
            add("iflonger", 3, 4) { run, a -> if (length(a[0].of(run).text) > int(a[1].of(run).text)) a[2].of(run) else a.orNothing(3, run) }
            add("select", 2, MANY) { run, a -> int(a[0].of(run).text).let { if (it >= 1 && it < a.size) a[it.toInt()].of(run) else NOTHING } }
            test("and", 1, MANY) { v -> v.all { it.found } }
            test("or", 1, MANY) { v -> v.any { it.found } }
            test("not", 1, 1) { v -> !v[0].found }
            test("xor", 2, MANY) { v -> v.count { it.found } % 2 == 1 }
            test("greater", 2, 2) { v -> int(v[0].text) > int(v[1].text) }
            test("strcmp", 2, 2) { v -> v[0].text == v[1].text }
            test("stricmp", 2, 2) { v -> v[0].text.lowercase() == v[1].text.lowercase() }
            test("longer", 2, 2) { v -> length(v[0].text) > length(v[1].text) }

            // arithmetic, whole numbers only
            number("add") { x, y -> x + y }
            number("sub") { x, y -> x - y }
            number("mul") { x, y -> x * y }
            number("div") { x, y -> if (y == 0L) 0 else x / y }
            number("mod") { x, y -> if (y == 0L) 0 else x % y }
            number("max") { x, y -> maxOf(x, y) }
            number("min") { x, y -> minOf(x, y) }
            text("muldiv", 3, 3) { a -> int(a[2]).let { if (it == 0L) 0 else int(a[0]) * int(a[1]) / it }.toString() }

            // text
            text("len", 1, 1) { a -> length(a[0]).toString() }
            text("upper", 1, 1) { a -> a[0].uppercase() }
            text("lower", 1, 1) { a -> a[0].lowercase() }
            text("caps", 1, 1) { a -> caps(a[0], true) }
            text("caps2", 1, 1) { a -> caps(a[0], false) }
            text("trim", 1, 1) { a -> a[0].trim(' ') }
            text("left", 2, 2) { a -> cut(a[0], 0, int(a[1])) }
            text("cut", 2, 2) { a -> cut(a[0], 0, int(a[1])) }
            text("right", 2, 2) { a -> length(a[0]).toLong().let { n -> cut(a[0], n - int(a[1]).coerceIn(0, n), n) } }
            text("substr", 3, 3) { a -> cut(a[0], int(a[1]) - 1, int(a[2]) - maxOf(0, int(a[1]) - 1)) }
            text("pad", 2, 3) { a -> a[0] + fill(a[0], int(a[1]), a.getOrNull(2)) }
            text("pad_right", 2, 3) { a -> fill(a[0], int(a[1]), a.getOrNull(2)) + a[0] }
            text("padcut", 2, 3) { a -> cut(a[0], 0, int(a[1])).let { it + fill(it, int(a[1]), a.getOrNull(2)) } }
            text("num", 2, 2) { a ->
                val n = int(a[0])
                val width = int(a[1]).coerceIn(0, 100).toInt()
                if (n < 0) "-" + (-n).toString().padStart(maxOf(0, width - 1), '0') else n.toString().padStart(width, '0')
            }
            text("replace", 3, MANY) { a ->
                var s = a[0]
                for (i in 1 until a.size - 1 step 2) if (a[i].isNotEmpty()) s = s.replace(a[i], a[i + 1]).take(LONGEST_TEXT)
                s
            }
            text("repeat", 2, 2) { a -> if (a[0].isEmpty()) "" else a[0].repeat(int(a[1]).coerceIn(0, (LONGEST_TEXT / a[0].length).toLong()).toInt()) }
            text("insert", 3, 3) { a ->
                val n = length(a[0]).toLong()
                val at = int(a[2]).coerceIn(0, n)
                cut(a[0], 0, at) + a[1] + cut(a[0], at, n)
            }
            text("abbr", 1, 2) { a ->
                if (a.size > 1 && length(a[0]) <= int(a[1])) a[0]
                else a[0].split(' ', '(', ')', '[', ']', '/', ',', '-').filter { it.isNotEmpty() }.joinToString("") { w -> if (w.all { it in '0'..'9' }) w else cut(w, 0, 1) }
            }
            text("longest", 1, MANY) { a -> a.reduce { x, y -> if (length(y) > length(x)) y else x } }
            text("shortest", 1, MANY) { a -> a.reduce { x, y -> if (length(y) < length(x)) y else x } }
            text("stripprefix", 1, MANY) { a -> prefix(a)?.let { a[0].substring(it.length + 1) } ?: a[0] }
            text("swapprefix", 1, MANY) { a -> prefix(a)?.let { "${a[0].substring(it.length + 1)}, ${a[0].substring(0, it.length)}" } ?: a[0] }
            text("roman", 1, 1) { a -> roman(int(a[0])) }
            add("char", 1, 1) { run, a -> int(a[0].of(run).text).let { Value(if (it > 0 && it <= 0x10FFFF && it !in 0xD800..0xDFFF) String(Character.toChars(it.toInt())) else "", false) } }
            add("tab", 0, 1) { run, a -> Value("\t".repeat(if (a.isEmpty()) 1 else int(a[0].of(run).text).coerceIn(0, 100).toInt()), false) }
            add("crlf", 0, 0) { _, _ -> Value("\n", false) }
            fun place(name: String, find: (String, String) -> Int) = add(name, 2, 2) { run, a ->
                val s = a[0].of(run).text
                val i = a[1].of(run).text.let { if (it.isEmpty()) -1 else find(s, it) }
                Value((if (i < 0) 0 else s.codePointCount(0, i) + 1).toString(), i >= 0)
            }
            place("strstr") { s, x -> s.indexOf(x) }
            place("strchr") { s, x -> s.indexOf(cut(x, 0, 1)) }
            place("strrchr") { s, x -> s.lastIndexOf(cut(x, 0, 1)) }

            // paths and dates
            text("filename", 1, 1) { a -> TitleFields.bare(TitleFields.nameOf(a[0])) }
            text("ext", 1, 1) { a -> TitleFields.nameOf(a[0]).substringAfterLast('.', "") }
            text("directory", 1, 2) { a ->
                val parts = a[0].split('/', '\\')
                val up = if (a.size > 1) int(a[1]) else 1
                if (up >= 1 && up < parts.size) parts[parts.size - 1 - up.toInt()] else ""
            }
            text("directory_path", 1, 1) { a -> a[0].lastIndexOfAny(charArrayOf('/', '\\')).let { if (it > 0) a[0].substring(0, it) else "" } }
            text("year", 1, 1) { a -> datePart(a[0], 0, 4) }
            text("month", 1, 1) { a -> datePart(a[0], 5, 2) }
            text("day_of_month", 1, 1) { a -> datePart(a[0], 8, 2) }
            text("date", 1, 1) { a -> a[0].take(10) }
            text("time", 1, 1) { a -> a[0].drop(11) }

            // several values in one tag, and variables
            add("meta", 1, 2) { run, a ->
                val parts = parts(run, a[0])
                if (a.size == 1) { if (parts.isEmpty()) Value("?", false) else Value(parts.joinToString(", "), true) }
                else int(a[1].of(run).text).let { i -> if (i >= 0 && i < parts.size) Value(parts[i.toInt()], true) else Value("?", false) }
            }
            add("meta_num", 1, 1) { run, a -> TitleFields.values(run.track, a[0].of(run).text).size.let { Value(it.toString(), it > 0) } }
            add("meta_sep", 2, 3) { run, a ->
                val parts = parts(run, a[0])
                val between = a[1].of(run).text
                when {
                    parts.isEmpty() -> Value("?", false)
                    a.size < 3 || parts.size < 2 -> Value(parts.joinToString(between), true)
                    else -> Value(parts.dropLast(1).joinToString(between) + a[2].of(run).text + parts.last(), true)
                }
            }
            add("meta_test", 1, MANY) { run, a -> Value("", a.all { TitleFields.values(run.track, it.of(run).text).isNotEmpty() }) }
            add("info", 1, 1) { run, a -> val name = a[0].of(run).text.trim().lowercase(); TitleFields.find(run.track, name, run.scene)?.let { Value(inName(run, name, it), true) } ?: Value("?", false) }
            add("put", 2, 2) { run, a -> val name = a[0].of(run).text; a[1].of(run).also { run.put(name, it) } }
            add("puts", 2, 2) { run, a -> val name = a[0].of(run).text; a[1].of(run).let { run.put(name, it); Value("", it.found) } }
            add("get", 1, 1) { run, a -> run.get(a[0].of(run).text) }
            return all
        }

        /** "AC/DC" is no folder in a folder, and several artists are listed the way people write them. */
        private fun inName(run: Run, name: String, value: String) =
            if (run.scene.names && name != "path" && name != "__path") value.replace(" / ", ", ").replace('/', '_').replace('\\', '_') else value
        private fun parts(run: Run, name: Node) = TitleFields.values(run.track, name.of(run).text).map { inName(run, "", it) }

        private fun length(s: String) = s.codePointCount(0, s.length)

        /** The whole number text starts with, or 0. */
        internal fun int(text: String): Long {
            val s = text.trimStart(' ')
            var i = if (s.startsWith('-') || s.startsWith('+')) 1 else 0
            val to = i + 15
            var n = 0L
            while (i < s.length && i < to && s[i] in '0'..'9') n = n * 10 + (s[i++] - '0')
            return if (s.startsWith('-')) -n else n
        }

        private fun cut(s: String, from: Long, count: Long): String {
            val n = length(s).toLong()
            val a = from.coerceIn(0, n)
            val b = (a + count.coerceIn(0, n)).coerceIn(a, n)
            return s.substring(s.offsetByCodePoints(0, a.toInt()), s.offsetByCodePoints(0, b.toInt()))
        }

        private fun fill(s: String, width: Long, with: String?) = (if (with.isNullOrEmpty()) " " else cut(with, 0, 1)).repeat((width - length(s)).coerceIn(0, 1000).toInt())

        internal fun caps(s: String, lowerRest: Boolean): String {
            val text = StringBuilder()
            var inWord = false
            for (c in s.codePoints().toArray()) {
                val one = String(Character.toChars(c))
                text.append(if (!inWord) one.uppercase() else if (lowerRest) one.lowercase() else one)
                inWord = !(c < 128 && c.toChar() in " /\\()[]{}-_.,;:!?\"&+")
            }
            return text.toString()
        }

        private fun prefix(a: List<String>) = (if (a.size > 1) a.drop(1) else listOf("A", "The")).firstOrNull { a[0].length > it.length + 1 && a[0][it.length] == ' ' && a[0].startsWith(it, true) }

        private fun datePart(s: String, from: Int, count: Int) = s.drop(from).take(count).let { p -> if (p.length == count && p.all { it in '0'..'9' }) p else "" }

        private fun roman(n: Long): String {
            if (n < 1 || n > 3999) return n.toString()
            val text = StringBuilder()
            var left = n
            for ((value, mark) in listOf(1000 to "M", 900 to "CM", 500 to "D", 400 to "CD", 100 to "C", 90 to "XC", 50 to "L", 40 to "XL", 10 to "X", 9 to "IX", 5 to "V", 4 to "IV", 1 to "I"))
                while (left >= value) { text.append(mark); left -= value }
            return text.toString()
        }
    }
}

/** The names a song's facts go by in patterns and searches. */
object TitleFields {
    class Info(val name: String, val zh: String, val en: String) { val label get() = t(zh, en) }

    /** Offered in menus, in this order. */
    val known = listOf(
        Info("title", "标题", "Title"), Info("artist", "艺术家", "Artist"), Info("album", "专辑", "Album"), Info("album artist", "专辑艺术家", "Album artist"),
        Info("genre", "流派", "Genre"), Info("composer", "作曲", "Composer"), Info("date", "日期", "Date"), Info("tracknumber", "音轨号", "Track number"),
        Info("discnumber", "碟号", "Disc number"), Info("length", "时长", "Length"), Info("length_seconds", "时长（秒）", "Length in seconds"),
        Info("codec", "格式", "Format"), Info("samplerate", "采样率", "Sample rate"), Info("bitspersample", "位深", "Bit depth"), Info("channels", "声道", "Channels"),
        Info("bitrate", "码率", "Bit rate"), Info("rating", "星级", "Rating"), Info("play_count", "播放次数", "Plays"), Info("skip_count", "跳过次数", "Skips"),
        Info("added", "添加时间", "Date added"), Info("first_played", "首次播放", "First played"), Info("last_played", "上次播放", "Last played"),
        Info("last_modified", "修改时间", "Date modified"), Info("filename", "文件名", "File name"), Info("filename_ext", "带扩展名的文件名", "File name with extension"),
        Info("directoryname", "文件夹名", "Folder name"), Info("path", "路径", "Path"), Info("filesize", "文件大小（字节）", "File size in bytes"), Info("filesize_natural", "文件大小", "File size"),
        Info("replaygain_track_gain", "单曲增益", "Track gain"), Info("replaygain_album_gain", "专辑增益", "Album gain"),
    )
    private val all = known.map { it.name }.toSet() + setOf("albumartist", "track artist", "year", "track number", "disc number", "length_ms", "bitdepth", "replaygain_track_peak", "replaygain_album_peak")
    fun isKnown(name: String) = name in all

    /** Null when the song has no such thing. [name] is in lower case. */
    fun find(t: Track, name: String, scene: FormatScene = FormatScene.PLAIN): String? {
        val n = name.removePrefix("__")
        scene.extra[n]?.let { return it }
        return when (n) {
            // What a listener would call them, even when the tag itself is empty.
            "title" -> t.title.ifEmpty { some(bare(nameOf(Track.plain(t.uri)))) }
            "artist" -> some(t.artist) ?: some(t.albumArtist)
            "album artist", "albumartist" -> some(t.albumArtist) ?: some(t.artist)
            "track artist" -> if (t.artist.isNotEmpty() && t.albumArtist.isNotEmpty() && t.artist != t.albumArtist) t.artist else null
            else -> raw(t, n, scene.zone)
        }
    }

    /** Exactly what is stored, for searches that ask whether a tag is there. */
    fun raw(t: Track, name: String, zone: ZoneId? = null): String? = when (name) {
        "title" -> some(t.title)
        "artist" -> some(t.artist)
        "album" -> some(t.album)
        "album artist", "albumartist" -> some(t.albumArtist)
        "genre" -> some(t.genre)
        "composer" -> some(t.composer)
        "date" -> t.tags["DATE"] ?: count(t.year)
        "year" -> count(t.year)
        "tracknumber" -> if (t.trackNo > 0) t.trackNo.toString().padStart(2, '0') else null
        "track number" -> count(t.trackNo)
        "discnumber", "disc number" -> count(t.discNo)
        "length" -> if (t.durationMs > 0) t.durationText else null
        "length_seconds" -> if (t.durationMs > 0) "${t.durationMs / 1000}" else null
        "length_ms" -> count(t.durationMs)
        "codec" -> some(t.codec)
        "samplerate" -> count(t.sampleRate)
        "bitspersample", "bitdepth" -> count(t.bitDepth)
        "channels" -> when { t.channels <= 0 -> null; t.channels == 1 -> "mono"; t.channels == 2 -> "stereo"; else -> "${t.channels}ch" }
        "bitrate" -> count(t.bitRate)
        "rating" -> count(t.rating)
        "play_count" -> count(t.playCount)
        "skip_count" -> count(t.skipCount)
        "added", "first_played", "last_played", "last_modified" -> timeOf(t, name)?.let { moment(it, zone) }
        "filename" -> some(bare(nameOf(Track.plain(t.uri))))
        "filename_ext" -> some(nameOf(Track.plain(t.uri)))
        "directoryname" -> Track.plain(t.uri).split('/', '\\').let { if (it.size > 1) some(it[it.size - 2]) else null }
        "path" -> some(Track.plain(t.uri))
        "filesize" -> count(t.size)
        "filesize_natural" -> if (t.size > 0) natural(t.size) else null
        "replaygain_track_gain" -> gain(t.trackGain)
        "replaygain_album_gain" -> gain(t.albumGain)
        "replaygain_track_peak" -> peak(t.trackPeak)
        "replaygain_album_peak" -> peak(t.albumPeak)
        else -> t.tags[name]
    }

    /** Unix milliseconds for the fields that are moments, null for the rest and when it never happened. */
    fun timeOf(t: Track, name: String): Long? = when (name) {
        "added" -> t.addedAt.takeIf { it > 0 }
        "first_played" -> t.firstPlayedAt
        "last_played" -> t.lastPlayedAt
        "last_modified" -> t.modifiedAt.takeIf { it > 0 }
        else -> null
    }
    fun isTime(name: String) = name in setOf("added", "first_played", "last_played", "last_modified")

    internal fun values(t: Track, name: String) = raw(t, name.trim().lowercase())?.split(" / ")?.filter { it.isNotEmpty() } ?: emptyList()
    internal fun nameOf(path: String) = path.substring(path.lastIndexOfAny(charArrayOf('/', '\\')) + 1)
    internal fun bare(name: String) = name.lastIndexOf('.').let { if (it > 0) name.substring(0, it) else name }

    private fun some(s: String) = s.ifEmpty { null }
    private fun count(n: Number) = if (n.toLong() > 0) n.toString() else null
    private fun gain(v: Double?) = v?.let { "%+.2f".format(Locale.ROOT, it).let { s -> if (s == "-0.00") "+0.00" else s } + " dB" }
    private fun peak(v: Double?) = v?.let { "%.6f".format(Locale.ROOT, it) }
    private val moments = DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm:ss", Locale.ROOT)
    private fun moment(ms: Long, zone: ZoneId?): String = moments.format(Instant.ofEpochMilli(ms).atZone(zone ?: ZoneId.systemDefault()))
    private fun natural(bytes: Long) = when {
        bytes < 1024 -> "$bytes B"
        bytes < 1 shl 20 -> "%.1f KB".format(Locale.ROOT, bytes / 1024.0)
        bytes < 1 shl 30 -> "%.1f MB".format(Locale.ROOT, bytes / 1048576.0)
        else -> "%.1f GB".format(Locale.ROOT, bytes / 1073741824.0)
    }
}
