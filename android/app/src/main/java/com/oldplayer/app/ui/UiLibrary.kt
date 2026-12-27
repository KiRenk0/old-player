package com.oldplayer.app.ui

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.oldplayer.core.library.*
import com.oldplayer.core.t
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/** One line of a filter column. The key is null for "all". */
class FilterValue(val key: String?, val title: String, val count: Int)
class FilterColumn(val facet: Facet, val values: List<FilterValue>, val chosen: Set<String>)

/** Everything besides the songs that decides what a page lists. Read once for each page, so the work in the background sees one state. */
data class How(val rules: LibraryRules, val filtering: Boolean, val facets: List<Facet>, val chosen: Map<Facet, Set<String>>, val grouping: TitleFormat?, val tabs: Boolean)

/** Searching, the further views, filters, folders of playlists and queues set aside. [Ui] only has the ways in. */
class Shelf(private val ui: Ui) {
    private val settings = ui.settings
    private val db = ui.music.db
    private val scope get() = ui.forever
    private val inTurn = Dispatchers.IO.limitedParallelism(1)

    var rules by mutableStateOf(settings.rules); private set
    private var filtering by mutableStateOf(settings.filtersOpen)
    private var facets by mutableStateOf(settings.filterFacets)
    private var chosen by mutableStateOf<Map<Facet, Set<String>>>(emptyMap())
    private var groupingText by mutableStateOf(settings.songGrouping)
    private var grouping by mutableStateOf(TitleFormat.parseOrNull(settings.songGrouping).takeIf { settings.songGrouping.isNotEmpty() })
    private var lineText by mutableStateOf(settings.songLine)
    private var line by mutableStateOf(TitleFormat.parseOrNull(settings.songLine).takeIf { settings.songLine.isNotEmpty() })
    var tabs by mutableStateOf(settings.playlistTabs); private set
    val how get() = How(rules, filtering, facets, chosen, grouping, tabs)

    fun use(new: LibraryRules) { settings.rules = new; rules = new; ui.open(null) }
    fun showTabs(on: Boolean) { settings.playlistTabs = on; tabs = on }

    // ---- search --------------------------------------------------------------------------------

    /** What the search box asks for. Ordinary words look in title, artist and album, as they always have. */
    class Finder(private val text: String, all: List<Track>) {
        private val parsed = if (text.isEmpty()) null else TrackQuery.parse(text, TrackQuery.namesIn(all))
        val problem = parsed?.error ?: ""
        val query = parsed?.query
        val sorts = query?.sorts == true
        fun of(tracks: List<Track>) = when {
            text.isEmpty() -> tracks
            problem.isNotEmpty() -> emptyList()
            query != null -> query.apply(tracks)
            else -> tracks.filter { t -> t.displayTitle.contains(text, true) || t.artist.contains(text, true) || t.album.contains(text, true) }
        }
    }

    // ---- folders -------------------------------------------------------------------------------

    private val names = Comparator<String> { a, b -> ui.order.compare(a, b) }
    private var tree: Pair<List<Track>, FolderNode>? = null
    @Synchronized private fun treeOf(all: List<Track>) = (tree?.takeIf { it.first === all } ?: (all to FolderNode.tree(all, names)).also { tree = it }).second
    private fun FolderNode.at(path: String): FolderNode? = if (this.path == path) this else folders.firstNotNullOfOrNull { it.at(path) }

    /** The last step of a folded path. A network library goes by its own name. */
    private fun labelOf(node: FolderNode): String {
        if (node.name.startsWith("src://") && node.name.indexOf('/', 6) < 0) return ui.music.sources.all.firstOrNull { it.id == node.name.drop(6) }?.name ?: node.name
        return node.name.substringAfterLast('/').ifEmpty { node.name }
    }

    /** One step down: everything below, then each folder. Null when there is no further folder in this one. A single folder at the top is open from the start. */
    fun folders(open: Group?, all: List<Track>, found: (List<Track>) -> List<Track> = { it }): List<Group>? {
        val root = treeOf(all)
        val only = root.folders.singleOrNull()?.takeIf { root.tracks.isEmpty() && it.folders.isNotEmpty() }
        val node = if (open == null) only ?: root else open.folder?.let { root.at(it.path) ?: it } ?: return null
        if (open != null && node.folders.isEmpty()) return null
        fun Iterable<Track>.asStored() = sortedWith(compareBy<Track, String>(ui.order) { it.uri }.thenBy { it.cueStartMs })
        val inside = node.folders.map { f -> found(f.allTracks.asStored()).let { Group(labelOf(f), ui.songCount(it.size), it, parent = open, folder = f) } }.filter { it.tracks.isNotEmpty() }
        val whole = if (node === root) null else found(node.allTracks.asStored()).takeIf { it.isNotEmpty() }?.let { Group(t("全部歌曲", "All Songs"), labelOf(node), it, parent = open) }
        return listOfNotNull(whole) + inside
    }

    // ---- folders of playlists ------------------------------------------------------------------

    private fun countOfLists(n: Int) = t("$n 个列表", if (n == 1) "1 playlist" else "$n playlists")

    /** The folders and then the playlists outside of them, or what is in the folder that is open. */
    fun lists(open: Group?, all: List<Group>): List<Group> {
        if (open != null) return all.filter { it.folderId == open.listFolder }.map { it.within(open) }
        val folders = db.playlistFolders()
        return folders.map { f -> all.filter { it.folderId == f.id }.let { own -> Group(f.name, countOfLists(own.size), own.flatMap { it.tracks }, listFolder = f.id) } } + all.filter { l -> folders.none { it.id == l.folderId } }
    }

    fun moveMenu(g: Group) = scope.launch {
        val folders = withContext(inTurn) { db.playlistFolders() }
        fun move(to: () -> Long?) = change { db.movePlaylist(g.playlist ?: g.smartPlaylist!!, g.smartPlaylist != null, to()) }
        ui.menu = Menu(t("移到文件夹", "Move to folder"), listOf(Action(t("不放进文件夹", "No folder"), on = g.folderId == null) { move { null } }) +
            folders.map { f -> Action(f.name, Icons.List, on = g.folderId == f.id) { move { f.id } } } +
            Action(t("新建文件夹…", "New folder…"), Icons.Plus) { ui.windows.add(Window.Name(t("新建文件夹", "New folder"), "") { n -> move { db.createPlaylistFolder(n) } }) })
    }

    /** What the menu of a folder has besides playing it. */
    fun folderActions(g: Group): List<Action> = listOfNotNull(
        g.folder?.let { f -> Action(t("不显示这个文件夹", "Hide this folder"), Icons.Close) { use(rules.copy(excludedFolders = rules.excludedFolders + f.path)) } },
        if (g.playlist != null || g.smartPlaylist != null) Action(t("移到文件夹…", "Move to folder…"), Icons.List) { moveMenu(g) } else null,
        g.listFolder?.let { id -> Action(t("文件夹改名…", "Rename folder…"), Icons.List) { ui.windows.add(Window.Name(t("文件夹改名", "Rename folder"), g.title) { n -> change { db.renamePlaylistFolder(id, n) } }) } },
        g.listFolder?.let { id -> Action(t("删除文件夹（保留列表）", "Delete folder (keeps playlists)"), Icons.Close, danger = true) { change { db.deletePlaylistFolder(id) } } },
    )

    private fun change(act: () -> Unit) { scope.launch(inTurn) { act(); ui.music.changes.update { it + 1 } } }

    // ---- filter --------------------------------------------------------------------------------

    fun filters(how: How, section: Section, open: Group?) = how.filtering && open == null && section in plainLists

    /** Each column lists what the columns before it leave. A choice that is not there at the moment is passed over, not forgotten. */
    fun filter(all: List<Track>, how: How): Pair<List<Track>, List<FilterColumn>> {
        var left = all
        return how.facets.map { facet ->
            val groups = LibraryViews.group(left, facet, how.rules, names)
            val keys = groups.mapTo(HashSet()) { it.key.lowercase() }
            val on = how.chosen[facet].orEmpty().filterTo(HashSet()) { it in keys }
            val column = FilterColumn(facet, listOf(FilterValue(null, t("全部（${groups.size}）", "All (${groups.size})"), left.size)) + groups.map { FilterValue(it.key.lowercase(), facet.titleOf(it.key), it.tracks.size) }, on)
            if (on.isNotEmpty()) left = LibraryViews.narrow(left, mapOf(facet to on), how.rules)
            column
        }.let { left to it }
    }

    fun openFilters(on: Boolean) { settings.filtersOpen = on; filtering = on }
    /** A tap picks one value, [more] adds to what is picked or takes it away. */
    fun choose(column: FilterColumn, value: FilterValue, more: Boolean) {
        val key = value.key
        chosen = chosen + (column.facet to when {
            key == null -> emptySet()
            more -> if (key in column.chosen) column.chosen - key else column.chosen + key
            column.chosen == setOf(key) -> emptySet()
            else -> setOf(key)
        })
    }

    fun facetMenu(facet: Facet) {
        val at = facets.indexOf(facet)
        if (at < 0) return
        fun set(new: List<Facet>) { settings.filterFacets = new; facets = new; chosen = chosen.filterKeys { it in new } }
        ui.menu = Menu(t("筛选栏", "Filter column"), Facet.entries.filter { it == facet || it !in facets }.map { f -> Action(f.title, on = f == facet) { set(facets.toMutableList().also { it[at] = f }) } } + listOfNotNull(
            if (facets.size < 4) Action(t("增加一栏", "Add a column"), Icons.Plus) { set(facets.toMutableList().also { l -> l.add(at + 1, Facet.entries.first { it !in l }) }) } else null,
            if (facets.size > 1) Action(t("去掉这一栏", "Remove this column"), Icons.Close) { set(facets - facet) } else null,
        ))
    }

    // ---- groups and the second line ------------------------------------------------------------

    /** Brings the songs of a group together, so that they play in the order they are shown. The headings stand at the first song of each. */
    fun together(songs: List<Track>, by: TitleFormat): Pair<List<Track>, Map<Int, String>> {
        val heads = HashMap<Int, String>()
        val list = ArrayList<Track>(songs.size)
        for ((name, own) in songs.groupBy { by.apply(it) }) { heads[list.size] = name.ifEmpty { t("（无）", "(none)") }; list += own }
        return list to heads
    }

    /** The listener's own text below a title; null leaves it to the skin. */
    val ownLine get() = line != null
    fun lineOf(s: Track): String? = line?.apply(s)

    private val groupings get() = listOf(t("不分组", "None") to "", t("专辑", "Album") to "%album artist% - %album%[ '('%date%')']", t("艺术家", "Artist") to "%artist%", t("流派", "Genre") to "%genre%",
        t("年份", "Year") to "\$left(%date%,4)", t("文件夹", "Folder") to "%directoryname%", t("星级", "Rating") to "\$repeat(★,%rating%)")
    private val lines get() = listOf(t("艺术家和专辑", "Artist and album") to "", t("格式和码率", "Format and bit rate") to "%codec%[ · %samplerate% Hz][ · %bitrate% kbps]", t("年份和流派", "Year and genre") to "[%date%][ · %genre%]",
        t("播放次数", "Play count") to t("'播放 '\$num(%play_count%,1)' 次'", "\$num(%play_count%,1)' plays'"), t("文件夹", "Folder") to "%directoryname%")

    private fun patternMenu(title: String, now: String, usual: List<Pair<String, String>>, set: (String) -> Unit) {
        ui.menu = Menu(title, usual.map { (name, pattern) -> Action(name, on = pattern == now) { set(pattern) } } + Action(t("自定义…", "Custom…"), Icons.Tune, on = usual.none { it.second == now }) {
            ui.windows.add(Window.Name(title, now, t("标题格式", "Title formatting"), t("例如 %artist%[ - %album%]。方括号里的字段没有内容时，整段不显示。", "Such as %artist%[ - %album%]. A part in brackets is left out when its field is empty."),
                { text -> try { TitleFormat.parse(text); null } catch (e: PatternException) { e.message } }, done = set))
        })
    }
    fun groupingMenu() = patternMenu(t("分组", "Group by"), groupingText, groupings) { p -> grouping = if (p.isEmpty()) null else TitleFormat.parse(p); groupingText = p; settings.songGrouping = p }
    fun lineMenu() = patternMenu(t("第二行内容", "Second line"), lineText, lines) { p -> line = if (p.isEmpty()) null else TitleFormat.parse(p); lineText = p; settings.songLine = p }

    /** Stands below the orders in the sort menu, so the lists look as they did until something is chosen. */
    fun listActions(): List<Action> = listOfNotNull(
        if (ui.group == null && ui.section in plainLists) Action(t("筛选", "Filter"), Icons.Search, on = filtering) { openFilters(!filtering) } else null,
        if (ui.group != null && ui.section == Section.Albums) null else Action(t("分组…", "Group by…"), Icons.List, on = grouping != null) { groupingMenu() },
        Action(t("第二行内容…", "Second line…"), Icons.Tag, on = line != null) { lineMenu() },
    )

    // ---- further views -------------------------------------------------------------------------

    fun moreViews(pick: (Section) -> Unit = ui::go) { ui.menu = Menu(t("更多视图", "More views"), Section.further.map { s -> Action(s.title, on = ui.section == s) { pick(s) } }) }

    // ---- queues set aside ----------------------------------------------------------------------

    private fun keep(id: Long) {
        val now = ui.player.current.value
        val queue = ui.player.queue.value.filter { it.track.id > 0 }
        db.saveQueue(id, queue.map { it.track.id }, queue.indexOf(now), (ui.player.position * 1000).toLong())
    }

    /** The queue in use stays under its name; one without a name gets one, so that nothing is lost. */
    private fun setAside() {
        val slot = settings.queueSlot
        if (slot > 0 && db.savedQueues().any { it.id == slot }) keep(slot)
        else if (ui.player.queue.value.any { it.track.id > 0 }) keep(db.createQueue(t("原来的队列", "Earlier queue")))
    }

    private fun take(id: Long) {
        if (id == settings.queueSlot) return
        setAside()
        val to = db.savedQueues().firstOrNull { it.id == id } ?: return
        val byId = db.allTracks().associateBy { it.id }
        // Songs that are gone move the place in the queue.
        val index = if (to.trackIds.getOrNull(to.index) in byId) to.trackIds.take(to.index).count { it in byId } else 0
        settings.queueSlot = id
        ui.player.switchQueue(to.trackIds.mapNotNull { byId[it] }, index, to.positionMs / 1000.0)
    }

    fun queues() = scope.launch {
        val all = withContext(inTurn) { db.savedQueues() }
        val now = settings.queueSlot
        fun ask(title: String, text: String, done: (String) -> Unit) = ui.windows.add(Window.Name(title, text, done = done))
        fun work(act: () -> Unit) { scope.launch(inTurn) { act() } }
        val here = all.firstOrNull { it.id == now }
        fun free(): String { val taken = all.map { it.name }.toSet(); return generateSequence(1) { it + 1 }.map { t("队列 $it", "Queue $it") }.first { it !in taken } }
        ui.menu = Menu(t("播放队列", "Queues"), all.map { q -> Action(if (q.id == now) q.name else t("${q.name}（${q.trackIds.size} 首）", "${q.name} (${q.trackIds.size})"), Icons.List, on = q.id == now) { work { take(q.id) } } } + listOfNotNull(
            Action(t("新建空队列…", "New empty queue…"), Icons.Plus) { ask(t("新建队列", "New queue"), free()) { n -> work { take(db.createQueue(n)) } } },
            if (ui.queue.isEmpty()) null else Action(t("把当前队列另存为…", "Keep this queue as…"), Icons.Plus) { ask(t("队列名称", "Name of the queue"), free()) { n -> work { if (settings.queueSlot > 0) keep(settings.queueSlot); db.createQueue(n).let { settings.queueSlot = it; keep(it) } } } },
            here?.let { q -> Action(t("改名“${q.name}”…", "Rename “${q.name}”…"), Icons.Tag) { ask(t("队列名称", "Name of the queue"), q.name) { n -> work { db.renameQueue(q.id, n) } } } },
            // What is playing goes on; it only has no name any more.
            if (all.isEmpty()) null else Action(t("删除队列…", "Delete a queue…"), Icons.Close, danger = true) { ui.menu = Menu(t("删除队列", "Delete a queue"), all.map { q -> Action(q.name, Icons.Close, danger = true) { work { db.deleteQueue(q.id); if (settings.queueSlot == q.id) settings.queueSlot = 0 } } }) },
        ))
    }

    companion object {
        /** Lists of songs from the whole library, where a filter makes sense. */
        val plainLists = setOf(Section.Songs, Section.Added, Section.Favorites, Section.Recent)
    }
}
