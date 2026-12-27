package com.oldplayer.core.library

import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import kotlin.math.abs

data class SmartRule(val field: String, val op: String, val value: String)

data class SmartSpec(val matchAll: Boolean, val rules: List<SmartRule>, val sortBy: String = "", val sortDesc: Boolean = false, val limit: Int = 0, val query: String = "") {
    fun toJson(): String = JSONObject().apply {
        put("matchAll", matchAll)
        put("rules", JSONArray().also { arr ->
            for (r in rules) arr.put(JSONObject().apply { put("field", r.field); put("op", r.op); put("value", r.value) })
        })
        put("sortBy", sortBy)
        put("sortDesc", sortDesc)
        put("limit", limit)
        put("query", query)
    }.toString()

    companion object {
        fun parse(json: String): SmartSpec = try {
            val o = JSONObject(json)
            val arr = o.optJSONArray("rules") ?: JSONArray()
            val rules = (0 until arr.length()).mapNotNull { i ->
                val r = arr.optJSONObject(i) ?: return@mapNotNull null
                SmartRule(r.optString("field"), r.optString("op"), r.optString("value"))
            }
            SmartSpec(o.optBoolean("matchAll", true), rules, o.optString("sortBy", ""), o.optBoolean("sortDesc", false), o.optInt("limit", 0), o.optString("query", ""))
        } catch (_: JSONException) {
            SmartSpec(true, emptyList())
        }
    }
}

object SmartPlaylistEngine {
    private const val DAY_MS = 86_400_000L

    data class FieldInfo(val field: String, val zh: String, val en: String, val numeric: Boolean)

    val fields = listOf(
        FieldInfo("rating", "星级 (0-5)", "Rating (0-5)", true),
        FieldInfo("year", "年份", "Year", true),
        FieldInfo("not_played_days", "未播放天数", "Days not played", true),
        FieldInfo("played_days", "最近播放天数", "Played within days", true),
        FieldInfo("play_count", "播放次数", "Play count", true),
        FieldInfo("added_days", "添加天数", "Added within days", true),
        FieldInfo("duration_sec", "时长（秒）", "Length (sec)", true),
        FieldInfo("genre", "流派", "Genre", false),
        FieldInfo("artist", "艺术家", "Artist", false),
        FieldInfo("album", "专辑", "Album", false),
        FieldInfo("title", "标题", "Title", false),
    )

    val numericOps = listOf(">=" to "≥", "<=" to "≤", ">" to ">", "<" to "<", "==" to "=", "!=" to "≠")
    val textOps = listOf("contains" to "包含 / contains", "==" to "等于 / is", "!=" to "不等于 / is not")

    fun isNumeric(field: String) = fields.any { it.field == field && it.numeric }

    fun evaluate(tracks: List<Track>, spec: SmartSpec, nowMs: Long = System.currentTimeMillis()): List<Track> {
        val ruled = if (spec.rules.isEmpty()) tracks else tracks.filter { t ->
            if (spec.matchAll) spec.rules.all { matches(t, it, nowMs) } else spec.rules.any { matches(t, it, nowMs) }
        }
        val found = if (spec.query.isBlank()) TrackQuery.Found(ruled, false) else TrackQuery.find(spec.query, ruled, nowMs)
        val filtered = found.tracks
        val sorted = if (spec.sortBy.isEmpty() && found.sorted) filtered else when (spec.sortBy) {
            "title" -> if (spec.sortDesc) filtered.sortedByDescending { it.displayTitle.lowercase() } else filtered.sortedBy { it.displayTitle.lowercase() }
            "artist" -> if (spec.sortDesc) filtered.sortedByDescending { it.displayArtist.lowercase() } else filtered.sortedBy { it.displayArtist.lowercase() }
            "year" -> filtered.sortedWith(compareBy<Track> { it.year == 0 }.thenBy { if (spec.sortDesc) -it.year else it.year })
            "added" -> if (spec.sortDesc) filtered.sortedByDescending { it.addedAt } else filtered.sortedBy { it.addedAt }
            "plays" -> if (spec.sortDesc) filtered.sortedByDescending { it.playCount } else filtered.sortedBy { it.playCount }
            "rating" -> if (spec.sortDesc) filtered.sortedByDescending { it.rating } else filtered.sortedBy { it.rating }
            else -> filtered.sortedWith(compareBy<Track> { it.displayArtist.lowercase() }.thenBy { it.displayAlbum.lowercase() }.thenBy { it.trackNo })
        }
        return if (spec.limit > 0) sorted.take(spec.limit) else sorted
    }

    fun matches(t: Track, r: SmartRule, nowMs: Long): Boolean {
        if (isNumeric(r.field)) {
            val target = r.value.trim().toDoubleOrNull() ?: return false
            return when (r.field) {
                "year" -> if ((r.op == "<" || r.op == "<=") && t.year == 0) false else compare(t.year.toDouble(), r.op, target)
                "rating" -> compare(t.rating.toDouble(), r.op, target)
                "play_count" -> compare(t.playCount.toDouble(), r.op, target)
                "duration_sec" -> compare(t.durationMs / 1000.0, r.op, target)
                "not_played_days" -> {
                    val last = t.lastPlayedAt
                    if (last == null) r.op == ">=" || r.op == ">" || r.op == "!="
                    else compare((nowMs - last) / DAY_MS.toDouble(), r.op, target)
                }
                "played_days" -> t.lastPlayedAt?.let { compare((nowMs - it) / DAY_MS.toDouble(), r.op, target) } ?: false
                "added_days" -> compare((nowMs - t.addedAt) / DAY_MS.toDouble(), r.op, target)
                else -> false
            }
        }
        val text = when (r.field) {
            "genre" -> t.genre
            "artist" -> t.artist.ifEmpty { t.albumArtist }
            "album" -> t.album
            "title" -> t.displayTitle
            else -> ""
        }
        val needle = r.value.trim()
        return when (r.op) {
            "contains" -> text.contains(needle, ignoreCase = true)
            "==" -> text.trim().equals(needle, ignoreCase = true)
            "!=" -> !text.trim().equals(needle, ignoreCase = true)
            else -> false
        }
    }

    private fun compare(actual: Double, op: String, target: Double) = when (op) {
        ">=" -> actual >= target
        "<=" -> actual <= target
        ">" -> actual > target
        "<" -> actual < target
        "==" -> abs(actual - target) < 1e-6
        "!=" -> abs(actual - target) >= 1e-6
        else -> false
    }
}

object SmartPlaylistPresets {
    data class Preset(val zh: String, val en: String, val spec: SmartSpec)
    val all = listOf(
        Preset("三十天没听过", "Not played in 30 days", SmartSpec(true, listOf(SmartRule("not_played_days", ">=", "30")), "added", true)),
        Preset("评分四星以上", "Rated 4+ stars", SmartSpec(true, listOf(SmartRule("rating", ">=", "4")), "rating", true)),
        Preset("2000 年以前", "Before 2000", SmartSpec(true, listOf(SmartRule("year", "<", "2000")), "year", false)),
        Preset("最常听", "Most played", SmartSpec(true, listOf(SmartRule("play_count", ">=", "5")), "plays", true, 50)),
    )
}
