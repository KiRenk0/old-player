package com.oldplayer.core

import android.Manifest
import android.content.Context
import android.content.pm.PackageManager
import android.os.Build
import com.oldplayer.core.audio.AndroidOutput
import com.oldplayer.core.library.*
import kotlinx.coroutines.*
import kotlinx.coroutines.flow.*

/** Everything that lives as long as the process: the library, the player and what they share. */
class Music private constructor(val context: Context) {
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    val settings = Settings(context)
    val db = LibraryDb(context)
    val files = SongFiles(context)
    private val scanner = LibraryScanner(context, db, files)

    private val _tracks = MutableStateFlow<List<Track>?>(null)
    private val _scanning = MutableStateFlow<String?>(null)
    private val _messages = MutableSharedFlow<String>(extraBufferCapacity = 8)
    /** Null until the database has been read once. */
    val tracks = _tracks.asStateFlow()
    /** What a running scan is doing, null when idle. */
    val scanning = _scanning.asStateFlow()
    val messages: Flow<String>
    /** Counts up when plays, playlists or statistics change. */
    val changes = MutableStateFlow(0)

    val player = Player(db, { t, _ -> files.open(t.uri) }, AndroidOutput.factory(context))
    private val focus = FocusKeeper(context, player)
    private var scan: Job? = null

    init {
        messages = merge(_messages, player.messages)
        player.engine.setEqualizer(settings.eqOn, settings.eqPreamp.toDouble(), settings.eqGains)
        player.apply(settings.engine)
        player.setShuffle(settings.shuffle)
        player.setRepeat(RepeatMode.entries.firstOrNull { it.name == settings.repeat } ?: RepeatMode.Off)
        player.onPlayRecorded = { scope.launch { reload() } }
        scope.launch(Dispatchers.IO) {
            reload()
            val byId = _tracks.value!!.associateBy { it.id }
            val saved = settings.queueIds.split(',').mapNotNull { it.toLongOrNull()?.let(byId::get) }
            if (saved.isNotEmpty()) player.restore(saved, settings.queueIndex.coerceIn(0, saved.size - 1))
            combine(player.queue, player.current) { q, c -> q to c }.collectLatest { (q, c) ->
                delay(1000)
                settings.queueIds = q.take(5000).joinToString(",") { it.track.id.toString() }
                settings.queueIndex = q.indexOf(c)
            }
        }
        scope.launch { player.shuffle.drop(1).collect { settings.shuffle = it } }
        scope.launch { player.repeat.drop(1).collect { settings.repeat = it.name } }
    }

    fun message(text: String) { _messages.tryEmit(text) }

    suspend fun reload() = withContext(Dispatchers.IO) {
        val all = db.allTracks()
        _tracks.value = all
        changes.update { it + 1 }
        player.refresh(all.associateBy { it.id })
    }

    val mayReadIndex get() = context.checkSelfPermission(if (Build.VERSION.SDK_INT >= 33) Manifest.permission.READ_MEDIA_AUDIO else Manifest.permission.READ_EXTERNAL_STORAGE) == PackageManager.PERMISSION_GRANTED

    /** @param byHand the scan at start-up only speaks when something changed. */
    fun rescan(byHand: Boolean) {
        if (scan?.isActive == true) return
        scan = scope.launch {
            _scanning.value = "正在查找音乐…"
            try {
                var last = 0L
                val r = scanner.scan(settings.folders, settings.useIndex && mayReadIndex) { done, total ->
                    val now = System.nanoTime()
                    if (now - last > 100_000_000 || done == total) { last = now; if (total > 0) _scanning.value = "正在读取 $done / $total" }
                }
                if (r.added + r.removed > 0) reload()
                if (r.added + r.removed + r.failed.size > 0) message("更新了 ${r.added} 首，移除 ${r.removed} 首" + if (r.failed.isEmpty()) "" else "，${r.failed.size} 个文件无法读取")
                else if (byHand) message("曲库已是最新")
            } catch (e: CancellationException) { throw e } catch (e: Exception) { message("扫描中断：${e.message}") } finally { _scanning.value = null }
        }
    }

    companion object {
        @Volatile private var only: Music? = null
        fun of(context: Context) = only ?: synchronized(this) { only ?: Music(context.applicationContext).also { only = it } }
    }
}
