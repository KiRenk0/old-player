package com.oldplayer.core

import com.oldplayer.core.cast.UpnpMediaServerBrowser
import com.oldplayer.core.sources.*
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File

class NetworkConnectTest {
    private fun loadData(): JSONObject {
        var dir = File(System.getProperty("user.dir") ?: ".").absoluteFile
        while (!File(dir, "shared/testdata/network-connect.json").exists()) {
            dir = dir.parentFile ?: error("shared/testdata/network-connect.json not found")
        }
        return JSONObject(File(dir, "shared/testdata/network-connect.json").readText())
    }

    @Test
    fun radioAndIcyMatchSharedData() {
        val s = loadData().getJSONObject("radioPlaylists")
        val pls = RadioPlaylistParser.parsePls(s.getString("pls"))
        assertEquals(2, pls.size)
        assertEquals("Night FM", pls[0].name)
        val m3u = RadioPlaylistParser.parseM3u(s.getString("m3u"))
        assertEquals(2, m3u.size)
        assertEquals("Lo-Fi Station", m3u[0].name)
        val icy = RadioPlaylistParser.parseIcy(s.getString("icyMeta"))
        assertEquals("Aki Mori", icy?.artist)
        assertEquals("Glass Garden", icy?.title)
    }

    @Test
    fun podcastRssMatchesSharedData() {
        val s = loadData().getJSONObject("podcastFeeds")
        val feed = PodcastParser.parse(s.getString("rss"), "https://pod.example.com/rss")
        assertEquals("Old Tape Radio", feed.title)
        assertEquals("https://pod.example.com/cover.jpg", feed.imageUrl)
        assertEquals(3, feed.episodes.size)
        assertEquals(3723, feed.episodes[0].durationSeconds)
        assertEquals(754, feed.episodes[1].durationSeconds)
        assertEquals(95, feed.episodes[2].durationSeconds)
    }

    @Test
    fun jellyfinAndFtpMatchSharedData() {
        val data = loadData()
        val jf = data.getJSONObject("jellyfinItems")
        val tracks = ExtraSourceParsers.parseJellyfinItems(jf.getJSONObject("json").toString(), "jf1")
        assertEquals(1, tracks.size)
        assertEquals("Starlight", tracks[0].title)
        assertEquals(243000L, tracks[0].durationMs)
        assertEquals("FLAC", tracks[0].codec)

        val ftp = data.getJSONObject("ftpList")
        val unix = ExtraSourceParsers.parseFtpUnixList(ftp.getString("unix"))
        val mlsd = ExtraSourceParsers.parseFtpMlsd(ftp.getString("mlsd"))
        assertEquals(2, unix.size)
        assertTrue(unix[0].isFolder)
        assertEquals(1048576L, unix[1].size)
        assertEquals(2, mlsd.size)
        assertEquals(2048L, mlsd[1].size)
    }

    @Test
    fun upnpDidlLanPairAndListenBrainzMatchSharedData() {
        val data = loadData()
        val res = UpnpMediaServerBrowser.parseDidl(data.getJSONObject("upnpDidl").getString("didl"))
        assertEquals(1, res.containers.size)
        assertEquals("Albums", res.containers[0].title)
        assertEquals(1, res.items.size)
        assertEquals(243000L, res.items[0].durationMs)

        val auth = LanAuth("482910")
        assertNull(auth.tryPair("000000"))
        val tok = auth.tryPair("482910")
        assertNotNull(tok)
        assertTrue(auth.validateToken(tok))
        assertFalse(auth.isRouteAllowed("/api/library"))
        auth.shareLibrary = true
        assertTrue(auth.isRouteAllowed("/api/library"))

        val lb = data.getJSONObject("listenBrainz")
        val single = ListenBrainzClient.buildPayloadJson("single", lb.getString("artist"), lb.getString("title"), lb.getString("album"), lb.getLong("durationMs"), lb.getLong("listenedAtSec"))
        assertEquals(lb.getJSONObject("expectedSingle").toString(), JSONObject(single).toString())
    }
}
