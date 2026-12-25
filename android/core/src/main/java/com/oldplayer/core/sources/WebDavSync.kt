package com.oldplayer.core.sources

import com.oldplayer.core.library.*
import com.oldplayer.core.t
import okhttp3.Credentials
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.IOException
import java.util.concurrent.TimeUnit

data class SyncSnapshot(
    val format: String, val version: Int, val updatedAt: Long,
    val tracks: List<BackupTrackMeta>, val playlists: List<BackupPlaylist>,
    val smartPlaylists: List<BackupSmartPlaylist>, val history: List<BackupHistory>,
)

data class SyncSummary(val tracksMerged: Int, val playlistsMerged: Int, val smartPlaylistsMerged: Int, val historyAdded: Int)

/** Syncs playlists, ratings, play counts, lyric offsets and history via the user's own WebDAV server. */
object WebDavSync {
    const val FORMAT_NAME = "oldplayer-sync"
    const val CURRENT_VERSION = 1
    const val DEFAULT_FILE = "oldplayer-sync.json"

    private val http by lazy { OkHttpClient.Builder().callTimeout(25, TimeUnit.SECONDS).build() }

    private fun trackKey(r: BackupTrackRef): String =
        if (r.title.isNotEmpty()) "m:${r.title.trim().lowercase()}\u001f${r.artist.trim().lowercase()}\u001f${r.durationMs / 3000}"
        else "f:${r.fileName.lowercase()}\u001f${r.durationMs / 3000}"

    fun exportLocal(db: LibraryDb): SyncSnapshot {
        val all = db.allTracks()
        val byId = all.associateBy { it.id }
        val tracks = all.filter { it.rating > 0 || it.playCount > 0 || it.lastPlayedAt != null || it.lyricOffsetMs != 0 }
            .map { BackupTrackMeta(BackupTrackRef.from(it), it.rating, it.playCount, it.lastPlayedAt, it.lyricOffsetMs) }
        val playlists = db.playlists().map { p -> BackupPlaylist(p.name, System.currentTimeMillis(), db.playlistTracks(p.id).map(BackupTrackRef::from)) }
        val smart = db.smartPlaylists().map { BackupSmartPlaylist(it.name, it.rulesJson, it.createdAt) }
        val history = db.allHistory().mapNotNull { h -> byId[h.trackId]?.let { BackupHistory(BackupTrackRef.from(it), h.playedAt, h.listenedMs) } }
        return SyncSnapshot(FORMAT_NAME, CURRENT_VERSION, System.currentTimeMillis(), tracks, playlists, smart, history)
    }

    fun merge(local: SyncSnapshot, remote: SyncSnapshot?): SyncSnapshot {
        if (remote == null) return local
        val trackMap = LinkedHashMap<String, BackupTrackMeta>()
        for (t in local.tracks) trackMap[trackKey(t.ref)] = t
        for (r in remote.tracks) {
            val k = trackKey(r.ref)
            val l = trackMap[k]
            if (l == null) { trackMap[k] = r; continue }
            val rating = when {
                r.rating > 0 && l.rating == 0 -> r.rating
                l.rating > 0 && r.rating == 0 -> l.rating
                (r.lastPlayedAt ?: 0L) > (l.lastPlayedAt ?: 0L) -> r.rating
                else -> l.rating
            }
            val offset = if (r.lyricOffsetMs != 0 && l.lyricOffsetMs == 0) r.lyricOffsetMs else l.lyricOffsetMs
            val last = listOfNotNull(l.lastPlayedAt, r.lastPlayedAt).maxOrNull()
            trackMap[k] = l.copy(rating = rating, playCount = maxOf(l.playCount, r.playCount), lastPlayedAt = last, lyricOffsetMs = offset)
        }

        val plMap = LinkedHashMap<String, BackupPlaylist>()
        for (p in local.playlists) plMap[p.name.lowercase()] = p
        for (r in remote.playlists) {
            val l = plMap[r.name.lowercase()]
            if (l == null) { plMap[r.name.lowercase()] = r; continue }
            val seen = l.items.map(::trackKey).toMutableSet()
            val merged = l.items.toMutableList()
            for (item in r.items) if (seen.add(trackKey(item))) merged.add(item)
            plMap[r.name.lowercase()] = l.copy(items = merged)
        }

        val smartMap = LinkedHashMap<String, BackupSmartPlaylist>()
        for (s in local.smartPlaylists) smartMap[s.name.lowercase()] = s
        for (r in remote.smartPlaylists) {
            val l = smartMap[r.name.lowercase()]
            if (l == null || r.createdAt > l.createdAt) smartMap[r.name.lowercase()] = r
        }

        val histMap = LinkedHashMap<Pair<String, Long>, BackupHistory>()
        for (h in local.history + remote.history) histMap.putIfAbsent(trackKey(h.ref) to h.playedAt, h)

        return SyncSnapshot(FORMAT_NAME, CURRENT_VERSION, System.currentTimeMillis(),
            trackMap.values.toList(), plMap.values.toList(), smartMap.values.toList(), histMap.values.sortedBy { it.playedAt })
    }

    fun serialize(s: SyncSnapshot): String = JSONObject().apply {
        put("format", s.format); put("version", s.version); put("updatedAt", s.updatedAt)
        put("tracks", JSONArray().also { arr ->
            for (t in s.tracks) arr.put(JSONObject().apply {
                put("ref", t.ref.toJson()); put("rating", t.rating); put("playCount", t.playCount)
                t.lastPlayedAt?.let { put("lastPlayedAt", it) }; put("lyricOffsetMs", t.lyricOffsetMs)
            })
        })
        put("playlists", JSONArray().also { arr ->
            for (p in s.playlists) arr.put(JSONObject().apply {
                put("name", p.name); put("createdAt", p.createdAt)
                put("items", JSONArray().also { i -> p.items.forEach { i.put(it.toJson()) } })
            })
        })
        put("smartPlaylists", JSONArray().also { arr ->
            for (sp in s.smartPlaylists) arr.put(JSONObject().apply { put("name", sp.name); put("rulesJson", sp.rulesJson); put("createdAt", sp.createdAt) })
        })
        put("history", JSONArray().also { arr ->
            for (h in s.history) arr.put(JSONObject().apply { put("ref", h.ref.toJson()); put("playedAt", h.playedAt); put("listenedMs", h.listenedMs) })
        })
    }.toString(2)

    fun parse(json: String?): SyncSnapshot? {
        if (json.isNullOrBlank()) return null
        val o = try { JSONObject(json) } catch (e: JSONException) { throw IOException(t("远端同步文件格式无效", "Invalid remote sync file format"), e) }
        if (o.optString("format") != FORMAT_NAME) throw IOException(t("远端同步文件格式无效", "Invalid remote sync file format"))
        val tracks = (o.optJSONArray("tracks") ?: JSONArray()).let { a -> (0 until a.length()).map { i ->
            val x = a.getJSONObject(i)
            BackupTrackMeta(BackupTrackRef.parse(x.getJSONObject("ref")), x.optInt("rating"), x.optInt("playCount"), if (x.isNull("lastPlayedAt")) null else x.optLong("lastPlayedAt"), x.optInt("lyricOffsetMs"))
        } }
        val playlists = (o.optJSONArray("playlists") ?: JSONArray()).let { a -> (0 until a.length()).map { i ->
            val x = a.getJSONObject(i); val items = x.optJSONArray("items") ?: JSONArray()
            BackupPlaylist(x.getString("name"), x.optLong("createdAt"), (0 until items.length()).map { BackupTrackRef.parse(items.getJSONObject(it)) })
        } }
        val smart = (o.optJSONArray("smartPlaylists") ?: JSONArray()).let { a -> (0 until a.length()).map { i ->
            val x = a.getJSONObject(i); BackupSmartPlaylist(x.getString("name"), x.getString("rulesJson"), x.optLong("createdAt"))
        } }
        val history = (o.optJSONArray("history") ?: JSONArray()).let { a -> (0 until a.length()).map { i ->
            val x = a.getJSONObject(i); BackupHistory(BackupTrackRef.parse(x.getJSONObject("ref")), x.optLong("playedAt"), x.optLong("listenedMs"))
        } }
        return SyncSnapshot(FORMAT_NAME, o.optInt("version", 1), o.optLong("updatedAt"), tracks, playlists, smart, history)
    }

    fun sync(
        db: LibraryDb, folderUrl: String, user: String, password: String,
        get: ((String) -> String?)? = null, put: ((String, String) -> Unit)? = null,
    ): SyncSummary {
        val url = folderUrl.trim().trimEnd('/') + "/" + DEFAULT_FILE
        val auth = if (user.isNotBlank()) Credentials.basic(user, password) else null
        val remoteJson = if (get != null) get(url) else {
            val req = Request.Builder().url(url).apply { if (auth != null) header("Authorization", auth) }.build()
            http.newCall(req).execute().use { r ->
                if (r.code == 404) null
                else if (r.isSuccessful) r.body.string()
                else throw IOException(t("同步读取失败 (${r.code})", "Sync GET failed (${r.code})"))
            }
        }
        val remote = parse(remoteJson)
        val merged = merge(exportLocal(db), remote)
        val applied = Backup.restore(db, BackupData(Backup.FORMAT_NAME, Backup.CURRENT_VERSION, merged.updatedAt, BackupSettings(),
            merged.tracks, merged.playlists, merged.smartPlaylists, merged.history))
        val payload = serialize(merged)
        if (put != null) put(url, payload) else {
            val req = Request.Builder().url(url).put(payload.toRequestBody("application/json; charset=utf-8".toMediaType()))
                .apply { if (auth != null) header("Authorization", auth) }.build()
            http.newCall(req).execute().use { r ->
                if (!r.isSuccessful) throw IOException(t("同步写入失败 (${r.code})", "Sync PUT failed (${r.code})"))
            }
        }
        return SyncSummary(applied.tracksMatched, applied.playlistsRestored, applied.smartPlaylistsRestored, applied.historyAdded)
    }
}
