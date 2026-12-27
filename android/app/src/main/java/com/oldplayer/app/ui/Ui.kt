package com.oldplayer.app.ui

import android.annotation.SuppressLint
import android.content.*
import android.icu.text.AlphabeticIndex
import android.icu.text.Collator
import android.media.AudioManager
import android.net.Uri
import android.os.Build
import androidx.compose.runtime.*
import androidx.core.content.ContextCompat
import com.oldplayer.core.*
import com.oldplayer.core.audio.PlaybackState
import com.oldplayer.core.audio.SourceInfo
import com.oldplayer.core.library.*
import com.oldplayer.core.lyrics.*
import com.oldplayer.core.plugins.Plugin
import com.oldplayer.core.plugins.PluginBook
import com.oldplayer.core.plugins.PluginManifest
import com.oldplayer.core.visuals.VizBook
import kotlinx.coroutines.*
import kotlinx.coroutines.flow.*
import java.io.IOException
import java.util.Locale

enum class Skin(val id: String, private val zh: String, private val en: String) {
    Wmp9("wmp9", "播放器 9 · 经典银", "Player 9 · classic silver"), Wmp10("wmp10", "播放器 10 · XP 蓝", "Player 10 · XP blue"), Wmp11("wmp11", "播放器 11 · 黑玻璃", "Player 11 · black glass"),
    Wmp12("wmp12", "播放器 12 · 浅蓝", "Player 12 · pale blue"), Winamp("winamp", "经典绿显", "Classic Green LCD"),
    Zune("zune", "极简暗黑", "Minimal Dark"), Iphone("iphone", "老手机音乐", "Classic phone"), Ipod("ipod", "转盘播放器", "Click wheel");
    val title get() = t(zh, en)
}

enum class Section(private val zh: String, private val en: String) {
    Playlists("播放列表", "Playlists"), Artists("艺术家", "Artists"), Songs("歌曲", "Songs"), Albums("专辑", "Albums"), Genres("流派", "Genres"),
    Recent("最近播放", "Recently played"), Added("最近添加", "Recently added"), Favorites("我喜欢的", "Favorites"), Stats("听歌统计", "Statistics"),
    Folders("文件夹", "Folders"), AlbumArtists("专辑艺术家", "Album artists"), Composers("作曲", "Composers"), Years("年份", "Years"), Decades("年代", "Decades");
    val title get() = t(zh, en)
    companion object {
        /** Kept behind one entry where room is short. */
        val further = listOf(Folders, AlbumArtists, Composers, Years, Decades)
        val usual = entries - further.toSet()
    }
}

enum class SongSort(private val zh: String, private val en: String) {
    Default("默认", "Default"), Title("标题", "Title"), Artist("艺术家", "Artist"), Year("年份", "Year"), Added("添加时间", "Date added"), Plays("播放次数", "Play count");
    val title get() = t(zh, en)
}

class Group(val title: String, val subtitle: String, val tracks: List<Track>, val playlist: Long? = null, val smartPlaylist: Long? = null,
    /** Where this one was opened from, for folders in folders. */ val parent: Group? = null, val folder: FolderNode? = null,
    /** Set for a folder of playlists. */ val listFolder: Long? = null, /** The folder a playlist lies in. */ val folderId: Long? = null, /** Holds the songs without a value. */ val nameless: Boolean = false) {
    val cover get() = tracks.firstOrNull()
    val depth: Int get() = 1 + (parent?.depth ?: 0)
    fun within(g: Group) = Group(title, subtitle, tracks, playlist, smartPlaylist, g, folder, listFolder, folderId, nameless)
}
class Stats(val range: StatsRange, val periodLabel: String, val periodSummary: String, val detailSummary: String, val total: String, val tables: List<Pair<String, List<PlayStat>>>)
/** A letter for the index at the side and where its rows begin. */
class Mark(val label: String, val at: Int)
class Page(val section: Section, val group: Group?, val groups: List<Group>?, val songs: List<Track>, val stats: Stats?, val marks: List<Mark>,
    /** What is wrong with the search; empty when it is fine. */ val problem: String = "", val filters: List<FilterColumn>? = null,
    /** Headings by the place of the song they stand above. */ val heads: Map<Int, String> = emptyMap(), /** The other playlists, when they are shown as tabs. */ val tabs: List<Group> = emptyList())

/** A new one for every change, because the plugins in it change without being replaced. */
class Plugins(val all: List<Plugin>)

class Action(val text: String, val icon: androidx.compose.ui.graphics.Path? = null, val danger: Boolean = false, val on: Boolean = false, val run: () -> Unit)
class Menu(val title: String, val actions: List<Action>)
/** Things only the activity can do. */
enum class Wish { ReadMusic, PickFolder, PickImage, AllowOverlay, PickPlugin, ImportM3u, ExportM3u, ExportBackup, ImportBackup, EnterPip, ImportAutoEq, ExportYearReport, AskCamera, AskMicrophone, PickImpulse, ExportLyrics, PickShelf, PickBackground }
/** Files the user must agree to have changed, and where to put the answer. */
class WriteAsk(val uris: List<Uri>, val answer: CompletableDeferred<Boolean>, val trash: Boolean = false)

/** Pages that lie on top of any skin. */
sealed interface Window {
    data object Settings : Window
    data object Equalizer : Window
    data object Effects : Window
    data object Playback : Window
    data object Bookmarks : Window
    data object AddSource : Window
    data object Licences : Window
    class AboutPlugin(val id: String) : Window
    /** Asks before anything of the plugin is kept. */
    class InstallPlugin(val zip: ByteArray, val manifest: PluginManifest, val hasScript: Boolean) : Window
    class Tags(val songs: List<Track>) : Window {
        val edits = mutableStateMapOf<String, String>()
        val extras = mutableStateListOf<String>().apply {
            addAll(songs.flatMap { it.tags.items.map { field -> field.key } }.filter { it != "DATE" }.distinct().sorted())
        }
        var noCover by mutableStateOf(false)
        var opened = false
    }
    class Rename(val songs: List<Track>) : Window
    /** Asks for a line of text. [check] says what is wrong with it. */
    class Name(val title: String, val text: String, val label: String? = null, val note: String? = null, val check: ((String) -> String?)? = null, val tall: Boolean = false, val done: (String) -> Unit) : Window
    class Info(val song: Track) : Window
    data object Rules : Window
    class SmartPlaylistEdit(val id: Long?) : Window
    data object Duplicates : Window
    data object Streaming : Window
    data object ErrorLogView : Window
    data object YearReport : Window
    data object Cast : Window
    data object WebDavSync : Window
    data object PluginCatalog : Window
    data object LastFm : Window
    data object SelfieSing : Window
    data object LyricLooks : Window
    data object Appearance : Window
    data object WmpLayoutEdit : Window
    data object SongMenuEdit : Window
    data object HeadsetButtons : Window
    data object RadioPodcast : Window
    data object UpnpBrowse : Window
    data object LanRemote : Window
    data object ListenBrainz : Window
    data object UsbDac : Window
    /** Keeps what was done while the phone is turned or another page lies above. */
    class LyricEdit(val song: Track, start: LyricDocument) : Window {
        val editor = LyricEditor(start)
        /** Counts up with every change, because the editor itself says nothing. */
        var version by mutableIntStateOf(0); private set
        var dirty = false
        fun change(what: LyricEditor.() -> Unit) { editor.what(); dirty = true; version++ }
        fun undo() { if (editor.undo()) { dirty = true; version++ } }
    }
    class LyricLineEdit(val of: LyricEdit, val line: Int) : Window
    class LyricCard(val song: Track, val lyrics: LyricDocument, first: Int) : Window {
        var chosen by mutableStateOf((first until minOf(first + 4, lyrics.lines.size)).toSet()); private set
        var style by mutableStateOf(com.oldplayer.app.ui.LyricCard.Style.Cover)
        var extras by mutableStateOf(true)
        fun pick(i: Int) { chosen = if (i in chosen) chosen - i else if (chosen.size < com.oldplayer.app.ui.LyricCard.MOST) chosen + i else chosen }
    }
}

/** What the skins show and what their buttons do. Lives as long as the process, so turning the phone or changing skin loses nothing. */
@SuppressLint("StaticFieldLeak") // the application context
class Ui private constructor(val context: Context) {
    val music = Music.of(context)
    val player = music.player
    val settings = music.settings
    val covers = Covers(context, music.files, { settings.onlineCovers }, { music.plugins.cover(it) })
    var pendingExportName = ""
    /** Where the folder picker opens next, null for where it was last. */
    var folderHint: Uri? = null
    /** Who asked for a folder to put files in. */
    var onShelf: ((String) -> Unit)? = null
    private var pendingExportTracks: List<Track> = emptyList()
    var pendingYearReportPng: ByteArray = ByteArray(0)
    var inPip by mutableStateOf(false)
    var manualCarMode by mutableStateOf(false); private set
    var systemCarMode by mutableStateOf(false); private set
    var carDisplayLabel by mutableStateOf<String?>(null); private set
    var carClientLabel by mutableStateOf<String?>(null); private set
    private var carModeDismissed by mutableStateOf(false)
    val carConnected: Boolean get() = systemCarMode || carDisplayLabel != null || carClientLabel != null
    val carConnectionLabel: String get() = carClientLabel ?: carDisplayLabel ?: if (systemCarMode) t("车机模式", "Car Mode") else t("车载预览", "Car Preview")
    val inCarMode: Boolean get() = manualCarMode || (carConnected && settings.autoCarMode && !carModeDismissed)
    /** The effect that gets the impulse response being picked, by its place in the chain. */
    var impulseFor = -1
    var statsMode by mutableStateOf("local")
    var localStatsRange by mutableStateOf(StatsRange.Days30); private set
    var lastFmPeriod by mutableStateOf("1month"); private set
    var lastFmStats by mutableStateOf<com.oldplayer.core.sources.LastFmStats?>(null); private set
    var lastFmStatus by mutableStateOf(""); private set
    var lastFmBusy by mutableStateOf(false); private set
    val book = VizBook.load(context.assets.open("viz-presets.json").use { it.readBytes().decodeToString() })
    /** Work that should outlast the screen that asked for it. Has a frame clock, because Cover Flow moves in it. */
    val forever = CoroutineScope(SupervisorJob() + androidx.compose.ui.platform.AndroidUiDispatcher.Main)
    internal val scope = forever
    private val inTurn = Dispatchers.IO.limitedParallelism(1)
    val floating = FloatingLyrics(this)
    val status = StatusLyrics(this)
    val updater = Updater(this)
    private val audio = context.getSystemService(AudioManager::class.java)
    val order: Collator = Collator.getInstance(Locale.CHINA).freeze() // frozen, so two threads may sort at once

    val shelf = Shelf(this)
    val stage5 = UiStage5(this)
    val stage6 = UiStage6(this)

    var skin by mutableStateOf(Skin.entries.firstOrNull { it.id == settings.skin } ?: Skin.Iphone); private set
    var customTheme by mutableStateOf<com.oldplayer.core.plugins.SkinTheme?>(null); private set
    var plugins by mutableStateOf(Plugins(music.plugins.all)); private set
    /** The player's own effects, then those of plugins. */
    var effects by mutableStateOf(book.presets + music.plugins.effects); private set
    var viz by mutableStateOf(effects.firstOrNull { it.id == settings.viz } ?: effects.first()); private set
    var vizLowRes by mutableStateOf(settings.vizLowRes); private set
    var section by mutableStateOf(Section.Albums); private set
    var group by mutableStateOf<Group?>(null); private set
    var sort by mutableStateOf(SongSort.Default); private set
    var sortDesc by mutableStateOf(false); private set
    var pickedIds by mutableStateOf<Set<Long>>(emptySet()); private set
    val picking get() = pickedIds.isNotEmpty()
    var search by mutableStateOf("")
    var page by mutableStateOf(Page(Section.Albums, null, emptyList(), emptyList(), null, emptyList())); private set
    /** False until the library has been read, so nobody is told it is empty too early. */
    var ready by mutableStateOf(false); private set
    /** The songs to show; [Music.tracks] has the hidden ones too. */
    var tracks by mutableStateOf<List<Track>>(emptyList()); private set
    var albums by mutableStateOf<List<Group>>(emptyList()); private set
    var current by mutableStateOf<QueueEntry?>(null); private set
    var info by mutableStateOf<SourceInfo?>(null); private set
    var output by mutableStateOf(""); private set
    var playing by mutableStateOf(false); private set
    var queue by mutableStateOf<List<QueueEntry>>(emptyList()); private set
    var shuffle by mutableStateOf(false); private set
    var repeat by mutableStateOf(RepeatMode.Off); private set
    var sleep by mutableStateOf(SleepState()); private set
    var scanning by mutableStateOf<String?>(null); private set
    var lyrics by mutableStateOf(NO_LYRICS); private set
    var lyricOffsetMs by mutableIntStateOf(0); private set
    // The two lines under each line of the lyrics.
    var showReading by mutableStateOf(settings.showReading); private set
    var showTranslation by mutableStateOf(settings.showTranslation); private set
    var chineseReading by mutableStateOf(settings.chineseReading.let { if (it.isEmpty()) Lang.english else it == "on" }); private set
    val lyricsHaveMore get() = lyrics.lines.any { it.reading != null || !it.translation.isNullOrEmpty() || it.text.any { c -> c in '\u4E00'..'\u9FFF' } }
    fun setLines(reading: Boolean = showReading, translation: Boolean = showTranslation, chinese: Boolean = chineseReading) {
        showReading = reading; settings.showReading = reading
        showTranslation = translation; settings.showTranslation = translation
        if (chinese != chineseReading) { chineseReading = chinese; settings.chineseReading = if (chinese) "on" else "off"; lyricsAgain() }
        floating.update()
        status.update()
    }
    fun linesMenu() {
        menu = Menu(t("歌词", "Lyrics"), listOf(
            Action(t("显示读音", "Show pronunciation"), on = showReading) { setLines(reading = !showReading) },
            Action(t("显示翻译", "Show translation"), on = showTranslation) { setLines(translation = !showTranslation) },
            Action(t("中文歌词也标拼音", "Pinyin for Chinese lyrics too"), on = chineseReading) { setLines(chinese = !chineseReading) },
        ))
    }
    var singEnabled by mutableStateOf(false); private set
    /** Singing is on, but the first seconds are not separated yet. */
    var singPreparing by mutableStateOf(false); private set
    var vocalLevel by mutableFloatStateOf(settings.singVocalLevel.coerceIn(0f, 1f)); private set
    var cameraGranted by mutableStateOf(
        ContextCompat.checkSelfPermission(context, android.Manifest.permission.CAMERA) == android.content.pm.PackageManager.PERMISSION_GRANTED
    )
    var toast by mutableStateOf<String?>(null); private set
    var volume by mutableFloatStateOf(0f); private set
    var position by mutableDoubleStateOf(0.0); private set
    var menu by mutableStateOf<Menu?>(null)
    val windows = mutableStateListOf<Window>()
    var english by mutableStateOf(Lang.english); private set
    /** The picture last chosen for a cover. */
    var picked by mutableStateOf<ByteArray?>(null)
    var mayRead by mutableStateOf(music.mayReadIndex)
    val wishes = MutableSharedFlow<Wish>(extraBufferCapacity = 1)
    fun askToRead() { wishes.tryEmit(Wish.ReadMusic) }
    fun askForFolder() { wishes.tryEmit(Wish.PickFolder) }
    /** @param place below the shared storage. The picker falls back to its own start when there is no such folder. */
    fun askForFolder(place: String) { folderHint = android.provider.DocumentsContract.buildDocumentUri("com.android.externalstorage.documents", "primary:$place"); askForFolder() }
    fun wish(w: Wish) { wishes.tryEmit(w) }
    val writeAsks = MutableSharedFlow<WriteAsk>(extraBufferCapacity = 1)
    fun openSettings() { windows.add(Window.Settings) }
    fun back() {
        val top = windows.lastOrNull()
        if (top is Window.LyricEdit && top.dirty) menu = Menu(t("歌词还没有保存", "The lyrics are not saved"), listOf(
            Action(t("放弃修改", "Discard the changes"), Icons.Close, danger = true) { windows.remove(top) }, Action(t("保存…", "Save…"), Icons.Check) { keepMenu(top) }))
        else windows.removeLastOrNull()
    }

    fun speak(code: String) {
        settings.language = code
        Lang.choose(code)
        english = Lang.english
        music.changes.update { it + 1 }
    }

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
        player.current.into { current = it; lyricOffsetMs = it?.track?.lyricOffsetMs ?: 0; refreshPosition() }
        player.playing.into { info = it?.second }
        player.output.into { output = it }
        player.engine.onSingState = { s -> scope.launch { onSingState(s) } }
        player.state.into { playing = it == PlaybackState.Playing; refreshPosition() }
        player.queue.into { queue = it }
        player.shuffle.into { shuffle = it }
        player.repeat.into { repeat = it }
        player.sleep.into { sleep = it }
        player.seeks.into { refreshPosition() }
        music.scanning.into { scanning = it }
        music.connectedCarClient.into { label ->
            carClientLabel = label
            if (!carConnected) carModeDismissed = false
        }
        music.plugins.changes.into {
            plugins = Plugins(music.plugins.all)
            effects = book.presets + music.plugins.effects
            if (viz !in effects) show(effects.firstOrNull { it.id == viz.id } ?: effects.first())
        }
        scope.launch { music.messages.collectLatest { toast = it; delay(3500); toast = null } }
        scope.launch {
            combine(music.tracks.filterNotNull(), snapshotFlow { shelf.rules }) { all, rules -> all to rules }.collectLatest { (all, rules) ->
                val (shown, sorted) = withContext(Dispatchers.Default) { all.filter(rules::shows).let { it to groups(Section.Albums, it) } }
                tracks = shown
                albums = sorted
                ready = true
            }
        }
        scope.launch {
            combine(snapshotFlow { Triple(section, group, search) }, snapshotFlow { sort to sortDesc }, snapshotFlow { shelf.how }, music.tracks.filterNotNull(), music.changes) { s, orderBy, how, all, _ -> Triple(s, orderBy, how to all) }
                .collectLatest { (s, orderBy, from) -> page = withContext(Dispatchers.Default) { build(s.first, s.second, s.third.trim(), from.second.filter(from.first.rules::shows), from.first, orderBy.first, orderBy.second) } }
        }
        scope.launch { player.current.map { it?.track }.distinctUntilChangedBy { it?.uri to it?.cueStartMs }.collectLatest { stage5.onTrackChanged(it); loadLyrics(it) } }
        scope.launch(Dispatchers.IO) { covers.trim() }
        floating.update()
        status.update()
        tellWords()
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
        Section.Artists, Section.AlbumArtists -> by(if (section == Section.Artists) Facet.Artist else Facet.AlbumArtist, from) { g -> g.distinctBy { it.displayAlbum }.size.let { n -> t("$n 张专辑，${g.size} 首", "$n albums, ${g.size} songs") } }
        Section.Albums -> from.groupBy { it.albumKey.lowercase() }.values.map { g ->
            Group(g[0].displayAlbum, if (g.distinctBy { it.groupArtist.lowercase() }.size > 1) t("群星", "Various artists") else g[0].groupArtist, inAlbumOrder(g)) }.byName { it.title }
        Section.Genres -> by(Facet.Genre, from)
        Section.Composers -> by(Facet.Composer, from)
        Section.Years -> by(Facet.Year, from)
        Section.Decades -> by(Facet.Decade, from)
        Section.Folders -> shelf.folders(null, from).orEmpty()
        Section.Playlists -> {
            val allItems = music.db.allPlaylistItemIds()
            val byId = (music.tracks.value ?: from).associateBy { it.id }
            music.db.playlists().map { p ->
                val list = allItems[p.id]?.mapNotNull { byId[it] } ?: emptyList()
                Group(p.name, songCount(p.count), list, p.id, folderId = p.folderId)
            } +
                music.db.smartPlaylists().map { sp ->
                    val list = SmartPlaylistEngine.evaluate(from, SmartSpec.parse(sp.rulesJson))
                    Group(sp.name, t("智能 · ${list.size} 首", "Smart · ${list.size} songs"), list, smartPlaylist = sp.id, folderId = sp.folderId)
                }
        }
        else -> emptyList()
    }

    private fun by(facet: Facet, from: List<Track>, about: (List<Track>) -> String = { songCount(it.size) }) = LibraryViews.group(from, facet, shelf.rules)
        .map { g -> Group(facet.titleOf(g.key), about(g.tracks), inAlbumOrder(g.tracks), nameless = g.key.isEmpty()) }
        .partition { !it.nameless }.let { (named, others) -> named.byName { it.title } + others }

    fun songCount(n: Int) = t("$n 首歌曲", if (n == 1) "1 song" else "$n songs")
    fun allSongs() = tracks.byName { it.displayTitle }
    fun recent(limit: Int) = music.db.recent(limit).filter(shelf.rules::shows)

    private fun applySort(list: List<Track>, by: SongSort, desc: Boolean, fallback: (List<Track>) -> List<Track>): List<Track> = when (by) {
        SongSort.Default -> fallback(list)
        SongSort.Title -> list.sortedWith(if (desc) compareByDescending(order) { it.displayTitle } else compareBy(order) { it.displayTitle })
        SongSort.Artist -> list.sortedWith(
            (if (desc) compareByDescending<Track, String>(order) { it.displayArtist } else compareBy<Track, String>(order) { it.displayArtist })
                .thenBy(order) { it.displayAlbum }.thenBy { it.trackNo }
        )
        SongSort.Year -> list.sortedWith(
            compareBy<Track> { it.year == 0 }
                .thenBy { if (desc) -it.year else it.year }
                .thenBy(order) { it.displayTitle }
        )
        SongSort.Added -> list.sortedWith(
            (if (desc) compareByDescending<Track> { it.addedAt } else compareBy { it.addedAt })
                .thenBy(order) { it.displayTitle }
        )
        SongSort.Plays -> list.sortedWith(
            (if (desc) compareByDescending<Track> { it.playCount } else compareBy { it.playCount })
                .thenBy(order) { it.displayTitle }
        )
    }

    private fun build(section: Section, open: Group?, find: String, all: List<Track>, how: How, by: SongSort, desc: Boolean): Page {
        val finder = Shelf.Finder(find, all)
        val named: (Group) -> Boolean = { it.title.contains(find, true) }
        /** Searches, filters, sorts and groups, in this order. */
        fun list(songs: List<Track>, lettered: Boolean = false, tabs: List<Group> = emptyList(), usual: (List<Track>) -> List<Track> = { it }): Page {
            val (left, filters) = finder.of(songs).let { if (shelf.filters(how, section, open)) shelf.filter(it, how) else it to null }
            val sorted = applySort(left, by, desc) { if (finder.sorts) it else usual(it) }
            // One open album is a group by itself.
            val (rows, heads) = how.grouping?.takeIf { !(open != null && section == Section.Albums) }?.let { shelf.together(sorted, it) } ?: (sorted to emptyMap())
            val marks = if (lettered && how.grouping == null && !finder.sorts && (by == SongSort.Default || by == SongSort.Title)) marks(rows) { it.displayTitle } else emptyList()
            return Page(section, open, null, rows, null, marks, finder.problem, filters, heads, tabs)
        }
        if (open?.listFolder != null) return Page(section, open, shelf.lists(open, groups(section, all)).filter(named), emptyList(), null, emptyList())
        if (open != null) {
            if (open.folder != null) shelf.folders(open, all, finder::of)?.let { return Page(section, open, it, emptyList(), null, emptyList(), finder.problem) }
            val fresh = when {
                open.playlist != null -> music.db.playlistTracks(open.playlist)
                open.smartPlaylist != null -> music.db.smartPlaylists().firstOrNull { it.id == open.smartPlaylist }
                    ?.let { SmartPlaylistEngine.evaluate(all, SmartSpec.parse(it.rulesJson)) } ?: emptyList()
                else -> { val byId = all.associateBy { it.id }; open.tracks.mapNotNull { byId[it.id] } }
            }
            return list(fresh, tabs = if (how.tabs && section == Section.Playlists) groups(section, all) else emptyList())
        }
        return when (section) {
            Section.Songs -> list(all, lettered = true) { it.byName { s -> s.displayTitle } }
            Section.Recent -> list(recent(300))
            Section.Added -> list(all) { it.sortedWith(compareByDescending<Track> { s -> s.addedAt }.thenBy(order) { s -> s.displayTitle }) }
            Section.Favorites -> list(all.filter { it.rating >= 4 }) { it.sortedWith(compareByDescending<Track> { s -> s.rating }.thenBy(order) { s -> s.displayTitle }) }
            Section.Stats -> Page(section, null, null, emptyList(), stats(all), emptyList())
            Section.Playlists -> groups(section, all).let { if (find.isEmpty()) shelf.lists(null, it) else it.filter(named) }.let { Page(section, null, it, emptyList(), null, emptyList()) }
            Section.Folders -> Page(section, null, shelf.folders(null, all, finder::of), emptyList(), null, emptyList(), finder.problem)
            else -> groups(section, finder.of(all)).let { Page(section, null, it, emptyList(), null, marks(it) { g -> if (g.nameless) "" else g.title }, finder.problem) }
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

    private fun stats(from: List<Track>): Stats {
        val snap = LocalStats.summarize(music.tracks.value ?: from, music.db.allHistory(), localStatsRange)
        fun words(plays: Int, ms: Long): String {
            val m = ms / 60_000
            return t("$plays 次，${m / 60} 小时 ${m % 60} 分", "$plays plays, ${m / 60} h ${m % 60} min")
        }
        val label = when (localStatsRange) {
            StatsRange.Days7 -> t("7 天", "7 days")
            StatsRange.Days30 -> t("30 天", "30 days")
            StatsRange.Days90 -> t("90 天", "90 days")
            StatsRange.ThisYear -> t("今年", "This year")
            StatsRange.All -> t("全部时间", "All time")
        }
        val detail = t(
            "${snap.uniqueTracks} 首歌曲 · ${snap.uniqueArtists} 位艺术家 · ${snap.activeDays} 个听歌日",
            "${snap.uniqueTracks} songs · ${snap.uniqueArtists} artists · ${snap.activeDays} active days",
        )
        val tables = listOf(
            t("艺术家", "Artists") to snap.topArtists,
            t("歌曲", "Songs") to snap.topSongs,
            t("专辑", "Albums") to snap.topAlbums,
            t("流派", "Genres") to snap.topGenres,
        ).filter { it.second.isNotEmpty() }
        return Stats(localStatsRange, label, words(snap.periodPlays, snap.periodMs), detail, words(snap.allTimePlays, snap.allTimeMs), tables)
    }

    fun selectLocalStatsRange(range: StatsRange) {
        localStatsRange = range
        music.changes.update { it + 1 }
    }

    fun selectStatsMode(mode: String) {
        statsMode = if (mode == "lastfm") "lastfm" else "local"
        if (statsMode == "lastfm" && lastFmStats == null && music.lastFmConfig().hasReadCredentials && !lastFmBusy) refreshLastFmStats()
    }

    fun selectLastFmPeriod(period: String) {
        lastFmPeriod = period
        if (statsMode == "lastfm" && music.lastFmConfig().hasReadCredentials && !lastFmBusy) refreshLastFmStats()
    }

    fun refreshLastFmStats() {
        val cfg = music.lastFmConfig()
        if (!cfg.hasReadCredentials) {
            lastFmStatus = t("请先在设置中填写 Last.fm API Key 和用户名", "Configure Last.fm API key and username in Settings first")
            return
        }
        lastFmBusy = true
        lastFmStatus = t("正在从 Last.fm 读取统计…", "Loading stats from Last.fm…")
        scope.launch(Dispatchers.IO) {
            try {
                val data = music.fetchLastFmStats(lastFmPeriod)
                withContext(Dispatchers.Main) {
                    lastFmStats = data
                    lastFmStatus = t("已更新：${data.user}（总计 ${data.totalScrobbles} 次）", "Updated: ${data.user} (${data.totalScrobbles} scrobbles)")
                }
            } catch (e: Exception) {
                ErrorLog.write("lastfm", e.message ?: "$e", e)
                withContext(Dispatchers.Main) { lastFmStatus = t("读取失败：${e.message}", "Load failed: ${e.message}") }
            } finally {
                withContext(Dispatchers.Main) { lastFmBusy = false }
            }
        }
    }

    fun flushLastFmQueue() {
        lastFmBusy = true
        scope.launch(Dispatchers.IO) {
            try {
                val r = music.flushLastFm()
                withContext(Dispatchers.Main) {
                    lastFmStatus = if (!r.error.isNullOrEmpty()) t("补发失败：${r.error}", "Flush failed: ${r.error}")
                    else t("已补发 ${r.submitted} 条，待发 ${r.remaining} 条", "Submitted ${r.submitted}, ${r.remaining} pending")
                }
            } finally {
                withContext(Dispatchers.Main) { lastFmBusy = false }
            }
        }
    }

    fun go(to: Section) { section = to; group = null; search = ""; pickedIds = emptySet() }
    fun open(g: Group?) { group = g; pickedIds = emptySet() }
    fun up() = open(group?.parent)

    val sortLabel: String get() = if (sort == SongSort.Default) t("排序", "Sort") else "${sort.title} ${if (sortDesc) "↓" else "↑"}"
    fun sortBy(by: SongSort) {
        if (by == sort && by != SongSort.Default) sortDesc = !sortDesc
        else { sort = by; sortDesc = by in setOf(SongSort.Year, SongSort.Added, SongSort.Plays) }
    }
    fun sortMenu() {
        menu = Menu(t("排序", "Sort"), SongSort.entries.map { by ->
            val label = by.title + if (by == sort && by != SongSort.Default) (if (sortDesc) " ↓" else " ↑") else ""
            Action(label, on = by == sort) { sortBy(by) }
        } + shelf.listActions())
    }

    fun setRating(songs: List<Track>, rating: Int) {
        val value = rating.coerceIn(0, 5)
        val valid = songs.filter { it.id > 0 }
        if (valid.isEmpty()) return
        val updated = valid.associate { it.id to it.copy(rating = value) }
        tracks = tracks.map { updated[it.id] ?: it }
        player.refresh(updated)
        scope.launch(Dispatchers.IO) {
            for (s in valid) music.db.setRating(s.id, value)
            music.changes.update { it + 1 }
        }
    }

    fun ratingMenu(songs: List<Track>) {
        menu = Menu(t("星级", "Rating"), listOf(Action(t("清除评分", "Clear rating"), Icons.Close) { setRating(songs, 0) }) +
            (1..5).map { r -> Action("★".repeat(r), Icons.Star) { setRating(songs, r) } })
    }

    private fun marked() { pickedIds.singleOrNull()?.let { id -> player.setCursor(tracks.firstOrNull { it.id == id }) } }
    fun startPick(track: Track) { if (track.id > 0) pickedIds = pickedIds + track.id; marked() }
    fun togglePick(track: Track) { if (track.id > 0) pickedIds = if (track.id in pickedIds) pickedIds - track.id else pickedIds + track.id; marked() }
    fun pickAll(songs: List<Track>) { pickedIds = songs.map { it.id }.filter { it > 0 }.toSet() }
    fun clearPick() { pickedIds = emptySet() }

    fun pickedMenu(songs: List<Track>, list: Group?) {
        val chosen = songs.filter { it.id in pickedIds }
        if (chosen.isEmpty()) return
        val own = chosen.filter(::editable)
        menu = Menu(t("已选 ${chosen.size} 首", "${chosen.size} selected"), listOfNotNull(
            Action(t("下一首播放", "Play next"), Icons.Next) { player.enqueue(chosen, true); clearPick() },
            Action(t("加入播放队列", "Add to queue"), Icons.Plus) { player.enqueue(chosen, false); clearPick() },
            Action(t("添加到播放列表…", "Add to playlist…"), Icons.List) { playlistMenu(chosen); clearPick() },
            Action(t("星级…", "Rating…"), Icons.Star) { ratingMenu(chosen); clearPick() },
            Action(t("编辑标签…", "Edit tags…"), Icons.Tag) { windows.add(Window.Tags(own)); clearPick() }.takeIf { own.isNotEmpty() },
            Action(t("按标签改文件名…", "Rename files from tags…"), Icons.Lyrics) { windows.add(Window.Rename(own)); clearPick() }.takeIf { own.isNotEmpty() },
            Action(t("文件工具：转换、查标签、移动…", "File tools: convert, look up, move…"), Icons.Tune) { fileMenu(chosen); clearPick() },
            Action(t("计算响度", "Measure loudness"), Icons.Volume) { measure(chosen); clearPick() },
            list?.playlist?.let { id ->
                Action(t("从列表中移除", "Remove from playlist"), Icons.Close, danger = true) {
                    val gone = chosen.map { it.id }.toSet()
                    edit { music.db.setPlaylist(id, music.db.playlistTracks(id).map { it.id }.filter { it !in gone }) }
                    clearPick()
                }
            },
        ) + commands(chosen).map { a -> Action(a.text, a.icon, a.danger, a.on) { a.run(); clearPick() } })
    }

    private suspend fun loadLyrics(track: Track?) {
        lyrics = NO_LYRICS
        if (track == null) return
        lyrics = withContext(Dispatchers.IO) { (music.db.ownLyrics(track.id) ?: music.files.lyrics(track)?.takeIf { it.isNotBlank() } ?: music.plugins.lyrics(track)?.takeIf { it.isNotBlank() } ?: if (settings.onlineLyrics) online(track) else null)?.let { Readings.add(LyricParser.parse(it), chineseReading) } } ?: NO_LYRICS
    }
    fun lyricsAgain() = scope.launch { loadLyrics(track) }
    fun setLyricOffset(ms: Int) {
        lyricOffsetMs = ms
        val t = track ?: return
        val updated = t.copy(lyricOffsetMs = ms)
        if (t.id > 0) {
            player.refresh(mapOf(t.id to updated))
            tracks = tracks.map { if (it.id == t.id) updated else it }
            scope.launch(Dispatchers.IO) { music.db.setLyricOffset(t.id, ms) }
        }
    }

    // ---- how lyrics look; see also UiLyrics.kt -------------------------------------------------

    private var ownLook by mutableStateOf(settings.lyricLook)
    val lyricLook get() = ownLook.copy(translation = showTranslation, roman = showReading)
    fun lookLyrics(look: LyricLook) { settings.lyricLook = look; ownLook = settings.lyricLook; setLines(look.roman, look.translation) }
    /** Where the lyrics are now, in their own time. */
    fun lyricMs() = (exactPosition() * 1000).toInt() + lyricOffsetMs
    fun lineNow(): LyricLine? = lyrics.takeIf { it.synced }?.let { it.lines.getOrNull(it.indexAt(lyricMs())) }

    var sessionWords by mutableStateOf(SessionWords.of(settings.sessionWords)); private set
    fun sendWords(how: SessionWords) { settings.sessionWords = how.name; sessionWords = how; music.lyricLine.value = "" }
    /** Tells headsets, cars and the notification each line as it comes. */
    private fun tellWords() = scope.launch {
        snapshotFlow { Triple(sessionWords != SessionWords.Off, playing, lyrics) }.collectLatest { (wanted, playing, _) ->
            if (!wanted) return@collectLatest
            do { music.lyricLine.value = lineNow()?.text.orEmpty(); delay(150) } while (playing)
        }
    }
    internal var lyricsToExport = ""

    /** What came from the net is kept, so a song is only ever asked about once. */
    private fun online(track: Track): String? {
        val name = java.security.MessageDigest.getInstance("SHA-1").digest("${track.artist}\n${track.title}\n${track.durationMs / 4000}".toByteArray()).joinToString("") { "%02x".format(it) }
        val kept = java.io.File(context.cacheDir, "lyrics").apply { mkdirs() }.resolve(name)
        return if (kept.exists()) kept.readText() else LrcLib.find(track)?.also { kept.writeText(it) }
    }

    // ---- playing -------------------------------------------------------------------------------

    fun play(songs: List<Track>, at: Int) = player.playAll(songs, at)
    fun openExternal(uri: Uri, displayName: String?) = scope.launch(Dispatchers.IO) {
        val path = if (uri.scheme == "file") uri.path ?: uri.toString() else uri.toString()
        val all = music.tracks.value ?: music.db.allTracks()
        val known = all.filter { it.uri == path }.sortedBy { it.cueStartMs }
        if (known.isNotEmpty()) { player.playAll(known, 0); return@launch }
        StreamingDownloads.lockedBy(displayName ?: path)?.let {
            music.message(t("这是${it.name}的加密下载文件，只能在原来的软件里播放", "This is a protected download of ${it.name} and only plays in its own app"))
            return@launch
        }
        try {
            val track = music.files.open(path).use { d ->
                SongFiles.read(d, Track(uri = path), displayName?.takeIf { it.isNotBlank() } ?: Track.nameOf(path))
            }
            player.playAll(listOf(track), 0)
        } catch (_: IOException) {
            music.message(t("无法打开这个文件", "Cannot open this file"))
        } catch (_: SecurityException) {
            music.message(t("没有权限打开这个文件", "No permission to open this file"))
        }
    }
    fun shuffleAll(songs: List<Track> = tracks) { if (songs.isEmpty()) return; player.setShuffle(true); player.playAll(songs, songs.indices.random()) }
    fun cycleRepeat() = player.setRepeat(RepeatMode.entries[(repeat.ordinal + 1) % 3])
    fun seekTo(share: Float) { position = share * duration; player.seek(position) }
    fun preview(share: Float) { position = share * duration }
    fun refreshPosition() { position = player.position }
    /** For words that light up between two ticks. */
    fun exactPosition() = player.position

    val sleepText: String get() = when {
        sleep.afterTrack -> t("播完这首再停", "End of song")
        sleep.endAtMs != null -> {
            val mins = ((sleep.endAtMs!! - System.currentTimeMillis() + 59_999) / 60_000).coerceAtLeast(1)
            t("剩 $mins 分钟", "$mins min left")
        }
        else -> t("关", "Off")
    }

    fun sleepMenu() {
        fun set(ms: Long?, after: Boolean, note: String) { player.setSleepTimer(ms, after); music.message(note) }
        menu = Menu(t("睡眠定时器", "Sleep timer"), listOf(
            Action(t("关闭", "Off"), on = !sleep.active) { set(null, false, t("已关闭睡眠定时器", "Sleep timer off")) },
            Action(t("播完这首再停", "End of current song"), on = sleep.afterTrack) { set(null, true, t("将在播完这首歌后停止", "Will stop after this song")) },
        ) + listOf(15, 30, 45, 60, 90).map { mins ->
            Action(t("$mins 分钟", "$mins min"), Icons.Moon) { set(mins * 60_000L, false, t("将在 $mins 分钟后暂停播放", "Will pause in $mins min")) }
        })
    }

    fun pitchMenu(then: () -> Unit = {}) {
        val current = settings.engine.pitchSemitones
        menu = Menu(t("音高", "Pitch"), (12 downTo -12).map { v ->
            Action(pitchText(v.toDouble()), on = kotlin.math.abs(current - v) < 0.01) {
                val next = settings.engine.copy(pitchSemitones = v.toDouble())
                settings.engine = next
                player.apply(next)
                then()
            }
        })
    }

    fun loopMenu() {
        val sound = music.sound
        menu = Menu(t("片段循环 (A-B)", "Repeat a passage (A-B)"), listOf(
            Action(t("从这里开始", "Start here"), Icons.Play) { sound.markLoopStart() },
            Action(t("到这里为止", "End here"), Icons.Stop) { sound.markLoopEnd() },
            Action(t("取消循环", "Stop repeating"), Icons.Close) { sound.clearLoop() }))
    }

    fun importImpulse(name: String, open: () -> java.io.InputStream?) = scope.launch(Dispatchers.IO) {
        try {
            val file = (open() ?: throw IOException(t("无法打开文件", "Cannot open file"))).use { music.sound.addImpulse(name, it) }
            val chain = music.sound.effects
            if (chain.getOrNull(impulseFor)?.kind == com.oldplayer.core.audio.EffectKind.Convolution) music.sound.setEffects(chain.mapIndexed { i, e -> if (i == impulseFor) e.copy(file = file) else e })
        } catch (e: IOException) { music.message(e.message ?: "$e") } catch (_: SecurityException) { music.message(t("无法打开文件", "Cannot open file")) }
    }

    fun speedMenu(then: () -> Unit = {}) {
        val current = settings.engine.playbackSpeed
        menu = Menu(t("播放速度", "Playback speed"), listOf(0.5, 0.75, 0.9, 1.0, 1.1, 1.25, 1.5, 1.75, 2.0).map { v ->
            val label = if (v == 1.0) t("1.0x（正常）", "1.0x (normal)") else "${v}x"
            Action(label, on = kotlin.math.abs(current - v) < 0.01) {
                val next = settings.engine.copy(playbackSpeed = v)
                settings.engine = next
                player.apply(next)
                music.message(t("播放速度：${v}x", "Playback speed: ${v}x"))
                then()
            }
        })
    }

    fun importM3u(name: String, bytes: ByteArray) = scope.launch(Dispatchers.IO) {
        try {
            val entries = M3u.parse(bytes)
            val (matched, total) = M3u.match(entries, music.db.allTracks())
            val title = name.ifBlank { t("导入的列表", "Imported playlist") }
            val id = music.db.createPlaylist(title)
            if (matched.isNotEmpty()) music.db.setPlaylist(id, matched.map { it.id })
            music.changes.update { it + 1 }
            music.message(t("已导入“$title”：${matched.size} / $total 首", "Imported “$title”: ${matched.size} / $total songs"))
        } catch (e: IOException) {
            ErrorLog.write("m3u", e.message ?: "$e", e)
            music.message(t("导入失败：${e.message}", "Import failed: ${e.message}"))
        }
    }

    fun startExportM3u(title: String, tracks: List<Track>) {
        pendingExportName = "$title.m3u8"
        pendingExportTracks = tracks
        wish(Wish.ExportM3u)
    }

    fun finishExportM3u(open: () -> java.io.OutputStream?) = scope.launch(Dispatchers.IO) {
        try {
            val content = M3u.export(pendingExportTracks)
            (open() ?: throw IOException(t("无法写入文件", "Cannot write file"))).use { it.write(content.toByteArray(Charsets.UTF_8)) }
            music.message(t("已导出 ${pendingExportTracks.size} 首", "Exported ${pendingExportTracks.size} songs"))
        } catch (e: IOException) {
            ErrorLog.write("m3u", e.message ?: "$e", e)
            music.message(t("导出失败：${e.message}", "Export failed: ${e.message}"))
        }
    }

    fun exportBackup(open: () -> java.io.OutputStream?) = scope.launch(Dispatchers.IO) {
        try {
            val e = settings.engine
            val bs = BackupSettings(
                skin = settings.skin, viz = settings.viz, language = settings.language,
                eqEnabled = settings.eqOn, eqPreamp = settings.eqPreamp.toDouble(), eqGains = settings.eqGains,
                replayGain = e.replayGain.name, replayGainPreampDb = e.replayGainPreampDb,
                crossfadeSeconds = e.crossfadeSeconds, playbackSpeed = e.playbackSpeed,
                onlineLyrics = settings.onlineLyrics, onlineCovers = settings.onlineCovers,
                lyricOffsetMs = settings.lyricOffsetMs, shuffle = settings.shuffle, repeat = settings.repeat,
                wheelClicks = settings.wheelClicks,
                lyricScale = lyricLook.scale.toDouble(), lyricCentered = lyricLook.centered, lyricSpacing = lyricLook.spacing.toDouble(), lyricBlur = lyricLook.blur,
                lyricGlow = lyricLook.glow,
                vizLowRes = settings.vizLowRes,
                pitchSemitones = e.pitchSemitones, fadeMs = e.fadeMs, smartCrossfade = e.smartCrossfade, skipSilence = e.skipSilence, volumeLimit = e.volumeLimit,
                rememberPlaces = settings.rememberPlaces, followCursor = settings.followCursor,
                effects = com.oldplayer.core.audio.EffectBook.write(music.sound.effects), soundPresets = settings.soundPresets.ifEmpty { "[]" },
                showReading = showReading, showTranslation = showTranslation, smartMix = e.smartMix,
                meterMode = settings.meterMode, waveformSeek = settings.waveformSeek, wmpLayout = settings.wmpLayoutJson,
                coverColor = settings.coverColor, customFont = settings.customFont, darkMode = settings.darkMode,
                lowSpecMode = settings.lowSpecMode, songMenu = settings.songMenuJson, headsetButtons = settings.headsetButtonsJson,
            )
            val json = Backup.exportJson(music.db, bs)
            (open() ?: throw IOException(t("无法写入文件", "Cannot write file"))).use { it.write(json.toByteArray(Charsets.UTF_8)) }
            music.message(t("备份已保存", "Backup saved"))
        } catch (e: IOException) {
            ErrorLog.write("backup", e.message ?: "$e", e)
            music.message(t("备份失败：${e.message}", "Backup failed: ${e.message}"))
        }
    }

    fun importBackup(open: () -> java.io.InputStream?) = scope.launch(Dispatchers.IO) {
        try {
            val text = (open() ?: throw IOException(t("无法打开文件", "Cannot open file"))).use { it.readBytes().decodeToString() }
            val data = Backup.parse(text)
            val res = Backup.restore(music.db, data)
            withContext(Dispatchers.Main) {
                val s = data.settings
                s.skin?.let { id -> Skin.entries.firstOrNull { it.id == id }?.let(::wear) }
                s.viz?.let { id -> effects.firstOrNull { it.id == id }?.let(::show) }
                s.language?.let(::speak)
                s.eqEnabled?.let { settings.eqOn = it }
                s.eqPreamp?.let { settings.eqPreamp = it.toFloat() }
                s.eqGains?.let { settings.eqGains = it }
                player.engine.setEqualizer(settings.eqOn, settings.eqPreamp.toDouble(), settings.eqGains)
                var eng = settings.engine
                s.replayGain?.let { n -> com.oldplayer.core.audio.ReplayGainMode.entries.firstOrNull { it.name == n }?.let { eng = eng.copy(replayGain = it) } }
                s.replayGainPreampDb?.let { eng = eng.copy(replayGainPreampDb = it) }
                s.crossfadeSeconds?.let { eng = eng.copy(crossfadeSeconds = it) }
                s.playbackSpeed?.let { eng = eng.copy(playbackSpeed = it.coerceIn(0.5, 2.0)) }
                eng = eng.copy(pitchSemitones = (s.pitchSemitones ?: eng.pitchSemitones).coerceIn(-12.0, 12.0), fadeMs = (s.fadeMs ?: eng.fadeMs).coerceIn(0, 5000),
                    smartCrossfade = s.smartCrossfade ?: eng.smartCrossfade, skipSilence = s.skipSilence ?: eng.skipSilence, volumeLimit = (s.volumeLimit ?: eng.volumeLimit).coerceIn(0.1, 1.0))
                s.smartMix?.let { eng = eng.copy(smartMix = it) }
                setLines(s.showReading ?: showReading, s.showTranslation ?: showTranslation)
                settings.engine = eng
                player.apply(eng)
                s.effects?.let { music.sound.setEffects(com.oldplayer.core.audio.EffectBook.read(it)) }
                s.soundPresets?.let { settings.soundPresets = com.oldplayer.core.audio.SoundPreset.write(com.oldplayer.core.audio.SoundPreset.read(it)) }
                s.rememberPlaces?.let { n -> PlaceMemory.entries.firstOrNull { it.name == n }?.let(music.sound::setPlaces) }
                s.followCursor?.let(music.sound::setFollowCursor)
                s.onlineLyrics?.let { settings.onlineLyrics = it }
                lookLyrics(lyricLook.copy(scale = s.lyricScale?.toFloat() ?: lyricLook.scale, centered = s.lyricCentered ?: lyricLook.centered, spacing = s.lyricSpacing?.toFloat() ?: lyricLook.spacing,
                    blur = s.lyricBlur ?: lyricLook.blur, glow = s.lyricGlow ?: lyricLook.glow))
                s.onlineCovers?.let { settings.onlineCovers = it }
                s.lyricOffsetMs?.let { settings.lyricOffsetMs = it }
                s.shuffle?.let { player.setShuffle(it) }
                s.repeat?.let { n -> RepeatMode.entries.firstOrNull { it.name == n }?.let { player.setRepeat(it) } }
                s.wheelClicks?.let { settings.wheelClicks = it }
                s.vizLowRes?.let(::setVizLowRes)
                s.meterMode?.let { n -> MeterMode.entries.firstOrNull { it.name.equals(n, true) }?.let(stage5::chooseMeterMode) }
                s.waveformSeek?.let(stage5::chooseWaveformSeek)
                s.wmpLayout?.let { stage5.updateWmpLayout(WmpLayout.parse(it)) }
                if (s.coverColor != null || s.customFont != null || s.darkMode != null || s.lowSpecMode != null) {
                    stage5.updateLook(stage5.look.copy(
                        coverColor = s.coverColor ?: stage5.look.coverColor,
                        customFont = s.customFont ?: stage5.look.customFont,
                        darkMode = s.darkMode ?: stage5.look.darkMode,
                        lowSpecMode = s.lowSpecMode ?: stage5.look.lowSpecMode,
                    ))
                }
                s.songMenu?.let { stage5.updateSongMenu(SongMenuConfig.parse(it)) }
                s.headsetButtons?.let { stage5.updateHeadsetButtons(HeadsetButtons.parse(it)) }
            }
            music.reload()
            music.message(t(
                "已恢复：${res.tracksMatched} 首曲目、${res.playlistsRestored} 个列表、${res.smartPlaylistsRestored} 个智能列表、${res.historyAdded} 条记录",
                "Restored: ${res.tracksMatched} tracks, ${res.playlistsRestored} playlists, ${res.smartPlaylistsRestored} smart playlists, ${res.historyAdded} history rows",
            ))
        } catch (e: IOException) {
            ErrorLog.write("backup", e.message ?: "$e", e)
            music.message(t("恢复失败：${e.message}", "Restore failed: ${e.message}"))
        }
    }

    fun removeFromLibrary(track: Track) = edit {
        music.db.remove(listOf(track.uri))
        scope.launch { music.reload() }
    }

    fun importAutoEq(name: String, text: String) {
        val profile = com.oldplayer.core.audio.AutoEqParser.parse(text, name)
        if (profile.bands.isEmpty()) {
            music.message(t("未能在这个文件里识别到 Filter 参数", "No Filter entries were found in this file"))
            return
        }
        music.applyPeq(true, profile.name, profile.preampDb, profile.bands)
        music.changes.update { it + 1 }
        music.message(t("已导入 ${profile.name}（${profile.bands.size} 个频段）", "Imported ${profile.name} (${profile.bands.size} bands)"))
    }

    fun saveYearReport(png: ByteArray, year: Int) {
        pendingYearReportPng = png
        pendingExportName = "oldplayer-$year.png"
        wish(Wish.ExportYearReport)
    }

    fun finishExportYearReport(open: () -> java.io.OutputStream?) = scope.launch(Dispatchers.IO) {
        try {
            (open() ?: throw IOException(t("无法写入文件", "Cannot write file"))).use { it.write(pendingYearReportPng) }
            music.message(t("图片已保存", "Picture saved"))
        } catch (e: IOException) {
            ErrorLog.write("year-report", e.message ?: "$e", e)
            music.message(t("保存失败：${e.message}", "Save failed: ${e.message}"))
        }
    }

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

    fun wear(s: Skin) { customTheme = null; skin = s; settings.skin = s.id }
    fun wearTheme(th: com.oldplayer.core.plugins.SkinTheme) {
        customTheme = th
        skin = Skin.entries.firstOrNull { it.id == th.base } ?: Skin.Wmp11
        settings.skin = th.id
    }
    fun show(p: com.oldplayer.core.visuals.VizPreset) { viz = p; settings.viz = p.id }
    @JvmName("updateVizLowRes")
    fun setVizLowRes(low: Boolean) { vizLowRes = low; settings.vizLowRes = low }
    fun setSing(enabled: Boolean, level: Float = vocalLevel) {
        if (enabled && !player.engine.canSing) {
            singEnabled = false
            music.message(t("比特完美输出和多声道输出不改动声音，请先切换到标准输出再唱歌", "Bit-perfect and multichannel output leave the sound alone. Switch to standard output to sing."))
            return
        }
        vocalLevel = level.coerceIn(0f, 1f)
        settings.singVocalLevel = vocalLevel
        singEnabled = enabled
        if (!enabled) singPreparing = false
        player.engine.setSing(enabled, vocalLevel)
    }
    private fun onSingState(s: com.oldplayer.core.audio.SingState) {
        singPreparing = s == com.oldplayer.core.audio.SingState.Preparing
        if (s != com.oldplayer.core.audio.SingState.TooSlow && s != com.oldplayer.core.audio.SingState.Failed) return
        singEnabled = false
        music.message(
            if (s == com.oldplayer.core.audio.SingState.TooSlow) t("这台设备来不及实时分离人声，已关闭唱歌", "This device is too slow to separate the vocals while playing. Sing is off.")
            else t("无法分离人声：缺少模型文件或内存不足", "Cannot separate the vocals: the model file is missing or there is too little memory."),
        )
    }
    /** Runs once the user has answered about the microphone. */
    var afterMicrophone: (() -> Unit)? = null
    fun openSelfieSing() {
        cameraGranted = ContextCompat.checkSelfPermission(context, android.Manifest.permission.CAMERA) == android.content.pm.PackageManager.PERMISSION_GRANTED
        if (windows.lastOrNull() !== Window.SelfieSing) windows.add(Window.SelfieSing)
    }
    fun nextViz(step: Int) { val all = effects; show(all[(all.indexOf(viz) + step + all.size) % all.size]) }

    fun enterCarMode() { manualCarMode = true; carModeDismissed = false }
    fun exitCarMode() { manualCarMode = false; if (carConnected) carModeDismissed = true }
    fun updateSystemCarMode(isCar: Boolean) {
        systemCarMode = isCar
        if (!carConnected) carModeDismissed = false
    }
    fun updateCarDisplay(label: String?) {
        carDisplayLabel = label
        if (!carConnected) carModeDismissed = false
    }
    fun cyclePlaybackSpeed() {
        val steps = listOf(1.0, 1.25, 1.5, 0.75)
        val cur = settings.engine.playbackSpeed
        val idx = steps.indexOfFirst { kotlin.math.abs(it - cur) < 0.05 }
        val next = steps[(idx + 1) % steps.size]
        val eng = settings.engine.copy(playbackSpeed = next)
        settings.engine = eng
        player.apply(eng)
        music.message(t("播放速度：${next}x", "Playback speed: ${next}x"))
    }
    fun toggleFavoriteCurrent() {
        val cur = track ?: return
        if (cur.id > 0) setRating(listOf(cur), if (cur.rating >= 4) 0 else 5)
    }

    fun skinMenu() {
        val base = Skin.entries.map { s -> Action(s.title, on = customTheme == null && s == skin) { wear(s) } }
        val extra = music.plugins.themes.map { th -> Action(th.name.toString(), on = customTheme?.id == th.id) { wearTheme(th) } }
        menu = Menu(t("皮肤", "Skin"), base + extra)
    }
    fun vizMenu() {
        val quality = Action(
            if (vizLowRes) t("画质：低清（点此切回高清）", "Quality: Low-res (tap for HD)")
            else t("画质：高清（点此切换低清）", "Quality: HD (tap for Low-res)"),
            Icons.Tune,
            on = vizLowRes,
        ) { setVizLowRes(!vizLowRes) }
        menu = Menu(t("可视化效果", "Visualisation"), listOf(quality) + effects.map { p -> Action(p.fullName, on = p === viz) { show(p) } })
    }

    // ---- plugins -------------------------------------------------------------------------------

    /** What plugins add to the menu of these songs. */
    private fun commands(songs: List<Track>) = music.plugins.commands.map { c -> Action(c.name.toString(), Icons.Tune) { scope.launch { music.plugins.run(c, songs) } } }

    /** Changes to plugins touch files, so they happen away from the screen, one after the other. The answer is whether it worked. */
    fun change(act: PluginBook.() -> Unit) = scope.async(inTurn) {
        try { music.plugins.act(); true } catch (e: IOException) { music.message(e.message ?: "$e"); false }
    }

    /** Looks at the file the user has picked and asks whether to install it. */
    fun offerPlugin(read: () -> java.io.InputStream?) = scope.launch {
        try {
            windows.add(withContext(Dispatchers.IO) {
                val zip = PluginManifest.run { (read() ?: throw IOException(t("无法打开这个文件", "Cannot open this file"))).use { it.upTo(20_000_000) } } ?: throw IOException(t("这个文件太大", "This file is too large"))
                val (json, code) = PluginManifest.unzip(zip.inputStream())
                Window.InstallPlugin(zip, PluginManifest.parse(json), code != null)
            })
        } catch (e: IOException) { music.message(e.message ?: "$e") } catch (_: SecurityException) { music.message(t("无法打开这个文件", "Cannot open this file")) }
    }
    fun install(w: Window.InstallPlugin) = scope.launch {
        if (!change { install(w.zip) }.await()) return@launch
        windows.remove(w)
        if (windows.none { it is Window.AboutPlugin && it.id == w.manifest.id }) windows.add(Window.AboutPlugin(w.manifest.id))
        if (lyrics === NO_LYRICS) lyricsAgain()
    }

    // ---- menus ---------------------------------------------------------------------------------

    fun songMenu(track: Track, list: Group?) {
        val liked = track.rating >= 4
        val items = linkedMapOf<String, Action>()
        items["playNext"] = Action(t("下一首播放", "Play next"), Icons.Next) { player.enqueue(listOf(track), true) }
        items["addQueue"] = Action(t("加入播放队列", "Add to queue"), Icons.Plus) { player.enqueue(listOf(track), false) }
        if (track.id > 0) {
            items["favorite"] = Action(if (liked) t("取消喜欢", "Unfavorite") else t("喜欢", "Favorite"), Icons.Star) { setRating(listOf(track), if (liked) 0 else 5) }
            items["rating"] = Action(t("星级…", "Rating…"), Icons.Star) { ratingMenu(listOf(track)) }
            items["select"] = Action(t("多选…", "Select multiple…"), Icons.Check) { startPick(track) }
        }
        items["playlist"] = Action(t("添加到播放列表…", "Add to playlist…"), Icons.List) { playlistMenu(listOf(track)) }
        if (editable(track)) items["tags"] = Action(t("编辑标签…", "Edit tags…"), Icons.Tag) { windows.add(Window.Tags(listOf(track))) }
        items["tools"] = Action(t("文件工具：转换、查标签、移动…", "File tools: convert, look up, move…"), Icons.Tune) { fileMenu(listOf(track)) }
        items["info"] = Action(t("歌曲信息…", "Song info…"), Icons.Note) { windows.add(Window.Info(track)) }
        if (track.id == this.track?.id) items["loop"] = Action(t("片段循环 (A-B)…", "Repeat a passage (A-B)…"), Icons.Repeat) { loopMenu() }
        if (track.id > 0 && track.id == this.track?.id) items["bookmarks"] = Action(t("书签…", "Bookmarks…"), Icons.Tag) { windows.add(Window.Bookmarks) }
        list?.playlist?.let { id -> items["removeFromList"] = Action(t("从列表中移除", "Remove from playlist"), Icons.Close, danger = true) { edit { music.db.setPlaylist(id, music.db.playlistTracks(id).map { it.id } - track.id) } } }
        val ordered = stage5.songMenuConfig.resolve(items.keys.toList()).mapNotNull { items[it] }
        menu = Menu(track.displayTitle, ordered + commands(listOf(track)))
    }

    internal fun editable(t: Track) = !t.isNetwork && !t.isCue

    fun groupMenu(g: Group) {
        val own = g.tracks.filter(::editable)
        menu = Menu(g.title, listOfNotNull(
            Action(t("播放", "Play"), Icons.Play) { play(g.tracks, 0) },
            Action(t("随机播放", "Shuffle"), Icons.Shuffle) { shuffleAll(g.tracks) },
            Action(t("下一首播放", "Play next"), Icons.Next) { player.enqueue(g.tracks, true) },
            Action(t("加入播放队列", "Add to queue"), Icons.Plus) { player.enqueue(g.tracks, false) },
            Action(t("添加到播放列表…", "Add to playlist…"), Icons.List) { playlistMenu(g.tracks) },
            Action(t("编辑标签…", "Edit tags…"), Icons.Tag) { windows.add(Window.Tags(own)) }.takeIf { own.isNotEmpty() },
            Action(t("按标签改文件名…", "Rename files from tags…"), Icons.Lyrics) { windows.add(Window.Rename(own)) }.takeIf { own.isNotEmpty() },
            Action(t("文件工具：转换、查标签、移动…", "File tools: convert, look up, move…"), Icons.Tune) { fileMenu(g.tracks) },
            Action(t("计算响度", "Measure loudness"), Icons.Volume) { measure(g.tracks) },
            g.smartPlaylist?.let { id -> Action(t("编辑智能规则…", "Edit smart rules…"), Icons.Tune) { windows.add(Window.SmartPlaylistEdit(id)) } },
            g.smartPlaylist?.let { id -> Action(t("删除智能列表", "Delete smart playlist"), Icons.Close, danger = true) { edit { music.db.deleteSmartPlaylist(id) } } },
            g.playlist?.let { id -> Action(t("列表改名…", "Rename playlist…"), Icons.List) { windows.add(Window.Name(t("列表改名", "Rename playlist"), g.title) { n -> edit { music.db.renamePlaylist(id, n) } }) } },
            (g.playlist != null || g.smartPlaylist != null).let { ok -> if (ok) Action(t("导出为 M3U…", "Export as M3U…"), Icons.List) { startExportM3u(g.title, g.tracks) } else null },
            g.playlist?.let { id -> Action(t("删除播放列表", "Delete playlist"), Icons.Close, danger = true) { edit { music.db.deletePlaylist(id) } } },
        ) + shelf.folderActions(g) + commands(g.tracks))
    }

    internal fun busy(started: Boolean) { if (!started) music.message(t("请等当前的工作结束", "Please wait for the current job to finish")) }
    fun measure(songs: List<Track>) { scope.launch { if (!settings.gainInFiles || mayWrite(songs.filter(::editable))) busy(music.measureGain(songs)) } }

    /** Asks for the right to change these files where the system wants the user to agree. */
    internal suspend fun mayWrite(songs: List<Track>): Boolean {
        val paths = songs.map { it.uri }.filter { !it.startsWith("content:") }.distinct()
        if (paths.isEmpty()) return true
        val uris = if (Build.VERSION.SDK_INT >= 30) withContext(Dispatchers.IO) { paths.mapNotNull { music.tags.storeUri(it) } } else emptyList()
        if (Build.VERSION.SDK_INT >= 30 && uris.size != paths.size) {
            music.message(t("有文件不在系统媒体库中，请先添加所在文件夹", "Files are missing from the system library. Add their folder first."))
            return false
        }
        val batches = if (uris.isEmpty()) listOf(emptyList()) else uris.chunked(1000)
        for (batch in batches) if (!CompletableDeferred<Boolean>().also { writeAsks.emit(WriteAsk(batch, it)) }.await()) return false
        return true
    }
    fun saveTags(songs: List<Track>, edit: TagEdit) = scope.launch { if (mayWrite(songs)) { busy(music.editTags(songs, edit)); covers.forget() } }
    fun rename(songs: List<Track>, steps: List<RenameStep>) = scope.launch {
        val moving = steps.filter { it.problem == null }.map { it.from }.toSet()
        if (mayWrite(songs.filter { it.uri in moving })) busy(music.rename(steps))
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

    internal fun edit(change: () -> Unit) = scope.launch(Dispatchers.IO) { change(); music.changes.update { it + 1 } }

    companion object {
        fun pitchText(semitones: Double) = if (semitones == 0.0) t("原来的音高", "Original") else "%+.1f".format(Locale.ROOT, semitones).removeSuffix(".0").let { t("$it 半音", "$it semitones") }
        val NO_LYRICS = LyricDocument(emptyList(), false)
        @Volatile private var only: Ui? = null
        fun of(context: Context) = only ?: Ui(context.applicationContext).also { only = it }
    }
}

val LocalUi = staticCompositionLocalOf<Ui> { error("no Ui") }
