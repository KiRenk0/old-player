package com.oldplayer.core

import com.oldplayer.core.library.Backup
import com.oldplayer.core.library.HistoryRow
import com.oldplayer.core.library.LocalStats
import com.oldplayer.core.library.StatsRange
import com.oldplayer.core.library.Track
import com.oldplayer.core.plugins.PluginManifest
import com.oldplayer.core.sources.LastFmClient
import com.oldplayer.core.sources.LastFmConfig
import com.oldplayer.core.sources.LastFmScrobbler
import com.oldplayer.core.visuals.VizQuality
import mockwebserver3.Dispatcher
import mockwebserver3.MockResponse
import mockwebserver3.MockWebServer
import mockwebserver3.RecordedRequest
import org.junit.Assert.*
import org.junit.Test
import java.io.File
import java.security.MessageDigest
import java.util.Calendar

class Step5Test {
    @Test fun localStatsSummarizesRangesAndGenres() {
        val cal = Calendar.getInstance().apply { set(2026, Calendar.JUNE, 15, 12, 0, 0); set(Calendar.MILLISECOND, 0) }
        val anchor = cal.timeInMillis
        val day = 86_400_000L
        val tracks = listOf(
            Track(id = 1, uri = "a.flac", title = "Alpha", artist = "Band A", album = "One", genre = "Rock"),
            Track(id = 2, uri = "b.flac", title = "Beta", artist = "Band B", album = "Two", genre = "Jazz"),
            Track(id = 3, uri = "c.flac", title = "Gamma", artist = "Band A", album = "One", genre = "Rock"),
        )
        val history = listOf(
            HistoryRow(1, anchor - 2 * day, 180_000),
            HistoryRow(1, anchor - 2 * day + 3_600_000, 180_000),
            HistoryRow(3, anchor - day, 200_000),
            HistoryRow(2, anchor - 20 * day, 240_000),
            HistoryRow(2, anchor - 120 * day, 300_000),
            HistoryRow(2, anchor - 730 * day, 400_000),
        )

        val d7 = LocalStats.summarize(tracks, history, StatsRange.Days7, anchor)
        assertEquals(3, d7.periodPlays)
        assertEquals(2, d7.uniqueTracks)
        assertEquals(1, d7.uniqueArtists)
        assertEquals(2, d7.activeDays)
        assertEquals(6, d7.allTimePlays)
        assertEquals("Band A", d7.topArtists[0].label)
        assertEquals("Rock", d7.topGenres[0].label)

        val d30 = LocalStats.summarize(tracks, history, StatsRange.Days30, anchor)
        assertEquals(4, d30.periodPlays)
        assertEquals(3, d30.uniqueTracks)
        assertEquals(2, d30.uniqueArtists)

        val year = LocalStats.summarize(tracks, history, StatsRange.ThisYear, anchor)
        assertEquals(5, year.periodPlays)

        val all = LocalStats.summarize(tracks, history, StatsRange.All, anchor)
        assertEquals(6, all.periodPlays)
        assertEquals(all.allTimeMs, all.periodMs)
    }

    @Test fun lastFmSignIsDeterministicAndSkipsFormat() {
        val params = mapOf(
            "method" to "auth.getMobileSession",
            "api_key" to "key123",
            "username" to "alice",
            "password" to "secret",
            "format" to "json",
        )
        val raw = "api_keykey123methodauth.getMobileSessionpasswordsecretusernamealiceMYSECRET"
        val expected = MessageDigest.getInstance("MD5").digest(raw.toByteArray()).joinToString("") { "%02x".format(it) }
        assertEquals(expected, LastFmClient.sign(params, "MYSECRET"))
    }

    @Test fun lastFmAuthOfflineQueueAndStatsWork() {
        var mode = "ok"
        val server = MockWebServer()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val url = request.target
                val bodyText = request.body?.utf8().orEmpty()
                if (request.method == "POST") {
                    return when {
                        bodyText.contains("method=auth.getMobileSession") -> MockResponse.Builder().body("""{"session":{"name":"Alice","key":"SK-999"}}""").build()
                        bodyText.contains("method=track.updateNowPlaying") -> MockResponse.Builder().body("""{"nowplaying":{"track":{"#text":"Alpha"}}}""").build()
                        bodyText.contains("method=track.scrobble") -> when (mode) {
                            "fail500" -> MockResponse.Builder().code(500).body("bad").build()
                            "auth9" -> MockResponse.Builder().body("""{"error":9,"message":"Invalid session key"}""").build()
                            else -> MockResponse.Builder().body("""{"scrobbles":{"@attr":{"accepted":1,"ignored":0}}}""").build()
                        }
                        else -> MockResponse.Builder().body("{}").build()
                    }
                }
                val json = when {
                    url.contains("user.getInfo") -> """{"user":{"name":"Alice","playcount":"1234"}}"""
                    url.contains("user.getTopArtists") -> """{"topartists":{"artist":{"name":"Solo Artist","playcount":"42"}}}"""
                    url.contains("user.getTopTracks") -> """{"toptracks":{"track":[{"name":"Song One","artist":{"name":"Solo Artist"},"playcount":"10","duration":"200"}]}}"""
                    url.contains("user.getTopAlbums") -> """{"topalbums":{"album":[{"name":"Album One","artist":{"#text":"Solo Artist"},"playcount":"8"}]}}"""
                    url.contains("user.getRecentTracks") -> """{"recenttracks":{"track":[{"name":"Song One","artist":{"#text":"Solo Artist"},"album":{"#text":"Album One"},"@attr":{"nowplaying":"true"}},{"name":"Song Two","artist":{"#text":"Other"},"album":{"#text":"Alb 2"},"date":{"uts":"1700000000"}}]}}"""
                    else -> "{}"
                }
                return MockResponse.Builder().body(json).build()
            }
        }
        server.start()
        val queueFile = File.createTempFile("op-lfm-", ".json").apply { delete() }
        try {
            val client = LastFmClient(baseUrl = server.url("/2.0/").toString())
            val (sk, user) = client.authenticate("k", "s", "alice", "pw")
            assertEquals("SK-999", sk)
            assertEquals("Alice", user)

            val cfg = LastFmConfig(true, true, "k", "s", user, sk)
            val track = Track(id = 1, uri = "a.flac", title = "Alpha", artist = "Band", album = "Rec", durationMs = 180_000, trackNo = 2)
            val scrobbler = LastFmScrobbler(queueFile, client)
            scrobbler.onTrackStarted(cfg, track)

            // Short tracks (< 30s) must be skipped.
            assertEquals(0, scrobbler.enqueueAndFlush(cfg, track.copy(durationMs = 15_000), 1_700_000_000_000).remaining)

            mode = "fail500"
            val f = scrobbler.enqueueAndFlush(cfg, track, 1_700_000_000_000)
            assertEquals(1, f.remaining)
            assertNotNull(f.error)

            mode = "auth9"
            val a = scrobbler.flush(cfg)
            assertEquals(1, a.remaining)
            assertTrue(a.error!!.contains("Invalid session key"))

            mode = "ok"
            val ok = scrobbler.flush(cfg)
            assertEquals(1, ok.submitted)
            assertEquals(0, ok.remaining)
            assertNull(ok.error)

            val stats = client.fetchStats("k", "Alice", "1month", 5)
            assertEquals("Alice", stats.user)
            assertEquals(1234L, stats.totalScrobbles)
            assertEquals(1, stats.topArtists.size)
            assertEquals("Solo Artist", stats.topArtists[0].label)
            assertEquals(42, stats.topArtists[0].plays)
            assertEquals("Solo Artist - Song One", stats.topTracks[0].label)
            assertEquals("Solo Artist - Album One", stats.topAlbums[0].label)
            assertTrue(stats.recentTracks[0].nowPlaying)
            assertEquals(1700000000L, stats.recentTracks[1].playedAtSec)
        } finally {
            server.close()
            queueFile.delete()
        }
    }

    @Test fun vizQualityScalesLowResAndPreservesHdAndTiny() {
        assertEquals(1920 to 1080, VizQuality.renderSize(1920, 1080, false))
        assertEquals(356 to 200, VizQuality.renderSize(1920, 1080, true))
        assertEquals(298 to 200, VizQuality.renderSize(790, 530, true))
        assertEquals(144 to 108, VizQuality.renderSize(320, 240, true))
        assertEquals(40 to 30, VizQuality.renderSize(40, 30, true))
    }

    @Test fun wmp9ThemeAndBackupVizLowResRoundTrip() {
        val manifest = PluginManifest.parse("""{"api":1,"id":"wmp9-theme","name":"银色主题","version":"1.0","themes":[{"id":"classic","name":"经典银","base":"wmp9","accent":"#2a5eb8"}]}""")
        assertEquals("wmp9", manifest.themes.single().base)

        val json = """{"format":"oldplayer-backup","version":1,"exportedAt":0,"settings":{"skin":"wmp9","vizLowRes":true},"tracks":[],"playlists":[],"smartPlaylists":[],"history":[]}"""
        val parsed = Backup.parse(json)
        assertEquals("wmp9", parsed.settings.skin)
        assertEquals(true, parsed.settings.vizLowRes)
    }
}
