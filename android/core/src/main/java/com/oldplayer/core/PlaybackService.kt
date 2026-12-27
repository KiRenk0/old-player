package com.oldplayer.core

import android.app.PendingIntent
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.util.LruCache
import android.view.KeyEvent
import androidx.annotation.OptIn
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import androidx.media3.common.Player.*
import androidx.media3.common.SimpleBasePlayer
import androidx.media3.common.util.UnstableApi
import androidx.media3.session.CommandButton
import androidx.media3.session.LibraryResult
import androidx.media3.session.MediaLibraryService
import androidx.media3.session.MediaSession
import androidx.media3.session.SessionCommand
import androidx.media3.session.SessionResult
import com.google.common.collect.ImmutableList
import com.google.common.util.concurrent.Futures
import com.google.common.util.concurrent.ListenableFuture
import com.google.common.util.concurrent.SettableFuture
import com.oldplayer.core.audio.PlaybackState
import com.oldplayer.core.lyrics.SessionWords
import kotlinx.coroutines.*
import kotlinx.coroutines.flow.*
import java.io.ByteArrayOutputStream
import java.net.URLEncoder

/** Notification, lock screen, headset buttons, watches, Android Auto, Baidu CarLife and cars all talk to this. */
class PlaybackService : MediaLibraryService(), MediaLibraryService.MediaLibrarySession.Callback {
    private var session: MediaLibrarySession? = null
    private val thumbCache = LruCache<String, ByteArray>(48)
    private val connectedCarClients = java.util.Collections.synchronizedSet(LinkedHashSet<String>())
    private val tapDetector = HeadsetTapDetector()
    private val tapHandler = Handler(Looper.getMainLooper())
    private val tapTick = Runnable {
        tapDetector.tick(android.os.SystemClock.uptimeMillis())?.let { runHeadsetAction(Music.of(this), it) }
    }

    private fun publishConnectedCarClient() {
        val label = synchronized(connectedCarClients) {
            connectedCarClients.firstNotNullOfOrNull { CarDetection.carClientLabel(it) }
        }
        Music.of(this).connectedCarClient.value = label
    }

    @OptIn(UnstableApi::class)
    override fun onCreate() {
        super.onCreate()
        val open = packageManager.getLaunchIntentForPackage(packageName)!!
        session = MediaLibrarySession.Builder(this, SessionPlayer(Music.of(this)), this)
            .setSessionActivity(PendingIntent.getActivity(this, 0, open, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT))
            .build()
        refreshCustomLayout()
        val music = Music.of(this)
        music.scope.launch {
            merge(music.player.current, music.player.shuffle, music.player.repeat).collect {
                withContext(Dispatchers.Main) { refreshCustomLayout() }
            }
        }
    }

    override fun onGetSession(controllerInfo: MediaSession.ControllerInfo) = session

    @OptIn(UnstableApi::class)
    override fun onMediaButtonEvent(session: MediaSession, controllerInfo: MediaSession.ControllerInfo, intent: Intent): Boolean {
        val music = Music.of(this)
        val buttons = HeadsetButtons.parse(music.settings.headsetButtonsJson)
        if (buttons.isDefault) return super.onMediaButtonEvent(session, controllerInfo, intent)
        val ev = @Suppress("DEPRECATION") intent.getParcelableExtra<KeyEvent>(Intent.EXTRA_KEY_EVENT)
            ?: return super.onMediaButtonEvent(session, controllerInfo, intent)
        if (ev.keyCode != KeyEvent.KEYCODE_HEADSETHOOK && ev.keyCode != KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE) {
            return super.onMediaButtonEvent(session, controllerInfo, intent)
        }
        val now = android.os.SystemClock.uptimeMillis()
        when (ev.action) {
            KeyEvent.ACTION_DOWN -> if (ev.repeatCount == 0) {
                tapDetector.down(now)
                tapHandler.removeCallbacks(tapTick)
                tapHandler.postDelayed(tapTick, HeadsetTapDetector.LONG_PRESS_MS + 10)
            }
            KeyEvent.ACTION_UP -> {
                tapHandler.removeCallbacks(tapTick)
                val fired = tapDetector.up(now)
                if (fired != null) runHeadsetAction(music, fired)
                else tapHandler.postDelayed(tapTick, HeadsetTapDetector.MULTI_TAP_WINDOW_MS + 10)
            }
        }
        return true
    }

    private fun runHeadsetAction(music: Music, tap: HeadsetTap) {
        val action = HeadsetButtons.parse(music.settings.headsetButtonsJson).actionFor(tap)
        val p = music.player
        when (action) {
            HeadsetAction.PlayPause -> if (p.state.value == PlaybackState.Playing) p.pause() else p.play()
            HeadsetAction.Next -> p.next()
            HeadsetAction.Previous -> p.previous()
            HeadsetAction.ToggleFavorite -> {
                val cur = p.current.value?.track ?: return
                if (cur.id > 0) {
                    val nextRating = if (cur.rating >= 4) 0 else 5
                    p.refresh(mapOf(cur.id to cur.copy(rating = nextRating)))
                    music.scope.launch(Dispatchers.IO) { music.db.setRating(cur.id, nextRating); music.changes.update { it + 1 } }
                }
            }
            HeadsetAction.SeekForward10 -> p.seek((p.position + 10.0).coerceAtLeast(0.0))
            HeadsetAction.SeekBack10 -> p.seek((p.position - 10.0).coerceAtLeast(0.0))
            HeadsetAction.VolumeUp -> getSystemService(android.media.AudioManager::class.java)?.adjustStreamVolume(android.media.AudioManager.STREAM_MUSIC, android.media.AudioManager.ADJUST_RAISE, 0)
            HeadsetAction.VolumeDown -> getSystemService(android.media.AudioManager::class.java)?.adjustStreamVolume(android.media.AudioManager.STREAM_MUSIC, android.media.AudioManager.ADJUST_LOWER, 0)
            HeadsetAction.AddBookmark -> {
                val cur = p.current.value?.track ?: return
                if (cur.id > 0) music.scope.launch(Dispatchers.IO) {
                    music.db.addBookmark(cur.id, (p.position * 1000).toLong().coerceAtLeast(0L), t("书签", "Bookmark"))
                    music.changes.update { it + 1 }
                }
            }
            HeadsetAction.ToggleSing -> { /* handled in UI when active */ }
            HeadsetAction.None -> {}
        }
    }

    @OptIn(UnstableApi::class)
    private fun customButtons(music: Music): ImmutableList<CommandButton> {
        val isFav = (music.player.current.value?.track?.rating ?: 0) >= 4
        val shuffleOn = music.player.shuffle.value
        val repeatMode = music.player.repeat.value
        val favBtn = CommandButton.Builder(if (isFav) CommandButton.ICON_HEART_FILLED else CommandButton.ICON_HEART_UNFILLED)
            .setDisplayName(if (isFav) t("取消喜欢", "Unfavorite") else t("喜欢", "Favorite"))
            .setSessionCommand(CMD_FAVORITE)
            .build()
        val shuffleBtn = CommandButton.Builder(if (shuffleOn) CommandButton.ICON_SHUFFLE_ON else CommandButton.ICON_SHUFFLE_OFF)
            .setDisplayName(t("随机", "Shuffle"))
            .setSessionCommand(CMD_SHUFFLE)
            .build()
        val repeatIcon = when (repeatMode) {
            RepeatMode.One -> CommandButton.ICON_REPEAT_ONE
            RepeatMode.All -> CommandButton.ICON_REPEAT_ALL
            RepeatMode.Off -> CommandButton.ICON_REPEAT_OFF
        }
        val repeatBtn = CommandButton.Builder(repeatIcon)
            .setDisplayName(t("循环", "Repeat"))
            .setSessionCommand(CMD_REPEAT)
            .build()
        return ImmutableList.of(favBtn, shuffleBtn, repeatBtn)
    }

    @OptIn(UnstableApi::class)
    private fun refreshCustomLayout() {
        val s = session ?: return
        val music = Music.of(this)
        try {
            s.setCustomLayout(customButtons(music))
        } catch (_: Throwable) {
            // Non-fatal on headless/Robolectric environments.
        }
    }

    @OptIn(UnstableApi::class)
    override fun onConnect(session: MediaSession, controller: MediaSession.ControllerInfo): MediaSession.ConnectionResult {
        if (CarDetection.isCarClientPackage(controller.packageName)) {
            connectedCarClients.add(controller.packageName)
            publishConnectedCarClient()
        }
        val base = super.onConnect(session, controller)
        val commands = base.availableSessionCommands.buildUpon()
            .add(CMD_FAVORITE)
            .add(CMD_SHUFFLE)
            .add(CMD_REPEAT)
            .build()
        return MediaSession.ConnectionResult.AcceptedResultBuilder(session)
            .setAvailableSessionCommands(commands)
            .setAvailablePlayerCommands(base.availablePlayerCommands)
            .setCustomLayout(customButtons(Music.of(this)))
            .build()
    }

    @OptIn(UnstableApi::class)
    override fun onDisconnected(session: MediaSession, controller: MediaSession.ControllerInfo) {
        if (connectedCarClients.remove(controller.packageName)) {
            publishConnectedCarClient()
        }
        super.onDisconnected(session, controller)
    }

    @OptIn(UnstableApi::class)
    override fun onCustomCommand(session: MediaSession, controller: MediaSession.ControllerInfo, customCommand: SessionCommand, args: Bundle): ListenableFuture<SessionResult> {
        val music = Music.of(this)
        when (customCommand.customAction) {
            ACTION_FAVORITE -> {
                val cur = music.player.current.value?.track
                if (cur != null && cur.id > 0) {
                    val nextRating = if (cur.rating >= 4) 0 else 5
                    val updated = cur.copy(rating = nextRating)
                    music.player.refresh(mapOf(cur.id to updated))
                    music.scope.launch(Dispatchers.IO) {
                        music.db.setRating(cur.id, nextRating)
                        music.changes.update { it + 1 }
                    }
                }
            }
            ACTION_SHUFFLE -> music.player.setShuffle(!music.player.shuffle.value)
            ACTION_REPEAT -> music.player.setRepeat(RepeatMode.entries[(music.player.repeat.value.ordinal + 1) % 3])
            else -> return Futures.immediateFuture(SessionResult(SessionResult.RESULT_ERROR_NOT_SUPPORTED))
        }
        refreshCustomLayout()
        return Futures.immediateFuture(SessionResult(SessionResult.RESULT_SUCCESS))
    }

    private fun thumbOf(music: Music, uri: String?): ByteArray? {
        if (uri.isNullOrEmpty()) return null
        synchronized(thumbCache) { thumbCache.get(uri)?.let { return it } }
        val raw = try { music.files.cover(uri) } catch (_: java.io.IOException) { null } ?: return null
        val small = shrinkBitmap(raw, 256) ?: return null
        synchronized(thumbCache) { thumbCache.put(uri, small) }
        return small
    }

    @OptIn(UnstableApi::class)
    private fun toMediaItem(music: Music, n: AutoBrowser.Node, includeArtwork: Boolean = false): MediaItem {
        val mediaType = when (n.kind) {
            AutoBrowser.NodeKind.Song -> MediaMetadata.MEDIA_TYPE_MUSIC
            AutoBrowser.NodeKind.Album -> MediaMetadata.MEDIA_TYPE_ALBUM
            AutoBrowser.NodeKind.Artist -> MediaMetadata.MEDIA_TYPE_ARTIST
            AutoBrowser.NodeKind.Genre -> MediaMetadata.MEDIA_TYPE_GENRE
            AutoBrowser.NodeKind.Playlist, AutoBrowser.NodeKind.SmartPlaylist -> MediaMetadata.MEDIA_TYPE_PLAYLIST
            AutoBrowser.NodeKind.Folder, AutoBrowser.NodeKind.Root -> when (n.id) {
                AutoBrowser.ALBUMS_ID -> MediaMetadata.MEDIA_TYPE_FOLDER_ALBUMS
                AutoBrowser.ARTISTS_ID -> MediaMetadata.MEDIA_TYPE_FOLDER_ARTISTS
                AutoBrowser.PLAYLISTS_ID -> MediaMetadata.MEDIA_TYPE_FOLDER_PLAYLISTS
                else -> MediaMetadata.MEDIA_TYPE_FOLDER_MIXED
            }
        }
        val styleExtras = Bundle().apply {
            putInt(CONTENT_STYLE_BROWSABLE_HINT, if (n.id == AutoBrowser.ALBUMS_ID) CONTENT_STYLE_GRID_ITEM_HINT_VALUE else CONTENT_STYLE_LIST_ITEM_HINT_VALUE)
            putInt(CONTENT_STYLE_PLAYABLE_HINT, CONTENT_STYLE_LIST_ITEM_HINT_VALUE)
        }
        val meta = MediaMetadata.Builder()
            .setTitle(n.title)
            .setArtist(n.subtitle.ifEmpty { null })
            .setAlbumTitle(n.track?.displayAlbum ?: if (n.kind == AutoBrowser.NodeKind.Album) n.title else null)
            .setTrackNumber(n.track?.trackNo?.takeIf { it > 0 })
            .setIsBrowsable(n.browsable)
            .setIsPlayable(n.playable)
            .setMediaType(mediaType)
            .setExtras(styleExtras)
        if (includeArtwork) {
            thumbOf(music, n.coverTrack?.uri)?.let { meta.setArtworkData(it, MediaMetadata.PICTURE_TYPE_FRONT_COVER) }
        }
        return MediaItem.Builder().setMediaId(n.id).setMediaMetadata(meta.build()).build()
    }

    @OptIn(UnstableApi::class)
    override fun onGetLibraryRoot(session: MediaLibrarySession, browser: MediaSession.ControllerInfo, params: LibraryParams?): ListenableFuture<LibraryResult<MediaItem>> {
        val extras = Bundle().apply {
            putBoolean(CONTENT_STYLE_SUPPORTED, true)
            putInt(CONTENT_STYLE_BROWSABLE_HINT, CONTENT_STYLE_LIST_ITEM_HINT_VALUE)
            putInt(CONTENT_STYLE_PLAYABLE_HINT, CONTENT_STYLE_LIST_ITEM_HINT_VALUE)
        }
        val outParams = LibraryParams.Builder().setExtras(extras).build()
        val rootNode = when {
            params?.isRecent == true -> AutoBrowser.carRecentRootNode()
            params?.isSuggested == true -> AutoBrowser.suggestedRootNode()
            else -> AutoBrowser.rootNode()
        }
        return Futures.immediateFuture(LibraryResult.ofItem(toMediaItem(Music.of(this), rootNode), outParams))
    }

    @OptIn(UnstableApi::class)
    override fun onGetChildren(session: MediaLibrarySession, browser: MediaSession.ControllerInfo, parentId: String, page: Int, pageSize: Int, params: LibraryParams?): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val music = Music.of(this)
        val future = SettableFuture.create<LibraryResult<ImmutableList<MediaItem>>>()
        music.scope.launch(Dispatchers.IO) {
            try {
                music.ensureRestored()
                val nodes = AutoBrowser.children(music.db, parentId, page, pageSize, music.settings.rules).map { toMediaItem(music, it, includeArtwork = true) }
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
                val node = AutoBrowser.item(music.db, mediaId, music.settings.rules)
                future.set(if (node != null) LibraryResult.ofItem(toMediaItem(music, node, includeArtwork = true), null) else LibraryResult.ofError(androidx.media3.session.SessionError.ERROR_IO))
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
            val count = AutoBrowser.search(music.db, query, rules = music.settings.rules).size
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
            val items = AutoBrowser.search(music.db, query, page, pageSize, music.settings.rules).map { toMediaItem(music, it, includeArtwork = true) }
            future.set(LibraryResult.ofItemList(ImmutableList.copyOf(items), params))
        }
        return future
    }

    @OptIn(UnstableApi::class)
    override fun onAddMediaItems(mediaSession: MediaSession, controller: MediaSession.ControllerInfo, mediaItems: MutableList<MediaItem>): ListenableFuture<MutableList<MediaItem>> {
        val searchQuery = mediaItems.firstOrNull()?.requestMetadata?.searchQuery
        if (searchQuery != null) {
            val music = Music.of(this)
            val future = SettableFuture.create<MutableList<MediaItem>>()
            music.scope.launch(Dispatchers.IO) {
                try {
                    music.ensureRestored()
                    val resolved = AutoBrowser.resolveSearchQueue(music.db, searchQuery, music.settings.rules)
                    if (resolved != null && resolved.first.isNotEmpty()) {
                        val firstTrack = resolved.first[resolved.second]
                        val id = if (searchQuery.trim().isNotEmpty()) {
                            "ctx:search:${URLEncoder.encode(searchQuery.trim(), "UTF-8")}/${firstTrack.id}"
                        } else {
                            "ctx:${AutoBrowser.RECENT_ID}/${firstTrack.id}"
                        }
                        val item = MediaItem.Builder()
                            .setMediaId(id)
                            .setMediaMetadata(
                                MediaMetadata.Builder()
                                    .setTitle(firstTrack.displayTitle)
                                    .setArtist(firstTrack.displayArtist)
                                    .setAlbumTitle(firstTrack.displayAlbum)
                                    .setIsPlayable(true)
                                    .setIsBrowsable(false)
                                    .build(),
                            ).build()
                        future.set(mutableListOf(item))
                    } else {
                        future.set(mediaItems)
                    }
                } catch (_: Exception) {
                    future.set(mediaItems)
                }
            }
            return future
        }
        return Futures.immediateFuture(mediaItems)
    }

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
        tapHandler.removeCallbacks(tapTick)
        connectedCarClients.clear()
        Music.of(this).connectedCarClient.value = null
        session?.run { player.release(); release() }
        session = null
        super.onDestroy()
    }

    companion object {
        const val ACTION_FAVORITE = "com.oldplayer.app.ACTION_FAVORITE"
        const val ACTION_SHUFFLE = "com.oldplayer.app.ACTION_SHUFFLE"
        const val ACTION_REPEAT = "com.oldplayer.app.ACTION_REPEAT"

        val CMD_FAVORITE = SessionCommand(ACTION_FAVORITE, Bundle.EMPTY)
        val CMD_SHUFFLE = SessionCommand(ACTION_SHUFFLE, Bundle.EMPTY)
        val CMD_REPEAT = SessionCommand(ACTION_REPEAT, Bundle.EMPTY)

        private const val CONTENT_STYLE_SUPPORTED = "android.media.browse.CONTENT_STYLE_SUPPORTED"
        private const val CONTENT_STYLE_BROWSABLE_HINT = "android.media.browse.CONTENT_STYLE_BROWSABLE_HINT"
        private const val CONTENT_STYLE_PLAYABLE_HINT = "android.media.browse.CONTENT_STYLE_PLAYABLE_HINT"
        private const val CONTENT_STYLE_LIST_ITEM_HINT_VALUE = 1
        private const val CONTENT_STYLE_GRID_ITEM_HINT_VALUE = 2
    }
}

/** Covers travel to other processes over Binder, which only takes small ones. */
private fun shrinkBitmap(data: ByteArray, targetSize: Int): ByteArray? {
    val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
    BitmapFactory.decodeByteArray(data, 0, data.size, o)
    if (o.outWidth <= 0) return null
    o.inSampleSize = maxOf(1, Integer.highestOneBit(maxOf(1, minOf(o.outWidth, o.outHeight) / targetSize)))
    o.inJustDecodeBounds = false
    val image = BitmapFactory.decodeByteArray(data, 0, data.size, o) ?: return null
    return ByteArrayOutputStream().also { image.compress(Bitmap.CompressFormat.JPEG, 86, it) }.toByteArray()
}

/** Shows the real player to Media3. The playlist it reports is only the previous, current and next song. */
@OptIn(UnstableApi::class)
private class SessionPlayer(private val music: Music) : SimpleBasePlayer(Looper.getMainLooper()) {
    private val player = music.player
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private var cover: Pair<Long, ByteArray>? = null

    init {
        scope.launch { merge(player.state, player.current, player.playing, player.queue, player.shuffle, player.repeat, player.seeks, music.lyricLine).collect { invalidateState() } }
        scope.launch {
            player.current.collectLatest { e ->
                val data = e?.let { withContext(Dispatchers.IO) { try { music.files.cover(it.track.uri)?.let { raw -> shrinkBitmap(raw, 512) } } catch (_: java.io.IOException) { null } } }
                cover = if (data != null) e.key to data else null
                invalidateState()
            }
        }
    }

    private fun data(e: QueueEntry): MediaItemData {
        val t = e.track
        val (title, artist) = if (e == player.current.value) SessionWords.of(music.settings.sessionWords).about(t, music.lyricLine.value) else t.displayTitle to t.displayArtist
        val about = MediaMetadata.Builder().setTitle(title).setArtist(artist).setAlbumTitle(t.displayAlbum).setIsPlayable(true).setIsBrowsable(false)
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
                AutoBrowser.resolveQueue(music.db, firstId, music.settings.rules)?.let { (tracks, idx) -> player.playAll(tracks, idx) }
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
