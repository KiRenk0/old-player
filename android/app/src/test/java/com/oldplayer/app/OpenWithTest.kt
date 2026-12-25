package com.oldplayer.app

import android.content.Intent
import android.net.Uri
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment

@RunWith(RobolectricTestRunner::class)
class OpenWithTest {
    @Test fun manifest_handles_audio_view_intents() {
        val pm = RuntimeEnvironment.getApplication().packageManager
        for ((uri, mime) in listOf(
            "content://example/song.flac" to "audio/flac",
            "content://example/song.mp3" to "audio/mpeg",
            "content://example/song.ogg" to "application/ogg",
        )) {
            val intent = Intent(Intent.ACTION_VIEW).setDataAndType(Uri.parse(uri), mime)
            val hits = pm.queryIntentActivities(intent, 0)
            assertTrue(
                "expected MainActivity for $mime",
                hits.any { it.activityInfo.name == "com.oldplayer.app.MainActivity" }
            )
        }
    }
}
