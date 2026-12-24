package com.oldplayer.app

import android.app.Activity
import android.app.Application
import android.content.ComponentName
import android.os.Bundle
import androidx.media3.session.MediaController
import androidx.media3.session.SessionToken
import com.google.common.util.concurrent.ListenableFuture
import com.oldplayer.core.Music
import com.oldplayer.core.PlaybackService

class App : Application() { override fun onCreate() { super.onCreate(); Music.of(this) } }

class MainActivity : Activity() {
    private var controller: ListenableFuture<MediaController>? = null
    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        requestPermissions(arrayOf(android.Manifest.permission.READ_MEDIA_AUDIO, android.Manifest.permission.POST_NOTIFICATIONS), 1)
        Music.of(this).rescan(true)
    }
    override fun onStart() { super.onStart(); controller = MediaController.Builder(this, SessionToken(this, ComponentName(this, PlaybackService::class.java))).buildAsync() }
    override fun onStop() { controller?.let { MediaController.releaseFuture(it) }; super.onStop() }
}
