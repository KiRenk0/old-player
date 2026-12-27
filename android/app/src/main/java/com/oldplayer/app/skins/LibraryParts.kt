package com.oldplayer.app.skins

import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.*
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.*
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.graphics.*
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.semantics.*
import androidx.compose.ui.unit.*
import com.oldplayer.app.ui.*
import com.oldplayer.core.library.*
import com.oldplayer.core.t

/** The colours the skins lend to the parts of the library they share. */
class Tint(val text: Color, val dim: Color, val accent: Color, val back: Color, val line: Color, val head: Brush, val rowOn: Brush, val textOn: Color)

fun sectionIcon(s: Section) = when (s) {
    Section.Playlists -> Icons.List; Section.Artists, Section.AlbumArtists -> Icons.Person; Section.Songs -> Icons.Note; Section.Albums -> Icons.Disc
    Section.Genres -> Icons.Tag; Section.Recent, Section.Years, Section.Decades -> Icons.Clock; Section.Added -> Icons.Plus; Section.Favorites -> Icons.Star; Section.Stats -> Icons.Chart
    Section.Folders -> Icons.Folder; Section.Composers -> Icons.Lyrics
}

/** Columns of values above a list of songs. Each lists what the columns before it leave. */
@Composable
fun FilterPane(columns: List<FilterColumn>, c: Tint) {
    val ui = LocalUi.current
    Row(Modifier.fillMaxWidth().height(if (LocalConfiguration.current.screenHeightDp < 500) 108.dp else 168.dp).background(c.back).underline(c.line)) {
        columns.forEachIndexed { at, column ->
            key(column.facet) {
                Column(Modifier.weight(1f).fillMaxHeight().drawBehind { if (at < columns.size - 1) drawRect(c.line, Offset(size.width - 1.dp.toPx(), 0f), Size(1.dp.toPx(), size.height)) }) {
                    Row(Modifier.fillMaxWidth().height(34.dp).fill(c.head).underline(c.line), verticalAlignment = Alignment.CenterVertically) {
                        Press(t("${column.facet.title}，更换筛选栏", "${column.facet.title}, change this column"), { ui.shelf.facetMenu(column.facet) }, Modifier.weight(1f).fillMaxHeight(), align = Alignment.CenterStart) { down ->
                            Words(column.facet.title + " ▾", c.text.copy(alpha = if (down) 0.5f else 1f), 12.sp, Modifier.padding(start = 8.dp).clearAndSetSemantics { }, bold = true)
                        }
                        if (at == columns.size - 1) Press(t("关闭筛选", "Close the filter"), { ui.shelf.openFilters(false) }, Modifier.size(36.dp, 34.dp)) { down -> Glyph(Icons.Close, c.dim.copy(alpha = if (down) 0.5f else 1f), 12.dp) }
                    }
                    LazyColumn(Modifier.weight(1f).fillMaxWidth()) {
                        items(column.values) { v ->
                            val on = if (v.key == null) column.chosen.isEmpty() else v.key in column.chosen
                            Press(null, { ui.shelf.choose(column, v, false) }, Modifier.fillMaxWidth(), onLong = { ui.shelf.choose(column, v, true) }, chosen = on) { down ->
                                Row(Modifier.fillMaxWidth().then(if (on || down) Modifier.fill(c.rowOn) else Modifier).heightIn(min = 34.dp).padding(8.dp, 5.dp), verticalAlignment = Alignment.CenterVertically) {
                                    Words(v.title, if (on || down) c.textOn else c.text, 12.5.sp, Modifier.weight(1f))
                                    if (v.key != null) Words("${v.count}", if (on || down) c.textOn else c.dim, 11.sp, Modifier.padding(start = 4.dp))
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

/** The other playlists above the one that is open. */
@Composable
fun PlaylistTabs(tabs: List<Group>, open: Group?, c: Tint) {
    val ui = LocalUi.current
    fun isOpen(g: Group) = open != null && g.playlist == open.playlist && g.smartPlaylist == open.smartPlaylist
    LazyRow(Modifier.fillMaxWidth().height(38.dp).fill(c.head).underline(c.line), rememberLazyListState(tabs.indexOfFirst(::isOpen).coerceAtLeast(0))) {
        items(tabs) { g ->
            val on = isOpen(g)
            Press(null, { ui.open(g) }, Modifier.fillMaxHeight(), onLong = { ui.groupMenu(g) }, role = Role.Tab, chosen = on) { down ->
                Box(Modifier.fillMaxHeight().widthIn(max = 180.dp).then(if (on) Modifier.underline(c.accent, 3.dp) else Modifier).padding(horizontal = 12.dp), Alignment.Center) { Words(g.title, (if (on) c.accent else c.text).copy(alpha = if (down) 0.5f else 1f), 13.sp, bold = on) }
            }
        }
    }
}

@Composable
fun GroupHeading(text: String, c: Tint) = Words(text, c.accent, 13.sp, Modifier.fillMaxWidth().fill(c.head).underline(c.line).padding(12.dp, 6.dp).semantics { heading() }, bold = true)

/** Says what is wrong with a search that has conditions. */
@Composable
fun SearchProblem(text: String, c: Tint) = Words("⚠ $text", c.text, 13.sp, Modifier.fillMaxWidth().background(c.back).underline(c.line).padding(12.dp, 9.dp).semantics { liveRegion = LiveRegionMode.Polite }, lines = 3)

/** Everything the library knows about one song. */
@Composable
fun InfoPage(song: Track) {
    val ui = LocalUi.current
    val d = LocalDress.current
    val now = remember(ui.tracks) { ui.music.tracks.value?.firstOrNull { it.id == song.id && song.id > 0 } ?: song }
    PageFrame(t("歌曲信息", "Song info")) {
        SelectionContainer {
            Column {
                for (part in remember(now, ui.english) { SongFacts.of(now) }) Block(part.heading) {
                    for ((name, value) in part.facts) Row(Modifier.fillMaxWidth().underline(d.line).padding(12.dp, 8.dp).semantics(mergeDescendants = true) { }) {
                        Words(name, d.dim, 13.5.sp, Modifier.width(112.dp).padding(end = 8.dp), lines = 2)
                        Words(value, d.text, 14.sp, Modifier.weight(1f), lines = 12)
                    }
                }
            }
        }
    }
}

/** How names are split and which songs are hidden. */
@Composable
fun RulesPage() {
    val ui = LocalUi.current
    val rules = ui.shelf.rules
    var split by rememberSaveable { mutableStateOf(rules.artistSeparators.isNotEmpty()) }
    var separators by rememberSaveable { mutableStateOf(rules.artistSeparators.ifEmpty { LibraryRules.usualSeparators }.joinToString("  ") { it.trim() }) }
    var exceptions by rememberSaveable { mutableStateOf(rules.artistExceptions.joinToString("\n")) }
    var genres by rememberSaveable { mutableStateOf(rules.splitGenres) }
    var folders by rememberSaveable { mutableStateOf(rules.excludedFolders.joinToString("\n")) }
    var shortest by rememberSaveable { mutableIntStateOf(rules.shortestSeconds) }
    var tabs by rememberSaveable { mutableStateOf(ui.shelf.tabs) }
    fun lines(s: String) = s.lines().map { it.trim() }.filter { it.isNotEmpty() }
    PageFrame(t("曲库显示", "Library display"), t("保存", "Save") to {
        // A slash only separates with room around it: "AC/DC" is one name.
        ui.shelf.use(LibraryRules(if (split) separators.split(Regex("\\s+")).filter { it.isNotEmpty() }.map { if (it == "/") " / " else it } else emptyList(), lines(exceptions), genres, lines(folders), shortest))
        ui.shelf.showTabs(tabs)
        ui.back()
    }) {
        Block(t("艺术家和流派", "Artists and genres"), if (!split) null else t("分隔符用空格隔开。不拆分的名字每行一个，例如 Simon & Garfunkel。", "Put spaces between the separators. Names to keep whole go one on a line, such as Simon & Garfunkel.")) {
            SwitchRow(t("拆分合写的艺术家和作曲", "Split joint artists and composers"), split) { split = it }
            if (split) {
                FieldRow(t("分隔符", "Separators"), separators) { separators = it }
                FieldRow(t("不拆分的名字", "Names to keep whole"), exceptions, tall = true) { exceptions = it }
            }
            SwitchRow(t("一首歌有多个流派时，分别列出", "List a song under each of its genres"), genres) { genres = it }
        }
        Block(t("不显示的歌曲", "Hidden songs"), t("在“文件夹”视图中长按一个文件夹，可以不显示它。里面的新歌曲也不再读取。已有的评分和播放次数会保留，文件不受影响。",
            "Hold a folder in the Folders view to hide it. New songs in it are not read either. Ratings and play counts stay, and so do the files.")) {
            for (f in lines(folders)) GoRow(f) { ui.menu = Menu(f.substringAfterLast('/'), listOf(Action(t("重新显示", "Show again"), Icons.Check) { folders = lines(folders).minus(f).joinToString("\n") })) }
            PickRow(t("不显示短歌曲", "Hide short songs"), shortest, (listOf(0, 10, 20, 30, 45, 60, 90, 120) + shortest).distinct().sorted().map { it to if (it == 0) t("全部显示", "Show all") else t("短于 $it 秒", "Under $it s") }) { shortest = it }
        }
        Block(t("播放列表", "Playlists")) { SwitchRow(t("打开播放列表时，用标签页显示其他列表", "Show the other playlists as tabs above an open one"), tabs) { tabs = it } }
    }
}
