package com.oldplayer.app.ui

import androidx.compose.runtime.*
import com.oldplayer.core.library.Track
import com.oldplayer.core.sources.*
import com.oldplayer.core.t
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.util.UUID

/** Stage 6 networking & connect state (all opt-in, default off). */
class UiStage6(private val ui: Ui) {
    private val s get() = ui.settings

    var stations by mutableStateOf(RadioPodcastStore.readStations(s.radioStationsJson)); private set
    var feeds by mutableStateOf(RadioPodcastStore.readFeeds(s.podcastFeedsJson)); private set
    var lanAuth by mutableStateOf(LanAuth()); private set
    var lanEnabled by mutableStateOf(s.lanRemoteEnabled); private set
    var lanShareLibrary by mutableStateOf(s.lanShareLibrary); private set
    var upnpRendererEnabled by mutableStateOf(s.upnpRendererEnabled); private set
    var lbEnabled by mutableStateOf(s.listenBrainzEnabled); private set
    var lbUser by mutableStateOf(s.listenBrainzUser); private set
    var lbHasToken by mutableStateOf(s.listenBrainzToken.isNotEmpty()); private set
    var lbPendingCount by mutableIntStateOf(0); private set
    private val lbQueue = mutableListOf<PendingListen>()

    fun addStation(name: String, url: String): String? {
        val clean = url.trim()
        if (!RadioPlaylistParser.isStreamUrl(clean)) return t("流地址必须以 http:// 或 https:// 开头", "Stream URL must start with http:// or https://")
        val next = stations + RadioStation(UUID.randomUUID().toString().take(8), name.trim().ifEmpty { clean }, clean)
        stations = next
        s.radioStationsJson = RadioPodcastStore.writeStations(next)
        return null
    }

    fun removeStation(id: String) {
        val next = stations.filterNot { it.id == id }
        stations = next
        s.radioStationsJson = RadioPodcastStore.writeStations(next)
    }

    fun playStream(url: String, title: String, artist: String = t("网络流", "Stream"), album: String = "") {
        val track = Track(
            uri = url.trim(),
            title = title.ifEmpty { url.trim() },
            artist = artist,
            album = album,
            codec = "STREAM",
        )
        ui.play(listOf(track), 0)
    }

    suspend fun subscribeFeed(feedUrl: String): Result<PodcastFeed> = withContext(Dispatchers.IO) {
        try {
            val clean = feedUrl.trim()
            if (!RadioPlaylistParser.isStreamUrl(clean)) throw IOException(t("订阅地址必须以 http:// 或 https:// 开头", "Feed URL must start with http:// or https://"))
            val conn = (URL(clean).openConnection() as HttpURLConnection).apply {
                connectTimeout = 15_000
                readTimeout = 20_000
            }
            val body = try {
                if (conn.responseCode !in 200..299) throw IOException("HTTP ${conn.responseCode}")
                conn.inputStream.bufferedReader(Charsets.UTF_8).use { it.readText() }
            } finally {
                conn.disconnect()
            }
            val parsed = PodcastParser.parse(body, clean)
            withContext(Dispatchers.Main) {
                val next = feeds.filterNot { it.feedUrl == clean } + parsed
                feeds = next
                s.podcastFeedsJson = RadioPodcastStore.writeFeeds(next)
            }
            Result.success(parsed)
        } catch (e: Exception) {
            Result.failure(e)
        }
    }

    fun removeFeed(id: String) {
        val next = feeds.filterNot { it.id == id }
        feeds = next
        s.podcastFeedsJson = RadioPodcastStore.writeFeeds(next)
    }

    fun toggleUpnpRenderer(on: Boolean) {
        upnpRendererEnabled = on
        s.upnpRendererEnabled = on
    }

    fun setLanOptions(enabled: Boolean, share: Boolean) {
        lanEnabled = enabled
        lanShareLibrary = share
        lanAuth.shareLibrary = share
        s.lanRemoteEnabled = enabled
        s.lanShareLibrary = share
    }

    fun rotateLanCode(): String {
        val code = lanAuth.rotateCode()
        lanAuth = lanAuth
        return code
    }

    fun saveListenBrainz(enabled: Boolean, user: String, token: String) {
        lbEnabled = enabled
        lbUser = user.trim()
        s.listenBrainzEnabled = enabled
        s.listenBrainzUser = lbUser
        if (token.isNotBlank()) {
            ui.music.saveListenBrainzToken(token)
            lbHasToken = true
        }
    }

    fun clearListenBrainz() {
        lbEnabled = false
        lbUser = ""
        lbHasToken = false
        s.listenBrainzEnabled = false
        s.listenBrainzUser = ""
        ui.music.saveListenBrainzToken("")
        lbQueue.clear()
        lbPendingCount = 0
    }

    fun queueOrSubmitListen(track: Track, listenedAtSec: Long) {
        val token = ui.music.listenBrainzToken()
        if (!lbEnabled || token.isEmpty()) return
        val item = PendingListen(track.displayArtist, track.displayTitle, track.displayAlbum, track.durationMs, listenedAtSec)
        val payload = ListenBrainzClient.buildPayloadJson("single", item.artist, item.title, item.album, item.durationMs, item.listenedAtSec)
        ui.forever.launch(Dispatchers.IO) {
            try {
                ListenBrainzClient().submit(token, payload)
            } catch (_: Exception) {
                synchronized(lbQueue) { lbQueue.add(item); lbPendingCount = lbQueue.size }
            }
        }
    }

    suspend fun flushListenBrainz(): Pair<Int, Int> = withContext(Dispatchers.IO) {
        val token = ui.music.listenBrainzToken()
        if (token.isEmpty()) return@withContext 0 to lbPendingCount
        val copy = synchronized(lbQueue) { lbQueue.toList() }
        val (sent, rem) = ListenBrainzClient().flushQueue(token, copy)
        synchronized(lbQueue) { lbQueue.clear(); lbQueue.addAll(rem); lbPendingCount = lbQueue.size }
        sent to rem.size
    }
}
