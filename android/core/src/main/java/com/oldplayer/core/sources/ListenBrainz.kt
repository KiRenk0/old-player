package com.oldplayer.core.sources

import com.oldplayer.core.library.Track
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONArray
import org.json.JSONObject

data class ListenBrainzConfig(val enabled: Boolean = false, val username: String = "", val token: String = "")
data class PendingListen(val artist: String, val title: String, val album: String, val durationMs: Long, val listenedAtSec: Long)

/** Built-in ListenBrainz client (strictly off by default) with offline retry queue. */
class ListenBrainzClient(private val apiBase: String = "https://api.listenbrainz.org", private val http: OkHttpClient = Net.client()) {
    fun submit(token: String, payloadJson: String) {
        val req = Request.Builder()
            .url("${apiBase.trimEnd('/')}/1/submit-listens")
            .header("Authorization", "Token $token")
            .post(payloadJson.toRequestBody("application/json; charset=utf-8".toMediaType()))
            .build()
        http.newCall(req).execute().use { if (!it.isSuccessful) throw RefusedException("ListenBrainz HTTP ${it.code}") }
    }

    fun flushQueue(token: String, queue: List<PendingListen>): Pair<Int, List<PendingListen>> {
        var submitted = 0
        val remaining = mutableListOf<PendingListen>()
        for (item in queue) {
            try {
                submit(token, buildPayloadJson("single", item.artist, item.title, item.album, item.durationMs, item.listenedAtSec))
                submitted++
            } catch (_: Exception) {
                remaining.add(item)
            }
        }
        return submitted to remaining
    }

    companion object {
        fun buildPayloadJson(listenType: String, track: Track, listenedAtSec: Long = 0L): String =
            buildPayloadJson(listenType, track.displayArtist, track.displayTitle, track.displayAlbum, track.durationMs, listenedAtSec)

        fun buildPayloadJson(listenType: String, artist: String, title: String, album: String, durationMs: Long, listenedAtSec: Long = 0L): String {
            val meta = JSONObject().apply {
                put("artist_name", artist)
                put("track_name", title)
                put("release_name", album)
                put("additional_info", JSONObject().apply { put("duration_ms", durationMs) })
            }
            val item = JSONObject().apply {
                if (listenType == "single") put("listened_at", listenedAtSec)
                put("track_metadata", meta)
            }
            return JSONObject().apply {
                put("listen_type", listenType)
                put("payload", JSONArray().put(item))
            }.toString()
        }
    }
}
