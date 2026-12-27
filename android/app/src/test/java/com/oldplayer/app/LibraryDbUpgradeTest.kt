package com.oldplayer.app

import android.database.sqlite.SQLiteDatabase
import com.oldplayer.core.library.*
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import java.io.File

@RunWith(RobolectricTestRunner::class)
class LibraryDbUpgradeTest {
    @Test fun upgrades_v1_database_and_preserves_data_and_lyric_offset() {
        val context = RuntimeEnvironment.getApplication()
        val file = File.createTempFile("op-v1-", ".db", context.cacheDir)
        try {
            SQLiteDatabase.openOrCreateDatabase(file, null).use { raw ->
                raw.execSQL("""CREATE TABLE tracks(
                    id INTEGER PRIMARY KEY, uri TEXT NOT NULL, title TEXT NOT NULL, artist TEXT NOT NULL, album TEXT NOT NULL,
                    album_artist TEXT NOT NULL, genre TEXT NOT NULL, composer TEXT NOT NULL, year INTEGER NOT NULL,
                    track_no INTEGER NOT NULL, disc_no INTEGER NOT NULL, duration_ms INTEGER NOT NULL, codec TEXT NOT NULL,
                    sample_rate INTEGER NOT NULL, bit_depth INTEGER NOT NULL, channels INTEGER NOT NULL, bit_rate INTEGER NOT NULL,
                    cue_start_ms INTEGER NOT NULL, cue_end_ms INTEGER, track_gain REAL, track_peak REAL, album_gain REAL,
                    album_peak REAL, size INTEGER NOT NULL, modified_at INTEGER NOT NULL, added_at INTEGER NOT NULL,
                    play_count INTEGER NOT NULL DEFAULT 0, last_played_at INTEGER, rating INTEGER NOT NULL DEFAULT 0,
                    UNIQUE(uri, cue_start_ms))""")
                raw.execSQL("CREATE TABLE playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, created_at INTEGER NOT NULL)")
                raw.execSQL("""CREATE TABLE playlist_items(
                    playlist_id INTEGER NOT NULL REFERENCES playlists(id) ON DELETE CASCADE, position INTEGER NOT NULL,
                    track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE, PRIMARY KEY(playlist_id, position))""")
                raw.execSQL("""CREATE TABLE history(
                    id INTEGER PRIMARY KEY, track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE,
                    played_at INTEGER NOT NULL, listened_ms INTEGER NOT NULL)""")
                raw.execSQL("CREATE INDEX history_time ON history(played_at)")
                raw.execSQL("""INSERT INTO tracks(id,uri,title,artist,album,album_artist,genre,composer,year,track_no,disc_no,duration_ms,codec,sample_rate,bit_depth,channels,bit_rate,cue_start_ms,size,modified_at,added_at,play_count,rating)
                    VALUES(7,'/m/old.flac','Old','Singer','Album','','','',2001,1,1,180000,'flac',44100,16,2,900,0,100,200,300,3,4)""")
                raw.execSQL("INSERT INTO playlists(id,name,created_at) VALUES(1,'Keep',300)")
                raw.execSQL("INSERT INTO playlist_items(playlist_id,position,track_id) VALUES(1,0,7)")
                raw.execSQL("INSERT INTO history(track_id,played_at,listened_ms) VALUES(7,400,180000)")
                raw.version = 1
            }

            LibraryDb(context, file.absolutePath).use { db ->
                val t = db.allTracks().single()
                assertEquals(7L, t.id)
                assertEquals(3, t.playCount)
                assertEquals(4, t.rating)
                assertEquals(0, t.lyricOffsetMs)
                assertEquals(7L, db.playlistTracks(1).single().id)
                assertEquals(1 to 180_000L, db.totals(0))

                db.setLyricOffset(7, -500)
                db.setRating(7, 5)
                assertEquals(-500, db.allTracks().single().lyricOffsetMs)
                assertEquals(5, db.allTracks().single().rating)

                db.upsert(listOf(t.copy(title = "New", size = 101)))
                val after = db.allTracks().single()
                assertEquals("New", after.title)
                assertEquals(3, after.playCount)
                assertEquals(5, after.rating)
                assertEquals(-500, after.lyricOffsetMs)
                assertEquals(5, db.readableDatabase.version)
                assertEquals(400L, after.firstPlayedAt)
                db.upsert(listOf(after.copy(tags = TagSet.from(listOf("mood" to "calm")), skipCount = 50, resumeMs = 50)))
                db.allTracks().single().let { assertEquals(listOf("calm", 0, 0L, 3), listOf(it.tags["MOOD"], it.skipCount, it.resumeMs, it.playCount)) }

                val sp = db.createSmartPlaylist("Loved", """{"matchAll":true,"rules":[{"field":"rating","op":">=","value":"4"}]}""")
                assertEquals(1, db.smartPlaylists().size)
                assertEquals(sp, db.smartPlaylists()[0].id)
            }
        } finally {
            file.delete()
            File(file.absolutePath + "-wal").delete()
            File(file.absolutePath + "-shm").delete()
        }
    }

    @Test fun what_version_4_adds_survives_a_backup() {
        val context = RuntimeEnvironment.getApplication()
        LibraryDb(context, null).use { a -> LibraryDb(context, null).use { b ->
            for (db in listOf(a, b)) db.upsert(listOf(Track(uri = "/m/x.mp3", title = "X"), Track(uri = "/m/y.mp3", title = "Y")))
            val id = a.allTracks().first { it.title == "Y" }.id
            a.setResume(id, 5000); a.recordSkip(id)
            a.addBookmark(id, 1000, "solo"); a.addBookmark(id, 1000, "bridge")
            a.setOwnLyrics(id, "[00:01.00]mine", 200); a.setOwnLyrics(id, "older", 100); a.setOwnLyrics(999, "nobody's")
            val folder = a.createPlaylistFolder("Trips")
            a.movePlaylist(a.createPlaylist("Car"), false, folder)
            a.movePlaylist(a.createSmartPlaylist("Loud", "{}"), true, folder)

            Backup.restore(b, Backup.parse(Backup.exportJson(a, BackupSettings())))
            val got = b.allTracks().first { it.title == "Y" }
            assertEquals(listOf(5000L, 1, "bridge"), listOf(got.resumeMs, got.skipCount, b.bookmarks(got.id).single().name))
            assertEquals(mapOf(got.id to ("[00:01.00]mine" to 200L)), b.allOwnLyrics())
            val there = b.playlistFolders().single()
            assertEquals(listOf("Trips", there.id, there.id), listOf(there.name, b.playlists().single().folderId, b.smartPlaylists().single().folderId))
            b.deletePlaylistFolder(there.id)
            assertNull(b.playlists().single().folderId)

            val queue = a.createQueue("Later")
            a.saveQueue(queue, listOf(2, 1, 2), 2, 777)
            assertEquals(listOf("Later", listOf(2L, 1L, 2L), 2, 777L), a.savedQueues().single().let { listOf(it.name, it.trackIds, it.index, it.positionMs) })
            a.remove(listOf("/m/y.mp3"))
            assertTrue(a.bookmarks().isEmpty() && a.allOwnLyrics().isEmpty())
            b.deleteOwnLyrics(got.id)
            assertNull(b.ownLyrics(got.id))
        } }
    }
}
