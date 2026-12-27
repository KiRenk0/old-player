package com.oldplayer.core.library

import okhttp3.HttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.security.MessageDigest
import java.util.concurrent.TimeUnit

/**
 * Optional album cover lookup via MusicBrainz + Cover Art Archive. Sends album and artist names, so it stays off until the user turns it on.
 */
object OnlineCovers {
    private const val MAX_BYTES = 5 * 1024 * 1024
    private const val MISS_TTL_MS = 7L * 86_400_000L
    private val http by lazy { OkHttpClient.Builder().callTimeout(15, TimeUnit.SECONDS).build() }
    private val rateLock = Any()
    private var lastQueryMs = 0L

    fun cacheKey(t: Track): String {
        val artist = t.albumArtist.ifEmpty { t.artist }.trim().lowercase()
        val album = t.album.trim().lowercase()
        return MessageDigest.getInstance("SHA-1").digest("$artist\n$album".toByteArray()).joinToString("") { "%02x".format(it) }
    }

    fun find(t: Track, cacheFolder: File?, fetch: ((String, String) -> ByteArray?)? = null): ByteArray? {
        if (t.album.isBlank()) return null
        val artist = t.albumArtist.ifEmpty { t.artist }.trim()
        val album = t.album.trim()
        val key = cacheKey(t)
        val img = cacheFolder?.resolve("$key.jpg")
        val miss = cacheFolder?.resolve("$key.miss")

        if (img != null && img.exists() && img.length() > 0) return try { img.readBytes() } catch (_: IOException) { null }
        if (miss != null && miss.exists() && System.currentTimeMillis() - miss.lastModified() < MISS_TTL_MS) return null

        val data = (fetch ?: ::fetchFromNetwork)(artist, album)
        if (cacheFolder != null) {
            try {
                cacheFolder.mkdirs()
                if (data != null && data.isNotEmpty()) {
                    val tmp = File(img!!.path + ".tmp")
                    tmp.writeBytes(data)
                    tmp.renameTo(img)
                    if (miss!!.exists()) miss.delete()
                } else {
                    miss!!.writeText("")
                }
            } catch (_: IOException) { }
        }
        return data?.takeIf { it.isNotEmpty() }
    }

    internal fun parseMbid(json: String): String? = try {
        val list = JSONObject(json).optJSONArray("release-groups") ?: return null
        (0 until list.length()).firstNotNullOfOrNull { list.optJSONObject(it)?.optString("id")?.takeIf { id -> id.isNotEmpty() } }
    } catch (_: JSONException) { null }

    private fun fetchFromNetwork(artist: String, album: String): ByteArray? = try {
        val q = if (artist.isNotEmpty()) "releasegroup:\"${escape(album)}\" AND artist:\"${escape(artist)}\"" else "releasegroup:\"${escape(album)}\""
        parseMbid(askMusicBrainz("release-group/", "query" to q, "limit" to "3"))?.let { front("release-group/$it/front-500") }
    } catch (_: IOException) { null } catch (_: JSONException) { null } catch (_: InterruptedException) { null }

    private fun get(url: HttpUrl) = http.newCall(Request.Builder().url(url).header("User-Agent", "OldPlayer/1.3 (https://github.com/KiRenk0/old-player)").build())

    /** One question a second, whoever asks: that is what MusicBrainz wants. Blocks. */
    internal fun askMusicBrainz(path: String, vararg query: Pair<String, String>): String = synchronized(rateLock) {
        val wait = 1100L - (System.currentTimeMillis() - lastQueryMs)
        if (wait > 0) Thread.sleep(wait)
        lastQueryMs = System.currentTimeMillis()
        val url = HttpUrl.Builder().scheme("https").host("musicbrainz.org").addPathSegments("ws/2/$path").apply { for ((k, v) in query) addQueryParameter(k, v) }.addQueryParameter("fmt", "json").build()
        get(url).execute().use { r -> if (r.isSuccessful) r.body.string() else throw IOException("MusicBrainz: ${r.code}") }
    }

    /** A picture from the Cover Art Archive; null when it has none. Blocks. */
    internal fun front(path: String): ByteArray? = get(HttpUrl.Builder().scheme("https").host("coverartarchive.org").addPathSegments(path).build()).execute().use { r ->
        if (r.isSuccessful) r.body.bytes().takeIf { it.size in 1..MAX_BYTES } else null
    }

    internal fun escape(s: String) = s.replace("\\", "\\\\").replace("\"", "\\\"")
}
