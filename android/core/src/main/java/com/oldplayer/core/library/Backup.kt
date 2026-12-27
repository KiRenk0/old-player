package com.oldplayer.core.library

import com.oldplayer.core.t
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.IOException
import kotlin.math.abs

data class BackupSettings(
    val skin: String? = null, val viz: String? = null, val language: String? = null,
    val eqEnabled: Boolean? = null, val eqPreamp: Double? = null, val eqGains: DoubleArray? = null,
    val replayGain: String? = null, val replayGainPreampDb: Double? = null, val crossfadeSeconds: Double? = null,
    val playbackSpeed: Double? = null, val onlineLyrics: Boolean? = null, val onlineCovers: Boolean? = null,
    val lyricOffsetMs: Int? = null, val shuffle: Boolean? = null, val repeat: String? = null, val wheelClicks: Boolean? = null,
    val showReading: Boolean? = null, val showTranslation: Boolean? = null, val smartMix: Boolean? = null,
    val vizLowRes: Boolean? = null,
)

data class BackupTrackRef(val uri: String, val cueStartMs: Long, val fileName: String, val title: String, val artist: String, val album: String, val durationMs: Long) {
    fun toJson() = JSONObject().apply {
        put("uri", uri); put("cueStartMs", cueStartMs); put("fileName", fileName)
        put("title", title); put("artist", artist); put("album", album); put("durationMs", durationMs)
    }

    companion object {
        fun from(t: Track) = BackupTrackRef(t.uri, t.cueStartMs, Track.nameOf(t.uri), t.title, t.artist, t.album, t.durationMs)
        fun parse(o: JSONObject) = BackupTrackRef(
            o.optString("uri"), o.optLong("cueStartMs"), o.optString("fileName"),
            o.optString("title"), o.optString("artist"), o.optString("album"), o.optLong("durationMs"),
        )
    }
}

data class BackupTrackMeta(val ref: BackupTrackRef, val rating: Int, val playCount: Int, val lastPlayedAt: Long?, val lyricOffsetMs: Int)
data class BackupPlaylist(val name: String, val createdAt: Long, val items: List<BackupTrackRef>)
data class BackupSmartPlaylist(val name: String, val rulesJson: String, val createdAt: Long)
data class BackupHistory(val ref: BackupTrackRef, val playedAt: Long, val listenedMs: Long)

data class BackupData(
    val format: String, val version: Int, val exportedAt: Long, val settings: BackupSettings,
    val tracks: List<BackupTrackMeta>, val playlists: List<BackupPlaylist>,
    val smartPlaylists: List<BackupSmartPlaylist>, val history: List<BackupHistory>,
)

data class BackupRestoreResult(val tracksMatched: Int, val playlistsRestored: Int, val smartPlaylistsRestored: Int, val historyAdded: Int)

object Backup {
    const val FORMAT_NAME = "oldplayer-backup"
    const val CURRENT_VERSION = 1

    fun exportJson(db: LibraryDb, settings: BackupSettings): String {
        val all = db.allTracks()
        val byId = all.associateBy { it.id }
        val root = JSONObject().apply {
            put("format", FORMAT_NAME)
            put("version", CURRENT_VERSION)
            put("exportedAt", System.currentTimeMillis())
            put("settings", JSONObject().apply {
                settings.skin?.let { put("skin", it) }
                settings.viz?.let { put("viz", it) }
                settings.language?.let { put("language", it) }
                settings.eqEnabled?.let { put("eqEnabled", it) }
                settings.eqPreamp?.let { put("eqPreamp", it) }
                settings.eqGains?.let { g -> put("eqGains", JSONArray().also { a -> g.forEach(a::put) }) }
                settings.replayGain?.let { put("replayGain", it) }
                settings.replayGainPreampDb?.let { put("replayGainPreampDb", it) }
                settings.crossfadeSeconds?.let { put("crossfadeSeconds", it) }
                settings.playbackSpeed?.let { put("playbackSpeed", it) }
                settings.onlineLyrics?.let { put("onlineLyrics", it) }
                settings.onlineCovers?.let { put("onlineCovers", it) }
                settings.lyricOffsetMs?.let { put("lyricOffsetMs", it) }
                settings.shuffle?.let { put("shuffle", it) }
                settings.repeat?.let { put("repeat", it) }
                settings.wheelClicks?.let { put("wheelClicks", it) }
                settings.showReading?.let { put("showReading", it) }
                settings.showTranslation?.let { put("showTranslation", it) }
                settings.smartMix?.let { put("smartMix", it) }
                settings.vizLowRes?.let { put("vizLowRes", it) }
            })
            put("tracks", JSONArray().also { arr ->
                for (t in all) if (t.rating > 0 || t.playCount > 0 || t.lastPlayedAt != null || t.lyricOffsetMs != 0)
                    arr.put(JSONObject().apply {
                        put("ref", BackupTrackRef.from(t).toJson())
                        put("rating", t.rating)
                        put("playCount", t.playCount)
                        t.lastPlayedAt?.let { put("lastPlayedAt", it) }
                        put("lyricOffsetMs", t.lyricOffsetMs)
                    })
            })
            put("playlists", JSONArray().also { arr ->
                for (p in db.playlists()) arr.put(JSONObject().apply {
                    put("name", p.name)
                    put("createdAt", System.currentTimeMillis())
                    put("items", JSONArray().also { items -> db.playlistTracks(p.id).forEach { items.put(BackupTrackRef.from(it).toJson()) } })
                })
            })
            put("smartPlaylists", JSONArray().also { arr ->
                for (s in db.smartPlaylists()) arr.put(JSONObject().apply {
                    put("name", s.name); put("rulesJson", s.rulesJson); put("createdAt", s.createdAt)
                })
            })
            put("history", JSONArray().also { arr ->
                for (h in db.allHistory()) {
                    val t = byId[h.trackId] ?: continue
                    arr.put(JSONObject().apply {
                        put("ref", BackupTrackRef.from(t).toJson())
                        put("playedAt", h.playedAt)
                        put("listenedMs", h.listenedMs)
                    })
                }
            })
        }
        return root.toString(2)
    }

    fun parse(json: String): BackupData {
        val o = try { JSONObject(json) } catch (e: JSONException) { throw IOException(t("备份文件格式无效", "Invalid backup file format"), e) }
        val format = o.optString("format")
        if (format != FORMAT_NAME) throw IOException(t("这不是 Old Player 的备份文件", "This is not an Old Player backup file"))
        val version = o.optInt("version", 0)
        if (version > CURRENT_VERSION) throw IOException(t("备份文件版本过新，请先更新 Old Player", "This backup file is from a newer version of Old Player"))

        val s = o.optJSONObject("settings") ?: JSONObject()
        val settings = BackupSettings(
            skin = if (s.has("skin") && !s.isNull("skin")) s.getString("skin") else null,
            viz = if (s.has("viz") && !s.isNull("viz")) s.getString("viz") else null,
            language = if (s.has("language") && !s.isNull("language")) s.getString("language") else null,
            eqEnabled = if (s.has("eqEnabled") && !s.isNull("eqEnabled")) s.getBoolean("eqEnabled") else null,
            eqPreamp = if (s.has("eqPreamp") && !s.isNull("eqPreamp")) s.getDouble("eqPreamp") else null,
            eqGains = s.optJSONArray("eqGains")?.let { a -> DoubleArray(a.length()) { a.getDouble(it) } }?.takeIf { it.size == 10 },
            replayGain = if (s.has("replayGain") && !s.isNull("replayGain")) s.getString("replayGain") else null,
            replayGainPreampDb = if (s.has("replayGainPreampDb") && !s.isNull("replayGainPreampDb")) s.getDouble("replayGainPreampDb") else null,
            crossfadeSeconds = if (s.has("crossfadeSeconds") && !s.isNull("crossfadeSeconds")) s.getDouble("crossfadeSeconds") else null,
            playbackSpeed = if (s.has("playbackSpeed") && !s.isNull("playbackSpeed")) s.getDouble("playbackSpeed") else null,
            onlineLyrics = if (s.has("onlineLyrics") && !s.isNull("onlineLyrics")) s.getBoolean("onlineLyrics") else null,
            onlineCovers = if (s.has("onlineCovers") && !s.isNull("onlineCovers")) s.getBoolean("onlineCovers") else null,
            lyricOffsetMs = if (s.has("lyricOffsetMs") && !s.isNull("lyricOffsetMs")) s.getInt("lyricOffsetMs") else null,
            shuffle = if (s.has("shuffle") && !s.isNull("shuffle")) s.getBoolean("shuffle") else null,
            repeat = if (s.has("repeat") && !s.isNull("repeat")) s.getString("repeat") else null,
            showReading = if (s.isNull("showReading")) null else s.getBoolean("showReading"),
            showTranslation = if (s.isNull("showTranslation")) null else s.getBoolean("showTranslation"),
            smartMix = if (s.isNull("smartMix")) null else s.getBoolean("smartMix"),
            wheelClicks = if (s.has("wheelClicks") && !s.isNull("wheelClicks")) s.getBoolean("wheelClicks") else null,
            vizLowRes = if (s.has("vizLowRes") && !s.isNull("vizLowRes")) s.getBoolean("vizLowRes") else null,
        )

        val tracksArr = o.optJSONArray("tracks") ?: JSONArray()
        val tracks = (0 until tracksArr.length()).map { i ->
            val t = tracksArr.getJSONObject(i)
            BackupTrackMeta(BackupTrackRef.parse(t.getJSONObject("ref")), t.optInt("rating"), t.optInt("playCount"), if (t.isNull("lastPlayedAt")) null else t.optLong("lastPlayedAt"), t.optInt("lyricOffsetMs"))
        }
        val plArr = o.optJSONArray("playlists") ?: JSONArray()
        val playlists = (0 until plArr.length()).map { i ->
            val p = plArr.getJSONObject(i)
            val items = p.optJSONArray("items") ?: JSONArray()
            BackupPlaylist(p.getString("name"), p.optLong("createdAt"), (0 until items.length()).map { j -> BackupTrackRef.parse(items.getJSONObject(j)) })
        }
        val spArr = o.optJSONArray("smartPlaylists") ?: JSONArray()
        val smart = (0 until spArr.length()).map { i ->
            val sp = spArr.getJSONObject(i)
            BackupSmartPlaylist(sp.getString("name"), sp.getString("rulesJson"), sp.optLong("createdAt"))
        }
        val hArr = o.optJSONArray("history") ?: JSONArray()
        val history = (0 until hArr.length()).map { i ->
            val h = hArr.getJSONObject(i)
            BackupHistory(BackupTrackRef.parse(h.getJSONObject("ref")), h.optLong("playedAt"), h.optLong("listenedMs"))
        }
        return BackupData(format, version, o.optLong("exportedAt"), settings, tracks, playlists, smart, history)
    }

    fun restore(db: LibraryDb, data: BackupData): BackupRestoreResult {
        val all = db.allTracks()
        val byUriCue = HashMap<Pair<String, Long>, Track>()
        val byMeta = HashMap<String, MutableList<Track>>()
        val byFile = HashMap<String, MutableList<Track>>()

        for (t in all) {
            byUriCue.putIfAbsent(t.uri.replace('\\', '/').lowercase() to t.cueStartMs, t)
            if (t.title.isNotEmpty()) byMeta.getOrPut("${t.title.trim().lowercase()}\u001f${t.artist.trim().lowercase()}\u001f${t.album.trim().lowercase()}") { ArrayList() }.add(t)
            val f = Track.nameOf(t.uri).lowercase()
            if (f.isNotEmpty()) byFile.getOrPut(f) { ArrayList() }.add(t)
        }

        fun resolve(r: BackupTrackRef): Track? {
            byUriCue[r.uri.replace('\\', '/').lowercase() to r.cueStartMs]?.let { return it }
            if (r.title.isNotEmpty()) {
                byMeta["${r.title.trim().lowercase()}\u001f${r.artist.trim().lowercase()}\u001f${r.album.trim().lowercase()}"]
                    ?.firstOrNull { r.durationMs <= 0 || abs(it.durationMs - r.durationMs) <= 3000 }?.let { return it }
            }
            if (r.fileName.isNotEmpty()) {
                byFile[r.fileName.lowercase()]
                    ?.firstOrNull { r.durationMs <= 0 || abs(it.durationMs - r.durationMs) <= 3000 }?.let { return it }
            }
            return null
        }

        var matched = 0
        for (m in data.tracks) {
            val t = resolve(m.ref) ?: continue
            db.restoreTrackMeta(t.id, m.rating, m.playCount, m.lastPlayedAt, m.lyricOffsetMs)
            matched++
        }

        val existingPl = db.playlists().associate { it.name.lowercase() to db.playlistTracks(it.id).map { t -> t.id } }.toMutableMap()
        var plRestored = 0
        for (p in data.playlists) {
            val ids = p.items.mapNotNull { resolve(it)?.id }
            if (existingPl[p.name.lowercase()] == ids) continue
            val id = db.createPlaylist(p.name)
            if (ids.isNotEmpty()) db.setPlaylist(id, ids)
            existingPl[p.name.lowercase()] = ids
            plRestored++
        }

        val existingSmart = db.smartPlaylists().map { it.name.lowercase() to it.rulesJson }.toMutableSet()
        var smartRestored = 0
        for (s in data.smartPlaylists) {
            if (!existingSmart.add(s.name.lowercase() to s.rulesJson)) continue
            db.createSmartPlaylist(s.name, s.rulesJson, s.createdAt)
            smartRestored++
        }

        val historyRows = data.history.mapNotNull { h -> resolve(h.ref)?.let { HistoryRow(it.id, h.playedAt, h.listenedMs) } }
        val historyAdded = db.importHistory(historyRows)
        return BackupRestoreResult(matched, plRestored, smartRestored, historyAdded)
    }
}
