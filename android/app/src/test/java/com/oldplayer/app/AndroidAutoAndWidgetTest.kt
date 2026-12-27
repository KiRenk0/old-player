package com.oldplayer.app

import com.oldplayer.core.AutoBrowser
import com.oldplayer.core.library.LibraryDb
import com.oldplayer.core.library.SmartPlaylistPresets
import com.oldplayer.core.library.Track
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment

@RunWith(RobolectricTestRunner::class)
class AndroidAutoAndWidgetTest {
    @Test fun autoBrowserBuildsTreeSearchesAndResolvesQueue() {
        val context = RuntimeEnvironment.getApplication()
        LibraryDb(context, null).use { db ->
            db.upsert(listOf(
                Track(uri = "/m/a1.flac", title = "Alpha", artist = "Band", album = "First", trackNo = 1, durationMs = 100_000),
                Track(uri = "/m/a2.flac", title = "Beta", artist = "Band", album = "First", trackNo = 2, durationMs = 120_000),
            ))
            val all = db.allTracks()
            db.setRating(all[0].id, 5)
            db.recordPlay(all[1].id, 120_000)
            val pl = db.createPlaylist("Mix")
            db.setPlaylist(pl, all.map { it.id })
            db.createSmartPlaylist("Favs", SmartPlaylistPresets.all.first { it.en == "Rated 4+ stars" }.spec.toJson())

            val root = AutoBrowser.children(db, AutoBrowser.ROOT_ID)
            assertEquals(listOf("recent", "favorites", "albums", "artists", "playlists"), root.map { it.id })

            val albums = AutoBrowser.children(db, AutoBrowser.ALBUMS_ID)
            assertEquals(1, albums.size)
            val songs = AutoBrowser.children(db, albums[0].id)
            assertEquals(2, songs.size)
            assertEquals("Alpha", songs[0].title)

            val resolved = AutoBrowser.resolveQueue(db, songs[1].id)
            assertNotNull(resolved)
            assertEquals(2, resolved!!.first.size)
            assertEquals(1, resolved.second)

            val found = AutoBrowser.search(db, "alph")
            assertEquals(1, found.size)
            assertEquals("Alpha", found[0].title)
        }
    }

    @Test fun autoBrowserEnhancedCarLifeNodesAndVoiceSearch() {
        val context = RuntimeEnvironment.getApplication()
        LibraryDb(context, null).use { db ->
            db.upsert(listOf(
                Track(uri = "/m/c1.flac", title = "Dawn", artist = "Band", album = "Morning", genre = "Pop", trackNo = 1, durationMs = 100_000),
                Track(uri = "/m/c2.flac", title = "Dusk", artist = "Band", album = "Morning", genre = "", trackNo = 2, durationMs = 120_000),
            ))
            val all = db.allTracks()
            db.setRating(all[0].id, 5)
            db.recordPlay(all[1].id, 120_000)

            val songs = AutoBrowser.children(db, AutoBrowser.SONGS_ID)
            assertEquals(listOf("Dawn", "Dusk"), songs.map { it.title })

            val albums = AutoBrowser.children(db, AutoBrowser.ALBUMS_ID)
            assertEquals(AutoBrowser.NodeKind.Album, albums[0].kind)
            assertNotNull(albums[0].coverTrack)

            val genres = AutoBrowser.children(db, AutoBrowser.GENRES_ID)
            assertEquals(2, genres.size)
            val popNode = genres.first { it.title == "Pop" }
            assertEquals(AutoBrowser.NodeKind.Genre, popNode.kind)
            assertEquals(listOf("Dawn"), AutoBrowser.children(db, popNode.id).map { it.title })

            val recentRoot = AutoBrowser.children(db, AutoBrowser.CAR_RECENT_ID)
            assertEquals(listOf("Dusk"), recentRoot.map { it.title })

            val suggested = AutoBrowser.children(db, AutoBrowser.SUGGESTED_ID)
            assertEquals(listOf("Dawn", "Dusk"), suggested.map { it.title })

            val voiceMatch = AutoBrowser.resolveSearchQueue(db, "dusk")
            assertNotNull(voiceMatch)
            assertEquals("Dusk", voiceMatch!!.first[voiceMatch.second].title)

            val voiceFallback = AutoBrowser.resolveSearchQueue(db, "")
            assertNotNull(voiceFallback)
            assertTrue(voiceFallback!!.first.isNotEmpty())
        }
    }

    @Test fun carModeStateMachineAndFavoriteToggle() {
        val context = RuntimeEnvironment.getApplication()
        val ui = com.oldplayer.app.ui.Ui.of(context)
        val prevAuto = ui.settings.autoCarMode
        try {
            ui.exitCarMode()
            ui.updateSystemCarMode(false)
            assertFalse(ui.inCarMode)

            ui.enterCarMode()
            assertTrue(ui.inCarMode)
            ui.exitCarMode()
            assertFalse(ui.inCarMode)

            // Auto-enter when system switches to UI_MODE_TYPE_CAR
            ui.settings.autoCarMode = true
            ui.updateSystemCarMode(true)
            assertTrue(ui.inCarMode)

            // Dismissing while still connected keeps it closed until disconnected
            ui.exitCarMode()
            assertFalse(ui.inCarMode)
            ui.updateSystemCarMode(false)
            ui.updateSystemCarMode(true)
            assertTrue(ui.inCarMode)

            // With autoCarMode disabled, system car mode does not force UI switch
            ui.updateSystemCarMode(false)
            ui.settings.autoCarMode = false
            ui.updateSystemCarMode(true)
            assertFalse(ui.inCarMode)

            ui.updateSystemCarMode(false)
            ui.exitCarMode()
        } finally {
            ui.settings.autoCarMode = prevAuto
            ui.updateSystemCarMode(false)
            ui.updateCarDisplay(null)
            ui.music.connectedCarClient.value = null
            ui.exitCarMode()
        }
    }

    @Test fun carDetectionAndSkinMenuSeparationWork() {
        val cd = com.oldplayer.core.CarDetection
        assertEquals("CarLife", cd.carClientLabel("com.baidu.carlife"))
        assertEquals("CarLife", cd.carClientLabel("com.baidu.carlife.vehicle"))
        assertEquals("Android Auto", cd.carClientLabel("com.google.android.projection.gearhead"))
        assertEquals("HiCar", cd.carClientLabel("com.huawei.hicar"))
        assertEquals("Carlink", cd.carClientLabel("com.miui.carlink"))
        assertNull(cd.carClientLabel("com.android.systemui"))
        assertNull(cd.carClientLabel(null))

        assertNull(cd.carDisplayLabel(0, "CarLife Display"))
        assertEquals("CarLife", cd.carDisplayLabel(2, "Baidu CarLife Virtual Display"))
        assertEquals("HiCar", cd.carDisplayLabel(3, "HUAWEI HiCar Screen"))
        assertEquals("Carlink", cd.carDisplayLabel(4, "ICCOA Carlink"))
        assertEquals("Car Display", cd.carDisplayLabel(5, "Vehicle Headunit"))
        assertNull(cd.carDisplayLabel(1, "HDMI Monitor"))

        val context = RuntimeEnvironment.getApplication()
        val ui = com.oldplayer.app.ui.Ui.of(context)
        val prevAuto = ui.settings.autoCarMode
        val prevSkin = ui.skin
        try {
            ui.settings.autoCarMode = true
            ui.exitCarMode()
            ui.updateSystemCarMode(false)
            ui.updateCarDisplay(null)
            ui.music.connectedCarClient.value = null

            // Car Mode must NOT be listed as a skin in skinMenu().
            ui.skinMenu()
            val items = ui.menu!!.actions.map { it.text }
            assertFalse("Car Mode must not appear in skinMenu(): $items", items.any { it.contains("CarLife") || it.contains("车载") })

            // Virtual car display auto-launches Car Mode and keeps active across skin switches.
            ui.updateCarDisplay("CarLife")
            assertTrue(ui.inCarMode)
            assertEquals("CarLife", ui.carConnectionLabel)
            ui.wear(com.oldplayer.app.ui.Skin.Winamp)
            assertTrue(ui.inCarMode)
            assertEquals(com.oldplayer.app.ui.Skin.Winamp, ui.skin)

            // Dismissing keeps it closed until disconnected.
            ui.exitCarMode()
            assertFalse(ui.inCarMode)
            ui.updateCarDisplay(null)
            assertFalse(ui.inCarMode)
            ui.updateCarDisplay("CarLife")
            assertTrue(ui.inCarMode)
        } finally {
            ui.settings.autoCarMode = prevAuto
            ui.wear(prevSkin)
            ui.updateSystemCarMode(false)
            ui.updateCarDisplay(null)
            ui.music.connectedCarClient.value = null
            ui.exitCarMode()
        }
    }

    @Test fun backupRestoresOnAndroidDb() {
        val context = RuntimeEnvironment.getApplication()
        LibraryDb(context, null).use { db ->
            db.upsert(listOf(Track(uri = "/m/s.flac", title = "Song", artist = "Art", album = "Alb", durationMs = 90_000)))
            val t = db.allTracks().single()
            db.setRating(t.id, 5)
            db.recordPlay(t.id, 90_000)
            val json = com.oldplayer.core.library.Backup.exportJson(db, com.oldplayer.core.library.BackupSettings(skin = "wmp12", playbackSpeed = 1.5))
            val data = com.oldplayer.core.library.Backup.parse(json)
            assertEquals("wmp12", data.settings.skin)
            assertEquals(1.5, data.settings.playbackSpeed ?: 0.0, 0.001)
            val res = com.oldplayer.core.library.Backup.restore(db, data)
            assertEquals(1, res.tracksMatched)
            assertEquals(0, res.historyAdded) // idempotent
        }
    }

    @Test fun yearReportAndNewSkinsWork() {
        val context = RuntimeEnvironment.getApplication()
        LibraryDb(context, null).use { db ->
            db.upsert(listOf(Track(uri = "/m/y.flac", title = "Song", artist = "Art", album = "Alb", genre = "Pop", durationMs = 120_000)))
            val t = db.allTracks().single()
            db.recordPlay(t.id, 120_000)
            val year = java.util.Calendar.getInstance().get(java.util.Calendar.YEAR)
            val report = com.oldplayer.core.library.YearReport.build(db, year)
            assertEquals(1, report.totalPlays)
            assertEquals("Pop", report.topGenre)
            val bmp = com.oldplayer.app.ui.YearReportRenderer.render(report)
            assertEquals(1080, bmp.width)
            assertEquals(1920, bmp.height)
            bmp.recycle()
        }
        val ids = com.oldplayer.app.ui.Skin.entries.map { it.id }
        assertTrue("winamp" in ids)
        assertTrue("zune" in ids)
    }
}
