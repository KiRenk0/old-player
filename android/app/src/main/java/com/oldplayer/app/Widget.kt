package com.oldplayer.app

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.widget.RemoteViews
import androidx.core.content.ContextCompat
import com.oldplayer.core.Music
import com.oldplayer.core.PlaybackService
import com.oldplayer.core.audio.PlaybackState
import com.oldplayer.core.t
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import java.io.IOException

/** Home screen mini playback widget. */
class Widget : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        updateIds(context, manager, ids)
    }

    override fun onReceive(context: Context, intent: Intent) {
        super.onReceive(context, intent)
        val action = intent.action ?: return
        if (action !in setOf(ACTION_PLAY_PAUSE, ACTION_PREV, ACTION_NEXT)) return
        val pending = goAsync()
        val music = Music.of(context)
        music.scope.launch(Dispatchers.IO) {
            try {
                music.ensureRestored()
                when (action) {
                    ACTION_PLAY_PAUSE -> {
                        val wasPlaying = music.player.state.value == PlaybackState.Playing
                        music.player.toggle()
                        if (!wasPlaying) ContextCompat.startForegroundService(context, Intent(context, PlaybackService::class.java))
                    }
                    ACTION_PREV -> music.player.previous()
                    ACTION_NEXT -> music.player.next()
                }
                updateAll(context)
            } finally {
                pending.finish()
            }
        }
    }

    companion object {
        const val ACTION_PLAY_PAUSE = "com.oldplayer.app.WIDGET_PLAY_PAUSE"
        const val ACTION_PREV = "com.oldplayer.app.WIDGET_PREV"
        const val ACTION_NEXT = "com.oldplayer.app.WIDGET_NEXT"

        fun updateAll(context: Context) {
            val manager = AppWidgetManager.getInstance(context)
            val ids = manager.getAppWidgetIds(ComponentName(context, Widget::class.java))
            if (ids.isNotEmpty()) updateIds(context, manager, ids)
        }

        private fun updateIds(context: Context, manager: AppWidgetManager, ids: IntArray) {
            val music = Music.of(context)
            val track = music.player.current.value?.track
            val playing = music.player.state.value == PlaybackState.Playing
            val cover = track?.let {
                try { music.files.cover(it.uri)?.let(::decodeSmall) } catch (_: IOException) { null }
            }
            val openApp = PendingIntent.getActivity(
                context, 0, Intent(context, MainActivity::class.java),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
            )
            fun button(action: String, code: Int) = PendingIntent.getBroadcast(
                context, code, Intent(context, Widget::class.java).setAction(action),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
            )
            for (id in ids) {
                val views = RemoteViews(context.packageName, R.layout.widget_player).apply {
                    setTextViewText(R.id.widget_title, track?.displayTitle ?: "Old Player")
                    setTextViewText(R.id.widget_artist, track?.displayArtist ?: t("点击打开播放器", "Tap to open player"))
                    setImageViewResource(R.id.widget_play_pause, if (playing) R.drawable.ic_widget_pause else R.drawable.ic_widget_play)
                    if (cover != null) setImageViewBitmap(R.id.widget_cover, cover)
                    else setImageViewResource(R.id.widget_cover, R.drawable.ic_widget_note)
                    setOnClickPendingIntent(R.id.widget_root, openApp)
                    setOnClickPendingIntent(R.id.widget_prev, button(ACTION_PREV, 1))
                    setOnClickPendingIntent(R.id.widget_play_pause, button(ACTION_PLAY_PAUSE, 2))
                    setOnClickPendingIntent(R.id.widget_next, button(ACTION_NEXT, 3))
                }
                manager.updateAppWidget(id, views)
            }
        }

        private fun decodeSmall(bytes: ByteArray): Bitmap? {
            val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
            BitmapFactory.decodeByteArray(bytes, 0, bytes.size, o)
            if (o.outWidth <= 0) return null
            o.inSampleSize = maxOf(1, Integer.highestOneBit(maxOf(1, minOf(o.outWidth, o.outHeight) / 192)))
            o.inJustDecodeBounds = false
            return BitmapFactory.decodeByteArray(bytes, 0, bytes.size, o)
        }
    }
}
