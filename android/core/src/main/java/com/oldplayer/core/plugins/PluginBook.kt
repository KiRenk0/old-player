package com.oldplayer.core.plugins

import com.oldplayer.core.Lang
import com.oldplayer.core.library.Track
import com.oldplayer.core.t
import com.oldplayer.core.visuals.VizPreset
import kotlinx.coroutines.TimeoutCancellationException
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeout
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.Closeable
import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.time.LocalTime
import java.time.temporal.ChronoUnit

/** What the player does for plugins. Called on the plugins' threads. */
interface PluginHost {
    val current: Track?
    val playing: Boolean
    val positionMs: Long
    /** [action] is play, pause, toggle, stop, next, previous or seek. */
    fun control(action: String, ms: Long)
    fun message(text: String)
    fun open(page: String)
    /** For settings of the kind "secret", which are not written to disk as they are. */
    fun hide(secret: String): String
    fun reveal(hidden: String): String
    fun findTracks(query: PluginLibraryQuery): List<Track> = emptyList()
    fun createPlaylist(name: String, trackIds: List<Long>): Long = throw PluginException("Library write is not supported here")
}

class PluginCommand(val plugin: Plugin, val name: Named, val index: Int)

/** An installed plugin. Changed only through [PluginBook]. */
class Plugin internal constructor(val manifest: PluginManifest, internal val code: String?) {
    private val lines = ArrayDeque<String>()
    @Volatile internal var script: PluginScript? = null
    internal var state = JSONObject()

    val hasScript get() = code != null
    @Volatile var enabled = false; internal set
    /** Why the script is not running although the plugin is on; empty when all is well. */
    @Volatile var trouble = ""; internal set
    @Volatile var givesLyrics = false; internal set
    @Volatile var givesCovers = false; internal set
    @Volatile var timerMinutes: List<Double> = emptyList(); internal set
    internal var timerScope: kotlinx.coroutines.CoroutineScope? = null
    @Volatile var commands = emptyList<PluginCommand>(); internal set
    val log get() = synchronized(lines) { lines.joinToString("\n") }

    internal fun write(text: String) = synchronized(lines) {
        lines.addLast("${LocalTime.now().truncatedTo(ChronoUnit.SECONDS)} ${if (text.length > 4000) text.take(4000) + "…" else text}")
        if (lines.size > 200) lines.removeFirst()
    }
}

/**
 * The installed plugins: a folder with plugin.json and main.js for each, and beside it {id}.json with its switch, settings
 * and storage. A port of PluginBook.cs.
 */
class PluginBook(private val folder: File, private val prelude: String, private val version: String, private val host: PluginHost) : Closeable {
    @Volatile var all: List<Plugin> = emptyList(); private set
    private val _changes = MutableStateFlow(0)
    /** Counts up when plugins come, go, start or fail. */
    val changes = _changes.asStateFlow()
    private var playing = false

    private val active get() = all.filter { it.enabled }
    val effects: List<VizPreset> get() = active.flatMap { it.manifest.effects }
    val eqPresets: List<EqPreset> get() = active.flatMap { it.manifest.eqPresets }
    val themes: List<SkinTheme> get() = active.flatMap { it.manifest.themes }
    val commands: List<PluginCommand> get() = active.flatMap { it.commands }

    init {
        folder.mkdirs()
        all = folder.listFiles().orEmpty().filter { it.isDirectory }.sortedBy { it.name }.mapNotNull { f ->
            // Written by install, so it was right once; a file damaged since then only costs this plugin.
            try { Plugin(PluginManifest.parse(File(f, "plugin.json").readText()), File(f, "main.js").takeIf { it.exists() }?.readText()).takeIf { it.manifest.id == f.name }?.also(::readState) } catch (_: IOException) { null }
        }
        for (p in active) start(p)
    }

    // ---- installing ----------------------------------------------------------------------------

    /** Installs or replaces; settings and storage of an earlier version stay. The plugin is switched on. [zip] is the whole file. */
    @Synchronized fun install(zip: ByteArray): Plugin {
        val (json, code) = PluginManifest.unzip(zip.inputStream())
        val plugin = Plugin(PluginManifest.parse(json), code)
        val id = plugin.manifest.id
        all.firstOrNull { it.manifest.id == id }?.let { before -> stop(before); all = all - before }
        val to = File(folder, id).apply { mkdirs() }
        File(to, "plugin.json").writeText(json)
        if (code != null) File(to, "main.js").writeText(code) else File(to, "main.js").delete()
        readState(plugin)
        plugin.enabled = true
        writeState(plugin)
        all = (all + plugin).sortedBy { it.manifest.id }
        start(plugin)
        changed()
        return plugin
    }

    /** Removes the plugin with everything it has stored. */
    @Synchronized fun remove(plugin: Plugin) {
        all = all - plugin
        stop(plugin)
        synchronized(plugin) { File(folder, plugin.manifest.id).deleteRecursively(); stateFile(plugin).delete() }
        changed()
    }

    @Synchronized fun enable(plugin: Plugin, on: Boolean) {
        if (plugin.enabled == on && plugin.trouble.isEmpty()) return
        stop(plugin)
        plugin.enabled = on
        writeState(plugin)
        if (on) start(plugin)
        changed()
    }

    private fun changed() = _changes.update { it + 1 }

    // ---- settings and storage ------------------------------------------------------------------

    private fun stateFile(p: Plugin) = File(folder, p.manifest.id + ".json")

    private fun readState(p: Plugin) {
        p.state = try { JSONObject(stateFile(p).readText()) } catch (_: IOException) { JSONObject() } catch (_: JSONException) { JSONObject() }
        p.enabled = p.state.optBoolean("enabled")
    }

    private fun writeState(p: Plugin) = synchronized(p) {
        p.state.put("enabled", p.enabled)
        val file = stateFile(p)
        val part = File(file.path + ".tmp")
        part.writeText(p.state.toString())
        Files.move(part.toPath(), file.toPath(), StandardCopyOption.REPLACE_EXISTING)
    }

    private fun part(p: Plugin, name: String) = p.state.optJSONObject(name) ?: JSONObject().also { p.state.put(name, it) }

    /** A String, or a Boolean for a switch. */
    fun setting(p: Plugin, s: PluginSetting): Any = synchronized(p) {
        val v = part(p, "settings").opt(s.id)
        when {
            v !is Boolean && v !is String || v is Boolean != (s.kind == "switch") -> s.default
            s.kind == "secret" -> host.reveal(v as String)
            else -> v
        }
    }

    fun setSetting(p: Plugin, s: PluginSetting, value: Any) {
        if (p !in all) return // removed or replaced while its page was open
        synchronized(p) { part(p, "settings").put(s.id, if (s.kind == "secret") host.hide(value as String) else value) }
        writeState(p)
    }

    // ---- scripts -------------------------------------------------------------------------------

    private fun start(p: Plugin) {
        p.trouble = ""
        val code = p.code ?: return
        lateinit var script: PluginScript
        script = PluginScript(p.manifest.id, prelude, code, { name, data -> serve(p, script, name, data) },
            { about ->
                p.givesLyrics = about.getBoolean("lyrics")
                p.givesCovers = about.optBoolean("covers")
                p.commands = about.getJSONArray("commands").let { a -> List(a.length()) { i -> a.getJSONObject(i).let { PluginCommand(p, Named(it.getString("name"), it.getString("nameEn")), i) } } }
                p.timerMinutes = about.optJSONArray("timers")?.let { a -> List(a.length()) { i -> maxOf(1.0, a.optDouble(i, 1.0)) } } ?: emptyList()
                startTimers(p)
                changed()
            },
            { why, ended ->
                p.write(why)
                if (ended) { stopTimers(p); p.givesLyrics = false; p.givesCovers = false; p.commands = emptyList(); p.timerMinutes = emptyList(); p.trouble = why; changed() }
            })
        p.script = script
        script.begin()
    }

    private fun startTimers(p: Plugin) {
        stopTimers(p)
        val s = p.script ?: return
        if (p.timerMinutes.isEmpty()) return
        val scope = kotlinx.coroutines.CoroutineScope(kotlinx.coroutines.SupervisorJob() + kotlinx.coroutines.Dispatchers.Default)
        p.timerScope = scope
        p.timerMinutes.forEachIndexed { idx, minutes ->
            val ms = (minutes * 60_000.0).toLong().coerceAtLeast(60_000L)
            scope.launch {
                while (true) {
                    kotlinx.coroutines.delay(ms)
                    s.tell("timer", JSONObject().put("index", idx))
                }
            }
        }
    }

    private fun stopTimers(p: Plugin) {
        p.timerScope?.cancel()
        p.timerScope = null
    }

    private fun stop(p: Plugin) {
        stopTimers(p)
        p.script?.close()
        p.script = null
        p.trouble = ""
        p.givesLyrics = false
        p.givesCovers = false
        p.timerMinutes = emptyList()
        p.commands = emptyList()
    }

    private fun serve(p: Plugin, script: PluginScript, name: String, data: Any?): Any? {
        when (name) {
            "log" -> { data as JSONObject; val level = data.getString("level"); p.write((if (level == "info") "" else "$level: ") + data.getString("text")) }
            "about" -> return JSONObject().put("language", if (Lang.english) "en" else "zh").put("platform", "android").put("version", version)
            "state" -> return JSONObject().put("track", host.current?.let(::describe) ?: JSONObject.NULL).put("playing", host.playing).put("positionMs", host.positionMs)
            "control" -> { data as JSONObject; host.control(data.getString("action"), data.getLong("ms")) }
            "message" -> host.message((data as String).take(300))
            "open" -> {
                // A page may only open because the user has just chosen something in a menu.
                if (script.now != "command") throw PluginException("player.open works only inside a command")
                val page = data as String
                if (!page.startsWith("https://", true) && !page.startsWith("http://", true)) throw PluginException("player.open takes web addresses only")
                host.open(page)
            }
            "http" -> return PluginWeb.send(data as JSONObject, p.manifest.hosts) { call -> script.waitingFor = call?.let { it::cancel }; if (script.closed) call?.cancel() }
            "library.find" -> {
                if ("library" !in p.manifest.permissions) throw PluginException("Plugin needs \"library\" permission in plugin.json")
                val q = data as? JSONObject ?: JSONObject()
                val query = PluginLibraryQuery(
                    artist = q.optString("artist"), album = q.optString("album"), genre = q.optString("genre"), title = q.optString("title"),
                    minRating = q.optInt("minRating"), minYear = q.optInt("minYear"), maxYear = q.optInt("maxYear"),
                    limit = q.optInt("limit", 200).coerceIn(1, 1000),
                )
                return JSONArray(host.findTracks(query).map(::describe))
            }
            "library.createPlaylist" -> {
                if ("library" !in p.manifest.permissions) throw PluginException("Plugin needs \"library\" permission in plugin.json")
                val o = data as? JSONObject ?: throw PluginException("Invalid playlist request")
                val plName = o.optString("name").trim()
                if (plName.isEmpty()) throw PluginException("Playlist name is required")
                val arr = o.optJSONArray("trackIds") ?: JSONArray()
                val ids = (0 until arr.length()).map { arr.getLong(it) }
                return host.createPlaylist(plName, ids)
            }
            "settings" -> return JSONObject().also { o -> for (s in p.manifest.settings) o.put(s.id, setting(p, s)) }
            "load" -> return synchronized(p) { part(p, "storage").opt(data as String) }
            "save" -> synchronized(p) {
                if (script.closed) return null // removed or replaced meanwhile
                data as JSONObject
                val storage = part(p, "storage")
                val key = data.getString("key")
                val value = if (data.isNull("value")) null else data.getString("value")
                if (value == null) storage.remove(key)
                else if (storage.keys().asSequence().filter { it != key }.sumOf { it.length + storage.getString(it).length } + key.length + value.length > LARGEST_STORAGE) throw PluginException("The storage of a plugin is limited to 2 MB")
                else storage.put(key, value)
                try { writeState(p) } catch (e: IOException) { throw PluginException(e.message ?: "$e") }
            }
            else -> throw PluginException("unknown call $name")
        }
        return null
    }

    private fun raise(name: String, data: () -> JSONObject) { for (p in active) p.script?.tell("event", JSONObject().put("name", name).put("data", data())) }

    fun trackStarted(t: Track) = raise("track") { describe(t) }
    /** May be called more often than the state really changes. */
    fun stateChanged(now: Boolean) {
        synchronized(this) { if (playing == now) return; playing = now }
        raise("state") { JSONObject().put("playing", now) }
    }
    fun played(t: Track, startedAt: Long, listenedMs: Long) = raise("played") { JSONObject().put("track", describe(t)).put("startedAt", startedAt).put("listenedMs", listenedMs) }

    /** Asks one plugin after the other. The text may have any format the player reads. */
    suspend fun lyrics(track: Track): String? {
        for (p in active) {
            val script = p.script ?: continue
            if (!p.givesLyrics && script.ready) continue // one that is still starting may yet offer some
            try { (withTimeout(LONGEST_LYRICS) { script.ask("lyrics", describe(track)) } as? String)?.let { return it } }
            catch (_: TimeoutCancellationException) { p.write(t("查找歌词超时", "Looking for lyrics took too long")) }
        }
        return null
    }

    suspend fun cover(track: Track): ByteArray? {
        for (p in active) {
            val script = p.script ?: continue
            if (!p.givesCovers && script.ready) continue
            try {
                val value = (withTimeout(LONGEST_LYRICS) { script.ask("cover", describe(track)) } as? String)?.trim() ?: continue
                decodeCoverAnswer(value, p.manifest.hosts)?.let { return it }
            } catch (_: TimeoutCancellationException) {
                p.write(t("查找封面超时", "Looking for cover took too long"))
            } catch (e: PluginException) {
                p.write(e.message ?: "$e")
            }
        }
        return null
    }

    internal fun decodeCoverAnswer(value: String, hosts: List<String>): ByteArray? {
        if (value.startsWith("data:image/", ignoreCase = true)) {
            val marker = ";base64,"
            val i = value.indexOf(marker, ignoreCase = true)
            if (i < 0) return null
            return try {
                val b = java.util.Base64.getDecoder().decode(value.substring(i + marker.length))
                if (b.size in 1..2_000_000) b else null
            } catch (_: IllegalArgumentException) { null }
        }
        if (value.startsWith("https://", ignoreCase = true)) return PluginWeb.fetchBytes(value, hosts)
        return null
    }

    suspend fun triggerTimer(p: Plugin, index: Int) { p.script?.ask("timer", JSONObject().put("index", index)) }

    suspend fun run(command: PluginCommand, tracks: List<Track>) { command.plugin.script?.ask("command", JSONObject().put("index", command.index).put("tracks", JSONArray(tracks.map(::describe)))) }

    override fun close() { for (p in all) stop(p) }

    companion object {
        private const val LARGEST_STORAGE = 2_000_000
        private const val LONGEST_LYRICS = 30_000L

        /** What plugins learn about a song. Not where the file is: that is nobody's business. */
        internal fun describe(t: Track) = JSONObject().put("id", t.id).put("title", t.displayTitle).put("artist", t.artist).put("album", t.album).put("albumArtist", t.albumArtist).put("genre", t.genre)
            .put("composer", t.composer).put("year", t.year).put("trackNo", t.trackNo).put("discNo", t.discNo).put("durationMs", t.durationMs).put("codec", t.codec).put("sampleRate", t.sampleRate)
            .put("bitDepth", t.bitDepth).put("bitRate", t.bitRate).put("playCount", t.playCount).put("network", t.isNetwork)
    }
}
