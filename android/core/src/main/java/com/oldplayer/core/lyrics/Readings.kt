package com.oldplayer.core.lyrics

import com.oldplayer.core.ErrorLog
import java.io.ByteArrayInputStream
import java.io.IOException
import java.io.InputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.text.Normalizer
import kotlin.math.max
import kotlin.math.min

/** How a part of a line is read: the characters from [start] on, and their sound in Latin letters. */
data class ReadingPiece(val start: Int, val length: Int, val text: String)

/**
 * Makes the line that tells how lyrics are read, on this device and while they load: romaji for Japanese, pinyin for Chinese,
 * romanised Korean, and Latin letters for Cyrillic and Greek. A port of windows/OldPlayer.Core/Lyrics/Readings.cs; the two must
 * agree with shared/testdata/readings.json. The words come out of shared/readings/readings.dat.
 */
object Readings {
    /** Opens readings.dat. */
    @Volatile var open: () -> InputStream = { ByteArrayInputStream(ByteArray(0)) }

    private val data: Words? by lazy {
        try { Words(open().use { it.readBytes() }) } catch (e: Exception) {
            if (e !is IOException && e !is IllegalArgumentException && e !is java.nio.BufferUnderflowException) throw e
            ErrorLog.write("readings", e.message ?: "$e", e)
            null
        }
    }

    // How words are joined, see make-readings.py.
    private const val HOST = 1
    private const val AFTER_HOST = 2
    private const val ALWAYS = 4
    private const val PREFIX = 8

    // ---- the whole song ------------------------------------------------------------------------

    /**
     * Gives every line that needs one its reading. A reading that came with the lyrics, in TTML or as a second line in Latin
     * letters, is used instead of a made one. [chinese]: Chinese lines get pinyin too.
     */
    fun add(document: LyricDocument, chinese: Boolean): LyricDocument {
        var kana = 0
        var east = 0
        for (l in document.lines) {
            val some = l.text.any(::isKana)
            if (some) kana++
            if (some || l.text.any(::isHan)) east++
        }
        val japanese = kana > 0 && kana >= east * 0.3
        return document.copy(lines = document.lines.map { line(it, japanese, chinese) })
    }

    private fun line(line: LyricLine, songJapanese: Boolean, chinese: Boolean): LyricLine {
        var japanese = songJapanese || line.text.count(::isKana) > 1
        val background = line.background?.let { line(it, japanese, chinese) }
        var pieces = of(line.text, japanese)
        // Characters nobody writes in Japanese: a Chinese line among Japanese ones.
        if (japanese && line.text.none(::isKana) && pieces.any { it.text.any(::isHan) }) {
            japanese = false
            pieces = of(line.text, false)
        }
        // A script that is not known here can still come with its reading.
        if (pieces.isEmpty()) return line.copy(background = background, reading = line.roman?.let { LyricLine(line.startMs, line.endMs, it, emptyList(), null, line.right) })

        // A line of romaji under the original is common in downloaded lyrics; the parser cannot tell it from a translation.
        var given = line.roman
        var translation = line.translation
        if (given == null && translation != null) {
            val parts = translation.split('\n')
            val made = letters(pieces.joinToString("") { it.text })
            val found = parts.indexOfFirst { p -> p.none { isHan(it) || isKana(it) || isHangul(it) } && alike(made, letters(p)) >= 0.55 }
            if (found >= 0) {
                given = parts[found].trim()
                translation = parts.filterIndexed { i, _ -> i != found }.joinToString("\n").ifEmpty { null }
            }
        }
        val pinyin = !japanese && line.text.none(::isKana) && line.text.any(::isHan) && line.text.none(::isHangul)
        if (given == null && pinyin && !chinese) return line.copy(background = background, translation = translation, reading = null)
        if (given != null) pieces = spread(given, pieces)
        return line.copy(background = background, translation = translation, roman = given, reading = timed(line, pieces))
    }

    /** The reading as a line of its own, whose words light up together with the characters they stand for. */
    private fun timed(line: LyricLine, pieces: List<ReadingPiece>): LyricLine {
        val tokens = line.karaokeWords()
        fun at(place: Int): Int {
            var last = line.startMs
            for (t in tokens) {
                if (place <= t.charStart) return max(last, t.startMs)
                if (place < t.charStart + t.charLength) return t.startMs + Math.rint((t.endMs - t.startMs) * (place - t.charStart) / t.charLength.toDouble()).toInt()
                last = t.endMs
            }
            return last
        }
        val words = pieces.mapIndexed { i, p -> LyricWord(at(p.start), max(at(p.start), at(p.start + p.length)), if (i < pieces.lastIndex) p.text + " " else p.text) }
        return LyricLine(words.first().startMs, words.last().endMs, pieces.joinToString(" ") { it.text }, words, null, line.right)
    }

    /** Lays a given reading over the made one, by how many letters have gone by. */
    private fun spread(given: String, made: List<ReadingPiece>): List<ReadingPiece> {
        val words = given.split(' ').filter { it.isNotEmpty() }
        val all = words.sumOf { it.length }.toDouble()
        val total = made.sumOf { it.text.length }.toDouble()
        fun place(share: Double): Int {
            var letters = share * total
            for (p in made) {
                if (letters <= p.text.length) return p.start + Math.rint(p.length * letters / p.text.length).toInt()
                letters -= p.text.length
            }
            return made.last().start + made.last().length
        }
        var gone = 0.0
        return words.map { w ->
            val from = place(gone / all)
            gone += w.length
            ReadingPiece(from, max(0, place(gone / all) - from), w)
        }
    }

    private fun letters(s: String) = Normalizer.normalize(s, Normalizer.Form.NFD).filter { it in 'a'..'z' || it in 'A'..'Z' }.lowercase()

    /** The share of letter pairs two texts have in common. */
    private fun alike(a: String, b: String): Double {
        if (a.length < 2 || b.length < 2) return if (a == b && a.isNotEmpty()) 1.0 else 0.0
        val pairs = HashMap<String, Int>()
        for (i in 1 until a.length) pairs.merge(a.substring(i - 1, i + 1), 1, Int::plus)
        var same = 0
        for (i in 1 until b.length) {
            val pair = b.substring(i - 1, i + 1)
            val n = pairs[pair] ?: 0
            if (n > 0) { same++; pairs[pair] = n - 1 }
        }
        return 2.0 * same / (a.length + b.length - 2)
    }

    // ---- one line ------------------------------------------------------------------------------

    private fun isKana(c: Char) = c in 'ぁ'..'ゖ' || c in 'ァ'..'ヺ'
    internal fun isHan(c: Char) = c in '\u4E00'..'\u9FFF' || c in '\u3400'..'\u4DBF' || c == '々' || c == '〆'
    private fun isHangul(c: Char) = c in '\uAC00'..'\uD7A3'
    private fun isCyrillic(c: Char) = c in '\u0400'..'\u045F' || c == 'ґ' || c == 'Ґ'
    private fun isGreek(c: Char) = c in '\u0386'..'\u03CE'
    private fun isWord(c: Char) = c < '\u0250' && c.isLetterOrDigit() || c == '\'' || c == '’' || c == '-'
    private fun isBar(c: Char) = c == 'ー'

    /** How a line is read, piece by piece; nothing when it is in Latin letters anyway. */
    fun of(line: String, japanese: Boolean): List<ReadingPiece> {
        if (line.none { isKana(it) || isHan(it) || isHangul(it) || isCyrillic(it) || isGreek(it) }) return emptyList()
        val pieces = ArrayList<ReadingPiece>()
        var i = 0
        while (i < line.length) {
            val c = line[i]
            val from = i
            fun run(of: (Char) -> Boolean) { while (i < line.length && of(line[i])) i++ }
            when {
                isKana(c) || japanese && isHan(c) -> {
                    run { isKana(it) || isBar(it) || japanese && isHan(it) }
                    japanese(line, from, i, pieces)
                }
                isHan(c) -> { run(::isHan); chinese(line, from, i, pieces) }
                isHangul(c) -> { run(::isHangul); pieces.add(ReadingPiece(from, i - from, korean(line.substring(from, i)))) }
                isCyrillic(c) -> { run(::isCyrillic); pieces.add(ReadingPiece(from, i - from, table(line.substring(from, i), CYRILLIC))) }
                isGreek(c) -> { run(::isGreek); pieces.add(ReadingPiece(from, i - from, table(line.substring(from, i), GREEK))) }
                isWord(c) -> { run(::isWord); pieces.add(ReadingPiece(from, i - from, line.substring(from, i))) }
                else -> {
                    i++
                    val sign = when (c) { '、', '，', ',' -> ","; '。', '．', '.' -> "."; '！', '!' -> "!"; '？', '?' -> "?"; '；', ';' -> ";"; '：', ':' -> ":"; '…' -> "…"; else -> "" }
                    val last = pieces.lastOrNull()
                    if (sign.isNotEmpty() && last != null && !last.text.endsWith(sign)) pieces[pieces.lastIndex] = last.copy(text = last.text + sign)
                }
            }
        }
        return pieces
    }

    // ---- Japanese ------------------------------------------------------------------------------

    private class Node(val cost: Int, val context: Int, val from: Int, val before: Node?, val kana: String, val flags: Int)

    private const val SIGN_CONTEXT = 2
    private const val NOUN_CONTEXT = 1277
    private const val LOAN_COST = 9461
    private const val KANJI_COST = 11426
    private const val ODD_COST = 13069
    private const val NAN_BEFORE = "でてのだなと年回度人時枚個千万本曲番"

    private fun japanese(line: String, from: Int, to: Int, pieces: ArrayList<ReadingPiece>) {
        val d = data
        if (d == null) { pieces.add(ReadingPiece(from, to - from, romaji(katakana(line.substring(from, to))))); return }
        val n = to - from
        val ends = arrayOfNulls<ArrayList<Node>>(n + 1)
        ends[0] = arrayListOf(Node(0, 0, 0, null, "", 0))
        fun put(at: Int, length: Int, context: Int, cost: Int, kana: String, flags: Int) {
            var best: Node? = null
            var least = Int.MAX_VALUE
            for (p in ends[at]!!) {
                val total = p.cost + d.link(p.context, context)
                if (total < least) { least = total; best = p }
            }
            (ends[at + length] ?: ArrayList<Node>().also { ends[at + length] = it }).add(Node(least + cost, context, at, best, kana, flags))
        }
        fun loan(c: Char) = c in 'ァ'..'ー'
        for (i in 0 until n) {
            if (ends[i] == null) continue
            var found = false
            for (length in 1..min(d.longest, n - i)) {
                val word = d.find(line, from + i, length)
                if (word < 0) continue
                found = true
                for (e in d.first[word] until d.first[word + 1]) put(i, length, d.context[e].toInt() and 0xFFFF, d.cost[e].toInt(), d.kana(e).ifEmpty { katakana(line.substring(from + i, from + i + length)) }, d.flags[e].toInt())
            }
            val c = line[from + i]
            if (loan(c)) {
                var length = 1
                while (i + length < n && loan(line[from + i + length])) length++
                put(i, length, NOUN_CONTEXT, LOAN_COST, line.substring(from + i, from + i + length), 0)
            } else if (isHan(c)) put(i, 1, NOUN_CONTEXT, KANJI_COST, if (c == '々' && i > 0) "" else c.toString(), 0)
            else if (!found) put(i, 1, SIGN_CONTEXT, ODD_COST, katakana(c.toString()), 0)
        }

        class Link(val from: Int, val to: Int, val kana: String, val flags: Int)
        val chain = ArrayList<Link>()
        var last: Node? = null
        for (p in ends[n]!!) if (last == null || p.cost + d.link(p.context, 0) < last.cost + d.link(last.context, 0)) last = p
        var end = n
        while (last?.before != null) { chain.add(Link(from + last.from, from + end, last.kana, last.flags)); end = last.from; last = last.before }
        chain.reverse()

        var start = 0
        var before = 0
        val sound = StringBuilder()
        fun close(at: Int) {
            if (sound.isNotEmpty()) pieces.add(ReadingPiece(start, at - start, romaji(sound.toString())))
            sound.setLength(0)
        }
        chain.forEachIndexed { i, l ->
            // なに is なん before these, whatever the dictionary thinks.
            val kana = if (l.kana == "ナニ" && l.to < line.length && i + 1 < chain.size && line[l.to] in NAN_BEFORE) "ナン" else l.kana
            if (sound.isEmpty() || before and PREFIX == 0 && l.flags and ALWAYS == 0 && (l.flags and AFTER_HOST == 0 || before and HOST == 0)) {
                close(l.from)
                start = l.from
            }
            sound.append(kana)
            before = l.flags
        }
        close(to)
    }

    private fun katakana(s: String) = buildString(s.length) { for (c in s) append(if (c in 'ぁ'..'ゖ') c + 0x60 else c) }

    // From ァ (30A1) to ヺ (30FA).
    private val SOUNDS = ("a a i i u u e e o o ka ga ki gi ku gu ke ge ko go sa za shi ji su zu se ze so zo ta da chi ji - tsu zu te de to do na ni nu ne no ha ba pa hi bi pi fu bu pu he be pe ho bo po " +
        "ma mi mu me mo ya ya yu yu yo yo ra ri ru re ro wa wa i e o n vu ka ke va vi ve vo").split(' ')

    /** Hepburn, long vowels as they are written in kana. */
    private fun romaji(kana: String): String {
        val b = StringBuilder()
        var twice = false
        var i = 0
        while (i < kana.length) {
            val c = kana[i]
            if (c == 'ッ') { twice = true; i++; continue }
            if (c == 'ー') {
                val v = if (b.isEmpty()) -1 else "aiueo".indexOf(b.last())
                if (v >= 0) b.setCharAt(b.length - 1, "āīūēō"[v])
                i++
                continue
            }
            if (c !in 'ァ'..'ヺ') { b.append(c); i++; continue }
            val at = i
            var s = SOUNDS[c - 'ァ']
            val next = kana.getOrElse(i + 1) { '\u0000' }
            if (next in "ャュョ" && s.length > 1 && s.last() == 'i') {
                val v = when (next) { 'ャ' -> "a"; 'ュ' -> "u"; else -> "o" }
                s = s.dropLast(1) + (if (s == "shi" || s == "chi" || s == "ji") "" else "y") + v
                i++
            } else if (next in "ァィゥェォュ") loan(c, next)?.let { s = it; i++ }
            if (twice && s[0] in 'a'..'z' && s[0] !in "aiueon") b.append(if (s.startsWith("ch")) 't' else s[0])
            twice = false
            if (b.isNotEmpty() && b.last() == 'n' && at > 0 && kana[at - 1] == 'ン' && s[0] in "aiueoy") b.append('\'')
            b.append(s)
            i++
        }
        return b.toString()
    }

    private fun loan(c: Char, small: Char): String? {
        val v = when (small) { 'ァ' -> "a"; 'ィ' -> "i"; 'ゥ' -> "u"; 'ェ' -> "e"; 'ォ' -> "o"; else -> "yu" }
        return when {
            c == 'フ' -> "f$v"
            c == 'ヴ' -> "v$v"
            c == 'ツ' && v != "yu" -> "ts$v"
            c in "シチジ" && v == "e" -> (if (c == 'シ') "sh" else if (c == 'チ') "ch" else "j") + v
            c in "テデ" && (v == "i" || v == "yu") -> (if (c == 'テ') "t" else "d") + v
            c in "トド" && v == "u" -> (if (c == 'ト') "t" else "d") + v
            c == 'ウ' && v in setOf("i", "e", "o") -> "w$v"
            else -> null
        }
    }

    // ---- Chinese -------------------------------------------------------------------------------

    private fun chinese(line: String, from: Int, to: Int, pieces: ArrayList<ReadingPiece>) {
        val d = data ?: return
        val n = to - from
        val plain = String(CharArray(n) { d.simple(line[from + it]) })
        // As few words as possible, and rather one long word than two of middling length.
        val cost = IntArray(n + 1) { if (it == 0) 0 else Int.MAX_VALUE }
        val back = IntArray(n + 1)
        val word = IntArray(n + 1)
        for (i in 0 until n) for (length in 1..min(8, n - i)) {
            val found = if (length == 1) -1 else d.phrase(plain, i, length)
            if (length > 1 && found < 0) continue
            val total = cost[i] + 1000 - length * length
            if (total < cost[i + length]) { cost[i + length] = total; back[i + length] = i; word[i + length] = found }
        }
        fun near(place: Int) = if (place in from until to) plain[place - from] else line.getOrElse(place) { '\u0000' }
        fun single(i: Int): Int {
            if (plain[i] == '地' && i > 1 && plain[i - 1] == plain[i - 2]) return d.light
            val after = d.neighbour(plain[i], near(from + i + 1), true)
            val behind = d.neighbour(plain[i], near(from + i - 1), false)
            return if (max(after.second, behind.second) == 0) d.sound(line[from + i]) else if (behind.second > after.second) behind.first else after.first
        }
        val sounds = IntArray(n)
        var end = n
        while (end > 0) {
            for (i in back[end] until end) sounds[i] = if (word[end] >= 0) d.phraseSound(word[end], i - back[end]) else single(i)
            end = back[end]
        }
        for (i in 0 until n) if (sounds[i] >= 0) pieces.add(ReadingPiece(from + i, 1, d.syllables[sounds[i]]))
    }

    // ---- Korean, Cyrillic, Greek ---------------------------------------------------------------

    private val STARTS = "g kk n d tt r m b pp s ss - j jj ch k t p h".split(' ')
    private val VOWELS = "a ae ya yae eo e yeo ye o wa wae oe yo u wo we wi yu eu ui i".split(' ')
    // What a final sounds like at the end, what of it stays before a vowel, and what moves over to it.
    private val FINALS = "- k k k n n n t l k m l l l p l m p p t t ng t t k t p t".split(' ')
    private val STAYS = "- - - k n n n - - l l l l l l - - - p - - ng - - - - - -".split(' ')
    private val MOVES = "- g kk s - j - d r g m b s t p r m b s s ss - j ch k t p -".split(' ')

    /** The Revised Romanisation of a word, with the sounds that change where syllables meet. */
    private fun korean(word: String): String {
        val b = StringBuilder()
        var start = ""
        for (i in word.indices) {
            val code = word[i].code - 0xAC00
            val final = code % 28
            if (i == 0) start = STARTS[code / 588]
            b.append(if (start == "-") "" else start).append(VOWELS[code / 28 % 21])
            if (i == word.lastIndex) { if (final != 0) b.append(FINALS[final]); break }

            val following = word[i + 1].code - 0xAC00
            start = STARTS[following / 588]
            if (final == 0) continue
            var end = FINALS[final]
            val breath = final == 6 || final == 15 || final == 27 // ㄶ ㅀ ㅎ
            if (start == "-") {
                end = STAYS[final]
                start = MOVES[final]
                if (following / 28 % 21 == 20) start = if (final == 7) "j" else if (final == 25 || final == 13) "ch" else start // 굳이, 같이
            } else if (breath && (start == "g" || start == "d" || start == "j")) {
                if (final == 27) end = "-"
                start = if (start == "g") "k" else if (start == "d") "t" else "ch"
            } else if (final == 27) end = if (start == "n" || start == "m") "n" else "-"
            else if (start == "n" || start == "m") end = when (end) { "k" -> "ng"; "t" -> "n"; "p" -> "m"; else -> end }
            else if (start == "r") when (end) {
                "k" -> { end = "ng"; start = "n" }
                "t" -> { end = "n"; start = "n" }
                "p" -> { end = "m"; start = "n" }
                "m", "ng" -> start = "n"
                "n", "l" -> { end = "l"; start = "l" }
            }
            if (end == "l" && start == "n") start = "l"
            if (end != "-") b.append(end)
        }
        return b.toString()
    }

    private val CYRILLIC = pairs("а a б b в v г g д d е e ё yo ж zh з z и i й y к k л l м m н n о o п p р r с s т t у u ф f х kh ц ts ч ch ш sh щ shch ъ - ы y ь - э e ю yu я ya і i ї yi є ye ґ g ў w ђ đ ј j љ lj њ nj ћ ć џ dž")
    private val GREEK = pairs("α a β v γ g δ d ε e ζ z η i θ th ι i κ k λ l μ m ν n ξ x ο o π p ρ r σ s ς s τ t υ y φ f χ ch ψ ps ω o ου ou αι ai ει ei οι oi αυ av ευ ev μπ b ντ d γκ g γγ ng τσ ts τζ tz")

    private fun pairs(text: String) = text.split(' ').chunked(2).associate { (a, b) -> a to if (b == "-") "" else b }

    private fun table(word: String, table: Map<String, String>): String {
        var lower = word.lowercase()
        if (table === GREEK) lower = Normalizer.normalize(lower, Normalizer.Form.NFD).filter { it in 'α'..'ω' }
        val b = StringBuilder()
        var i = 0
        while (i < lower.length) {
            val length = if (i + 1 < lower.length && lower.substring(i, i + 2) in table) 2 else 1
            val part = lower.substring(i, i + length)
            b.append(table[part] ?: part)
            i += length
        }
        if (b.isNotEmpty() && word[0].isUpperCase()) b.setCharAt(0, b[0].uppercaseChar())
        return b.toString()
    }

    // ---- the file ------------------------------------------------------------------------------

    private class Words(file: ByteArray) {
        private val at: ByteBuffer = ByteBuffer.wrap(file).order(ByteOrder.LITTLE_ENDIAN)
        private fun bytes(count: Int) = ByteArray(count).also { at.get(it) }
        private fun shorts(count: Int) = ShortArray(count).also { at.asShortBuffer().get(it); at.position(at.position() + 2 * count) }
        private fun text(count: Int) = CharArray(count).also { at.asCharBuffer().get(it); at.position(at.position() + 2 * count) }
        private fun sums(lengths: ByteArray) = IntArray(lengths.size + 1).also { for (i in lengths.indices) it[i + 1] = it[i] + (lengths[i].toInt() and 0xFF) }

        val longest: Int
        val first: IntArray
        val context: ShortArray
        val cost: ShortArray
        val flags: ByteArray
        val syllables: List<String>
        /** The syllable de. */
        val light: Int
        private val word: IntArray
        private val letters: CharArray
        private val kana: IntArray
        private val kanaBytes: ByteArray
        private val contexts: Int
        private val links: ByteArray
        private val characters: CharArray
        private val simple: CharArray
        private val sounds: IntArray
        private val phrase: IntArray
        private val phraseLetters: CharArray
        private val phraseSounds: ShortArray
        private val near = HashMap<Long, Pair<Int, Int>>()

        init {
            require(file.size > 32 && String(bytes(4), Charsets.US_ASCII) == "RDG1") { "readings.dat" }
            val words = at.int
            val letterCount = at.int
            val entries = at.int
            val kanaCount = at.int
            contexts = at.int
            val lengths = bytes(words)
            longest = lengths.max().toInt()
            word = sums(lengths)
            letters = text(letterCount)
            first = sums(bytes(words))
            context = shorts(entries)
            cost = shorts(entries)
            flags = bytes(entries)
            kana = sums(bytes(entries))
            kanaBytes = bytes(kanaCount)
            links = bytes(contexts * contexts)

            val syllableCount = at.int
            val syllableBytes = at.int
            val ends = sums(bytes(syllableCount))
            val coded = bytes(syllableBytes)
            syllables = List(syllableCount) { String(coded, ends[it], ends[it + 1] - ends[it], Charsets.UTF_8) }
            light = syllables.indexOf("de")
            val count = at.int
            val rows = text(count * 3)
            characters = CharArray(count) { rows[3 * it] }
            simple = CharArray(count) { rows[3 * it + 1] }
            sounds = IntArray(count) { rows[3 * it + 2].code }
            val phrases = at.int
            val phraseCount = at.int
            phrase = sums(bytes(phrases))
            phraseLetters = text(phraseCount)
            phraseSounds = shorts(phraseCount)
            repeat(at.int) {
                val c = at.char
                val other = at.char
                val sound = at.char.code
                val after = at.get().toInt() == 1
                near[key(c, other, after)] = sound to (at.get().toInt() and 0xFF)
            }
        }

        private fun key(c: Char, other: Char, after: Boolean) = (c.code.toLong() shl 17) or (other.code.toLong() shl 1) or if (after) 1 else 0

        private fun search(text: String, from: Int, length: Int, letters: CharArray, starts: IntArray): Int {
            var lo = 0
            var hi = starts.size - 2
            while (lo <= hi) {
                val mid = (lo + hi) / 2
                val size = starts[mid + 1] - starts[mid]
                var order = 0
                var k = 0
                while (order == 0 && k < length && k < size) { order = text[from + k].compareTo(letters[starts[mid] + k]); k++ }
                if (order == 0) order = length - size
                if (order == 0) return mid
                if (order < 0) hi = mid - 1 else lo = mid + 1
            }
            return -1
        }

        fun find(text: String, from: Int, length: Int) = search(text, from, length, letters, word)
        fun phrase(text: String, from: Int, length: Int) = search(text, from, length, phraseLetters, phrase)
        fun phraseSound(which: Int, place: Int) = phraseSounds[phrase[which] + place].toInt() and 0xFFFF
        fun link(before: Int, after: Int) = links[before * contexts + after] * 96
        fun kana(entry: Int) = String(CharArray(kana[entry + 1] - kana[entry]) { ((kanaBytes[kana[entry] + it].toInt() and 0xFF) + 0x30A0).toChar() })
        fun simple(c: Char) = characters.binarySearch(c).let { if (it >= 0) simple[it] else c }
        fun sound(c: Char) = characters.binarySearch(c).let { if (it >= 0) sounds[it] else -1 }
        fun neighbour(c: Char, other: Char, after: Boolean) = near[key(c, other, after)] ?: NONE
        private companion object { val NONE = -1 to 0 }
    }
}
