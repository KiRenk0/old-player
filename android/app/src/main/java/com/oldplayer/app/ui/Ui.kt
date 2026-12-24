package com.oldplayer.app.ui

import android.annotation.SuppressLint
import android.content.*
import android.icu.text.AlphabeticIndex
import android.icu.text.Collator
import android.media.AudioManager
import androidx.compose.runtime.*
import androidx.core.content.ContextCompat
import com.oldplayer.core.*
import com.oldplayer.core.audio.PlaybackState
import com.oldplayer.core.audio.SourceInfo
import com.oldplayer.core.library.*
import com.oldplayer.core.lyrics.LyricDocument
import com.oldplayer.core.lyrics.LyricParser
import com.oldplayer.core.visuals.VizBook
import kotlinx.coroutines.*
import kotlinx.coroutines.flow.*
import java.util.Locale

enum class Skin(val id: String, private val zh: String, private val en: String) {
    Wmp10("wmp10", "播放器 10 · XP 蓝", "Player 10 · XP blue"), Wmp11("wmp11", "播放器 11 · 黑玻璃", "Player 11 · black glass"),
    Wmp12("wmp12", "播放器 12 · 浅蓝", "Player 12 · pale blue"), Iphone("iphone", "老手机音乐", "Classic phone"), Ipod("ipod", "转盘播放器", "Click wheel");
    val title get() = t(zh, en)
}

enum class Section(private val zh: String, private val en: String) {
    Playlists("播放列表", "Playlists"), Artists("艺术家", "Artists"), Songs("歌曲", "Songs"), Albums("专辑", "Albums"), Genres("流派", "Genres"),
    Recent("最近播放", "Recently played"), Stats("听歌统计", "Statistics");
    val title get() = t(zh, en)
}

class Group(val title: String, val subtitle: String, val tracks: List<Track>, val playlist: Long? = null) { val cover get() = tracks.firstOrNull() }
class Stats(val week: String, val total: String, val tables: List<Pair<String, List<PlayStat>>>)
/** A letter for the index at the side and where its rows begin. */
class Mark(val label: String, val at: Int)
class Page(val section: Section, val group: Group?, val groups: List<Group>?, val songs: List<Track>, val stats: Stats?, val marks: List<Mark>)

class Action(val text: String, val icon: androidx.compose.ui.graphics.Path? = null, val danger: Boolean = false, val on: Boolean = false, val run: () -> Unit)
class Menu(val title: String, val actions: List<Action>)
/** Things only the activity can do. */
enum class Wish { ReadMusic, PickFolder }

/** What the skins show and what their buttons do. Lives as long as the process, so turning the phone or changing skin loses nothing. */
@SuppressLint("StaticFieldLeak") // the application context
class Ui private constructor(val context: Context) {
    val music = Music.of(context)
    val player = music.player
    val settings = music.settings
    val covers = Covers(context, music.files)
    val book = VizBook.load(context.assets.open("viz-presets.json").use { it.readBytes().decodeToString() })
    /** Work that should outlast the screen that asked for it. Has a frame clock, because Cover Flow moves in it. */
    val forever = CoroutineScope(SupervisorJob() + androidx.compose.ui.platform.AndroidUiDispatcher.Main)
    private val scope = forever
    private val audio = context.getSystemService(AudioManager::class.java)
    private val order: Collator = Collator.getInstance(Locale.CHINA).freeze() // frozen, so two threads may sort at once

    var skin by mutableStateOf(Skin.entries.firstOrNull { it.id == settings.skin } ?: Skin.Iphone); private set
    var viz by mutableStateOf(book.presets.firstOrNull { it.id == settings.viz } ?: book.presets.first()); private set
    var section by mutableStateOf(Section.Albums); private set
    var group by mutableStateOf<Group?>(null); private set
    var search by mutableStateOf("")
    var page by mutableStateOf(Page(Section.Albums, null, emptyList(), emptyList(), null, emptyList())); private set
    /** False until the library has been read, so nobody is told it is empty too early. */
    var ready by mutableStateOf(false); private set
    var tracks by mutableStateOf<List<Track>>(emptyList()); private set
    var albums by mutableStateOf<List<Group>>(emptyList()); private set
    var current by mutableStateOf<QueueEntry?>(null); private set
    var info by mutableStateOf<SourceInfo?>(null); private set
    var output by mutableStateOf(""); private set
    var playing by mutableStateOf(false); private set
    var queue by mutableStateOf<List<QueueEntry>>(emptyList()); private set
    var shuffle by mutableStateOf(false); private set
    var repeat by mutableStateOf(RepeatMode.Off); private set
    var scanning by mutableStateOf<String?>(null); private set
    var lyrics by mutableStateOf(NO_LYRICS); private set
    var toast by mutableStateOf<String?>(null); private set
    var volume by mutableFloatStateOf(0f); private set
    var position by mutableDoubleStateOf(0.0); private set
    var menu by mutableStateOf<Menu?>(null)
    var settingsOpen by mutableStateOf(false)
    var mayRead by mutableStateOf(music.mayReadIndex)
    val wishes = MutableSharedFlow<Wish>(extraBufferCapacity = 1)
    fun askToRead() { wishes.tryEmit(Wish.ReadMusic) }
    fun askForFolder() { wishes.tryEmit(Wish.PickFolder) }
    fun openSettings() { settingsOpen = true }

    val track get() = current?.track
    val duration get() = track?.durationMs?.takeIf { it > 0 }?.div(1000.0) ?: 0.0
    val progress get() = if (duration > 0) (position / duration).toFloat().coerceIn(0f, 1f) else 0f
    val positionText get() = Track.formatTime((position * 1000).toLong())
    val remainingText get() = "-" + Track.formatTime(((duration - position) * 1000).toLong())
    val formatText get() = info?.let { i ->
        listOfNotNull(i.codec.uppercase(), if (i.isDsd) "DSD" else null, "${(i.sampleRate / 100.0).let { if (it % 10 == 0.0) (it / 10).toInt().toString() else (it / 10).toString() }} kHz",
            if (i.bitDepth > 0) "${i.bitDepth} bit" else null, if (i.bitRate > 0) "${i.bitRate / 1000} kbps" else null).joinToString(" · ")
    } ?: ""

    init {
        fun <T> Flow<T>.into(set: (T) -> Unit) = scope.launch { collect { set(it) } }
        player.current.into { current = it; refreshPosition() }
        player.playing.into { info = it?.second }
        player.output.into { output = it }
        player.state.into { playing = it == PlaybackState.Playing; refreshPosition() }
        player.queue.into { queue = it }
        player.shuffle.into { shuffle = it }
        player.repeat.into { repeat = it }
        player.seeks.into { refreshPosition() }
        music.scanning.into { scanning = it }
        scope.launch { music.messages.collectLatest { toast = it; delay(3500); toast = null } }
        scope.launch {
            music.tracks.filterNotNull().collectLatest { all ->
                val sorted = withContext(Dispatchers.Default) { groups(Section.Albums, all) }
                tracks = all
                albums = sorted
                ready = true
            }
        }
        scope.launch {
            combine(snapshotFlow { Triple(section, group, search) }, music.tracks.filterNotNull(), music.changes) { s, all, _ -> s to all }
                .collectLatest { (s, all) -> page = withContext(Dispatchers.Default) { build(s.first, s.second, s.third.trim(), all) } }
        }
        scope.launch { player.current.map { it?.track }.distinctUntilChangedBy { it?.uri to it?.cueStartMs }.collectLatest { loadLyrics(it) } }
        scope.launch(Dispatchers.IO) { covers.trim() }
        readVolume()
        // Sent for every stream by all versions of Android, though it is not part of the documented interface.
        ContextCompat.registerReceiver(context, object : BroadcastReceiver() { override fun onReceive(c: Context, i: Intent) = readVolume() },
            IntentFilter("android.media.VOLUME_CHANGED_ACTION"), ContextCompat.RECEIVER_EXPORTED)
    }

    // ---- library -------------------------------------------------------------------------------

    private val letters = AlphabeticIndex<Int>(Locale.CHINA).addLabels(Locale.ENGLISH).buildImmutableIndex()
    /** A to Z with Chinese filed under its pinyin letter, everything else at the end. */
    private fun letter(name: String) = synchronized(letters) { letters.getBucketIndex(name) }.let { if (it <= 0) letters.bucketCount else it }
    private fun <T> Iterable<T>.byName(name: (T) -> String) = map { val n = name(it); Triple(letter(n), order.getCollationKey(n), it) }
        .sortedWith { a, b -> if (a.first != b.first) a.first - b.first else a.second.compareTo(b.second) }.map { it.third }
    private fun inAlbumOrder(all: List<Track>) = all.sortedWith(compareBy(order) { t: Track -> t.displayAlbum }.thenBy { it.discNo }.thenBy { it.trackNo }.thenBy { it.uri }.thenBy { it.cueStartMs })

    fun groups(section: Section, from: List<Track>): List<Group> = when (section) {
        Section.Artists -> from.groupBy { it.groupArtist.lowercase() }.values.map { g ->
            Group(g[0].groupArtist, t("${g.distinctBy { it.displayAlbum }.size} 张专辑，${g.size} 首", "${g.distinctBy { it.displayAlbum }.size} albums, ${g.size} songs"), inAlbumOrder(g)) }.byName { it.title }
        Section.Albums -> from.groupBy { it.albumKey.lowercase() }.values.map { g ->
            Group(g[0].displayAlbum, if (g.distinctBy { it.groupArtist.lowercase() }.size > 1) t("群星", "Various artists") else g[0].groupArtist, inAlbumOrder(g)) }.byName { it.title }
        Section.Genres -> from.groupBy { it.genre.ifEmpty { t("未知流派", "Unknown genre") }.lowercase() }.values.map { g ->
            Group(g[0].genre.ifEmpty { t("未知流派", "Unknown genre") }, songCount(g.size), inAlbumOrder(g)) }.byName { it.title }
        Section.Playlists -> music.db.playlists().map { Group(it.name, songCount(it.count), music.db.playlistTracks(it.id), it.id) }
        else -> emptyList()
    }

    fun songCount(n: Int) = t("$n 首歌曲", if (n == 1) "1 song" else "$n songs")
    fun allSongs() = tracks.byName { it.displayTitle }
    fun recent(limit: Int) = music.db.recent(limit)

    private fun build(section: Section, open: Group?, find: String, all: List<Track>): Page {
        fun fits(t: Track) = find.isEmpty() || t.displayTitle.contains(find, true) || t.artist.contains(find, true) || t.album.contains(find, true)
        if (open != null) {
            val fresh = if (open.playlist != null) music.db.playlistTracks(open.playlist) else { val byId = all.associateBy { it.id }; open.tracks.mapNotNull { byId[it.id] } }
            return Page(section, open, null, fresh.filter(::fits), null, emptyList())
        }
        return when (section) {
            Section.Songs -> all.filter(::fits).byName { it.displayTitle }.let { Page(section, null, null, it, null, marks(it) { s -> s.displayTitle }) }
            Section.Recent -> Page(section, null, null, recent(300).filter(::fits), null, emptyList())
            Section.Stats -> Page(section, null, null, emptyList(), stats(), emptyList())
            Section.Playlists -> Page(section, null, groups(section, all).filter { it.title.contains(find, true) }, emptyList(), null, emptyList())
            else -> groups(section, all.filter(::fits)).let { Page(section, null, it, emptyList(), null, marks(it) { g -> g.title }) }
        }
    }

    private fun <T> marks(rows: List<T>, name: (T) -> String): List<Mark> {
        if (rows.size < 40) return emptyList()
        var last = -1
        return rows.mapIndexedNotNull { i, r ->
            val b = letter(name(r))
            if (b == last) null else { last = b; Mark(letters.getBucket(b.coerceAtMost(letters.bucketCount - 1)).label.let { if (it == "…") "#" else it }, i) }
        }.distinctBy { it.label }
    }

    private fun stats(): Stats {
        val day = 86_400_000L
        val now = System.currentTimeMillis()
        fun words(p: Pair<Int, Long>): String { val m = p.second / 60_000; return t("${p.first} 次，${m / 60} 小时 ${m % 60} 分", "${p.first} plays, ${m / 60} h ${m % 60} min") }
        return Stats(words(music.db.totals(now - 7 * day)), words(music.db.totals(0)), listOf(t("30 天内的艺术家", "Artists, 30 days") to "artist", t("30 天内的歌曲", "Songs, 30 days") to "title",
            t("30 天内的专辑", "Albums, 30 days") to "album").map { (title, column) -> title to music.db.topPlayed(column, now - 30 * day, 10) }.filter { it.second.isNotEmpty() })
    }

    fun go(to: Section) { section = to; group = null; search = "" }
    fun open(g: Group?) { group = g }

    private suspend fun loadLyrics(track: Track?) {
        lyrics = NO_LYRICS
        if (track == null) return
        lyrics = withContext(Dispatchers.IO) { music.files.lyrics(track)?.let { LyricParser.parse(it) } } ?: NO_LYRICS
    }

    // ---- playing -------------------------------------------------------------------------------

    fun play(songs: List<Track>, at: Int) = player.playAll(songs, at)
    fun shuffleAll(songs: List<Track> = tracks) { if (songs.isEmpty()) return; player.setShuffle(true); player.playAll(songs, songs.indices.random()) }
    fun cycleRepeat() = player.setRepeat(RepeatMode.entries[(repeat.ordinal + 1) % 3])
    fun seekTo(share: Float) { position = share * duration; player.seek(position) }
    fun preview(share: Float) { position = share * duration }
    fun refreshPosition() { position = player.engine.position }
    /** For words that light up between two ticks. */
    fun exactPosition() = player.engine.position

    fun setLoudness(v: Float) {
        volume = v.coerceIn(0f, 1f)
        try { audio.setStreamVolume(AudioManager.STREAM_MUSIC, Math.round(volume * audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC)), 0) } catch (_: SecurityException) { } // do not disturb
    }
    private fun readVolume() {
        val most = audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC)
        val now = audio.getStreamVolume(AudioManager.STREAM_MUSIC)
        // Keep the finger's exact place when the system only confirms it.
        if (Math.round(volume * most) != now) volume = now / most.toFloat()
    }

    // ---- looks ---------------------------------------------------------------------------------

    fun wear(s: Skin) { skin = s; settings.skin = s.id }
    fun show(p: com.oldplayer.core.visuals.VizPreset) { viz = p; settings.viz = p.id }
    fun nextViz(step: Int) { val all = book.presets; show(all[(all.indexOf(viz) + step + all.size) % all.size]) }

    fun skinMenu() { menu = Menu(t("皮肤", "Skin"), Skin.entries.map { s -> Action(s.title, on = s == skin) { wear(s) } }) }
    fun vizMenu() { menu = Menu(t("可视化效果", "Visualisation"), book.presets.map { p -> Action(p.fullName, on = p === viz) { show(p) } }) }

    fun songMenu(track: Track, list: Group?) {
        menu = Menu(track.displayTitle, listOfNotNull(
            Action(t("下一首播放", "Play next"), Icons.Next) { player.enqueue(listOf(track), true) },
            Action(t("加入播放队列", "Add to queue"), Icons.Plus) { player.enqueue(listOf(track), false) },
            Action(t("添加到播放列表…", "Add to playlist…"), Icons.List) { playlistMenu(listOf(track)) },
            list?.playlist?.let { id -> Action(t("从列表中移除", "Remove from playlist"), Icons.Close, danger = true) { edit { music.db.setPlaylist(id, music.db.playlistTracks(id).map { it.id } - track.id) } } },
        ))
    }

    fun playlistMenu(songs: List<Track>) = scope.launch {
        val all = withContext(Dispatchers.IO) { music.db.playlists() }
        fun add(id: Long, name: String) = edit { music.db.addToPlaylist(id, songs.map { it.id }); music.message(t("已加入“$name”", "Added to “$name”")) }
        menu = Menu(t("添加到播放列表", "Add to playlist"), all.map { p -> Action(p.name, Icons.List) { add(p.id, p.name) } } +
            Action(t("新建播放列表", "New playlist"), Icons.Plus) {
                val taken = all.map { it.name }.toSet()
                val name = generateSequence(1) { it + 1 }.map { t("我的列表 $it", "My playlist $it") }.first { it !in taken }
                edit { music.db.addToPlaylist(music.db.createPlaylist(name), songs.map { it.id }); music.message(t("已加入“$name”", "Added to “$name”")) }
            })
    }

    private fun edit(change: () -> Unit) { scope.launch(Dispatchers.IO) { change(); music.changes.update { it + 1 } } }

    companion object {
        val NO_LYRICS = LyricDocument(emptyList(), false)
        @Volatile private var only: Ui? = null
        fun of(context: Context) = only ?: Ui(context.applicationContext).also { only = it }
    }
}

val LocalUi = staticCompositionLocalOf<Ui> { error("no Ui") }
