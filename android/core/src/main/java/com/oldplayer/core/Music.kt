package com.oldplayer.core

import android.Manifest
import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import com.oldplayer.core.audio.NativeVoiceCutter
import com.oldplayer.core.audio.AndroidOutput
import com.oldplayer.core.audio.LoudnessMeter
import com.oldplayer.core.audio.PlaybackState
import com.oldplayer.core.library.*
import com.oldplayer.core.plugins.PluginBook
import com.oldplayer.core.plugins.PluginHost
import com.oldplayer.core.sources.Secrets
import com.oldplayer.core.sources.SourceBook
import com.oldplayer.core.sources.SourceKind
import kotlinx.coroutines.*
import kotlinx.coroutines.flow.*
import java.io.File
import java.io.IOException
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger

/** Everything that lives as long as the process: the library, the player and what they share. */
class Music private constructor(val context: Context) {
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    val settings = Settings(context)
    val db = LibraryDb(context)
    val sources = SourceBook(context, settings)
    val files = SongFiles(context, sources)
    val tags = TagWriter(context, files)
    private val scanner = LibraryScanner(context, db, files)
    val tools = Toolbox(context, this)

    internal fun refresh(uri: String) = scanner.refresh(uri)
    /** Takes in files a job has just made. For use inside of [work]. */
    internal suspend fun lookAgain() { scanner.scan(settings.folders, settings.useIndex && mayReadIndex, settings.rules) { _, _ -> } }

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
    /** The line being sung, kept up to date while something outside the app shows it. */
    val lyricLine = MutableStateFlow("")
    /** Friendly name of the currently connected car head-unit client (e.g. "CarLife", "Android Auto"), or null. */
    val connectedCarClient = MutableStateFlow<String?>(null)

    val player = Player(db, { t, cancelled -> files.open(t.uri, cancelled) }, { rate -> NativeVoiceCutter(context.assets, rate) }, com.oldplayer.core.audio.NativeMixer(context.assets), AndroidOutput.factory(context))
    val lastFm = com.oldplayer.core.sources.LastFmScrobbler(File(context.filesDir, "lastfm-queue.json"))
    private val focus = FocusKeeper(context, player)
    private val restored = CompletableDeferred<Unit>()
    val plugins: PluginBook
    val sound: SoundBook

    suspend fun ensureRestored() = restored.await()

    init {
        com.oldplayer.core.lyrics.Readings.open = { context.assets.open("readings/readings.dat") }
        ErrorLog.init(File(context.filesDir, "error.log"))
        Lang.choose(settings.language)
        messages = merge(_messages, player.messages)
        scope.launch { player.messages.collect { ErrorLog.write("player", it) } }
        player.engine.setEqualizer(settings.eqOn, settings.eqPreamp.toDouble(), settings.eqGains)
        player.engine.setParametricEq(settings.peqOn, settings.peqPreamp.toDouble(), loadPeqBands())
        player.apply(settings.engine)
        sound = SoundBook(this).also { it.start() }
        player.setShuffle(settings.shuffle)
        player.setRepeat(RepeatMode.entries.firstOrNull { it.name == settings.repeat } ?: RepeatMode.Off)
        // Last of what scripts can ask for, because they start running here.
        plugins = PluginBook(File(context.filesDir, "plugins"), context.assets.open("plugin-api.js").use { it.readBytes().decodeToString() },
            context.packageManager.getPackageInfo(context.packageName, 0).versionName ?: "", Host())
        player.onStarted = { t ->
            plugins.trackStarted(t)
            val cfg = lastFmConfig()
            if (cfg.hasWriteCredentials && cfg.nowPlaying) scope.launch(Dispatchers.IO) { lastFm.onTrackStarted(cfg, t) }
        }
        player.onPlayed = { t, startedAt, ms ->
            plugins.played(t, startedAt, ms)
            val cfg = lastFmConfig()
            if (cfg.enabled) scope.launch(Dispatchers.IO) {
                val res = lastFm.enqueueAndFlush(cfg, t, startedAt)
                if (!res.error.isNullOrEmpty()) message(t("Last.fm 提交失败：${res.error}", "Last.fm submit failed: ${res.error}"))
                changes.update { it + 1 }
            }
            scope.launch { reload() }
        }
        scope.launch { player.state.collect { plugins.stateChanged(it == PlaybackState.Playing) } }
        scope.launch(Dispatchers.IO) { tags.recover(); sources.trimCache() }
        scope.launch(Dispatchers.IO) {
            try {
                reload()
                val byId = _tracks.value!!.associateBy { it.id }
                val saved = settings.queueIds.split(',').mapNotNull { it.toLongOrNull()?.let(byId::get) }
                if (saved.isNotEmpty()) player.restore(saved, settings.queueIndex.coerceIn(0, saved.size - 1), settings.queuePositionMs / 1000.0)
            } finally {
                restored.complete(Unit)
            }
            launch {
                combine(player.queue, player.current) { q, c -> q to c }.collectLatest { (q, c) ->
                    delay(1000)
                    settings.queueIds = q.take(5000).joinToString(",") { it.track.id.toString() }
                    settings.queueIndex = q.indexOf(c)
                }
            }
            launch {
                merge(player.state, player.seeks, player.current).collect {
                    settings.queuePositionMs = (player.position * 1000).toLong()
                }
            }
            launch {
                player.state.collectLatest { s ->
                    if (s == PlaybackState.Playing) while (true) {
                        delay(5000)
                        settings.queuePositionMs = (player.position * 1000).toLong()
                    }
                }
            }
        }
        scope.launch { player.shuffle.drop(1).collect { settings.shuffle = it } }
        scope.launch { player.repeat.drop(1).collect { settings.repeat = it.name } }
    }

    fun loadPeqBands(): List<com.oldplayer.core.audio.ParametricBand> = try {
        val arr = org.json.JSONArray(settings.peqBandsJson)
        (0 until arr.length()).mapNotNull { i ->
            val o = arr.optJSONObject(i) ?: return@mapNotNull null
            val kind = com.oldplayer.core.audio.FilterKind.entries.firstOrNull { it.name == o.optString("kind") } ?: com.oldplayer.core.audio.FilterKind.Peaking
            com.oldplayer.core.audio.ParametricBand(kind, o.optDouble("freq"), o.optDouble("gain"), o.optDouble("q", 0.707), o.optBoolean("on", true))
        }
    } catch (_: org.json.JSONException) { emptyList() }

    fun applyPeq(enabled: Boolean, name: String, preamp: Double, bands: List<com.oldplayer.core.audio.ParametricBand>) {
        settings.peqOn = enabled
        settings.peqName = name
        settings.peqPreamp = preamp.toFloat()
        settings.peqBandsJson = org.json.JSONArray().also { arr ->
            for (b in bands) arr.put(org.json.JSONObject().apply { put("kind", b.kind.name); put("freq", b.frequency); put("gain", b.gainDb); put("q", b.q); put("on", b.enabled) })
        }.toString()
        player.engine.setParametricEq(enabled, preamp, bands)
    }

    fun syncWebDav(url: String, user: String, password: String): com.oldplayer.core.sources.SyncSummary {
        val effective = password.ifEmpty { if (settings.syncSecret.isNotEmpty()) Secrets.show(settings.syncSecret) else "" }
        val r = com.oldplayer.core.sources.WebDavSync.sync(db, url, user, effective)
        settings.syncUrl = url
        settings.syncUser = user
        settings.syncSecret = if (effective.isNotEmpty()) Secrets.hide(effective) else ""
        settings.lastSyncAt = System.currentTimeMillis()
        scope.launch { reload() }
        return r
    }

    fun lastFmConfig(): com.oldplayer.core.sources.LastFmConfig = com.oldplayer.core.sources.LastFmConfig(
        enabled = settings.lastFmEnabled,
        nowPlaying = settings.lastFmNowPlaying,
        apiKey = settings.lastFmApiKey.trim(),
        apiSecret = if (settings.lastFmApiSecret.isNotEmpty()) Secrets.show(settings.lastFmApiSecret) else "",
        username = settings.lastFmUsername.trim(),
        sessionKey = if (settings.lastFmSessionKey.isNotEmpty()) Secrets.show(settings.lastFmSessionKey) else "",
    )

    fun saveLastFm(enabled: Boolean, nowPlaying: Boolean, apiKey: String, apiSecret: String, username: String, sessionKey: String) {
        settings.lastFmEnabled = enabled
        settings.lastFmNowPlaying = nowPlaying
        settings.lastFmApiKey = apiKey.trim()
        if (apiSecret.isNotEmpty()) settings.lastFmApiSecret = Secrets.hide(apiSecret.trim())
        settings.lastFmUsername = username.trim()
        if (sessionKey.isNotEmpty()) settings.lastFmSessionKey = Secrets.hide(sessionKey.trim())
        changes.update { it + 1 }
    }

    fun signInLastFm(apiKey: String, apiSecret: String, username: String, password: String): Pair<String, String> {
        val key = apiKey.trim()
        val secret = apiSecret.trim().ifEmpty { if (settings.lastFmApiSecret.isNotEmpty()) Secrets.show(settings.lastFmApiSecret) else "" }
        val user = username.trim()
        require(key.isNotEmpty() && secret.isNotEmpty() && user.isNotEmpty() && password.isNotEmpty()) {
            t("请填写 API Key、API Secret、用户名和密码", "Fill in API key, API secret, username and password")
        }
        val (sk, resolvedUser) = com.oldplayer.core.sources.LastFmClient().authenticate(key, secret, user, password)
        saveLastFm(settings.lastFmEnabled, settings.lastFmNowPlaying, key, secret, resolvedUser, sk)
        return sk to resolvedUser
    }

    fun signOutLastFm() {
        settings.lastFmEnabled = false
        settings.lastFmApiSecret = ""
        settings.lastFmSessionKey = ""
        settings.lastFmUsername = ""
        changes.update { it + 1 }
    }

    fun flushLastFm(): com.oldplayer.core.sources.LastFmFlushResult {
        val res = lastFm.flush(lastFmConfig())
        changes.update { it + 1 }
        return res
    }

    fun fetchLastFmStats(period: String): com.oldplayer.core.sources.LastFmStats {
        val cfg = lastFmConfig()
        require(cfg.hasReadCredentials) { t("请先填写 Last.fm API Key 和用户名", "Configure Last.fm API key and username first") }
        return com.oldplayer.core.sources.LastFmClient().fetchStats(cfg.apiKey, cfg.username, period, 10)
    }

    fun saveListenBrainzToken(token: String) {
        settings.listenBrainzToken = if (token.isNotEmpty()) Secrets.hide(token.trim()) else ""
    }

    fun listenBrainzToken(): String =
        if (settings.listenBrainzToken.isNotEmpty()) Secrets.show(settings.listenBrainzToken) else ""

    fun message(text: String) { _messages.tryEmit(text) }

    fun openPage(address: String) {
        try { context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(address)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
        catch (_: ActivityNotFoundException) { message(address) } // no browser
    }

    private inner class Host : PluginHost {
        private val stopped get() = player.state.value == PlaybackState.Stopped
        override val current get() = player.current.value?.track
        override val playing get() = player.state.value == PlaybackState.Playing
        override val positionMs get() = if (stopped) 0 else (player.engine.position * 1000).toLong()
        override fun control(action: String, ms: Long) = when (action) {
            "play" -> player.play()
            "pause" -> player.pause()
            "toggle" -> player.toggle()
            "stop" -> player.stop()
            "next" -> player.next()
            "previous" -> player.previous()
            "seek" -> if (stopped) Unit else player.seek(ms / 1000.0)
            else -> {}
        }
        override fun message(text: String) = this@Music.message(text)
        override fun open(page: String) = openPage(page)
        override fun hide(secret: String) = Secrets.hide(secret)
        override fun reveal(hidden: String) = Secrets.show(hidden)
        override fun findTracks(query: com.oldplayer.core.plugins.PluginLibraryQuery): List<Track> {
            var list = tracks.value ?: db.allTracks()
            if (query.artist.isNotEmpty()) list = list.filter { it.displayArtist.contains(query.artist, true) }
            if (query.album.isNotEmpty()) list = list.filter { it.album.contains(query.album, true) }
            if (query.genre.isNotEmpty()) list = list.filter { it.genre.contains(query.genre, true) }
            if (query.title.isNotEmpty()) list = list.filter { it.displayTitle.contains(query.title, true) }
            if (query.minRating > 0) list = list.filter { it.rating >= query.minRating }
            if (query.minYear > 0) list = list.filter { it.year >= query.minYear }
            if (query.maxYear > 0) list = list.filter { it.year in 1..query.maxYear }
            return list.take(query.limit)
        }
        override fun createPlaylist(name: String, trackIds: List<Long>): Long {
            val id = db.createPlaylist(name)
            if (trackIds.isNotEmpty()) db.setPlaylist(id, trackIds)
            changes.update { it + 1 }
            return id
        }
    }

    suspend fun reload() = withContext(Dispatchers.IO) {
        val all = db.allTracks()
        _tracks.value = all
        changes.update { it + 1 }
        player.refresh(all.associateBy { it.id })
    }

    val mayReadIndex get() = context.checkSelfPermission(if (Build.VERSION.SDK_INT >= 33) Manifest.permission.READ_MEDIA_AUDIO else Manifest.permission.READ_EXTERNAL_STORAGE) == PackageManager.PERMISSION_GRANTED

    /** One long job at a time: a scan, a loudness measurement or a batch of edits. False if one is running. */
    internal fun work(text: String, act: suspend CoroutineScope.() -> Unit): Boolean = synchronized(this) {
        if (job?.isActive == true) return false
        stopped = AtomicBoolean()
        _scanning.value = text
        job = scope.launch(Dispatchers.IO) {
            try { act() } catch (e: CancellationException) { throw e } catch (e: Exception) { ErrorLog.write("work", e.message ?: "$e", e); message(t("已中断：", "Interrupted: ") + (e.message ?: e)) } finally {
                withContext(NonCancellable) { reload() }
                _scanning.value = null
            }
        }
        true
    }
    private var job: Job? = null
    private var stopped = AtomicBoolean()
    fun stopWork() { stopped.set(true); job?.cancel() }

    private var lastWord = 0L
    internal fun say(text: String, always: Boolean) { val now = System.nanoTime(); if (always || now - lastWord > 100_000_000) { lastWord = now; _scanning.value = text } }

    /** @param byHand the scan at start-up only speaks when something changed, and leaves servers alone: it may be on mobile data. */
    fun rescan(byHand: Boolean) = work(t("正在查找音乐…", "Looking for music…")) {
        val r = scanner.scan(settings.folders, settings.useIndex && mayReadIndex, settings.rules) { done, total -> if (total > 0) say(t("正在读取 $done / $total", "Reading $done of $total"), done == total) }
        if (r.added + r.removed > 0) reload()
        var added = r.added
        var removed = r.removed
        val troubles = ArrayList<String>()
        if (byHand) for (c in sources.all) {
            say(t("正在读取 ${c.name}…", "Reading ${c.name}…"), true)
            try { scanner.scanSource(sources.source(c.id), stopped) { say(t("正在读取 ${c.name}：$it 首", "Reading ${c.name}: $it songs"), false) }.let { (a, g) -> added += a; removed += g } }
            catch (e: IOException) { ensureActive(); ErrorLog.write("source", "${c.name}: ${e.message}", e); troubles.add("${c.name}：${e.message}") } // its songs stay, and the others are still asked
        }
        val shut = if (byHand && r.locked.isNotEmpty()) "\n" + t("有加密的下载文件不能播放：${StreamingDownloads.describe(r.locked)}。它们只能在原来的软件里播放。",
            "Protected downloads cannot be played: ${StreamingDownloads.describe(r.locked)}. Only their own app can play them.") else ""
        if (troubles.isNotEmpty()) message(troubles.joinToString("\n"))
        else if (added + removed + r.failed.size > 0) message(t("更新了 $added 首，移除 $removed 首", "$added updated, $removed removed") + if (r.failed.isEmpty()) "" else t("，${r.failed.size} 个文件无法读取", ", ${r.failed.size} unreadable") + shut)
        else if (byHand) message(t("曲库已是最新", "The library is up to date") + shut)
    }

    /** Blocks; throws with a readable message. */
    fun addSource(kind: SourceKind, name: String, address: String, user: String, password: String) { sources.add(kind, name, address, user, password); rescan(true) }
    fun removeSource(id: String) = scope.launch(Dispatchers.IO) {
        sources.remove(id)
        db.remove(db.fingerprints().keys.filter { it.startsWith("src://$id/") })
        reload()
    }

    /** Measures loudness and keeps the ReplayGain in the library, and in the files as well if the settings say so; those must be open for writing then. */
    fun measureGain(songs: List<Track>): Boolean {
        val local = songs.filter { !it.isNetwork }
        if (local.isEmpty()) { message(t("网络歌曲不能在这里计算响度", "Loudness of network songs cannot be measured")); return true }
        return work(t("正在计算响度…", "Measuring loudness…")) {
            val done = AtomicInteger()
            val failed = AtomicInteger()
            val width = Dispatchers.IO.limitedParallelism(maxOf(1, Runtime.getRuntime().availableProcessors() / 2))
            for ((key, album) in local.groupBy { it.albumKey }) {
                val meters = album.map { s -> async(width) {
                    val meter = try {
                        files.open(s.uri).use { LoudnessMeter.measure(it, s.cueStartMs / 1000.0, s.cueEndMs?.let { e -> e / 1000.0 }) { isActive } }
                    } catch (_: IOException) { failed.incrementAndGet(); null }
                    if (meter != null) LoudnessMeter.integrated(listOf(meter))?.let { db.setGain(s.id, LoudnessMeter.TARGET_LUFS - it, meter.peak) }
                    say(t("正在计算响度 ${done.incrementAndGet()} / ${local.size}", "Measuring loudness ${done.get()} of ${local.size}"), done.get() == local.size)
                    meter
                } }.awaitAll().filterNotNull()
                // An album figure only makes sense when the whole album was measured.
                if (album[0].album.isNotEmpty() && meters.size == tracks.value.orEmpty().count { it.albumKey == key })
                    LoudnessMeter.integrated(meters)?.let { db.setAlbumGain(album.map { s -> s.id }, LoudnessMeter.TARGET_LUFS - it, meters.maxOf { m -> m.peak }) }
            }
            if (settings.gainInFiles) {
                val ids = local.filter { !it.isCue }.map { it.id }.toSet()
                for (s in db.allTracks().filter { it.id in ids && it.trackGain != null }) {
                    ensureActive()
                    say(t("正在写入响度标签…", "Writing loudness tags…"), true)
                    try { tags.write(s.uri, TagEdit(TagEdit.gainTags(s.gain))); scanner.refresh(s.uri) } catch (e: IOException) { ErrorLog.write("gain", "${s.uri}: ${e.message}", e); failed.incrementAndGet() }
                }
            }
            message(t("已计算 ${done.get() - failed.get()} 首的响度", "Measured ${done.get() - failed.get()} songs") + if (failed.get() > 0) t("，${failed.get()} 首失败", ", ${failed.get()} failed") else "")
        }
    }

    /** The files must already be open for writing: see TagWriter.storeUri. */
    fun editTags(songs: List<Track>, edit: TagEdit) = work(t("正在写入标签…", "Writing tags…")) {
        val troubles = ArrayList<String>()
        val uris = songs.filter { !it.isNetwork && !it.isCue }.map { it.uri }.distinct()
        uris.forEachIndexed { i, uri ->
            ensureActive()
            say(t("正在写入标签 ${i + 1} / ${uris.size}", "Writing tags ${i + 1} of ${uris.size}"), true)
            try { tags.write(uri, edit); scanner.refresh(uri) } catch (e: IOException) { troubles.add("${Track.nameOf(uri)}：${e.message}") }
        }
        message(if (troubles.isEmpty()) t("已写入 ${uris.size} 个文件", "${uris.size} files changed") else troubles.take(3).joinToString("\n"))
    }

    /** What undoes the last batch of new names. */
    @Volatile var undoNames: List<RenameStep> = emptyList(); private set
    fun rename(steps: List<RenameStep>) = work(t("正在改名…", "Renaming…")) {
        val undo = ArrayList<RenameStep>()
        val troubles = ArrayList<String>()
        for (s in steps) {
            if (s.problem != null) continue
            ensureActive()
            try {
                val to = tags.rename(s.from, s.name)
                db.rename(s.from, to)
                undo.add(0, RenameStep(to, Track.nameOf(s.from), null))
            } catch (e: IOException) { troubles.add("${Track.nameOf(s.from)}：${e.message}") }
        }
        undoNames = undo
        message(if (troubles.isEmpty()) t("已改名 ${undo.size} 个文件", "${undo.size} files renamed") else troubles.take(3).joinToString("\n"))
    }

    companion object {
        @Volatile private var only: Music? = null
        fun of(context: Context) = only ?: synchronized(this) { only ?: Music(context.applicationContext).also { only = it } }
    }
}
