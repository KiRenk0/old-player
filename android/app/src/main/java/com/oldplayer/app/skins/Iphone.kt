package com.oldplayer.app.skins

import androidx.activity.compose.BackHandler
import androidx.compose.animation.*
import androidx.compose.animation.core.*
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.*
import androidx.compose.ui.draw.*
import androidx.compose.ui.geometry.*
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.*
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.semantics.*
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.*
import com.oldplayer.app.ui.*
import com.oldplayer.app.viz.VizView
import com.oldplayer.core.RepeatMode
import com.oldplayer.core.t
import kotlinx.coroutines.launch

internal val navBlue = glass(0.0 to 0xCBD5E1, 0.02 to 0xB0BCCD, 0.5 to 0x889BB3, 0.505 to 0x8095AE, 1.0 to 0x6D84A2)
private val navBlack = glass(0.0 to 0x8A8A8A, 0.03 to 0x4C4C4C, 0.5 to 0x1F1F1F, 0.505 to 0x050505, 1.0 to 0x000000)
private val rowBlue = glass(0x058CF5, 0x015DE6)
private val barButton = glass(0.0 to 0x8EA4C1, 0.5 to 0x5877A2, 0.51 to 0x476999, 1.0 to 0x4A6C9B)
private val blackButton = glass(0.0 to 0x707070, 0.5 to 0x3A3A3A, 0.51 to 0x1C1C1C, 1.0 to 0x2A2A2A)
private val rowLine = color(0xDDDFE2)
private val grey = color(0x7F858C)

private val tint = Tint(Color.Black, grey, color(0x2E6CC8), Color.White, rowLine, glass(0xF7F8FA, 0xE4E8ED), rowBlue, Color.White)

private enum class Face { Cover, Words, Viz, Queue }

/** The music app of the first smartphones: blue glass bars, leather, linen, a cover on a polished table. Turning the phone brings Cover Flow. */
@Composable
fun IphoneSkin() {
    val ui = LocalUi.current
    var player by rememberSaveable { mutableStateOf(false) }
    var flow by rememberSaveable { mutableStateOf(false) }
    val flowState = remember { FlowState() }
    BoxWithConstraints(Modifier.fillMaxSize().background(Color.Black)) {
        val wide = maxWidth > 700.dp && maxHeight > 460.dp
        val turned = maxWidth > maxHeight && maxHeight <= 460.dp
        if (flow || turned && ui.albums.isNotEmpty()) {
            BackHandler(flow) { flow = false }
            Flow(flowState, if (turned) null else { { flow = false } })
        } else Column(Modifier.fillMaxSize()) {
            Leather()
            if (wide) Row(Modifier.weight(1f)) {
                Library(Modifier.width(360.dp).fillMaxHeight(), null) { flow = true }
                Player(Modifier.weight(1f).fillMaxHeight().drawWithContent { drawContent(); drawRect(Brush.horizontalGradient(listOf(56.dark, Color.Transparent), 0f, 9.dp.toPx()), size = Size(9.dp.toPx(), size.height)) }, null) { flow = true }
            } else {
                BackHandler(player) { player = false }
                AnimatedContent(player, Modifier.weight(1f), { slide(targetState) }, label = "side") { p ->
                    if (p) Player(Modifier.fillMaxSize(), { player = false }) { flow = true } else Library(Modifier.fillMaxSize(), { player = true }) { flow = true }
                }
            }
        }
        Toast(Modifier.align(Alignment.BottomCenter).navigationBarsPadding().padding(bottom = 90.dp))
    }
}

/** The new page pushes the old one out, forwards to the left. */
private fun slide(deeper: Boolean): ContentTransform {
    val time = tween<IntOffset>(320, easing = CubicBezierEasing(0.25f, 0.1f, 0.25f, 1f))
    val way = if (deeper) 1 else -1
    return ContentTransform(slideInHorizontally(time) { it * way }, slideOutHorizontally(time) { -it * way }, sizeTransform = null)
}

/** A stitched strip under the clock and battery. */
@Composable
private fun Leather() = Box(Modifier.fillMaxWidth().drawBehind {
    drawRect(Textures.leather)
    drawRect(glass(0.0 to 0x50FFFFFF, 0.12 to 0x10FFFFFF, 1.0 to 0x60000000))
    val y = size.height - 5.dp.toPx()
    val dash = PathEffect.dashPathEffect(floatArrayOf(6.dp.toPx(), 3.6f.dp.toPx()))
    drawLine(63.dark, Offset(0f, y + 1.dp.toPx()), Offset(size.width, y + 1.dp.toPx()), 1.6f.dp.toPx(), pathEffect = dash)
    drawLine(color(0xD9C29A), Offset(0f, y), Offset(size.width, y), 1.4f.dp.toPx(), pathEffect = dash)
}.windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Top)).height(9.dp))

@Composable
fun BarButton(text: String?, modifier: Modifier = Modifier, back: Boolean = false, face: Brush = barButton, icon: Path? = null, name: String? = null, onClick: () -> Unit) {
    Press(name, onClick, modifier.height(44.dp)) { down ->
        Box(Modifier.height(31.dp).widthIn(min = 40.dp, max = 110.dp).drawBehind {
            val w = size.width
            val h = size.height - 1
            val r = 5.dp.toPx()
            val p = if (back) h * 0.4f else 0f
            val shape = Path().apply {
                if (back) { moveTo(0f, h / 2); lineTo(p - r * 0.3f, r * 0.4f); quadraticTo(p, 0f, p + r * 0.6f, 0f) } else { moveTo(0f, r); arcTo(Rect(0f, 0f, 2 * r, 2 * r), 180f, 90f, false) }
                lineTo(w - r, 0f); arcTo(Rect(w - 2 * r, 0f, w, 2 * r), 270f, 90f, false)
                lineTo(w, h - r); arcTo(Rect(w - 2 * r, h - 2 * r, w, h), 0f, 90f, false)
                if (back) { lineTo(p + r * 0.6f, h); quadraticTo(p, h, p - r * 0.3f, h - r * 0.4f) } else { lineTo(r, h); arcTo(Rect(0f, h - 2 * r, 2 * r, h), 90f, 90f, false) }
                close()
            }
            translate(0f, 1.dp.toPx()) { drawPath(shape, 30.light) }
            drawPath(shape, face)
            drawPath(shape, color(0x70101C30), style = Stroke(1.dp.toPx()))
            if (down) drawPath(shape, 32.dark)
        }.padding(start = if (back) 17.dp else 10.dp, end = 10.dp), Alignment.Center) {
            if (icon != null) Glyph(icon, Color.White, 18.dp, Modifier.offset(x = if (icon === Icons.Play && text == null) 1.dp else 0.dp))
            if (text != null) Words(text, Color.White, if ('\n' in text) 10.5.sp else 13.sp, bold = true, lines = 2, align = TextAlign.Center, shadow = engraved)
        }
    }
}

// ---- library -----------------------------------------------------------------------------------

private val tabs = listOf(Section.Playlists to Icons.List, Section.Artists to Icons.Person, Section.Songs to Icons.Note, Section.Albums to Icons.Disc)

@Composable
private fun Library(modifier: Modifier, onNow: (() -> Unit)?, onFlow: () -> Unit) {
    val ui = LocalUi.current
    var more by rememberSaveable { mutableStateOf(false) }
    val extra = tabs.none { it.first == ui.section }
    BackHandler(ui.group != null || (extra && !more)) { if (ui.group != null) ui.up() else more = true }
    // The page is worked out in the background, so what slides in is always the finished one.
    val page = ui.page
    val level = if (more) 0 else 1 + (page.group?.depth ?: 0)
    Column(modifier.background(Color.White).windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Left))) {
        Box(Modifier.fillMaxWidth().height(45.dp).fill(navBlue).underline(color(0x2D3642)).padding(horizontal = 6.dp)) {
            Words(if (more) t("更多", "More") else page.group?.title ?: page.section.title, Color.White, 19.sp, Modifier.align(Alignment.Center).padding(horizontal = 84.dp).semantics { heading() }, bold = true, align = TextAlign.Center, shadow = engraved)
            if (!more && page.group != null) BarButton(page.group.parent?.title ?: page.section.title, Modifier.align(Alignment.CenterStart), back = true, name = t("返回", "Back")) { ui.up() }
            else if (!more && extra) BarButton(t("更多", "More"), Modifier.align(Alignment.CenterStart), back = true) { more = true }
            if (onNow != null && ui.track != null) BarButton(t("正在\n播放", "Now\nPlaying"), Modifier.align(Alignment.CenterEnd), name = t("正在播放", "Now playing"), onClick = onNow)
        }
        AnimatedContent(Triple(level, page, more), Modifier.weight(1f).fillMaxWidth().clipToBounds(), {
            if (initialState.first == targetState.first) EnterTransition.None togetherWith ExitTransition.None else slide(targetState.first > initialState.first)
        }, contentKey = { if (it.third) "more" else "${it.second.section} ${it.second.group?.depth} ${it.second.group?.title}" }, label = "list") { (_, p, m) ->
            Box(Modifier.fillMaxSize().background(Color.White)) {
                if (m) More(onFlow) { ui.go(it); more = false }
                else if (ui.ready && ui.tracks.isEmpty()) Empty(color(0x8A9097))
                else if (p.stats != null) StatsSheet(p.stats)
                else Table(p, onNow)
            }
        }
        Row(Modifier.fillMaxWidth().fill(navBlack).navigationBarsPadding().height(52.dp)) {
            for ((s, icon) in tabs) TabItem(s.title, icon, !more && ui.section == s, Modifier.weight(1f)) { more = false; if (ui.section == s) ui.open(null) else ui.go(s) }
            TabItem(t("更多", "More"), Icons.Dots, more || extra, Modifier.weight(1f)) { more = true }
        }
    }
}

@Composable
private fun TabItem(text: String, icon: Path, on: Boolean, modifier: Modifier, onClick: () -> Unit) = Press(null, onClick, modifier.fillMaxHeight().padding(2.dp, 3.dp), role = Role.Tab, chosen = on) {
    Column(Modifier.fillMaxSize().then(if (on) Modifier.background(15.light, RoundedCornerShape(4.dp)) else Modifier), Arrangement.Center, Alignment.CenterHorizontally) {
        Glyph(icon, if (on) glass(0.0 to 0xE4F2FF, 0.48 to 0x6DB3F8, 0.5 to 0x1F7BE8, 1.0 to 0x4FA8FF) else glass(0xB4B4B4, 0x6E6E6E), 26.dp)
        Words(text, if (on) Color.White else color(0x9A9A9A), 10.sp, Modifier.padding(top = 1.dp), bold = true)
    }
}

@Composable
private fun CellRow(name: String?, onClick: () -> Unit, height: Dp, onLong: (() -> Unit)? = null, content: @Composable RowScope.(down: Boolean) -> Unit) = Press(name, onClick, Modifier.fillMaxWidth(), onLong) { down ->
    Row(Modifier.fillMaxWidth().height(height).then(if (down) Modifier.fill(rowBlue) else Modifier).underline(rowLine), verticalAlignment = Alignment.CenterVertically) { content(down) }
}

@Composable
private fun Table(page: Page, onNow: (() -> Unit)?) {
    val ui = LocalUi.current
    val list = rememberLazyListState(if (page.group == null) 1 else 0) // the search field hides above the first row, as it did
    val strip = if (page.marks.isEmpty()) 0.dp else 20.dp
    BackHandler(ui.picking) { ui.clearPick() }
    val shelf = ui.shelf
    Column(Modifier.fillMaxSize()) {
        if (page.tabs.isNotEmpty()) PlaylistTabs(page.tabs, page.group, tint)
        page.filters?.let { FilterPane(it, tint) }
        Box(Modifier.weight(1f).fillMaxWidth()) {
            LazyColumn(Modifier.fillMaxSize(), list) {
                if (page.group == null) item("search") {
                    Box(Modifier.fillMaxWidth().height(44.dp).fill(glass(0xF0F2F4, 0xC6CDD6)).underline(color(0x8A97A6)).padding(7.dp, 6.dp)) {
                        SearchField(ui, Color.Black, color(0x8A9097), Modifier.fillMaxSize().background(Color.White, RoundedCornerShape(16.dp)).border(1.dp, color(0x7D8B9B), RoundedCornerShape(16.dp)), 14.5.sp)
                    }
                } else item("album") {
                    Row(Modifier.fillMaxWidth().fill(glass(0xFFFFFF, 0xE6E8EB)).underline(color(0xC4C8CD)).padding(10.dp)) {
                        Cover(page.group.cover, Covers.MIDDLE, Modifier.size(96.dp).border(1.dp, 38.dark))
                        Column(Modifier.padding(start = 12.dp, top = 2.dp).weight(1f)) {
                            Words(page.group.subtitle, color(0x5B6168), 13.5.sp, bold = true)
                            Words(page.group.title, Color.Black, 17.sp, bold = true, lines = 2)
                            if (page.groups == null) Words(ui.songCount(page.songs.size), grey, 12.5.sp, Modifier.padding(top = 4.dp))
                        }
                    }
                }
                if (page.problem.isNotEmpty()) item("problem") { SearchProblem(page.problem, tint) }
                if (page.groups != null) items(page.groups) { g ->
                    CellRow(null, { ui.open(g) }, 57.dp, { ui.groupMenu(g) }) { down ->
                        Cover(g.cover, Covers.SMALL, Modifier.size(56.dp))
                        Column(Modifier.weight(1f).padding(start = 10.dp)) { Words(g.title, if (down) Color.White else Color.Black, 16.sp, bold = true); Words(g.subtitle, if (down) Color.White else grey, 13.sp, Modifier.padding(top = 1.dp)) }
                        Glyph(Icons.Chevron, if (down) Color.White else color(0xA4AAB2), 15.dp, Modifier.padding(start = 6.dp, end = 0.dp).padding(end = maxOf(10.dp, strip)))
                    }
                } else {
                    if (page.songs.isNotEmpty()) item("shuffle") {
                        Row(Modifier.fillMaxWidth().height(44.dp).underline(rowLine), verticalAlignment = Alignment.CenterVertically) {
                            Press(null, { ui.shuffleAll(page.songs); onNow?.invoke() }, Modifier.weight(1f).fillMaxHeight(), align = Alignment.CenterStart) { down ->
                                Row(Modifier.fillMaxSize().then(if (down) Modifier.fill(rowBlue) else Modifier).padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                                    Words(t("随机播放", "Shuffle"), if (down) Color.White else Color.Black, 16.sp, Modifier.weight(1f), bold = true)
                                    Glyph(Icons.Shuffle, if (down) Color.White else color(0x3A62A8), 19.dp)
                                }
                            }
                            Press(t("排序", "Sort"), ui::sortMenu, Modifier.fillMaxHeight().padding(horizontal = 10.dp).padding(end = if (strip > 0.dp) strip - 4.dp else 0.dp)) { down ->
                                Words(ui.sortLabel, if (down) Color.Black else color(0x3A62A8), 13.sp, bold = true)
                            }
                        }
                    }
                    itemsIndexed(page.songs) { i, s ->
                        val on = s.id == ui.track?.id
                        val picked = s.id in ui.pickedIds
                        page.heads[i]?.let { GroupHeading(it, tint) }
                        CellRow(null, { if (ui.picking) ui.togglePick(s) else { ui.play(page.songs, i); onNow?.invoke() } }, if (page.group != null && !shelf.ownLine) 45.dp else 50.dp, { ui.songMenu(s, page.group) }) { down ->
                            if (ui.picking) Box(Modifier.padding(start = 10.dp).size(18.dp).background(if (picked) color(0x2E6CC8) else Color.Transparent, RoundedCornerShape(9.dp)).border(1.5.dp, if (picked) color(0x2E6CC8) else grey, RoundedCornerShape(9.dp)), Alignment.Center) {
                                if (picked) Glyph(Icons.Check, Color.White, 11.dp)
                            }
                            if (page.group != null) Words(if (s.trackNo > 0) "${s.trackNo}." else "", if (down) Color.White else grey, 14.sp, Modifier.width(38.dp), bold = true, align = TextAlign.End)
                            Row(Modifier.weight(1f).padding(start = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                                if (on && !ui.picking) Glyph(Icons.Volume, if (down) Color.White else color(0x2E6CC8), 17.dp, Modifier.padding(end = 6.dp))
                                Column { Words(s.displayTitle, if (down) Color.White else Color.Black, 16.sp, bold = true); if (page.group == null || shelf.ownLine) Words(shelf.lineOf(s) ?: "${s.displayArtist} - ${s.displayAlbum}", if (down) Color.White else grey, 13.sp) }
                            }
                            if (s.rating > 0) Words("★${s.rating}", if (down) Color.White else color(0xE8A825), 11.5.sp, Modifier.padding(start = 6.dp), bold = true)
                            Words(s.durationText, if (down) Color.White else grey, 13.sp, Modifier.padding(start = 8.dp, end = maxOf(12.dp, strip)))
                        }
                    }
                }
            }
            if (page.marks.isNotEmpty()) IndexStrip(page.marks, list, color(0x6B737D), Modifier.align(Alignment.CenterEnd), if (page.groups != null) 1 else 2)
        }
        if (ui.picking) SelectionBar(ui.pickedIds.size, { ui.pickAll(page.songs) }, { ui.pickedMenu(page.songs, page.group) }, ui::clearPick,
            color(0xE8EEF5), Color.Black, color(0x2E6CC8))
    }
}

@Composable
private fun More(onFlow: () -> Unit, open: (Section) -> Unit) {
    val ui = LocalUi.current
    LazyColumn(Modifier.fillMaxSize()) {
        items(listOf(
            Triple("Cover Flow", Icons.Flow, onFlow), Triple(Section.Genres.title, Icons.Tag) { open(Section.Genres) }) + Section.further.map { s -> Triple(s.title, sectionIcon(s)) { open(s) } } + listOf(
            Triple(Section.Recent.title, Icons.Clock) { open(Section.Recent) },
            Triple(Section.Added.title, Icons.Plus) { open(Section.Added) }, Triple(Section.Favorites.title, Icons.Star) { open(Section.Favorites) },
            Triple(Section.Stats.title, Icons.Chart) { open(Section.Stats) }, Triple(t("可视化效果", "Visualisation"), Icons.Full, ui::vizMenu), Triple(t("皮肤", "Skin"), Icons.Disc, ui::skinMenu),
            Triple(t("声音与设置", "Sound and settings"), Icons.Tune, ui::openSettings), Triple(t("播放速度", "Playback speed"), Icons.Clock) { ui.speedMenu() }, Triple(t("睡眠定时器", "Sleep timer"), Icons.Moon, ui::sleepMenu),
            Triple(t("片段循环 (A-B)", "Repeat a passage (A-B)"), Icons.Repeat, ui::loopMenu), Triple(t("书签", "Bookmarks"), Icons.Tag) { ui.windows.add(Window.Bookmarks) },
            Triple(t("播放队列…", "Queues…"), Icons.List) { ui.shelf.queues() },
            Triple(t("画中画迷你模式", "Picture-in-picture"), Icons.Full) { ui.wish(Wish.EnterPip) },
            Triple(t("听歌年报", "Year in Music"), Icons.Chart) { ui.windows.add(Window.YearReport) },
            Triple(t("投送到设备", "Cast to device"), Icons.Disc) { ui.windows.add(Window.Cast) },
            Triple(t("重新扫描音乐", "Scan for music"), Icons.Repeat) { ui.music.rescan(true) })) { (text, icon, go) ->
            CellRow(null, go, 47.dp) { down ->
                Glyph(icon, if (down) Color.White else color(0x5F6871), 22.dp, Modifier.padding(start = 0.dp).padding(horizontal = 12.dp))
                Words(text, if (down) Color.White else Color.Black, 16.sp, Modifier.weight(1f), bold = true)
                Glyph(Icons.Chevron, if (down) Color.White else color(0xA4AAB2), 15.dp, Modifier.padding(end = 10.dp))
            }
        }
    }
}

/** Grouped white cards on linen. */
@Composable
private fun StatsSheet(s: Stats) {
    val ui = LocalUi.current
    val lfm = ui.lastFmStats
    val ranges = listOf(
        com.oldplayer.core.library.StatsRange.Days7 to t("7天", "7d"),
        com.oldplayer.core.library.StatsRange.Days30 to t("30天", "30d"),
        com.oldplayer.core.library.StatsRange.Days90 to t("90天", "90d"),
        com.oldplayer.core.library.StatsRange.ThisYear to t("今年", "Year"),
        com.oldplayer.core.library.StatsRange.All to t("全部", "All"),
    )
    LazyColumn(Modifier.fillMaxSize().drawBehind { drawRect(Textures.linen) }, contentPadding = PaddingValues(12.dp)) {
        item {
            Row(Modifier.fillMaxWidth().padding(bottom = 10.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                BarButton(t("本地", "Local"), onClick = { ui.selectStatsMode("local") })
                BarButton("Last.fm", onClick = { ui.selectStatsMode("lastfm") })
                BarButton(t("年报", "Year"), onClick = { ui.windows.add(Window.YearReport) })
                BarButton(t("设置", "Settings"), onClick = { ui.windows.add(Window.LastFm) })
            }
        }
        if (ui.statsMode == "local") {
            item {
                Row(Modifier.fillMaxWidth().padding(bottom = 10.dp), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    for ((r, label) in ranges) BarButton(label, onClick = { ui.selectLocalStatsRange(r) })
                }
                Card(t("听歌时间", "Listening time"), listOf(s.periodLabel to s.periodSummary, t("概览", "Summary") to s.detailSummary, t("总计", "In total") to s.total))
            }
            items(s.tables) { (title, rows) -> Card(title, rows.map { it.label to "${it.plays}" }) }
        } else {
            item {
                Row(Modifier.fillMaxWidth().padding(bottom = 10.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    BarButton(t("刷新", "Refresh"), onClick = { ui.refreshLastFmStats() })
                    BarButton(t("补发", "Flush"), onClick = { ui.flushLastFmQueue() })
                }
                if (ui.lastFmStatus.isNotEmpty()) Card("Last.fm", listOf(t("状态", "Status") to ui.lastFmStatus))
            }
            if (lfm != null) {
                item { Card(lfm.user, listOf(t("总记录", "Total") to "${lfm.totalScrobbles}")) }
                if (lfm.recentTracks.isNotEmpty()) item { Card(t("最近听过", "Recent"), lfm.recentTracks.map { (if (it.artist.isNotEmpty()) "${it.artist} - ${it.track}" else it.track) to if (it.nowPlaying) t("正在播放", "Now") else "" }) }
                if (lfm.topArtists.isNotEmpty()) item { Card(t("艺术家", "Artists"), lfm.topArtists.map { it.label to "${it.plays}" }) }
                if (lfm.topTracks.isNotEmpty()) item { Card(t("歌曲", "Tracks"), lfm.topTracks.map { it.label to "${it.plays}" }) }
                if (lfm.topAlbums.isNotEmpty()) item { Card(t("专辑", "Albums"), lfm.topAlbums.map { it.label to "${it.plays}" }) }
            }
        }
    }
}

@Composable
fun Card(title: String, rows: List<Pair<String, String>>) {
    Words(title, Color.White, 15.sp, Modifier.padding(8.dp, 0.dp, 8.dp, 6.dp).semantics { heading() }, bold = true, shadow = engraved)
    Column(Modifier.fillMaxWidth().padding(bottom = 18.dp).background(color(0xF9FAFB), RoundedCornerShape(9.dp)).border(1.dp, 50.dark, RoundedCornerShape(9.dp))) {
        rows.forEachIndexed { i, (label, value) ->
            Row(Modifier.fillMaxWidth().then(if (i < rows.size - 1) Modifier.underline(rowLine) else Modifier).padding(12.dp, 11.dp), verticalAlignment = Alignment.CenterVertically) {
                Words(label, Color.Black, 15.sp, Modifier.weight(1f), bold = true)
                Words(value, color(0x3F5C8A), 14.sp, Modifier.padding(start = 8.dp))
            }
        }
    }
}

// ---- now playing -------------------------------------------------------------------------------

@Composable
private fun Player(modifier: Modifier, onBack: (() -> Unit)?, onFlow: () -> Unit) {
    val ui = LocalUi.current
    var face by rememberSaveable { mutableStateOf(Face.Cover) }
    Column(modifier.drawBehind { drawRect(Textures.linen) }.windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Right)), horizontalAlignment = Alignment.CenterHorizontally) {
        Box(Modifier.fillMaxWidth().height(52.dp).fill(navBlack).padding(horizontal = 6.dp)) {
            Column(Modifier.align(Alignment.Center).padding(horizontal = 74.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                val pale = color(0xB4B4B4)
                Words(ui.track?.displayArtist ?: "", pale, 11.5.sp, bold = true, align = TextAlign.Center)
                Words(ui.track?.displayTitle ?: t("没有在播放", "Nothing playing"), Color.White, 13.sp, bold = true, align = TextAlign.Center)
                Words(ui.track?.displayAlbum ?: "", pale, 11.5.sp, bold = true, align = TextAlign.Center)
            }
            if (onBack != null) BarButton(t("返回", "Back"), Modifier.align(Alignment.CenterStart), back = true, face = blackButton, onClick = onBack)
            BarButton(null, Modifier.align(Alignment.CenterEnd), face = blackButton, icon = Icons.Flow, name = "Cover Flow", onClick = onFlow)
        }
        Column(Modifier.fillMaxWidth().background(69.dark).underline(25.light).padding(12.dp, 2.dp, 12.dp, 6.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Words(ui.positionText, Color.White, 12.sp, Modifier.width(46.dp), bold = true)
                SeekSlide(Modifier.weight(1f).height(34.dp), 11.dp, DrawScope::knob)
                Words(ui.remainingText, Color.White, 12.sp, Modifier.width(48.dp), bold = true, align = TextAlign.End)
            }
            Row(verticalAlignment = Alignment.CenterVertically) {
                val lit = color(0x4FA2FF)
                Press(t("重复播放", "Repeat"), ui::cycleRepeat, Modifier.size(44.dp, 36.dp), chosen = ui.repeat != RepeatMode.Off) { Glyph(if (ui.repeat == RepeatMode.One) Icons.RepeatOne else Icons.Repeat, if (ui.repeat != RepeatMode.Off) lit else color(0xE8E8E8), 21.dp) }
                Row(Modifier.weight(1f), Arrangement.Center) {
                    Row(Modifier.clip(RoundedCornerShape(5.dp)).border(1.dp, 50.dark, RoundedCornerShape(5.dp))) {
                        for ((f, text) in listOf(Face.Cover to t("封面", "Cover"), Face.Words to t("歌词", "Lyrics"), Face.Viz to t("效果", "Effects"), Face.Queue to t("列表", "Queue")))
                            Press(null, { face = f }, role = Role.Tab, chosen = face == f) {
                                Box(Modifier.height(31.dp).fill(if (face == f) glass(0.0 to 0x7FB0F0, 0.5 to 0x2F74DA, 0.51 to 0x135CC8, 1.0 to 0x2B72DC) else glass(0.0 to 0x6A6A6A, 0.5 to 0x3C3C3C, 0.51 to 0x262626, 1.0 to 0x303030)).padding(horizontal = 13.dp), Alignment.Center) { Words(text, Color.White, 12.5.sp, bold = true) }
                            }
                    }
                }
                Press(t("随机播放", "Shuffle"), { ui.player.setShuffle(!ui.shuffle) }, Modifier.size(44.dp, 36.dp), chosen = ui.shuffle) { Glyph(Icons.Shuffle, if (ui.shuffle) lit else color(0xE8E8E8), 21.dp) }
            }
        }
        Box(Modifier.weight(1f).fillMaxWidth().clipToBounds()) {
            when (face) {
                // A pool of light on the cloth.
                Face.Cover -> Box(Modifier.fillMaxSize().drawBehind { drawRect(Brush.radialGradient(listOf(22.light, 44.dark), Offset(size.width / 2, size.height * 0.35f), size.maxDimension * 0.7f)) }, Alignment.Center) {
                    ReflectedCover(ui.track, Modifier.fillMaxSize().padding(26.dp, 22.dp, 26.dp, 2.dp))
                }
                Face.Words -> LyricsView(Color.White, 27.sp, Modifier.fillMaxSize().background(63.dark))
                Face.Viz -> VizView(Modifier.fillMaxSize())
                Face.Queue -> Queue()
            }
        }
        Column(Modifier.fillMaxWidth().fill(navBlack).navigationBarsPadding().padding(vertical = 8.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            Row(Modifier.widthIn(max = 420.dp).fillMaxWidth(), Arrangement.SpaceEvenly) {
                Big(t("上一首", "Previous"), Icons.Rewind, ui.player::previous)
                Big(if (ui.playing) t("暂停", "Pause") else t("播放", "Play"), if (ui.playing) Icons.Pause else Icons.Play, ui.player::toggle)
                Big(t("下一首", "Next"), Icons.Forward, ui.player::next)
            }
            Row(Modifier.widthIn(max = 420.dp).padding(horizontal = 28.dp), verticalAlignment = Alignment.CenterVertically) {
                Glyph(Icons.Speaker, color(0xC8C8C8), 17.dp)
                VolumeSlide(Modifier.weight(1f).height(38.dp).padding(horizontal = 6.dp), 11.dp, DrawScope::knob)
                Glyph(Icons.Volume, color(0xC8C8C8), 19.dp)
            }
        }
    }
}

@Composable
private fun Big(name: String, icon: Path, onClick: () -> Unit) = Press(name, onClick, Modifier.size(84.dp, 52.dp)) { down ->
    if (down) Canvas(Modifier.fillMaxSize()) { drawCircle(Brush.radialGradient(listOf(56.light, Color.Transparent), radius = size.height * 0.75f), size.height * 0.75f) }
    Glyph(icon, glass(0.0 to 0xFFFFFF, 0.5 to 0xF2F2F2, 0.51 to 0xD4D4D4, 1.0 to 0xEDEDED), 36.dp, Modifier.offset(x = if (icon === Icons.Play) 1.5.dp else 0.dp))
}

/** A chrome knob on a blue groove. */
private fun DrawScope.knob(share: Float, held: Boolean) {
    val pad = 11.dp.toPx()
    val h = 9.dp.toPx()
    val y = center.y - h / 2
    val w = size.width - 2 * pad
    fun band(vararg c: Long) = Brush.verticalGradient(c.map(::color), y, y + h)
    drawRoundRect(band(0x8E8E8E, 0xE4E4E4, 0xFFFFFF), Offset(pad - h / 2, y), Size(w + h, h), CornerRadius(h / 2))
    drawRoundRect(band(0x1B48A8, 0x3C7EE8, 0x8EC0FF), Offset(pad - h / 2, y), Size(w * share + h / 2, h), CornerRadius(h / 2))
    drawRoundRect(63.dark, Offset(pad - h / 2, y), Size(w + h, h), CornerRadius(h / 2), style = Stroke(1.dp.toPx()))
    val c = Offset(pad + w * share, center.y)
    val r = (if (held) 13.dp else 11.dp).toPx()
    drawCircle(Brush.radialGradient(0.75f to 60.dark, 1f to Color.Transparent, center = c + Offset(0f, 1.5f.dp.toPx()), radius = r * 1.2f), r * 1.2f, c + Offset(0f, 1.5f.dp.toPx()))
    drawCircle(color(0x606468), r, c)
    drawCircle(Brush.verticalGradient(listOf(color(0xBFC3C8), color(0xE6E8EA), Color.White), c.y - r, c.y + r), r - 1.dp.toPx(), c)
}

@Composable
private fun Queue() {
    val ui = LocalUi.current
    val list = rememberLazyListState(maxOf(0, ui.queue.indexOf(ui.current) - 2))
    val reorder = remember(ui) { QueueReorderState(ui) }
    Column(Modifier.fillMaxSize().background(75.dark)) {
        LazyColumn(Modifier.weight(1f), list) {
            itemsIndexed(ui.queue, { _, e -> e.key }) { i, e ->
                val lifted = reorder.draggingKey == e.key
                Press(null, { ui.player.playEntry(e) }, Modifier.fillMaxWidth().zIndex(if (lifted) 1f else 0f)
                    .graphicsLayer { if (lifted) { translationY = reorder.offsetY; alpha = 0.92f } }
                    .onSizeChanged { if (it.height > 0) reorder.rowHeight = it.height.toFloat() }, { queueMenu(ui, e) }, chosen = e === ui.current) { down ->
                    Row(Modifier.fillMaxWidth().then(if (down || lifted) Modifier.fill(rowBlue) else Modifier.background(if (i % 2 == 0) 8.light else 2.light)).underline(12.light).padding(12.dp, 5.dp, 4.dp, 5.dp), verticalAlignment = Alignment.CenterVertically) {
                        Box(Modifier.width(18.dp)) { if (e === ui.current) Glyph(Icons.Play, if (down) Color.White else color(0x4FA2FF), 11.dp) }
                        Words(e.track.displayTitle, Color.White, 14.5.sp, Modifier.weight(1f), bold = true)
                        Words(e.track.durationText, 70.light, 13.sp, Modifier.padding(start = 8.dp))
                        DragHandle(e.key, reorder, 60.light)
                    }
                }
            }
        }
        if (ui.queue.isNotEmpty()) Row(Modifier.fillMaxWidth().background(55.dark).padding(12.dp, 7.dp), verticalAlignment = Alignment.CenterVertically) {
            Words(ui.songCount(ui.queue.size), 70.light, 12.sp, Modifier.weight(1f))
            Press(null, { ui.shelf.queues() }, Modifier.padding(end = 14.dp)) { Words(t("队列 ▾", "Queues ▾"), 85.light, 12.sp) }
            Press(null, { ui.player.clearQueue() }, Modifier.padding(end = 14.dp)) { Words(t("清空", "Clear"), 85.light, 12.sp) }
            Press(null, { ui.playlistMenu(ui.queue.map { it.track }) }) { Words(t("存为播放列表", "Save as playlist"), color(0x6FB5FF), 12.sp) }
        }
    }
}

// ---- cover flow --------------------------------------------------------------------------------

@Composable
private fun Flow(state: FlowState, onDone: (() -> Unit)?) {
    val ui = LocalUi.current
    val scope = rememberCoroutineScope()
    BackHandler(state.flipped) { scope.launch { state.flipClose() } }
    LaunchedEffect(Unit) { ui.track?.let { now -> ui.albums.indexOfFirst { a -> a.tracks.any { it.id == now.id } }.let { if (it >= 0) state.jump(it) } } }
    Box(Modifier.fillMaxSize().background(Color.Black).safeDrawingPadding()) {
        CoverFlow(
            items = ui.albums,
            state = state,
            modifier = Modifier.fillMaxSize().padding(bottom = 58.dp),
            flipAspect = 1f,
            backContent = { album, close -> FlowBackCard(album, close) },
        ) { scope.launch { state.flipOpen() } }
        ui.albums.getOrNull(state.index)?.let { a ->
            Column(
                Modifier.align(Alignment.BottomCenter).padding(64.dp, 0.dp, 64.dp, 12.dp)
                    .graphicsLayer { alpha = (1f - state.flipProgress * 2.2f).coerceIn(0f, 1f) },
                horizontalAlignment = Alignment.CenterHorizontally,
            ) {
                Words(a.title, Color.White, 16.sp, bold = true, align = TextAlign.Center)
                Words(a.subtitle, color(0xA8AEB6), 13.5.sp, align = TextAlign.Center)
            }
        }
        BarButton(null, Modifier.align(Alignment.BottomStart).padding(10.dp), face = blackButton, icon = if (ui.playing) Icons.Pause else Icons.Play, name = if (ui.playing) t("暂停", "Pause") else t("播放", "Play"), onClick = ui.player::toggle)
        if (onDone != null) BarButton(t("完成", "Done"), Modifier.align(Alignment.BottomEnd).padding(10.dp), face = blackButton) {
            scope.launch { state.snapClosed() }
            onDone()
        }
    }
}

@Composable
private fun FlowBackCard(album: Group, onClose: () -> Unit) {
    val ui = LocalUi.current
    Column(Modifier.fillMaxSize().background(Color.White).border(1.dp, color(0x666E78))) {
        Press(t("翻转回封面", "Flip back to cover"), onClose, Modifier.fillMaxWidth()) { down ->
            Row(
                Modifier.fillMaxWidth()
                    .fill(glass(0.0 to 0xFFFFFF, 0.45 to 0xE8ECF1, 0.5 to 0xD5DBE3, 1.0 to 0xDFE4EB))
                    .then(if (down) Modifier.background(20.dark) else Modifier)
                    .underline(color(0xAEB6C0))
                    .padding(10.dp, 8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Cover(album.cover, Covers.SMALL, Modifier.size(36.dp).border(1.dp, 38.dark))
                Column(Modifier.weight(1f).padding(horizontal = 10.dp)) {
                    Words(album.title, color(0x14181E), 14.5.sp, bold = true)
                    Words(album.subtitle, color(0x555D67), 12.sp)
                }
                Canvas(Modifier.size(24.dp)) {
                    val stroke = Stroke(1.4.dp.toPx())
                    val ink = color(0x4E5866)
                    drawCircle(color(0x30FFFFFF))
                    drawCircle(color(0x586372), style = stroke)
                    val cx = size.width / 2f
                    drawCircle(ink, radius = 1.6.dp.toPx(), center = Offset(cx, size.height * 0.30f))
                    drawRect(ink, Offset(cx - 1.2.dp.toPx(), size.height * 0.44f), Size(2.4.dp.toPx(), size.height * 0.31f))
                }
            }
        }
        LazyColumn(Modifier.weight(1f).fillMaxWidth()) {
            itemsIndexed(album.tracks) { i, s ->
                val isCurrent = s.id == ui.track?.id
                Press(null, { ui.play(album.tracks, i) }, Modifier.fillMaxWidth()) { down ->
                    Row(
                        Modifier.fillMaxWidth().height(38.dp)
                            .then(if (down) Modifier.fill(rowBlue) else Modifier.background(if (i % 2 == 1) color(0xF1F3F6) else Color.White))
                            .underline(color(0xDCE0E6)),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Box(Modifier.width(34.dp).fillMaxHeight().drawBehind {
                            drawLine(color(0xE2E6EC), Offset(size.width, 0f), Offset(size.width, size.height), 1.dp.toPx())
                        }, Alignment.CenterEnd) {
                            Words(if (s.trackNo > 0) "${s.trackNo}" else "", if (down) Color.White else grey, 12.5.sp, Modifier.padding(end = 7.dp), align = TextAlign.End)
                        }
                        Row(Modifier.weight(1f).padding(horizontal = 9.dp), verticalAlignment = Alignment.CenterVertically) {
                            if (isCurrent) Glyph(Icons.Volume, if (down) Color.White else color(0x1D64D0), 13.dp, Modifier.padding(end = 6.dp))
                            Words(s.displayTitle, if (down) Color.White else if (isCurrent) color(0x1D64D0) else color(0x1C2026), 13.5.sp, bold = true)
                        }
                        Box(Modifier.width(50.dp).fillMaxHeight().drawBehind {
                            drawLine(color(0xE2E6EC), Offset(0f, 0f), Offset(0f, size.height), 1.dp.toPx())
                        }, Alignment.CenterEnd) {
                            Words(s.durationText, if (down) Color.White else grey, 12.sp, Modifier.padding(end = 8.dp), align = TextAlign.End)
                        }
                    }
                }
            }
        }
    }
}
