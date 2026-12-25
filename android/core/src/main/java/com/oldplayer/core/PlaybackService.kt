package com.oldplayer.core

import android.app.PendingIntent
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.os.Looper
import androidx.annotation.OptIn
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import androidx.media3.common.Player.*
import androidx.media3.common.SimpleBasePlayer
import androidx.media3.common.util.UnstableApi
import androidx.media3.session.LibraryResult
import androidx.media3.session.MediaLibraryService
import androidx.media3.session.MediaSession
import com.google.common.collect.ImmutableList
import com.google.common.util.concurrent.Futures
import com.google.common.util.concurrent.ListenableFuture
import com.google.common.util.concurrent.SettableFuture
import com.oldplayer.core.audio.PlaybackState
import kotlinx.coroutines.*
import kotlinx.coroutines.flow.*
import java.io.ByteArrayOutputStream

/** Notification, lock screen, headset buttons, watches, Android Auto and cars all talk to this. */
class PlaybackService : MediaLibraryService(), MediaLibraryService.MediaLibrarySession.Callback {
    private var session: MediaLibrarySession? = null

    @OptIn(UnstableApi::class)
    override fun onCreate() {
        super.onCreate()
        val open = packageManager.getLaunchIntentForPackage(packageName)!!
        session = MediaLibrarySession.Builder(this, SessionPlayer(Music.of(this)), this)
            .setSessionActivity(PendingIntent.getActivity(this, 0, open, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)).build()
    }

    override fun onGetSession(controllerInfo: MediaSession.ControllerInfo) = session

    private fun toMediaItem(n: AutoBrowser.Node): MediaItem {
        val meta = MediaMetadata.Builder()
            .setTitle(n.title)
            .setArtist(n.subtitle.ifEmpty { null })
            .setIsBrowsable(n.browsable)
            .setIsPlayable(n.playable)
            .setMediaType(if (n.playable) MediaMetadata.MEDIA_TYPE_MUSIC else MediaMetadata.MEDIA_TYPE_FOLDER_MIXED)
            .build()
        return MediaItem.Builder().setMediaId(n.id).setMediaMetadata(meta).build()
    }

    @OptIn(UnstableApi::class)
    override fun onGetLibraryRoot(session: MediaLibrarySession, browser: MediaSession.ControllerInfo, params: LibraryParams?): ListenableFuture<LibraryResult<MediaItem>> =
        Futures.immediateFuture(LibraryResult.ofItem(toMediaItem(AutoBrowser.rootNode()), params))

    @OptIn(UnstableApi::class)
    override fun onGetChildren(session: MediaLibrarySession, browser: MediaSession.ControllerInfo, parentId: String, page: Int, pageSize: Int, params: LibraryParams?): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val music = Music.of(this)
        val future = SettableFuture.create<LibraryResult<ImmutableList<MediaItem>>>()
        music.scope.launch(Dispatchers.IO) {
            try {
                music.ensureRestored()
                val nodes = AutoBrowser.children(music.db, parentId, page, pageSize).map(::toMediaItem)
                future.set(LibraryResult.ofItemList(ImmutableList.copyOf(nodes), params))
            } catch (e: Exception) {
                ErrorLog.write("auto", "onGetChildren($parentId): ${e.message}", e)
                future.set(LibraryResult.ofItemList(ImmutableList.of(), params))
            }
        }
        return future
    }

    @OptIn(UnstableApi::class)
    override fun onGetItem(session: MediaLibrarySession, browser: MediaSession.ControllerInfo, mediaId: String): ListenableFuture<LibraryResult<MediaItem>> {
        val music = Music.of(this)
        val future = SettableFuture.create<LibraryResult<MediaItem>>()
        music.scope.launch(Dispatchers.IO) {
            try {
                music.ensureRestored()
                val node = AutoBrowser.item(music.db, mediaId)
                future.set(if (node != null) LibraryResult.ofItem(toMediaItem(node), null) else LibraryResult.ofError(androidx.media3.session.SessionError.ERROR_IO))
            } catch (e: Exception) {
                future.set(LibraryResult.ofError(androidx.media3.session.SessionError.ERROR_UNKNOWN))
            }
        }
        return future
    }

    @OptIn(UnstableApi::class)
    override fun onSearch(session: MediaLibrarySession, browser: MediaSession.ControllerInfo, query: String, params: LibraryParams?): ListenableFuture<LibraryResult<Void>> {
        val music = Music.of(this)
        music.scope.launch(Dispatchers.IO) {
            music.ensureRestored()
            val count = AutoBrowser.search(music.db, query).size
            session.notifySearchResultChanged(browser, query, count, params)
        }
        return Futures.immediateFuture(LibraryResult.ofVoid(params))
    }

    @OptIn(UnstableApi::class)
    override fun onGetSearchResult(session: MediaLibrarySession, browser: MediaSession.ControllerInfo, query: String, page: Int, pageSize: Int, params: LibraryParams?): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val music = Music.of(this)
        val future = SettableFuture.create<LibraryResult<ImmutableList<MediaItem>>>()
        music.scope.launch(Dispatchers.IO) {
            music.ensureRestored()
            val items = AutoBrowser.search(music.db, query, page, pageSize).map(::toMediaItem)
            future.set(LibraryResult.ofItemList(ImmutableList.copyOf(items), params))
        }
        return future
    }

    @OptIn(UnstableApi::class)
    override fun onAddMediaItems(mediaSession: MediaSession, controller: MediaSession.ControllerInfo, mediaItems: MutableList<MediaItem>): ListenableFuture<MutableList<MediaItem>> =
        Futures.immediateFuture(mediaItems)

    @OptIn(UnstableApi::class)
    @Suppress("OVERRIDE_DEPRECATION")
    override fun onPlaybackResumption(mediaSession: MediaSession, controller: MediaSession.ControllerInfo): ListenableFuture<MediaSession.MediaItemsWithStartPosition> {
        val music = Music.of(this)
        val future = SettableFuture.create<MediaSession.MediaItemsWithStartPosition>()
        music.scope.launch(Dispatchers.IO) {
            try {
                music.ensureRestored()
                val queue = music.player.queue.value
                val current = music.player.current.value
                val posMs = (music.player.position * 1000).toLong().coerceAtLeast(0L)
                if (queue.isEmpty()) {
                    future.set(MediaSession.MediaItemsWithStartPosition(emptyList(), C.INDEX_UNSET, C.TIME_UNSET))
                    return@launch
                }
                val items = queue.map { e ->
                    val t = e.track
                    MediaItem.Builder().setMediaId(t.id.toString()).setMediaMetadata(
                        MediaMetadata.Builder().setTitle(t.displayTitle).setArtist(t.displayArtist).setAlbumTitle(t.displayAlbum).setIsPlayable(true).setIsBrowsable(false).build()
                    ).build()
                }
                future.set(MediaSession.MediaItemsWithStartPosition(items, queue.indexOf(current).coerceAtLeast(0), posMs))
            } catch (e: Exception) {
                future.setException(e)
            }
        }
        return future
    }

    override fun onTaskRemoved(rootIntent: Intent?) {
        val p = session?.player
        if (p == null || !p.playWhenReady || p.mediaItemCount == 0) stopSelf()
    }

    override fun onDestroy() {
        session?.run { player.release(); release() }
        session = null
        super.onDestroy()
    }
}

/** Shows the real player to Media3. The playlist it reports is only the previous, current and next song. */
@OptIn(UnstableApi::class)
private class SessionPlayer(private val music: Music) : SimpleBasePlayer(Looper.getMainLooper()) {
    private val player = music.player
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private var cover: Pair<Long, ByteArray>? = null

    init {
        scope.launch { merge(player.state, player.current, player.playing, player.queue, player.shuffle, player.repeat, player.seeks).collect { invalidateState() } }
        scope.launch {
            player.current.collectLatest { e ->
                val data = e?.let { withContext(Dispatchers.IO) { try { music.files.cover(it.track.uri)?.let(::shrink) } catch (_: java.io.IOException) { null } } }
                cover = if (data != null) e.key to data else null
                invalidateState()
            }
        }
    }

    /** Covers travel to other processes, which only take small ones. */
    private fun shrink(data: ByteArray): ByteArray? {
        val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(data, 0, data.size, o)
        if (o.outWidth <= 0) return null
        o.inSampleSize = maxOf(1, Integer.highestOneBit(maxOf(1, minOf(o.outWidth, o.outHeight) / 512)))
        o.inJustDecodeBounds = false
        val image = BitmapFactory.decodeByteArray(data, 0, data.size, o) ?: return null
        return ByteArrayOutputStream().also { image.compress(Bitmap.CompressFormat.JPEG, 88, it) }.toByteArray()
    }

    private fun data(e: QueueEntry): MediaItemData {
        val t = e.track
        val about = MediaMetadata.Builder().setTitle(t.displayTitle).setArtist(t.displayArtist).setAlbumTitle(t.displayAlbum).setIsPlayable(true).setIsBrowsable(false)
        cover?.let { (key, data) -> if (key == e.key) about.setArtworkData(data, MediaMetadata.PICTURE_TYPE_FRONT_COVER) }
        return MediaItemData.Builder(e.key).setMediaItem(MediaItem.Builder().setMediaId(t.id.toString()).setMediaMetadata(about.build()).build())
            .setDurationUs(if (t.durationMs > 0) t.durationMs * 1000 else C.TIME_UNSET).setIsSeekable(true).build()
    }

    override fun getState(): State {
        val now = player.current.value
        val state = player.state.value
        val b = State.Builder().setAvailableCommands(COMMANDS)
            .setPlayWhenReady(state == PlaybackState.Playing, PLAY_WHEN_READY_CHANGE_REASON_USER_REQUEST)
            .setShuffleModeEnabled(player.shuffle.value)
            .setRepeatMode(when (player.repeat.value) { RepeatMode.Off -> REPEAT_MODE_OFF; RepeatMode.All -> REPEAT_MODE_ALL; RepeatMode.One -> REPEAT_MODE_ONE })
        if (now == null) return b.setPlaybackState(STATE_IDLE).build()
        val around = listOfNotNull(player.neighbour(-1, true), now, player.neighbour(1, true)).distinct()
        return b.setPlaylist(around.map(::data)).setCurrentMediaItemIndex(around.indexOf(now)).setPlaybackState(STATE_READY)
            .setContentPositionMs { (player.engine.position * 1000).toLong() }.build()
    }

    private fun did(act: () -> Unit): ListenableFuture<*> { act(); return Futures.immediateVoidFuture() }

    override fun handleSetPlayWhenReady(playWhenReady: Boolean) = did {
        if (!playWhenReady) player.pause()
        else if (player.current.value != null) player.play()
        else scope.launch { music.ensureRestored(); player.play() }
    }
    override fun handleSetMediaItems(mediaItems: List<MediaItem>, startIndex: Int, startPositionMs: Long) = did {
        val firstId = mediaItems.getOrNull(startIndex.coerceAtLeast(0))?.mediaId ?: mediaItems.firstOrNull()?.mediaId
        if (firstId != null && firstId.startsWith("ctx:")) {
            scope.launch(Dispatchers.IO) {
                music.ensureRestored()
                AutoBrowser.resolveQueue(music.db, firstId)?.let { (tracks, idx) -> player.playAll(tracks, idx) }
            }
        } else if (player.current.value != null && player.state.value == PlaybackState.Stopped && startPositionMs != C.TIME_UNSET && startPositionMs > 0) {
            player.seek(startPositionMs / 1000.0)
        }
    }
    override fun handleStop() = did { player.stop() }
    override fun handlePrepare() = did { }
    override fun handleRelease() = did { scope.cancel() }
    override fun handleSetShuffleModeEnabled(shuffleModeEnabled: Boolean) = did { player.setShuffle(shuffleModeEnabled) }
    override fun handleSetRepeatMode(repeatMode: Int) = did { player.setRepeat(when (repeatMode) { REPEAT_MODE_ONE -> RepeatMode.One; REPEAT_MODE_ALL -> RepeatMode.All; else -> RepeatMode.Off }) }
    override fun handleSeek(mediaItemIndex: Int, positionMs: Long, seekCommand: Int) = did {
        when (seekCommand) {
            COMMAND_SEEK_TO_NEXT, COMMAND_SEEK_TO_NEXT_MEDIA_ITEM -> player.next()
            COMMAND_SEEK_TO_PREVIOUS -> player.previous()
            COMMAND_SEEK_TO_PREVIOUS_MEDIA_ITEM -> player.neighbour(-1, true)?.let { player.playEntry(it) }
            else -> if (positionMs != C.TIME_UNSET) player.seek(positionMs / 1000.0)
        }
    }

    private companion object {
        val COMMANDS: Commands = Commands.Builder().addAll(COMMAND_PLAY_PAUSE, COMMAND_PREPARE, COMMAND_STOP, COMMAND_SEEK_IN_CURRENT_MEDIA_ITEM, COMMAND_SEEK_TO_NEXT,
            COMMAND_SEEK_TO_NEXT_MEDIA_ITEM, COMMAND_SEEK_TO_PREVIOUS, COMMAND_SEEK_TO_PREVIOUS_MEDIA_ITEM, COMMAND_SEEK_BACK, COMMAND_SEEK_FORWARD, COMMAND_SET_SHUFFLE_MODE,
            COMMAND_SET_REPEAT_MODE, COMMAND_SET_MEDIA_ITEM, COMMAND_CHANGE_MEDIA_ITEMS, COMMAND_GET_CURRENT_MEDIA_ITEM, COMMAND_GET_TIMELINE, COMMAND_GET_METADATA, COMMAND_RELEASE).build()
    }
}
