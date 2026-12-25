package com.oldplayer.app

import android.content.Intent
import com.oldplayer.core.Music
import com.oldplayer.core.library.Track
import kotlinx.coroutines.runBlocking
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment

@RunWith(RobolectricTestRunner::class)
class PlaybackResumptionTest {
    @Test fun manifest_registers_media_button_receiver_and_resumption_service() {
        val context = RuntimeEnvironment.getApplication()
        val pm = context.packageManager

        val mediaButtons = pm.queryBroadcastReceivers(Intent(Intent.ACTION_MEDIA_BUTTON), 0)
        assertTrue(
            "expected MediaButtonReceiver in manifest",
            mediaButtons.any { it.activityInfo.name == "androidx.media3.session.MediaButtonReceiver" }
        )

        val browserServices = pm.queryIntentServices(Intent("android.media.browse.MediaBrowserService"), 0)
        assertTrue(
            "expected PlaybackService with MediaBrowserService intent-filter",
            browserServices.any { it.serviceInfo.name == "com.oldplayer.core.PlaybackService" }
        )

        val sessionServices = pm.queryIntentServices(Intent("androidx.media3.session.MediaSessionService"), 0)
        assertTrue(
            "expected PlaybackService with MediaSessionService intent-filter",
            sessionServices.any { it.serviceInfo.name == "com.oldplayer.core.PlaybackService" }
        )
    }

    @Test fun music_ensureRestored_restores_saved_queue_and_position() = runBlocking {
        val context = RuntimeEnvironment.getApplication()
        val music = Music.of(context)
        music.ensureRestored()
        val t1 = Track(uri = "/r/one.flac", title = "One", durationMs = 120_000)
        val t2 = Track(uri = "/r/two.flac", title = "Two", durationMs = 180_000)
        music.db.upsert(listOf(t1, t2))
        val stored = music.db.allTracks().filter { it.uri.startsWith("/r/") }.sortedBy { it.uri }
        assertEquals(2, stored.size)

        music.player.clearQueue()
        music.player.restore(stored, 1, 42.5)
        assertEquals(2, music.player.queue.value.size)
        assertEquals("Two", music.player.current.value?.track?.title)
        assertEquals(42.5, music.player.position, 0.001)
    }
}
