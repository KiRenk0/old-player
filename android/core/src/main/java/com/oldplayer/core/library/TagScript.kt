package com.oldplayer.core.library

import com.oldplayer.core.t
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.time.ZoneOffset
import java.util.TreeMap

/** A song's tags as names and values, the ones with columns of their own included. Names follow TagLib's property map. The same as in TagScript.cs. */
object TagFields {
    const val TITLE = "TITLE"; const val ARTIST = "ARTIST"; const val ALBUM = "ALBUM"; const val ALBUM_ARTIST = "ALBUMARTIST"; const val GENRE = "GENRE"; const val COMPOSER = "COMPOSER"
    const val DATE = "DATE"; const val TRACK = "TRACKNUMBER"; const val DISC = "DISCNUMBER"
    /** Offered in menus, in this order. */
    val known = listOf(TITLE, ARTIST, ALBUM, ALBUM_ARTIST, TRACK, "TOTALTRACKS", DISC, "TOTALDISCS", DATE, GENRE, COMPOSER, "COMMENT", "LABEL", "COPYRIGHT", "ISRC", "BPM", "MOOD", "LYRICIST", "CONDUCTOR", "REMIXER", "GROUPING")

    /** The name as it is stored: "album artist" and "Year" mean what a listener thinks they mean. */
    fun nameOf(typed: String) = when (val name = TagSet.nameOf(typed)) {
        "ALBUM ARTIST", "ALBUM_ARTIST" -> ALBUM_ARTIST; "TRACK", "TRACK NUMBER" -> TRACK; "DISC", "DISC NUMBER" -> DISC; "YEAR" -> DATE; else -> name
    }

    fun valid(name: String) = name.length in 1..60 && name.all { it in 'A'..'Z' || it in '0'..'9' || it in " _-" }

    fun of(t: Track): TreeMap<String, String> {
        val all = TreeMap<String, String>()
        for ((name, value) in t.tags.items) all[name] = value
        fun put(name: String, value: String) { if (value.isNotEmpty()) all[name] = value }
        put(TITLE, t.title); put(ARTIST, t.artist); put(ALBUM, t.album); put(ALBUM_ARTIST, t.albumArtist); put(GENRE, t.genre); put(COMPOSER, t.composer)
        if (DATE !in all && t.year > 0) put(DATE, "${t.year}")
        if (t.trackNo > 0) put(TRACK, "${t.trackNo}")
        if (t.discNo > 0) put(DISC, "${t.discNo}")
        return all
    }

    /** The song as it would be with these tags instead of its own. */
    fun put(t: Track, tags: Map<String, String>): Track {
        fun text(name: String) = tags[name].orEmpty()
        fun number(name: String) = TitleFormat.int(text(name)).coerceIn(0, 99999).toInt()
        return t.copy(title = text(TITLE), artist = text(ARTIST), album = text(ALBUM), albumArtist = text(ALBUM_ARTIST), genre = text(GENRE), composer = text(COMPOSER),
            year = text(DATE).let { if (it.length >= 4) TitleFormat.int(it.take(4)).toInt() else 0 }, trackNo = number(TRACK), discNo = number(DISC), tags = TagSet.from(tags.toList()))
    }
}

enum class TagAction { Set, Remove, Keep, Replace, Guess, Number, Case, Trim }

/**
 * One step of a tag script. What [text] and [with] mean depends on the action: Set writes the pattern text; Remove drops
 * [field]; Keep drops all but the fields in text; Replace puts with for text; Guess reads the file name after the pattern
 * text; Number counts from text, afresh for each "album" or "disc" in with; Case makes with: title, first, upper or lower.
 * A field of "*" means all of them.
 */
data class TagStep(val action: TagAction, val field: String = "", val text: String = "", val with: String = "")

/** A tag before and after. An empty [new] removes it. */
data class TagChange(val track: Track, val field: String, val old: String, val new: String)

/** Changes the tags of many songs by steps. Only works out what would change; writing is up to the caller. */
object TagScript {
    /** Throws a PatternException with a message for the user. */
    fun run(songs: List<Track>, steps: List<TagStep>): List<TagChange> {
        val before = songs.map(TagFields::of)
        val now = before.map { TreeMap(it) }
        for (step in steps) act(songs, now, step)
        return songs.indices.flatMap { i ->
            (before[i].keys + now[i].keys).toSortedSet().mapNotNull { name ->
                val old = before[i][name].orEmpty()
                val new = now[i][name].orEmpty()
                if (old == new) null else TagChange(songs[i], name, old, new)
            }
        }
    }

    private fun act(songs: List<Track>, all: List<TreeMap<String, String>>, step: TagStep) {
        var field = if (step.field.trim() == "*") "*" else TagFields.nameOf(step.field)
        fun nameless(): Nothing = throw PatternException(t("请填写字段名", "A field name is missing"))
        if (step.action in setOf(TagAction.Set, TagAction.Number) && field.isNotEmpty() && !TagFields.valid(field)) nameless()
        if (field.isEmpty() && step.action !in setOf(TagAction.Keep, TagAction.Guess, TagAction.Number)) nameless()
        fun each(change: (String) -> String) {
            for (tags in all) for (name in if (field == "*") tags.keys.toList() else listOf(field).filter { it in tags }) put(tags, name, change(tags.getValue(name)))
        }
        when (step.action) {
            TagAction.Set -> {
                if (field == "*") nameless()
                val pattern = TitleFormat.parse(step.text)
                for (i in all.indices) put(all[i], field, pattern.apply(TagFields.put(songs[i], all[i]), FormatScene(ZoneOffset.UTC)))
            }
            TagAction.Remove -> each { "" }
            TagAction.Keep -> {
                val kept = step.text.split(';', ',').map { it.trim() }.filter { it.isNotEmpty() }.map(TagFields::nameOf).toSet()
                for (tags in all) tags.keys.retainAll(kept)
            }
            TagAction.Replace -> {
                if (step.text.isEmpty()) throw PatternException(t("请填写要查找的文字", "The text to look for is missing"))
                each { it.replace(step.text, step.with) }
            }
            TagAction.Guess -> {
                val guess = NameGuess.parse(step.text)
                for (i in all.indices) for ((name, value) in guess.read(Track.plain(songs[i].uri)).orEmpty()) put(all[i], name, value)
            }
            TagAction.Number -> {
                if (field.isEmpty()) field = TagFields.TRACK
                val first = if (step.text.isBlank()) 1 else TitleFormat.int(step.text)
                val next = HashMap<String, Long>()
                for (i in all.indices) {
                    val group = if (step.with == "album" || step.with == "disc") TagFields.put(songs[i], all[i]).albumKey + (if (step.with == "disc") "\u001f" + all[i][TagFields.DISC].orEmpty() else "") else ""
                    val n = next[group] ?: first
                    next[group] = n + 1
                    put(all[i], field, "$n")
                }
            }
            TagAction.Case -> each { v -> when (step.with) { "upper" -> v.uppercase(); "lower" -> v.lowercase(); "first" -> first(v); else -> TitleFormat.caps(v, true) } }
            TagAction.Trim -> each { it.replace(SPACES, " ").trim(' ') }
        }
    }

    private val SPACES = Regex("[ \t\u3000]+")
    private fun first(s: String) = if (s.isEmpty()) s else s.offsetByCodePoints(0, 1).let { s.substring(0, it).uppercase() + s.substring(it).lowercase() }
    private fun put(tags: TreeMap<String, String>, name: String, value: String) { if (value.trim(' ').isEmpty()) tags.remove(name) else tags[name] = value }

    // ---- keeping scripts ---------------------------------------------------------------------

    fun write(steps: List<TagStep>): String = JSONArray().apply {
        for (s in steps) put(JSONObject().put("do", s.action.name.lowercase()).put("field", s.field).put("text", s.text).put("with", s.with))
    }.toString()

    /** Steps this version does not know are left out. */
    fun read(json: String): List<TagStep> {
        val all = try { JSONArray(json) } catch (_: JSONException) { return emptyList() }
        return (0 until all.length()).mapNotNull { i ->
            val o = all.optJSONObject(i) ?: return@mapNotNull null
            fun text(name: String) = o.opt(name) as? String ?: ""
            TagAction.entries.find { it.name.lowercase() == text("do") }?.let { TagStep(it, text("field"), text("text"), text("with")) }
        }
    }
}

/** Reads tags out of file names: "%artist%/%album%/%tracknumber% - %title%". A field that is to be ignored is called %dummy%. */
class NameGuess private constructor(private val regex: Regex, private val fields: List<String>) {
    /** Null when the name does not look like the pattern. */
    fun read(path: String): List<Pair<String, String>>? {
        var p = path.replace('\\', '/')
        val dot = p.lastIndexOf('.')
        if (dot > p.lastIndexOf('/') + 1) p = p.substring(0, dot)
        val m = regex.find(p) ?: return null
        return fields.mapIndexedNotNull { i, name ->
            val value = m.groupValues[i + 1].trim(' ')
            if (name.isEmpty() || value.isEmpty()) null else name to if (name == TagFields.TRACK || name == TagFields.DISC) "${TitleFormat.int(value)}" else value
        }
    }

    companion object {
        private val NUMBERS = setOf(TagFields.TRACK, TagFields.DISC, TagFields.DATE, "TOTALTRACKS", "TOTALDISCS")

        fun parse(pattern: String): NameGuess {
            val text = StringBuilder("(?:^|/)")
            val fields = ArrayList<String>()
            var i = 0
            while (i < pattern.length) {
                val c = if (pattern[i] == '\\') '/' else pattern[i]
                if (c != '%') { if (c in "^$.|?*+()[]{}/-#") text.append('\\'); text.append(c); i++; continue }
                val end = pattern.indexOf('%', i + 1)
                if (end < 0) throw PatternException(t("缺少“%”", "Missing “%”"))
                val name = TagFields.nameOf(pattern.substring(i + 1, end))
                fields.add(if (name == "DUMMY") "" else name)
                text.append(if (name in NUMBERS) "([0-9]+)" else "([^/]+?)")
                i = end + 1
            }
            if (fields.isEmpty()) throw PatternException(t("格式里要有 %字段%", "The pattern needs a %field%"))
            return NameGuess(Regex(text.append('$').toString()), fields)
        }
    }
}
