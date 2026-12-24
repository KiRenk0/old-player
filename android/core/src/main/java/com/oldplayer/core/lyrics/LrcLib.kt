package com.oldplayer.core.lyrics

import com.oldplayer.core.library.Track
import okhttp3.HttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONArray
import org.json.JSONException
import java.io.IOException
import java.util.concurrent.TimeUnit
import kotlin.math.abs

/** Optional lookup at lrclib.net. Sends title and artist, so it stays off until the user turns it on. */
object LrcLib {
    private val http by lazy { OkHttpClient.Builder().callTimeout(12, TimeUnit.SECONDS).build() }

    /** Blocks. Null when nothing fits or the network is down. */
    fun find(t: Track): String? {
        if (t.title.isEmpty() || t.artist.isEmpty()) return null
        val url = HttpUrl.Builder().scheme("https").host("lrclib.net").addPathSegments("api/search").addQueryParameter("track_name", t.title).addQueryParameter("artist_name", t.artist).build()
        return try {
            http.newCall(Request.Builder().url(url).header("User-Agent", "music-player/1.0").build()).execute().use { r -> if (r.isSuccessful) choose(JSONArray(r.body.string()), t.durationMs) else null }
        } catch (_: IOException) { null } catch (_: JSONException) { null }
    }

    /** The same song in another version has other timings, so only a close length will do. Timed lines win over plain ones. */
    internal fun choose(answers: JSONArray, durationMs: Long): String? {
        val near = (0 until answers.length()).map { answers.getJSONObject(it) }.filter { abs(it.optDouble("duration", -1e9) - durationMs / 1000.0) < 4 }
        fun first(key: String) = near.firstNotNullOfOrNull { o -> if (o.isNull(key)) null else o.getString(key).takeIf { it.isNotBlank() } }
        return first("syncedLyrics") ?: first("plainLyrics")
    }
}
