package com.oldplayer.core

import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject

enum class MeterMode { Off, VuPeak, Spectrum, Spectrogram, All }

object WmpPanelId {
    const val NAV = "nav"
    const val MAIN = "main"
    const val QUEUE = "queue"
    const val METERS = "meters"
    val ALL = listOf(NAV, MAIN, QUEUE, METERS)
}

data class WmpPanelSpec(val id: String, val visible: Boolean, val dock: String, val order: Int)

/** Editable layout for WMP-family skins. Defaults match the untouched classic layout. */
class WmpLayout(panels: List<WmpPanelSpec>) {
    val panels: List<WmpPanelSpec> = normalise(panels)

    val isDefault: Boolean get() = panels == DEFAULT.panels

    fun get(id: String): WmpPanelSpec = panels.firstOrNull { it.id == id } ?: DEFAULT.panels.first { it.id == id }

    fun toggle(id: String, visible: Boolean) = WmpLayout(
        panels.map { if (it.id == id) it.copy(visible = id == WmpPanelId.MAIN || visible) else it },
    )

    fun setDock(id: String, dock: String): WmpLayout {
        if (id == WmpPanelId.MAIN) return this
        val d = if (dock in ALLOWED_DOCKS) dock else "bottom"
        return WmpLayout(panels.map { if (it.id == id) it.copy(dock = d) else it })
    }

    fun move(id: String, delta: Int): WmpLayout {
        val list = panels.sortedBy { it.order }.toMutableList()
        val i = list.indexOfFirst { it.id == id }
        if (i < 0) return this
        val j = (i + delta).coerceIn(0, list.lastIndex)
        if (i == j) return this
        val item = list.removeAt(i)
        list.add(j, item)
        return WmpLayout(list.mapIndexed { idx, p -> p.copy(order = idx) })
    }

    fun write(): String = JSONArray().apply {
        for (p in panels) put(JSONObject().apply {
            put("id", p.id); put("visible", p.visible); put("dock", p.dock); put("order", p.order)
        })
    }.toString()

    companion object {
        private val ALLOWED_DOCKS = setOf("left", "right", "top", "bottom", "center")
        private val DEFAULTS = mapOf(
            WmpPanelId.NAV to WmpPanelSpec(WmpPanelId.NAV, true, "left", 0),
            WmpPanelId.MAIN to WmpPanelSpec(WmpPanelId.MAIN, true, "center", 1),
            WmpPanelId.QUEUE to WmpPanelSpec(WmpPanelId.QUEUE, true, "right", 2),
            WmpPanelId.METERS to WmpPanelSpec(WmpPanelId.METERS, false, "bottom", 3),
        )
        val DEFAULT = WmpLayout(DEFAULTS.values.toList())

        fun parse(json: String?): WmpLayout {
            if (json.isNullOrBlank()) return DEFAULT
            return try {
                val arr = JSONArray(json)
                val list = (0 until arr.length()).map { i ->
                    val o = arr.getJSONObject(i)
                    WmpPanelSpec(o.optString("id"), o.optBoolean("visible", true), o.optString("dock", "bottom"), o.optInt("order", i))
                }
                if (list.isEmpty()) DEFAULT else WmpLayout(list)
            } catch (_: JSONException) { DEFAULT }
        }

        private fun normalise(source: List<WmpPanelSpec>): List<WmpPanelSpec> {
            val kept = mutableListOf<WmpPanelSpec>()
            val seen = mutableSetOf<String>()
            for (p in source.sortedBy { it.order }) {
                val def = DEFAULTS[p.id] ?: continue
                if (!seen.add(p.id)) continue
                val isMain = p.id == WmpPanelId.MAIN
                val dock = if (isMain) "center" else if (p.dock in ALLOWED_DOCKS) p.dock else def.dock
                kept.add(WmpPanelSpec(p.id, isMain || p.visible, dock, kept.size))
            }
            for (id in WmpPanelId.ALL) {
                if (seen.add(id)) kept.add(DEFAULTS.getValue(id).copy(order = kept.size))
            }
            return kept
        }
    }
}

/** Optional appearance tweaks. Everything defaults to off so all 8 skins look untouched. */
data class LookPrefs(
    val coverColor: Boolean = false,
    val backgroundPath: String = "",
    val backgroundOpacity: Double = 0.28,
    val backgroundBlur: Double = 12.0,
    val customFont: String = "",
    val darkMode: Boolean = false,
    val immersiveMode: Boolean = false,
    val lowSpecMode: Boolean = false,
) {
    val isDefault get() = !coverColor && backgroundPath.isEmpty() && customFont.isEmpty() && !darkMode && !immersiveMode && !lowSpecMode
}

data class SongMenuConfig(val order: List<String> = emptyList(), val hidden: List<String> = emptyList()) {
    fun resolve(all: List<String>): List<String> {
        val known = all.toHashSet()
        val hiddenSet = hidden.toHashSet()
        val seen = HashSet<String>()
        val result = mutableListOf<String>()
        for (id in order) if (id in known && id !in hiddenSet && seen.add(id)) result.add(id)
        for (id in all) if (id !in hiddenSet && seen.add(id)) result.add(id)
        return result
    }

    fun write(): String = JSONObject().apply {
        put("order", JSONArray(order))
        put("hidden", JSONArray(hidden))
    }.toString()

    companion object {
        val DEFAULT = SongMenuConfig()
        fun parse(json: String?): SongMenuConfig {
            if (json.isNullOrBlank()) return DEFAULT
            return try {
                val o = JSONObject(json)
                val ord = o.optJSONArray("order")?.let { a -> (0 until a.length()).map { a.optString(it) } }.orEmpty()
                val hid = o.optJSONArray("hidden")?.let { a -> (0 until a.length()).map { a.optString(it) } }.orEmpty()
                SongMenuConfig(ord, hid)
            } catch (_: JSONException) { DEFAULT }
        }
    }
}

enum class HeadsetAction { PlayPause, Next, Previous, ToggleFavorite, SeekForward10, SeekBack10, VolumeUp, VolumeDown, AddBookmark, ToggleSing, None }
enum class HeadsetTap { Single, Double, Triple, LongPress }

data class HeadsetButtons(
    val single: HeadsetAction = HeadsetAction.PlayPause,
    val double: HeadsetAction = HeadsetAction.Next,
    val triple: HeadsetAction = HeadsetAction.Previous,
    val longPress: HeadsetAction = HeadsetAction.None,
) {
    val isDefault get() = single == HeadsetAction.PlayPause && double == HeadsetAction.Next && triple == HeadsetAction.Previous && longPress == HeadsetAction.None
    fun actionFor(tap: HeadsetTap) = when (tap) {
        HeadsetTap.Single -> single
        HeadsetTap.Double -> double
        HeadsetTap.Triple -> triple
        HeadsetTap.LongPress -> longPress
    }
    fun write(): String = JSONObject().apply {
        put("single", single.name); put("double", double.name); put("triple", triple.name); put("longPress", longPress.name)
    }.toString()

    companion object {
        val DEFAULT = HeadsetButtons()
        private fun act(s: String, fallback: HeadsetAction) = HeadsetAction.entries.firstOrNull { it.name.equals(s, true) } ?: fallback
        fun parse(json: String?): HeadsetButtons {
            if (json.isNullOrBlank()) return DEFAULT
            return try {
                val o = JSONObject(json)
                HeadsetButtons(
                    act(o.optString("single"), HeadsetAction.PlayPause),
                    act(o.optString("double"), HeadsetAction.Next),
                    act(o.optString("triple"), HeadsetAction.Previous),
                    act(o.optString("longPress"), HeadsetAction.None),
                )
            } catch (_: JSONException) { DEFAULT }
        }
    }
}

class HeadsetTapDetector {
    private var down = false
    private var longFired = false
    private var downAt = 0L
    private var lastUpAt = 0L
    private var pending = 0

    fun down(atMs: Long): HeadsetTap? {
        down = true; longFired = false; downAt = atMs
        return null
    }

    fun up(atMs: Long): HeadsetTap? {
        if (!down) return null
        down = false
        if (longFired) return null
        if (atMs - downAt >= LONG_PRESS_MS) { pending = 0; return HeadsetTap.LongPress }
        pending++; lastUpAt = atMs
        if (pending >= 3) { pending = 0; return HeadsetTap.Triple }
        return null
    }

    fun tick(atMs: Long): HeadsetTap? {
        if (down && !longFired && atMs - downAt >= LONG_PRESS_MS) {
            longFired = true; pending = 0
            return HeadsetTap.LongPress
        }
        if (!down && pending > 0 && atMs - lastUpAt >= MULTI_TAP_WINDOW_MS) {
            val taps = pending; pending = 0
            return if (taps >= 3) HeadsetTap.Triple else if (taps == 2) HeadsetTap.Double else HeadsetTap.Single
        }
        return null
    }

    companion object {
        const val MULTI_TAP_WINDOW_MS = 380L
        const val LONG_PRESS_MS = 600L
    }
}

data class CommandEntry(val id: String, val titleZh: String, val titleEn: String, val categoryZh: String, val categoryEn: String, val keywords: String = "", val shortcut: String = "")

object CommandSearch {
    fun rank(entries: List<CommandEntry>, query: String?): List<CommandEntry> {
        val q = (query ?: "").trim().lowercase()
        if (q.isEmpty()) return entries
        val tokens = q.split(' ').filter { it.isNotEmpty() }
        val scored = mutableListOf<Triple<Int, Int, CommandEntry>>()
        for ((i, e) in entries.withIndex()) {
            var total = 0; var allMatch = true
            for (tok in tokens) {
                val s = score(e, tok)
                if (s <= 0) { allMatch = false; break }
                total += s
            }
            if (allMatch) scored.add(Triple(total, i, e))
        }
        return scored.sortedWith(compareByDescending<Triple<Int, Int, CommandEntry>> { it.first }.thenBy { it.second }).map { it.third }
    }

    private fun score(e: CommandEntry, tok: String): Int {
        val zh = e.titleZh.lowercase(); val en = e.titleEn.lowercase()
        if (en == tok || zh == tok) return 100
        if (en.startsWith(tok) || zh.startsWith(tok)) return 80
        if (en.contains(tok) || zh.contains(tok)) return 60
        val initials = en.split(' ', '-', '_', '&', '/').filter { it.isNotEmpty() }.joinToString("") { it[0].toString() }
        if (initials.contains(tok)) return 50
        if (e.keywords.lowercase().contains(tok)) return 40
        if (e.categoryZh.lowercase().contains(tok) || e.categoryEn.lowercase().contains(tok)) return 25
        return 0
    }
}
