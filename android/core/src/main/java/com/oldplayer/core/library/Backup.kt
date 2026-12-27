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
    val pitchSemitones: Double? = null, val fadeMs: Int? = null, val smartCrossfade: Boolean? = null, val skipSilence: Boolean? = null, val volumeLimit: Double? = null,
    val rememberPlaces: String? = null, val followCursor: Boolean? = null, val effects: String? = null, val soundPresets: String? = null,
    val lyricScale: Double? = null, val lyricCentered: Boolean? = null, val lyricSpacing: Double? = null, val lyricBlur: Boolean? = null, val lyricGlow: Boolean? = null,
    val meterMode: String? = null, val waveformSeek: Boolean? = null, val wmpLayout: String? = null,
    val coverColor: Boolean? = null, val customFont: String? = null, val darkMode: Boolean? = null, val lowSpecMode: Boolean? = null,
    val songMenu: String? = null, val headsetButtons: String? = null,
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

data class BackupTrackMeta(val ref: BackupTrackRef, val rating: Int, val playCount: Int, val lastPlayedAt: Long?, val lyricOffsetMs: Int,
    val firstPlayedAt: Long? = null, val skipCount: Int = 0, val resumeMs: Long = 0, val bookmarks: List<BackupBookmark> = emptyList(),
    val ownLyrics: String? = null, val ownLyricsAt: Long? = null) {
    fun toJson() = JSONObject().apply {
        put("ref", ref.toJson()); put("rating", rating); put("playCount", playCount)
        lastPlayedAt?.let { put("lastPlayedAt", it) }
        put("lyricOffsetMs", lyricOffsetMs)
        firstPlayedAt?.let { put("firstPlayedAt", it) }
        put("skipCount", skipCount); put("resumeMs", resumeMs)
        if (bookmarks.isNotEmpty()) put("bookmarks", JSONArray().also { a -> for (b in bookmarks) a.put(JSONObject().apply { put("positionMs", b.positionMs); put("name", b.name); put("createdAt", b.createdAt) }) })
        ownLyrics?.let { put("ownLyrics", it); put("ownLyricsAt", ownLyricsAt ?: 0L) }
    }

    companion object {
        fun parse(o: JSONObject): BackupTrackMeta {
            val marks = o.optJSONArray("bookmarks") ?: JSONArray()
            return BackupTrackMeta(BackupTrackRef.parse(o.getJSONObject("ref")), o.optInt("rating"), o.optInt("playCount"), if (o.isNull("lastPlayedAt")) null else o.optLong("lastPlayedAt"), o.optInt("lyricOffsetMs"),
                if (o.isNull("firstPlayedAt")) null else o.optLong("firstPlayedAt"), o.optInt("skipCount"), o.optLong("resumeMs"),
                (0 until marks.length()).map { marks.getJSONObject(it).let { b -> BackupBookmark(b.optLong("positionMs"), b.optString("name"), b.optLong("createdAt")) } },
                if (o.isNull("ownLyrics")) null else o.optString("ownLyrics").ifEmpty { null }, if (o.isNull("ownLyricsAt")) null else o.optLong("ownLyricsAt"))
        }

        /** Leaves out songs there is nothing to remember about. */
        fun allOf(db: LibraryDb, tracks: List<Track>): List<BackupTrackMeta> {
            val marks = db.bookmarks().groupBy { it.trackId }
            val lyrics = db.allOwnLyrics()
            return tracks.mapNotNull { t ->
                val own = marks[t.id].orEmpty().map { BackupBookmark(it.positionMs, it.name, it.createdAt) }
                if (t.rating == 0 && t.playCount == 0 && t.lastPlayedAt == null && t.lyricOffsetMs == 0 && t.skipCount == 0 && t.resumeMs == 0L && own.isEmpty() && t.id !in lyrics) null
                else BackupTrackMeta(BackupTrackRef.from(t), t.rating, t.playCount, t.lastPlayedAt, t.lyricOffsetMs, t.firstPlayedAt, t.skipCount, t.resumeMs, own, lyrics[t.id]?.first, lyrics[t.id]?.second)
            }
        }
    }
}
data class BackupBookmark(val positionMs: Long, val name: String, val createdAt: Long)
data class BackupPlaylist(val name: String, val createdAt: Long, val items: List<BackupTrackRef>, val folder: String? = null) {
    fun toJson() = JSONObject().apply {
        put("name", name); put("createdAt", createdAt)
        put("items", JSONArray().also { a -> items.forEach { a.put(it.toJson()) } })
        folder?.let { put("folder", it) }
    }
    companion object {
        fun parse(o: JSONObject): BackupPlaylist {
            val items = o.optJSONArray("items") ?: JSONArray()
            return BackupPlaylist(o.getString("name"), o.optLong("createdAt"), (0 until items.length()).map { BackupTrackRef.parse(items.getJSONObject(it)) }, if (o.isNull("folder")) null else o.optString("folder"))
        }
    }
}
data class BackupSmartPlaylist(val name: String, val rulesJson: String, val createdAt: Long, val folder: String? = null) {
    fun toJson() = JSONObject().apply { put("name", name); put("rulesJson", rulesJson); put("createdAt", createdAt); folder?.let { put("folder", it) } }
    companion object { fun parse(o: JSONObject) = BackupSmartPlaylist(o.getString("name"), o.getString("rulesJson"), o.optLong("createdAt"), if (o.isNull("folder")) null else o.optString("folder")) }
}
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
                settings.pitchSemitones?.let { put("pitchSemitones", it) }
                settings.fadeMs?.let { put("fadeMs", it) }
                settings.smartCrossfade?.let { put("smartCrossfade", it) }
                settings.skipSilence?.let { put("skipSilence", it) }
                settings.volumeLimit?.let { put("volumeLimit", it) }
                settings.rememberPlaces?.let { put("rememberPlaces", it) }
                settings.followCursor?.let { put("followCursor", it) }
                settings.effects?.let { put("effects", it) }
                settings.soundPresets?.let { put("soundPresets", it) }
                settings.lyricScale?.let { put("lyricScale", it) }
                settings.lyricCentered?.let { put("lyricCentered", it) }
                settings.lyricSpacing?.let { put("lyricSpacing", it) }
                settings.lyricBlur?.let { put("lyricBlur", it) }
                settings.lyricGlow?.let { put("lyricGlow", it) }
                settings.meterMode?.let { put("meterMode", it) }
                settings.waveformSeek?.let { put("waveformSeek", it) }
                settings.wmpLayout?.let { put("wmpLayout", it) }
                settings.coverColor?.let { put("coverColor", it) }
                settings.customFont?.let { put("customFont", it) }
                settings.darkMode?.let { put("darkMode", it) }
                settings.lowSpecMode?.let { put("lowSpecMode", it) }
                settings.songMenu?.let { put("songMenu", it) }
                settings.headsetButtons?.let { put("headsetButtons", it) }
            })
            val (playlists, smart) = lists(db)
            put("tracks", JSONArray().also { arr -> for (t in BackupTrackMeta.allOf(db, all)) arr.put(t.toJson()) })
            put("playlists", JSONArray().also { arr -> for (p in playlists) arr.put(p.toJson()) })
            put("smartPlaylists", JSONArray().also { arr -> for (s in smart) arr.put(s.toJson()) })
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

    internal fun lists(db: LibraryDb): Pair<List<BackupPlaylist>, List<BackupSmartPlaylist>> {
        val folders = db.playlistFolders().associate { it.id to it.name }
        return db.playlists().map { p -> BackupPlaylist(p.name, System.currentTimeMillis(), db.playlistTracks(p.id).map(BackupTrackRef::from), folders[p.folderId]) } to
            db.smartPlaylists().map { BackupSmartPlaylist(it.name, it.rulesJson, it.createdAt, folders[it.folderId]) }
    }

    fun parse(json: String): BackupData {
        val o = try { JSONObject(json) } catch (e: JSONException) { throw IOException(t("备份文件格式无效", "Invalid backup file format"), e) }
        val format = o.optString("format")
        if (format != FORMAT_NAME) throw IOException(t("这不是 Old Player 的备份文件", "This is not an Old Player backup file"))
        val version = o.optInt("version", 0)
        if (version > CURRENT_VERSION) throw IOException(t("备份文件版本过新，请先更新 Old Player", "This backup file is from a newer version of Old Player"))

        val s = o.optJSONObject("settings") ?: JSONObject()
        fun switch(name: String, old: String): Boolean? = when {
            !s.isNull(name) -> s.getBoolean(name)
            !s.isNull(old) -> s.getBoolean(old)
            else -> null
        }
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
            showReading = switch("showReading", "lyricRoman"),
            showTranslation = switch("showTranslation", "lyricTranslation"),
            smartMix = if (s.isNull("smartMix")) null else s.getBoolean("smartMix"),
            wheelClicks = if (s.has("wheelClicks") && !s.isNull("wheelClicks")) s.getBoolean("wheelClicks") else null,
            vizLowRes = if (s.has("vizLowRes") && !s.isNull("vizLowRes")) s.getBoolean("vizLowRes") else null,
            pitchSemitones = if (s.has("pitchSemitones") && !s.isNull("pitchSemitones")) s.getDouble("pitchSemitones") else null,
            fadeMs = if (s.has("fadeMs") && !s.isNull("fadeMs")) s.getInt("fadeMs") else null,
            smartCrossfade = if (s.has("smartCrossfade") && !s.isNull("smartCrossfade")) s.getBoolean("smartCrossfade") else null,
            skipSilence = if (s.has("skipSilence") && !s.isNull("skipSilence")) s.getBoolean("skipSilence") else null,
            volumeLimit = if (s.has("volumeLimit") && !s.isNull("volumeLimit")) s.getDouble("volumeLimit") else null,
            rememberPlaces = if (s.has("rememberPlaces") && !s.isNull("rememberPlaces")) s.getString("rememberPlaces") else null,
            followCursor = if (s.has("followCursor") && !s.isNull("followCursor")) s.getBoolean("followCursor") else null,
            effects = if (s.has("effects") && !s.isNull("effects")) s.getString("effects") else null,
            soundPresets = if (s.has("soundPresets") && !s.isNull("soundPresets")) s.getString("soundPresets") else null,
            lyricScale = if (s.has("lyricScale") && !s.isNull("lyricScale")) s.getDouble("lyricScale") else null,
            lyricCentered = if (s.has("lyricCentered") && !s.isNull("lyricCentered")) s.getBoolean("lyricCentered") else null,
            lyricSpacing = if (s.has("lyricSpacing") && !s.isNull("lyricSpacing")) s.getDouble("lyricSpacing") else null,
            lyricBlur = if (s.has("lyricBlur") && !s.isNull("lyricBlur")) s.getBoolean("lyricBlur") else null,
            lyricGlow = if (s.has("lyricGlow") && !s.isNull("lyricGlow")) s.getBoolean("lyricGlow") else null,
            meterMode = if (s.has("meterMode") && !s.isNull("meterMode")) s.getString("meterMode") else null,
            waveformSeek = if (s.has("waveformSeek") && !s.isNull("waveformSeek")) s.getBoolean("waveformSeek") else null,
            wmpLayout = if (s.has("wmpLayout") && !s.isNull("wmpLayout")) s.getString("wmpLayout") else null,
            coverColor = if (s.has("coverColor") && !s.isNull("coverColor")) s.getBoolean("coverColor") else null,
            customFont = if (s.has("customFont") && !s.isNull("customFont")) s.getString("customFont") else null,
            darkMode = if (s.has("darkMode") && !s.isNull("darkMode")) s.getBoolean("darkMode") else null,
            lowSpecMode = if (s.has("lowSpecMode") && !s.isNull("lowSpecMode")) s.getBoolean("lowSpecMode") else null,
            songMenu = if (s.has("songMenu") && !s.isNull("songMenu")) s.getString("songMenu") else null,
            headsetButtons = if (s.has("headsetButtons") && !s.isNull("headsetButtons")) s.getString("headsetButtons") else null,
        )

        val tracksArr = o.optJSONArray("tracks") ?: JSONArray()
        val tracks = (0 until tracksArr.length()).map { i ->
            BackupTrackMeta.parse(tracksArr.getJSONObject(i))
        }
        val plArr = o.optJSONArray("playlists") ?: JSONArray()
        val playlists = (0 until plArr.length()).map { i ->
            BackupPlaylist.parse(plArr.getJSONObject(i))
        }
        val spArr = o.optJSONArray("smartPlaylists") ?: JSONArray()
        val smart = (0 until spArr.length()).map { i ->
            BackupSmartPlaylist.parse(spArr.getJSONObject(i))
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
            db.restoreTrackMeta(t.id, m.rating, m.playCount, m.lastPlayedAt, m.lyricOffsetMs, m.firstPlayedAt, m.skipCount, m.resumeMs)
            for (b in m.bookmarks) db.addBookmark(t.id, b.positionMs, b.name, b.createdAt)
            m.ownLyrics?.let { db.setOwnLyrics(t.id, it, m.ownLyricsAt ?: 0L) }
            matched++
        }

        val folders = db.playlistFolders().associateTo(HashMap()) { it.name.lowercase() to it.id }
        fun putInFolder(id: Long, smart: Boolean, folder: String?) {
            if (!folder.isNullOrEmpty()) db.movePlaylist(id, smart, folders.getOrPut(folder.lowercase()) { db.createPlaylistFolder(folder) })
        }

        val existingPl = db.playlists().associate { it.name.lowercase() to db.playlistTracks(it.id).map { t -> t.id } }.toMutableMap()
        var plRestored = 0
        for (p in data.playlists) {
            val ids = p.items.mapNotNull { resolve(it)?.id }
            if (existingPl[p.name.lowercase()] == ids) continue
            val id = db.createPlaylist(p.name)
            if (ids.isNotEmpty()) db.setPlaylist(id, ids)
            putInFolder(id, false, p.folder)
            existingPl[p.name.lowercase()] = ids
            plRestored++
        }

        val existingSmart = db.smartPlaylists().map { it.name.lowercase() to it.rulesJson }.toMutableSet()
        var smartRestored = 0
        for (s in data.smartPlaylists) {
            if (!existingSmart.add(s.name.lowercase() to s.rulesJson)) continue
            putInFolder(db.createSmartPlaylist(s.name, s.rulesJson, s.createdAt), true, s.folder)
            smartRestored++
        }

        val historyRows = data.history.mapNotNull { h -> resolve(h.ref)?.let { HistoryRow(it.id, h.playedAt, h.listenedMs) } }
        val historyAdded = db.importHistory(historyRows)
        return BackupRestoreResult(matched, plRestored, smartRestored, historyAdded)
    }
}
