package com.oldplayer.core.sources

import com.oldplayer.core.ErrorLog
import com.oldplayer.core.library.PlayStat
import com.oldplayer.core.library.Track
import okhttp3.FormBody
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.security.MessageDigest
import java.util.TreeMap
import java.util.concurrent.TimeUnit

data class LastFmConfig(
    val enabled: Boolean,
    val nowPlaying: Boolean,
    val apiKey: String,
    val apiSecret: String,
    val username: String,
    val sessionKey: String,
) {
    val hasReadCredentials get() = apiKey.isNotEmpty() && username.isNotEmpty()
    val hasWriteCredentials get() = enabled && apiKey.isNotEmpty() && apiSecret.isNotEmpty() && sessionKey.isNotEmpty()
    override fun toString() = "LastFmConfig(enabled=$enabled, username=$username)"
}

data class LastFmScrobble(
    val artist: String,
    val track: String,
    val album: String,
    val timestampSec: Long,
    val durationSec: Int,
    val trackNo: Int,
)

data class LastFmRecentTrack(
    val artist: String,
    val track: String,
    val album: String,
    val playedAtSec: Long,
    val nowPlaying: Boolean,
)

data class LastFmStats(
    val user: String,
    val totalScrobbles: Long,
    val period: String,
    val topArtists: List<PlayStat>,
    val topTracks: List<PlayStat>,
    val topAlbums: List<PlayStat>,
    val recentTracks: List<LastFmRecentTrack>,
    val fetchedAtMs: Long,
)

data class LastFmFlushResult(val submitted: Int, val remaining: Int, val error: String?)

class LastFmException(val code: Int, message: String) : IOException(message) {
    val isAuthError get() = code == 4 || code == 9 || code == 10 || code == 26
}

/** Last.fm API 2.0 client. Disabled by default until configured and turned on by the user. */
class LastFmClient(
    private val http: OkHttpClient = defaultClient(),
    private val baseUrl: String = DEFAULT_BASE_URL,
) {
    fun authenticate(apiKey: String, apiSecret: String, username: String, password: String): Pair<String, String> {
        val params = linkedMapOf(
            "method" to "auth.getMobileSession",
            "api_key" to apiKey,
            "username" to username,
            "password" to password,
        )
        val obj = postSigned(params, apiSecret)
        val session = obj.getJSONObject("session")
        return session.getString("key") to session.optString("name", username)
    }

    fun updateNowPlaying(config: LastFmConfig, track: Track) {
        if (!config.hasWriteCredentials || !config.nowPlaying) return
        if (track.artist.isBlank() || track.title.isBlank()) return
        val params = linkedMapOf(
            "method" to "track.updateNowPlaying",
            "api_key" to config.apiKey,
            "sk" to config.sessionKey,
            "artist" to track.artist,
            "track" to track.title,
        )
        if (track.album.isNotEmpty()) params["album"] = track.album
        if (track.durationMs > 0) params["duration"] = (track.durationMs / 1000).toString()
        if (track.trackNo > 0) params["trackNumber"] = track.trackNo.toString()
        postSigned(params, config.apiSecret)
    }

    fun scrobbleBatch(config: LastFmConfig, batch: List<LastFmScrobble>): Int {
        if (batch.isEmpty()) return 0
        val count = minOf(50, batch.size)
        val params = linkedMapOf(
            "method" to "track.scrobble",
            "api_key" to config.apiKey,
            "sk" to config.sessionKey,
        )
        for (i in 0 until count) {
            val s = batch[i]
            params["artist[$i]"] = s.artist
            params["track[$i]"] = s.track
            params["timestamp[$i]"] = s.timestampSec.toString()
            if (s.album.isNotEmpty()) params["album[$i]"] = s.album
            if (s.durationSec > 0) params["duration[$i]"] = s.durationSec.toString()
            if (s.trackNo > 0) params["trackNumber[$i]"] = s.trackNo.toString()
        }
        postSigned(params, config.apiSecret)
        return count
    }

    fun fetchStats(apiKey: String, username: String, period: String = "1month", limit: Int = 10): LastFmStats {
        val userObj = get(mapOf("method" to "user.getInfo", "user" to username, "api_key" to apiKey)).optJSONObject("user")
        val artistsObj = get(mapOf("method" to "user.getTopArtists", "user" to username, "period" to period, "limit" to limit.toString(), "api_key" to apiKey))
        val tracksObj = get(mapOf("method" to "user.getTopTracks", "user" to username, "period" to period, "limit" to limit.toString(), "api_key" to apiKey))
        val albumsObj = get(mapOf("method" to "user.getTopAlbums", "user" to username, "period" to period, "limit" to limit.toString(), "api_key" to apiKey))
        val recentObj = get(mapOf("method" to "user.getRecentTracks", "user" to username, "limit" to limit.toString(), "api_key" to apiKey))

        val name = userObj?.optString("name", username)?.ifEmpty { username } ?: username
        val total = readLong(userObj, "playcount")
        return LastFmStats(
            user = name,
            totalScrobbles = total,
            period = period,
            topArtists = parseRanked(artistsObj, "topartists", "artist", includeArtist = false),
            topTracks = parseRanked(tracksObj, "toptracks", "track", includeArtist = true),
            topAlbums = parseRanked(albumsObj, "topalbums", "album", includeArtist = true),
            recentTracks = parseRecent(recentObj),
            fetchedAtMs = System.currentTimeMillis(),
        )
    }

    private fun postSigned(params: MutableMap<String, String>, apiSecret: String): JSONObject {
        params["api_sig"] = sign(params, apiSecret)
        params["format"] = "json"
        val form = FormBody.Builder().apply { for ((k, v) in params) add(k, v) }.build()
        val req = Request.Builder().url(baseUrl).post(form).build()
        http.newCall(req).execute().use { resp ->
            return parseAndCheck(resp.body?.string().orEmpty(), resp.code)
        }
    }

    private fun get(params: Map<String, String>): JSONObject {
        val url = baseUrl.toHttpUrl().newBuilder().apply {
            for ((k, v) in params) addQueryParameter(k, v)
            addQueryParameter("format", "json")
        }.build()
        val req = Request.Builder().url(url).get().build()
        http.newCall(req).execute().use { resp ->
            return parseAndCheck(resp.body?.string().orEmpty(), resp.code)
        }
    }

    private fun parseAndCheck(body: String, status: Int): JSONObject {
        val obj = try { JSONObject(body) } catch (e: JSONException) { throw IOException("Last.fm HTTP $status: invalid JSON", e) }
        if (obj.has("error")) {
            val code = obj.optInt("error", status)
            val msg = obj.optString("message", "Last.fm error $code")
            throw LastFmException(code, msg)
        }
        if (status !in 200..299) throw IOException("Last.fm HTTP $status")
        return obj
    }

    private fun parseRanked(root: JSONObject, container: String, itemKey: String, includeArtist: Boolean): List<PlayStat> {
        val box = root.optJSONObject(container) ?: return emptyList()
        val out = ArrayList<PlayStat>()
        for (item in oneOrMany(box.opt(itemKey))) {
            val title = item.optString("name", "")
            if (title.isEmpty()) continue
            val artist = if (includeArtist) readArtist(item) else ""
            val label = if (artist.isNotEmpty()) "$artist - $title" else title
            val plays = readLong(item, "playcount").coerceIn(0L, Int.MAX_VALUE.toLong()).toInt()
            val durationMs = readLong(item, "duration") * 1000L
            out.add(PlayStat(label, plays, durationMs * plays))
        }
        return out
    }

    private fun parseRecent(root: JSONObject): List<LastFmRecentTrack> {
        val box = root.optJSONObject("recenttracks") ?: return emptyList()
        val out = ArrayList<LastFmRecentTrack>()
        for (item in oneOrMany(box.opt("track"))) {
            val title = item.optString("name", "")
            if (title.isEmpty()) continue
            val artist = readArtist(item)
            val album = readTextObject(item, "album")
            val nowPlaying = item.optJSONObject("@attr")?.let { it.optString("nowplaying") == "true" || it.optBoolean("nowplaying") } == true
            val playedAt = item.optJSONObject("date")?.let { readLong(it, "uts") } ?: 0L
            out.add(LastFmRecentTrack(artist, title, album, playedAt, nowPlaying))
        }
        return out
    }

    private fun oneOrMany(node: Any?): List<JSONObject> = when (node) {
        is JSONArray -> (0 until node.length()).mapNotNull { node.optJSONObject(it) }
        is JSONObject -> listOf(node)
        else -> emptyList()
    }

    private fun readTextObject(obj: JSONObject, key: String): String = when (val v = obj.opt(key)) {
        is String -> v
        is JSONObject -> v.optString("#text", "")
        else -> ""
    }

    private fun readArtist(obj: JSONObject): String = when (val v = obj.opt("artist")) {
        is String -> v
        is JSONObject -> v.optString("name", "").ifEmpty { v.optString("#text", "") }
        else -> ""
    }

    private fun readLong(obj: JSONObject?, key: String): Long {
        if (obj == null || !obj.has(key)) return 0L
        return when (val v = obj.opt(key)) {
            is Number -> v.toLong()
            is String -> v.toLongOrNull() ?: 0L
            else -> 0L
        }
    }

    companion object {
        const val DEFAULT_BASE_URL = "https://ws.audioscrobbler.com/2.0/"

        private fun defaultClient() = OkHttpClient.Builder()
            .connectTimeout(15, TimeUnit.SECONDS)
            .readTimeout(15, TimeUnit.SECONDS)
            .writeTimeout(15, TimeUnit.SECONDS)
            .build()

        fun sign(params: Map<String, String>, apiSecret: String): String {
            val sorted = TreeMap<String, String>()
            for ((k, v) in params) if (k != "format" && k != "callback") sorted[k] = v
            val raw = buildString {
                for ((k, v) in sorted) append(k).append(v)
                append(apiSecret)
            }
            val digest = MessageDigest.getInstance("MD5").digest(raw.toByteArray(Charsets.UTF_8))
            return digest.joinToString("") { "%02x".format(it) }
        }
    }
}

/** Persistent offline queue + batching scrobbler for Last.fm (max 1000 pending items). */
class LastFmScrobbler(
    private val queueFile: File,
    private val client: LastFmClient = LastFmClient(),
) {
    private val gate = Any()
    private val flushGate = Any()

    val pendingCount: Int get() = loadQueue().size

    fun loadQueue(): MutableList<LastFmScrobble> = synchronized(gate) {
        if (!queueFile.exists()) return ArrayList()
        return try {
            val arr = JSONArray(queueFile.readText())
            (0 until arr.length()).mapNotNull { i ->
                val o = arr.optJSONObject(i) ?: return@mapNotNull null
                LastFmScrobble(
                    artist = o.optString("artist"),
                    track = o.optString("track"),
                    album = o.optString("album"),
                    timestampSec = o.optLong("ts"),
                    durationSec = o.optInt("dur"),
                    trackNo = o.optInt("no"),
                )
            }.toMutableList()
        } catch (_: IOException) { ArrayList() } catch (_: JSONException) { ArrayList() }
    }

    private fun saveQueue(queue: List<LastFmScrobble>) = synchronized(gate) {
        queueFile.parentFile?.mkdirs()
        val trimmed = if (queue.size > MAX_QUEUE) queue.takeLast(MAX_QUEUE) else queue
        val arr = JSONArray()
        for (s in trimmed) {
            arr.put(JSONObject().apply {
                put("artist", s.artist)
                put("track", s.track)
                put("album", s.album)
                put("ts", s.timestampSec)
                put("dur", s.durationSec)
                put("no", s.trackNo)
            })
        }
        val tmp = File(queueFile.parentFile, "${queueFile.name}.tmp")
        tmp.writeText(arr.toString())
        if (!tmp.renameTo(queueFile)) {
            queueFile.writeText(arr.toString())
            tmp.delete()
        }
    }

    fun onTrackStarted(config: LastFmConfig, track: Track) {
        if (!config.hasWriteCredentials || !config.nowPlaying) return
        try { client.updateNowPlaying(config, track) }
        catch (e: Exception) { ErrorLog.write("lastfm", e.message ?: "$e", e) }
    }

    fun enqueueAndFlush(config: LastFmConfig, track: Track, startedAtMs: Long): LastFmFlushResult {
        if (!config.enabled) return LastFmFlushResult(0, pendingCount, null)
        if (track.artist.isBlank() || track.title.isBlank()) return LastFmFlushResult(0, pendingCount, null)
        if (track.durationMs in 1L..29_999L) return LastFmFlushResult(0, pendingCount, null)

        synchronized(gate) {
            val list = loadQueue()
            list.add(LastFmScrobble(
                artist = track.artist,
                track = track.title,
                album = track.album,
                timestampSec = startedAtMs / 1000L,
                durationSec = if (track.durationMs > 0) (track.durationMs / 1000L).toInt() else 0,
                trackNo = track.trackNo,
            ))
            saveQueue(list)
        }
        return flush(config)
    }

    fun flush(config: LastFmConfig): LastFmFlushResult {
        if (!config.hasWriteCredentials) return LastFmFlushResult(0, pendingCount, null)
        synchronized(flushGate) {
            var submitted = 0
            while (true) {
                val queue = loadQueue()
                if (queue.isEmpty()) return LastFmFlushResult(submitted, 0, null)
                val batch = queue.take(BATCH_SIZE)
                try {
                    val sent = client.scrobbleBatch(config, batch)
                    synchronized(gate) {
                        val latest = loadQueue()
                        val keep = if (sent >= latest.size) emptyList() else latest.drop(sent)
                        saveQueue(keep)
                    }
                    submitted += sent
                } catch (e: LastFmException) {
                    ErrorLog.write("lastfm", "Auth/API error ${e.code}: ${e.message}", e)
                    return LastFmFlushResult(submitted, loadQueue().size, e.message)
                } catch (e: Exception) {
                    ErrorLog.write("lastfm", e.message ?: "$e", e)
                    return LastFmFlushResult(submitted, loadQueue().size, e.message)
                }
            }
        }
    }

    companion object {
        const val MAX_QUEUE = 1000
        private const val BATCH_SIZE = 50
    }
}
