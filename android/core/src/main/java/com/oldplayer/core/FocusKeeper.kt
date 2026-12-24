package com.oldplayer.core

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.os.PowerManager
import androidx.core.content.ContextCompat
import com.oldplayer.core.audio.AndroidOutput
import com.oldplayer.core.audio.PlaybackState
import kotlinx.coroutines.*

/** Good manners: pauses for calls and other players, when headphones are pulled out, and keeps the processor awake while playing. */
internal class FocusKeeper(private val context: Context, private val player: Player) {
    private val audio = context.getSystemService(AudioManager::class.java)
    private val awake = context.getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "OldPlayer:play").apply { setReferenceCounted(false) }
    private var holds = false
    private var resumeLater = false

    private val request = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN).setAudioAttributes(AndroidOutput.ATTRIBUTES).setOnAudioFocusChangeListener { change ->
        when (change) {
            AudioManager.AUDIOFOCUS_GAIN -> { holds = true; if (resumeLater) player.play(); resumeLater = false }
            AudioManager.AUDIOFOCUS_LOSS -> { holds = false; resumeLater = false; player.pause() }
            AudioManager.AUDIOFOCUS_LOSS_TRANSIENT -> { resumeLater = player.state.value == PlaybackState.Playing; player.pause() }
        }
    }.build()

    private val unplugged = object : BroadcastReceiver() {
        override fun onReceive(c: Context, i: Intent) { resumeLater = false; player.pause() }
    }

    init {
        CoroutineScope(SupervisorJob() + Dispatchers.Main).launch {
            var listening = false
            player.state.collect { s ->
                if (s == PlaybackState.Playing) {
                    awake.acquire(12 * 3600_000L)
                    if (!listening) { ContextCompat.registerReceiver(context, unplugged, IntentFilter(AudioManager.ACTION_AUDIO_BECOMING_NOISY), ContextCompat.RECEIVER_NOT_EXPORTED); listening = true }
                    if (!holds) { if (audio.requestAudioFocus(request) == AudioManager.AUDIOFOCUS_REQUEST_GRANTED) holds = true else player.pause() }
                } else {
                    if (awake.isHeld) awake.release()
                    if (listening) { context.unregisterReceiver(unplugged); listening = false }
                    // While paused the focus is kept, so music does not jump back in from another app.
                    if (s == PlaybackState.Stopped && holds && !resumeLater) { audio.abandonAudioFocusRequest(request); holds = false }
                }
            }
        }
    }
}
