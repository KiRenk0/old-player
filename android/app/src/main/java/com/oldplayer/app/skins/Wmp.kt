package com.oldplayer.app.skins

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.*
import androidx.compose.foundation.lazy.grid.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.*
import androidx.compose.ui.draw.*
import androidx.compose.ui.geometry.*
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.*
import com.oldplayer.app.ui.*
import com.oldplayer.app.viz.VizView
import com.oldplayer.core.RepeatMode
import com.oldplayer.core.library.Track
import com.oldplayer.core.t

private enum class Tab { Now, Library, Lyrics }
private val LocalLook = staticCompositionLocalOf { WmpLook.Eleven }

/** The desktop player of three generations. On an upright phone the picture is above and the controls are below it. */
@Composable
fun WmpSkin(skin: Skin) {
    val ui = LocalUi.current
    val baseLook = when (skin) { Skin.Wmp9 -> WmpLook.Nine; Skin.Wmp10 -> WmpLook.Ten; Skin.Wmp12 -> WmpLook.Twelve; Skin.Winamp -> WmpLook.Winamp; Skin.Zune -> WmpLook.Zune; else -> WmpLook.Eleven }
    val themed = ui.customTheme?.let { baseLook.withTheme(it) } ?: baseLook
    val look = themed.withAppearance(ui.stage5.look, ui.stage5.coverPalette)
    val layout = ui.stage5.wmpLayout
    val showMeters = ui.stage5.meterMode != com.oldplayer.core.MeterMode.Off || layout.get(com.oldplayer.core.WmpPanelId.METERS).visible
    val metersTop = layout.get(com.oldplayer.core.WmpPanelId.METERS).dock == "top"
    val showNav = layout.get(com.oldplayer.core.WmpPanelId.NAV).visible
    var tab by rememberSaveable { mutableStateOf(Tab.Now) }
    BackHandler(tab == Tab.Library && ui.group != null) { ui.up() }
    BackHandler(tab != Tab.Now && !(tab == Tab.Library && ui.group != null)) { tab = Tab.Now }
    CompositionLocalProvider(LocalLook provides look) {
        BoxWithConstraints(Modifier.fillMaxSize().fill(look.frame)) {
            val wide = maxWidth > 720.dp
            val low = maxHeight < 460.dp
            Column {
                if (skin == Skin.Wmp9 && wide) {
                    TopBarNine()
                } else {
                    Tabs(tab, wide) { tab = it }
                }
                val body: @Composable (Modifier) -> Unit = { m ->
                    Box(m, Alignment.BottomCenter) {
                        when (tab) {
                            Tab.Now -> NowPane(wide)
                            Tab.Library -> LibraryPane(wide)
                            Tab.Lyrics -> LyricsView(look.fieldText.takeIf { skin == Skin.Wmp10 } ?: Color.White, 26.sp, Modifier.fillMaxSize().background(color(if (skin == Skin.Wmp9) 0x101829 else if (skin == Skin.Wmp10) 0x101C38 else 0x0B0E12)))
                        }
                        Toast()
                    }
                }
                val sides = WindowInsets.safeDrawing.only(WindowInsetsSides.Horizontal)
                if (showMeters && metersTop) {
                    MeterPanel(ui.stage5.meterMode, look.accent, look.back, look.paneDim, look.line, ui.stage5.look.lowSpecMode, Modifier.windowInsetsPadding(sides).padding(horizontal = 6.dp, vertical = 2.dp))
                }
                when {
                    skin == Skin.Wmp9 && wide -> Row(Modifier.weight(1f).fillMaxWidth().windowInsetsPadding(sides).padding(horizontal = 6.dp, vertical = 4.dp)) {
                        if (showNav) {
                            LeftRailNine(tab) { if (it == Tab.Library && tab == Tab.Library) ui.open(null); tab = it }
                            Spacer(Modifier.width(5.dp))
                        }
                        body(Modifier.weight(1f).fillMaxHeight().border(2.dp, glass(0x465877, 0xEEF3FA), RoundedCornerShape(4.dp)).padding(2.dp).clip(RoundedCornerShape(2.dp)))
                    }
                    skin == Skin.Wmp9 -> body(Modifier.weight(1f).fillMaxWidth().windowInsetsPadding(sides).padding(horizontal = 6.dp, vertical = 3.dp).border(2.dp, glass(0x465877, 0xEEF3FA), RoundedCornerShape(4.dp)).padding(2.dp).clip(RoundedCornerShape(2.dp)))
                    skin == Skin.Wmp10 -> body(Modifier.weight(1f).fillMaxWidth().windowInsetsPadding(sides).padding(horizontal = 6.dp).border(2.dp, glass(0x1B3266, 0xA9C3EC), RoundedCornerShape(4.dp)).padding(2.dp).clip(RoundedCornerShape(2.dp)))
                    else -> body(Modifier.weight(1f).fillMaxWidth().windowInsetsPadding(sides))
                }
                if (showMeters && !metersTop) {
                    MeterPanel(ui.stage5.meterMode, look.accent, look.back, look.paneDim, look.line, ui.stage5.look.lowSpecMode, Modifier.windowInsetsPadding(sides).padding(horizontal = 6.dp, vertical = 2.dp))
                }
                when (skin) {
                    Skin.Wmp9 -> DeckNine(wide || low)
                    Skin.Wmp10 -> DeckTen(wide || low)
                    else -> Deck(skin, wide || low)
                }
            }
        }
    }
}

@Composable
private fun TopBarNine() {
    val ui = LocalUi.current
    val look = LocalLook.current
    Row(Modifier.fillMaxWidth().fill(look.tabs).underline(color(0x6E809E)).windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Top + WindowInsetsSides.Horizontal)).height(38.dp)
        .padding(horizontal = 10.dp), verticalAlignment = Alignment.CenterVertically) {
        Glyph(Icons.Note, look.accent, 15.dp)
        Words("Old Player", look.text, 13.5.sp, Modifier.padding(start = 6.dp, end = 18.dp), bold = true)
        TabItem(t("效果 ▾", "Effects ▾"), null) { ui.vizMenu() }
        TabItem(t("皮肤 ▾", "Skins ▾"), null) { ui.skinMenu() }
        TabItem(t("速度 ▾", "Speed ▾"), null) { ui.speedMenu() }
        TabItem(t("定时 ▾", "Sleep ▾"), null) { ui.sleepMenu() }
    }
}

@Composable
private fun LeftRailNine(tab: Tab, choose: (Tab) -> Unit) {
    val ui = LocalUi.current
    val railBrush = Brush.horizontalGradient(listOf(color(0x4E658C), color(0x2D4165), color(0x1E2E4D)))
    Column(Modifier.width(116.dp).fillMaxHeight().clip(RoundedCornerShape(4.dp)).background(railBrush).border(1.dp, color(0x1A2842), RoundedCornerShape(4.dp)).padding(vertical = 6.dp)) {
        RailTabNine(t("正在播放", "Now Playing"), Icons.Play, tab == Tab.Now) { choose(Tab.Now) }
        RailTabNine(t("媒体库", "Library"), Icons.Note, tab == Tab.Library) { choose(Tab.Library) }
        RailTabNine(t("歌词", "Lyrics"), Icons.Lyrics, tab == Tab.Lyrics) { choose(Tab.Lyrics) }
        Box(Modifier.fillMaxWidth().padding(horizontal = 8.dp, vertical = 6.dp).height(1.dp).background(color(0x5A74A0).copy(alpha = 0.6f)))
        RailTabNine(t("效果 ▾", "Effects ▾"), Icons.Full, false) { ui.vizMenu() }
        RailTabNine(t("皮肤 ▾", "Skins ▾"), Icons.Disc, false) { ui.skinMenu() }
        RailTabNine(t("设置", "Settings"), Icons.Tune, false) { ui.openSettings() }
        Spacer(Modifier.weight(1f))
        ui.track?.let { tr ->
            Column(Modifier.fillMaxWidth().padding(6.dp).clip(RoundedCornerShape(3.dp)).background(color(0x16233B)).border(1.dp, color(0x4C648C), RoundedCornerShape(3.dp)).padding(4.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                Cover(tr, Covers.SMALL, Modifier.size(92.dp).border(1.dp, color(0x5C77A6)))
                Words(tr.displayTitle, color(0xD8E6FC), 10.5.sp, Modifier.padding(top = 4.dp), align = TextAlign.Center)
                Words(tr.displayArtist, color(0x8DA7D1), 9.5.sp, align = TextAlign.Center)
            }
        }
    }
}

@Composable
private fun RailTabNine(text: String, icon: Path, on: Boolean, onClick: () -> Unit) {
    Press(null, onClick, Modifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 2.dp), role = Role.Tab, chosen = on.takeIf { it }) { down ->
        val bg = when {
            on -> glass(0.0 to 0xFFFFFF, 0.45 to 0xDCE9FA, 0.52 to 0xC2D7F4, 1.0 to 0x9CB9E4)
            down -> glass(0.0 to 0x7290BE, 0.5 to 0x4E6A99, 1.0 to 0x3B5582)
            else -> glass(0.0 to 0x56709B, 0.48 to 0x3C537C, 0.52 to 0x2E4266, 1.0 to 0x374F79)
        }
        val fg = if (on) color(0x13264A) else color(0xEAF1FC)
        Row(Modifier.fillMaxWidth().height(36.dp).clip(RoundedCornerShape(3.dp)).fill(bg).border(1.dp, if (on) color(0xE8F2FF) else color(0x1C2C4A), RoundedCornerShape(3.dp)).padding(start = 3.dp, end = 6.dp), verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.width(3.dp).height(22.dp).clip(RoundedCornerShape(1.5.dp)).background(if (on) color(0x8EF05A) else Color.Transparent))
            Spacer(Modifier.width(5.dp))
            Glyph(icon, fg, 12.dp)
            Spacer(Modifier.width(5.dp))
            Words(text, fg, 11.5.sp, bold = on)
        }
    }
}

// ---- top ---------------------------------------------------------------------------------------

@Composable
private fun Tabs(tab: Tab, wide: Boolean, choose: (Tab) -> Unit) {
    val ui = LocalUi.current
    val look = LocalLook.current
    Row(Modifier.fillMaxWidth().fill(look.tabs).underline(look.tabLine).windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Top + WindowInsetsSides.Horizontal)).height(44.dp)
        .horizontalScroll(rememberScrollState()), verticalAlignment = Alignment.CenterVertically) {
        if (wide) { Spacer(Modifier.width(10.dp)); Glyph(Icons.Note, look.text, 15.dp); Words("Old Player", look.text, 13.sp, Modifier.padding(6.dp, 0.dp, 16.dp, 0.dp), bold = true) }
        TabItem(t("正在播放", "Now Playing"), tab == Tab.Now) { choose(Tab.Now) }
        TabItem(t("媒体库", "Library"), tab == Tab.Library) { if (tab == Tab.Library) ui.open(null); choose(Tab.Library) }
        TabItem(t("歌词", "Lyrics"), tab == Tab.Lyrics) { choose(Tab.Lyrics) }
        TabItem(t("效果 ▾", "Effects ▾"), null) { ui.vizMenu() }
        TabItem(t("皮肤 ▾", "Skins ▾"), null) { ui.skinMenu() }
        TabItem(t("速度 ▾", "Speed ▾"), null) { ui.speedMenu() }
        TabItem(t("定时 ▾", "Sleep ▾"), null) { ui.sleepMenu() }
    }
}

@Composable
private fun TabItem(text: String, on: Boolean?, onClick: () -> Unit) {
    val look = LocalLook.current
    val round = look === WmpLook.Nine || look === WmpLook.Ten
    val shape = if (round) RoundedCornerShape(topStart = 7.dp, topEnd = 7.dp) else RectangleShape
    Press(null, onClick, Modifier.fillMaxHeight().padding(top = if (round) 6.dp else 0.dp, start = if (round) 3.dp else 0.dp), role = if (on == null) Role.Button else Role.Tab, chosen = on) { down ->
        Box(Modifier.fillMaxHeight().clip(shape).then(if (on == true) Modifier.fill(look.tabOn) else if (down) Modifier.background(look.text.copy(alpha = 0.2f)) else Modifier).padding(horizontal = 13.dp), Alignment.Center) {
            Words(text, if (on == true) look.tabOnText else look.text, 13.5.sp)
        }
    }
}

// ---- now playing -------------------------------------------------------------------------------

@Composable
private fun NowPane(wide: Boolean) {
    val look = LocalLook.current
    val viz: @Composable (Modifier) -> Unit = { m ->
        val ui = LocalUi.current
        Box(m) {
            VizView(Modifier.fillMaxSize())
            Press(t("切换效果清晰度", "Toggle effect quality"), { ui.setVizLowRes(!ui.vizLowRes) },
                Modifier.align(Alignment.BottomEnd).padding(8.dp).clip(RoundedCornerShape(4.dp)).background(Color(0x99000000)).border(1.dp, Color(0x80FFFFFF), RoundedCornerShape(4.dp)).padding(horizontal = 8.dp, vertical = 4.dp)) {
                Words(if (ui.vizLowRes) t("低清", "SD") else t("高清", "HD"), Color.White, 11.5.sp, bold = true)
            }
        }
    }
    if (wide) Row(Modifier.fillMaxSize()) { viz(Modifier.weight(1f).fillMaxHeight()); QueuePane(Modifier.width(280.dp).fillMaxHeight()) }
    else Column(Modifier.fillMaxSize()) {
        viz(Modifier.fillMaxWidth().weight(1.25f))
        Box(Modifier.fillMaxWidth().height(4.dp).fill(look.bar))
        QueuePane(Modifier.fillMaxWidth().weight(1f))
    }
}

@Composable
private fun QueuePane(modifier: Modifier) {
    val ui = LocalUi.current
    val look = LocalLook.current
    val pale = look === WmpLook.Twelve
    val back = when {
        pale -> color(0xF7FAFD)
        look === WmpLook.Nine -> color(0x121A2B)
        look === WmpLook.Ten -> color(0x14213F)
        else -> color(0x101214)
    }
    val text = when {
        pale -> color(0x2B4259)
        look === WmpLook.Nine -> color(0xD8E4F8)
        look === WmpLook.Ten -> color(0xD6E2F8)
        else -> color(0xD5DBE0)
    }
    val now = if (look === WmpLook.Eleven) color(0x6FD6F2) else look.now
    Column(modifier.background(back)) {
        ui.track?.let { track ->
            Row(Modifier.fillMaxWidth().padding(10.dp), verticalAlignment = Alignment.CenterVertically) {
                Cover(track, Covers.MIDDLE, Modifier.size(64.dp).border(1.dp, text.copy(alpha = 0.3f)))
                Column(Modifier.padding(start = 12.dp).weight(1f)) {
                    Words(track.displayTitle, text, 15.sp, bold = true, lines = 2)
                    Words(track.displayArtist, text, 13.sp, Modifier.padding(top = 2.dp))
                    Words(track.displayAlbum, text.copy(alpha = 0.65f), 12.sp, Modifier.padding(top = 2.dp))
                    if (track.id > 0) StarRow(track.rating, color(0xE8A825), text.copy(alpha = 0.28f), 15.dp) { r -> ui.setRating(listOf(track), r) }
                }
            }
            Box(Modifier.fillMaxWidth().height(1.dp).background(text.copy(alpha = 0.18f)))
        }
        if (ui.queue.isEmpty()) Column(Modifier.weight(1f).fillMaxWidth(), Arrangement.Center, Alignment.CenterHorizontally) {
            Words(t("播放列表是空的\n从媒体库中选择歌曲", "Nothing is queued\nPick a song in the library"), text.copy(alpha = 0.6f), 13.sp, lines = 3, align = TextAlign.Center)
            Press(null, { ui.shelf.queues() }) { Words(t("队列 ▾", "Queues ▾"), now, 12.sp, Modifier.padding(12.dp, 8.dp)) }
        }
        else {
            val list = rememberLazyListState()
            val reorder = remember(ui) { QueueReorderState(ui) }
            LaunchedEffect(ui.current) { ui.queue.indexOf(ui.current).let { if (it >= 0 && list.layoutInfo.visibleItemsInfo.none { v -> v.index == it }) list.scrollToItem(maxOf(0, it - 2)) } }
            LazyColumn(Modifier.weight(1f), list) {
                items(ui.queue, { it.key }) { e ->
                    val on = e === ui.current
                    val lifted = reorder.draggingKey == e.key
                    Press(null, { ui.player.playEntry(e) }, Modifier.fillMaxWidth().zIndex(if (lifted) 1f else 0f)
                        .graphicsLayer { if (lifted) { translationY = reorder.offsetY; alpha = 0.92f } }
                        .onSizeChanged { if (it.height > 0) reorder.rowHeight = it.height.toFloat() }, onLong = { queueMenu(ui, e) }, chosen = on) { down ->
                        Row(Modifier.fillMaxWidth().background(if (lifted) text.copy(alpha = 0.18f) else if (down) text.copy(alpha = 0.14f) else Color.Transparent).padding(10.dp, 4.dp, 2.dp, 4.dp), verticalAlignment = Alignment.CenterVertically) {
                            Box(Modifier.width(14.dp)) { if (on) Glyph(Icons.Play, now, 9.dp) }
                            Words(e.track.displayTitle, if (on) now else text, 13.5.sp, Modifier.weight(1f), bold = on)
                            Words(e.track.durationText, (if (on) now else text).copy(alpha = 0.75f), 12.sp, Modifier.padding(start = 8.dp))
                            DragHandle(e.key, reorder, text.copy(alpha = 0.45f))
                        }
                    }
                }
            }
            Row(Modifier.fillMaxWidth().padding(10.dp, 6.dp), verticalAlignment = Alignment.CenterVertically) {
                Words(ui.songCount(ui.queue.size), text.copy(alpha = 0.6f), 12.sp, Modifier.weight(1f))
                Press(null, { ui.shelf.queues() }, Modifier.padding(end = 12.dp)) { Words(t("队列 ▾", "Queues ▾"), text.copy(alpha = 0.78f), 12.sp) }
                Press(null, { ui.player.clearQueue() }, Modifier.padding(end = 12.dp)) { Words(t("清空", "Clear"), text.copy(alpha = 0.78f), 12.sp) }
                Press(null, { ui.playlistMenu(ui.queue.map { it.track }) }) { Words(t("存为播放列表", "Save as playlist"), now, 12.sp) }
            }
        }
    }
}

fun queueMenu(ui: Ui, e: com.oldplayer.core.QueueEntry) {
    val idx = ui.queue.indexOf(e)
    ui.menu = Menu(e.track.displayTitle, listOfNotNull(
        Action(t("播放", "Play"), Icons.Play) { ui.player.playEntry(e) },
        if (idx > 0) Action(t("上移", "Move up"), Icons.Ahead) { ui.player.moveInQueue(idx, idx - 1) } else null,
        if (idx in 0 until ui.queue.lastIndex) Action(t("下移", "Move down"), Icons.Down) { ui.player.moveInQueue(idx, idx + 1) } else null,
        if (e !== ui.current) Action(t("从队列中移除", "Remove from queue"), Icons.Close, danger = true) { ui.player.removeFromQueue(e) } else null,
        Action(t("添加到播放列表…", "Add to playlist…"), Icons.List) { ui.playlistMenu(listOf(e.track)) },
        Action(t("歌曲信息…", "Song info…"), Icons.Note) { ui.windows.add(com.oldplayer.app.ui.Window.Info(e.track)) },
        Action(t("清空队列", "Clear queue"), Icons.Close, danger = true) { ui.player.clearQueue() }))
}

// ---- library -----------------------------------------------------------------------------------

private val WmpLook.tint get() = Tint(paneText, paneDim, accent, back, line, header, rowOn, paneText)

/** The further views share one entry, so the usual ones stay where they were. */
@Composable
private fun Sections(modifier: Modifier) {
    val ui = LocalUi.current
    for (s in Section.usual) {
        SideItem(s.title, sectionIcon(s), ui.section == s, modifier) { ui.go(s) }
        if (s == Section.Genres) (ui.section in Section.further).let { on -> SideItem((if (on) ui.section.title else t("更多视图", "More views")) + " ▾", if (on) sectionIcon(ui.section) else Icons.Folder, on, modifier) { ui.shelf.moreViews() } }
    }
}

@Composable
private fun LibraryPane(wide: Boolean) {
    val ui = LocalUi.current
    val look = LocalLook.current
    Row(Modifier.fillMaxSize().background(look.back)) {
        if (wide) Column(Modifier.width(170.dp).fillMaxHeight().fill(look.nav).verticalScroll(rememberScrollState()).padding(6.dp)) { Sections(Modifier.fillMaxWidth()) }
        Column(Modifier.weight(1f)) {
            if (!wide) Row(Modifier.fillMaxWidth().fill(look.nav).underline(look.line).horizontalScroll(rememberScrollState()).padding(6.dp, 5.dp)) { Sections(Modifier) }
            Heading()
            val page = ui.page
            if (page.problem.isNotEmpty()) SearchProblem(page.problem, look.tint)
            if (page.tabs.isNotEmpty()) PlaylistTabs(page.tabs, page.group, look.tint)
            page.filters?.let { FilterPane(it, look.tint) }
            when {
                !ui.ready -> {}
                ui.tracks.isEmpty() -> Empty(look.paneDim)
                page.stats != null -> StatsPane(page.stats)
                page.groups == null -> SongTable(page)
                page.section == Section.Albums -> LazyVerticalGrid(GridCells.Adaptive(104.dp), Modifier.fillMaxSize(), contentPadding = PaddingValues(8.dp)) {
                    items(page.groups) { g ->
                        Press(null, { ui.open(g) }, onLong = { ui.groupMenu(g) }) { down ->
                            Column(Modifier.fillMaxWidth().alpha(if (down) 0.6f else 1f).padding(6.dp)) {
                                Cover(g.cover, Covers.MIDDLE, Modifier.fillMaxWidth().aspectRatio(1f).border(1.dp, look.line))
                                Words(g.title, look.paneText, 13.sp, Modifier.padding(top = 5.dp))
                                Words(g.subtitle, look.paneDim, 11.5.sp)
                            }
                        }
                    }
                }
                else -> LazyColumn(Modifier.fillMaxSize()) {
                    itemsIndexed(page.groups) { i, g ->
                        Press(null, { ui.open(g) }, Modifier.fillMaxWidth(), onLong = { ui.groupMenu(g) }) { down ->
                            Row(Modifier.fillMaxWidth().row(down, i % 2 == 1).padding(10.dp, 6.dp), verticalAlignment = Alignment.CenterVertically) {
                                Cover(g.cover, Covers.SMALL, Modifier.size(42.dp).border(1.dp, look.line))
                                Column(Modifier.padding(start = 12.dp).weight(1f)) { Words(g.title, look.paneText, 14.5.sp); Words(g.subtitle, look.paneDim, 12.sp, Modifier.padding(top = 2.dp)) }
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun Modifier.row(on: Boolean, odd: Boolean): Modifier { val look = LocalLook.current; return if (on) fill(look.rowOn).border(1.dp, look.rowEdge) else background(if (odd) look.alt else look.back) }

@Composable
private fun SideItem(text: String, icon: Path, on: Boolean, modifier: Modifier, onClick: () -> Unit) {
    val look = LocalLook.current
    Press(null, onClick, modifier, role = Role.Tab, chosen = on, align = Alignment.CenterStart) { down ->
        Row(Modifier.then(if (on || down) Modifier.clip(RoundedCornerShape(3.dp)).fill(look.rowOn).border(1.dp, look.rowEdge, RoundedCornerShape(3.dp)) else Modifier).padding(9.dp, 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Glyph(icon, if (on && look === WmpLook.Ten) Color.White else look.accent, 14.dp)
            Words(text, look.paneText, 13.sp, Modifier.padding(start = 6.dp))
        }
    }
}

@Composable
private fun Heading() {
    val ui = LocalUi.current
    val look = LocalLook.current
    val page = ui.page
    Row(Modifier.fillMaxWidth().fill(look.header).underline(look.line).padding(10.dp, 6.dp), verticalAlignment = Alignment.CenterVertically) {
        if (ui.group != null) Press(t("返回", "Back"), { ui.up() }, Modifier.size(34.dp)) { down ->
            Canvas(Modifier.size(26.dp)) { drawCircle(look.bezel); drawCircle(look.body, size.minDimension / 2 - 1.5.dp.toPx()); glyph(Icons.Back, SolidColor(Color.White.copy(alpha = if (down) 0.6f else 1f)), size.width * 0.6f) }
        }
        Column(Modifier.weight(1f).padding(start = 4.dp)) {
            Words(ui.group?.title ?: ui.section.title, look.paneText, 17.sp)
            Words(if (page.groups != null) t("${page.groups.size} 项", if (page.groups.size == 1) "1 item" else "${page.groups.size} items") else ui.songCount(page.songs.size), look.paneDim, 11.5.sp)
        }
        SearchField(ui, look.fieldText, look.paneDim, Modifier.width(124.dp).height(30.dp).background(look.field, RoundedCornerShape(3.dp)).border(1.dp, look.fieldEdge, RoundedCornerShape(3.dp)))
        if (page.groups == null && page.stats == null) Press(t("排序", "Sort"), ui::sortMenu, Modifier.size(36.dp)) { down ->
            Glyph(Icons.Sort, (if (ui.sort != SongSort.Default) look.accent else look.paneDim).copy(alpha = if (down) 0.5f else 1f), 18.dp)
        }
        val songs = if (page.groups == null) page.songs else ui.group?.tracks ?: ui.tracks
        if (songs.isNotEmpty()) Press(t("随机播放", "Shuffle"), { ui.shuffleAll(songs) }, Modifier.size(40.dp)) { down -> Glyph(Icons.Shuffle, look.accent.copy(alpha = if (down) 0.5f else 1f), 19.dp) }
    }
}

@Composable
private fun SongTable(page: Page) {
    val ui = LocalUi.current
    val look = LocalLook.current
    val list = rememberLazyListState()
    LaunchedEffect(page.section, page.group?.title) { list.scrollToItem(0) }
    BackHandler(ui.picking) { ui.clearPick() }
    Column(Modifier.fillMaxSize()) {
        Box(Modifier.weight(1f).fillMaxWidth()) {
            LazyColumn(Modifier.fillMaxSize(), list) {
                itemsIndexed(page.songs) { i, s ->
                    val on = s.id == ui.track?.id
                    val picked = s.id in ui.pickedIds
                    page.heads[i]?.let { GroupHeading(it, look.tint) }
                    Press(null, { if (ui.picking) ui.togglePick(s) else ui.play(page.songs, i) }, Modifier.fillMaxWidth(), onLong = { ui.songMenu(s, page.group) }, chosen = if (ui.picking) picked else on) { down ->
                        Row(Modifier.fillMaxWidth().row(down || on || picked, i % 2 == 1).padding(10.dp, 8.dp), verticalAlignment = Alignment.CenterVertically) {
                            if (ui.picking) Box(Modifier.padding(end = 10.dp).size(18.dp).background(if (picked) look.accent else Color.Transparent, RoundedCornerShape(3.dp)).border(1.dp, if (picked) look.accent else look.paneDim, RoundedCornerShape(3.dp)), Alignment.Center) {
                                if (picked) Glyph(Icons.Check, Color.White, 12.dp)
                            }
                            if (page.group != null && s.trackNo > 0) Words("${s.trackNo}", look.paneDim, 12.sp, Modifier.width(26.dp))
                            Column(Modifier.weight(1f)) { Words(s.displayTitle, look.paneText, 14.sp); Words(ui.shelf.lineOf(s) ?: "${s.displayArtist} · ${s.displayAlbum}", look.paneDim, 11.5.sp, Modifier.padding(top = 2.dp)) }
                            if (s.rating > 0) Box(Modifier.padding(start = 6.dp)) { StarRow(s.rating, color(0xE8A825), look.paneDim.copy(alpha = 0.25f), 10.dp) }
                            Words(s.durationText, look.paneDim, 12.sp, Modifier.padding(start = 8.dp, end = if (page.marks.isEmpty()) 0.dp else 14.dp))
                        }
                    }
                }
            }
            if (page.marks.isNotEmpty()) IndexStrip(page.marks, list, look.accent, Modifier.align(Alignment.CenterEnd))
        }
        if (ui.picking) SelectionBar(ui.pickedIds.size, { ui.pickAll(page.songs) }, { ui.pickedMenu(page.songs, page.group) }, ui::clearPick,
            if (look === WmpLook.Twelve) color(0xE8F2FB) else color(0x1C2026), look.paneText, look.accent)
    }
}

@Composable
private fun StatsPane(s: Stats) {
    val ui = LocalUi.current
    val look = LocalLook.current
    val lfm = ui.lastFmStats
    val ranges = listOf(
        com.oldplayer.core.library.StatsRange.Days7 to t("7 天", "7d"),
        com.oldplayer.core.library.StatsRange.Days30 to t("30 天", "30d"),
        com.oldplayer.core.library.StatsRange.Days90 to t("90 天", "90d"),
        com.oldplayer.core.library.StatsRange.ThisYear to t("今年", "Year"),
        com.oldplayer.core.library.StatsRange.All to t("全部", "All"),
    )
    val periods = listOf("7day" to t("7 天", "7d"), "1month" to t("1 月", "1m"), "3month" to t("3 月", "3m"), "6month" to t("6 月", "6m"), "12month" to t("12 月", "12m"), "overall" to t("全部", "All"))
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(14.dp)) {
        item {
            Row(Modifier.fillMaxWidth().padding(bottom = 10.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                StatChip(t("本地统计", "Local"), ui.statsMode == "local", look) { ui.selectStatsMode("local") }
                StatChip("Last.fm", ui.statsMode == "lastfm", look) { ui.selectStatsMode("lastfm") }
                Spacer(Modifier.weight(1f))
                StatChip(t("年报", "Year"), false, look) { ui.windows.add(com.oldplayer.app.ui.Window.YearReport) }
                StatChip(t("设置", "Settings"), false, look) { ui.windows.add(com.oldplayer.app.ui.Window.LastFm) }
            }
        }
        if (ui.statsMode == "local") {
            item {
                Row(Modifier.fillMaxWidth().padding(bottom = 10.dp), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    for ((r, label) in ranges) StatChip(label, s.range == r, look) { ui.selectLocalStatsRange(r) }
                }
                Words("${s.periodLabel}：${s.periodSummary}", look.paneText, 14.sp, bold = true)
                Words(s.detailSummary, look.paneDim, 12.sp, Modifier.padding(top = 3.dp))
                Words(t("总计：", "All time: ") + s.total, look.paneText, 13.5.sp, Modifier.padding(top = 4.dp))
            }
            for ((title, rows) in s.tables) {
                item { Words(title, look.accent, 15.sp, Modifier.padding(top = 18.dp, bottom = 6.dp), bold = true) }
                val most = rows.maxOf { it.plays }.coerceAtLeast(1)
                items(rows) { r ->
                    Row(Modifier.fillMaxWidth().padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                        Words(r.label, look.paneText, 13.5.sp, Modifier.weight(1f))
                        Canvas(Modifier.width(110.dp).height(10.dp)) { drawRoundRect(look.track, cornerRadius = CornerRadius(5.dp.toPx())); drawRoundRect(look.fill, size = Size(size.width * r.plays / most, size.height), cornerRadius = CornerRadius(5.dp.toPx())) }
                        Words("${r.plays}", look.paneDim, 12.sp, Modifier.width(34.dp), align = TextAlign.End)
                    }
                }
            }
        } else {
            item {
                Row(Modifier.fillMaxWidth().padding(bottom = 8.dp), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    for ((p, label) in periods) StatChip(label, ui.lastFmPeriod == p, look) { ui.selectLastFmPeriod(p) }
                }
                Row(Modifier.fillMaxWidth().padding(bottom = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    StatChip(t("刷新", "Refresh"), false, look) { ui.refreshLastFmStats() }
                    StatChip(t("补发队列 (${ui.music.lastFm.pendingCount})", "Flush (${ui.music.lastFm.pendingCount})"), false, look) { ui.flushLastFmQueue() }
                }
                if (ui.lastFmStatus.isNotEmpty()) Words(ui.lastFmStatus, look.paneDim, 12.5.sp, Modifier.padding(bottom = 8.dp), lines = 3)
            }
            if (lfm != null) {
                item { Words("${lfm.user} · ${lfm.totalScrobbles} " + t("次记录", "scrobbles"), look.paneText, 14.sp, bold = true) }
                if (lfm.recentTracks.isNotEmpty()) {
                    item { Words(t("最近听过", "Recent tracks"), look.accent, 15.sp, Modifier.padding(top = 16.dp, bottom = 6.dp), bold = true) }
                    items(lfm.recentTracks) { r ->
                        val label = if (r.artist.isNotEmpty()) "${r.artist} - ${r.track}" else r.track
                        Row(Modifier.fillMaxWidth().padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                            Words(label, look.paneText, 13.5.sp, Modifier.weight(1f))
                            Words(if (r.nowPlaying) t("正在播放", "Now") else "", look.paneDim, 11.5.sp, Modifier.padding(start = 8.dp))
                        }
                    }
                }
                val tables = listOf(t("艺术家", "Artists") to lfm.topArtists, t("歌曲", "Tracks") to lfm.topTracks, t("专辑", "Albums") to lfm.topAlbums).filter { it.second.isNotEmpty() }
                for ((title, rows) in tables) {
                    item { Words(title, look.accent, 15.sp, Modifier.padding(top = 16.dp, bottom = 6.dp), bold = true) }
                    val most = rows.maxOf { it.plays }.coerceAtLeast(1)
                    items(rows) { r ->
                        Row(Modifier.fillMaxWidth().padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                            Words(r.label, look.paneText, 13.5.sp, Modifier.weight(1f))
                            Canvas(Modifier.width(110.dp).height(10.dp)) { drawRoundRect(look.track, cornerRadius = CornerRadius(5.dp.toPx())); drawRoundRect(look.fill, size = Size(size.width * r.plays / most, size.height), cornerRadius = CornerRadius(5.dp.toPx())) }
                            Words("${r.plays}", look.paneDim, 12.sp, Modifier.width(34.dp), align = TextAlign.End)
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun StatChip(label: String, active: Boolean, look: WmpLook, onClick: () -> Unit) {
    Press(null, onClick, Modifier.clip(RoundedCornerShape(4.dp)).then(if (active) Modifier.fill(look.rowOn) else Modifier.background(look.alt)).border(1.dp, if (active) look.accent else look.line, RoundedCornerShape(4.dp)).padding(horizontal = 8.dp, vertical = 4.dp)) {
        Words(label, if (active) look.accent else look.paneText, 12.sp, bold = active)
    }
}

// ---- control decks -----------------------------------------------------------------------------

@Composable
private fun SeekLine(modifier: Modifier) {
    val ui = LocalUi.current
    val look = LocalLook.current
    if (ui.stage5.waveformSeek) {
        val len = ui.player.engine.duration.coerceAtLeast(ui.track?.durationMs?.div(1000.0) ?: 1.0)
        val share = (ui.position / len).toFloat().coerceIn(0f, 1f)
        WaveformSeekBar(share, ui.stage5.currentWaveform, look.accent, look.line.copy(alpha = 0.55f), { p -> ui.player.seek(p * len) }, modifier.padding(horizontal = 7.dp))
        return
    }
    SeekSlide(modifier.height(28.dp), 7.dp) { share, held ->
        val pad = 7.dp.toPx()
        val h = 6.dp.toPx()
        val y = center.y - h / 2
        val w = size.width - 2 * pad
        drawRoundRect(look.track, Offset(pad, y), Size(w, h), CornerRadius(h / 2))
        drawRoundRect(SolidColor(look.trackEdge), Offset(pad, y), Size(w, h), CornerRadius(h / 2), style = Stroke(1.dp.toPx()))
        translateBrush(look.fill, y, h) { drawRoundRect(it, Offset(pad, y), Size(w * share, h), CornerRadius(h / 2)) }
        val r = (if (held) 9.dp else 6.5.dp).toPx()
        val c = Offset(pad + w * share, center.y)
        drawCircle(50.dark, r + 0.8.dp.toPx(), c)
        drawCircle(Brush.verticalGradient(listOf(Color.White, color(0xA9BECA)), c.y - r, c.y + r), r, c)
    }
}

/** Gradients made with [glass] span the whole canvas; this draws with one squeezed into a band. */
private inline fun androidx.compose.ui.graphics.drawscope.DrawScope.translateBrush(brush: Brush, top: Float, height: Float, draw: androidx.compose.ui.graphics.drawscope.DrawScope.(Brush) -> Unit) {
    val shader = (brush as? ShaderBrush)?.createShader(Size(size.width, height))
    if (shader == null) { draw(brush); return }
    shader.setLocalMatrix(android.graphics.Matrix().apply { setTranslate(0f, top) })
    draw(ShaderBrush(shader))
}

@Composable
private fun VolumeWedge(modifier: Modifier) {
    val look = LocalLook.current
    VolumeSlide(modifier.size(84.dp, 34.dp)) { share, _ ->
        val top = size.height * 0.26f
        val wedge = Path().apply { moveTo(0f, size.height * 0.62f); lineTo(size.width, top); lineTo(size.width, size.height * 0.74f); lineTo(0f, size.height * 0.74f); close() }
        drawPath(wedge, look.track)
        drawContext.canvas.save()
        drawContext.canvas.clipRect(0f, 0f, size.width * share, size.height)
        drawPath(wedge, look.fill)
        drawContext.canvas.restore()
        drawPath(wedge, look.trackEdge, style = Stroke(0.8.dp.toPx()))
    }
}

/** The big round play button: metal rim, dark bezel, deep blue body with light rising from below. */
@Composable
private fun Orb(side: Dp) {
    val ui = LocalUi.current
    val look = LocalLook.current
    Press(if (ui.playing) t("暂停", "Pause") else t("播放", "Play"), ui.player::toggle, Modifier.size(side)) { down ->
        Canvas(Modifier.fillMaxSize()) {
            val r = size.minDimension / 2
            drawCircle(look.rim, r)
            drawCircle(look.bezel, r * 0.955f)
            val b = r * 0.87f
            drawCircle(look.body, b)
            drawCircle(Brush.radialGradient(0f to look.glow[0], 0.45f to look.glow[1], 1f to look.glow[2], center = Offset(center.x, center.y + b), radius = b * (if (down || ui.playing) 1.65f else 1.35f)), b)
            glyph(if (ui.playing) Icons.Pause else Icons.Play, SolidColor(Color.White.copy(alpha = if (down) 0.7f else 1f)), r * 0.92f, Offset(center.x - r * (if (ui.playing) 0.46f else 0.42f), center.y - r * 0.46f))
            // The upper half reflects the ceiling.
            val shine = Path().apply { addOval(Rect(center.x - b * 0.86f, center.y - b * 0.96f, center.x + b * 0.86f, center.y + b * 0.12f)) }
            drawPath(shine, Brush.verticalGradient(listOf(Color.White.copy(alpha = 0.62f), Color.White.copy(alpha = 0.06f)), center.y - b, center.y + b * 0.12f))
        }
    }
}

@Composable
private fun DeckButton(name: String, icon: Path, on: Boolean = false, side: Dp = 19.dp, box: Dp = 40.dp, onClick: () -> Unit) {
    val look = LocalLook.current
    Press(name, onClick, Modifier.size(box, 44.dp), chosen = on.takeIf { it }) { down -> Glyph(icon, (if (on) (if (look.darkBars) color(0x8FE4FF) else look.accent) else look.text).copy(alpha = if (down) 0.5f else 1f), side) }
}

@Composable private fun ShuffleButton() { val ui = LocalUi.current; DeckButton(t("随机播放", "Shuffle"), Icons.Shuffle, ui.shuffle) { ui.player.setShuffle(!ui.shuffle) } }
@Composable private fun RepeatButton() { val ui = LocalUi.current; DeckButton(t("重复播放", "Repeat"), if (ui.repeat == RepeatMode.One) Icons.RepeatOne else Icons.Repeat, ui.repeat != RepeatMode.Off, onClick = ui::cycleRepeat) }
@Composable private fun SettingsButton() { val ui = LocalUi.current; DeckButton(t("声音与设置", "Sound and settings"), Icons.Tune) { ui.openSettings() } }

/** Generations 11 and 12: a glass pill with the orb in its middle. */
@Composable
private fun Deck(skin: Skin, flat: Boolean) {
    val ui = LocalUi.current
    val look = LocalLook.current
    val glow = if (skin == Skin.Wmp11) color(0x702E9DBE) else color(0x80FFFFFF)
    Column(Modifier.fillMaxWidth().fill(look.bar).drawBehind { drawRect(Brush.radialGradient(listOf(glow, glow.copy(alpha = 0f)), Offset(size.width / 2, size.height), size.width * 0.5f)) }
        .windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Bottom + WindowInsetsSides.Horizontal)), horizontalAlignment = Alignment.CenterHorizontally) {
        SeekLine(Modifier.fillMaxWidth().padding(horizontal = 4.dp))
        val about: @Composable (Modifier) -> Unit = { m ->
            Row(m, verticalAlignment = Alignment.CenterVertically) {
                Cover(ui.track, Covers.SMALL, Modifier.size(44.dp).border(1.dp, look.text.copy(alpha = 0.4f)))
                Column(Modifier.weight(1f).padding(horizontal = 10.dp)) {
                    Words(ui.track?.displayTitle ?: t("没有在播放", "Nothing playing"), look.text, 14.sp)
                    Words(ui.track?.displayArtist ?: "", look.dim, 12.sp)
                    if (ui.info != null) Words(ui.formatText, look.dim.copy(alpha = 0.8f), 10.5.sp)
                }
                if (ui.track != null) Words("${ui.positionText} / ${Track.formatTime((ui.duration * 1000).toLong())}", look.dim, 12.sp)
            }
        }
        if (flat) Row(Modifier.fillMaxWidth().padding(10.dp, 0.dp, 10.dp, 6.dp), verticalAlignment = Alignment.CenterVertically) { about(Modifier.weight(1f)); Spacer(Modifier.width(10.dp)); Pill(390.dp, 62.dp); SettingsButton() }
        else {
            about(Modifier.fillMaxWidth().padding(horizontal = 12.dp))
            Row(Modifier.fillMaxWidth().padding(8.dp, 6.dp, 8.dp, 10.dp), Arrangement.Center, Alignment.CenterVertically) { Pill(Dp.Unspecified, 74.dp) }
        }
    }
}

@Composable
private fun Pill(width: Dp, orb: Dp) {
    val ui = LocalUi.current
    val look = LocalLook.current
    val compact = width == Dp.Unspecified
    Box(if (compact) Modifier.fillMaxWidth().widthIn(max = 460.dp) else Modifier.width(width), Alignment.Center) {
        Box(Modifier.fillMaxWidth().height(46.dp).clip(CircleShape).fill(look.pill).border(1.dp, look.pillEdge, CircleShape).padding(1.dp).border(1.dp, look.pillShine, CircleShape))
        Row(Modifier.fillMaxWidth().padding(horizontal = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Row(Modifier.weight(1f), Arrangement.SpaceEvenly, Alignment.CenterVertically) { ShuffleButton(); RepeatButton(); DeckButton(t("上一首", "Previous"), Icons.Rewind, side = 22.dp, onClick = ui.player::previous) }
            Spacer(Modifier.width(orb))
            Row(Modifier.weight(1f), Arrangement.SpaceEvenly, Alignment.CenterVertically) {
                DeckButton(t("下一首", "Next"), Icons.Forward, side = 22.dp, onClick = ui.player::next)
                if (compact) { DeckButton(t("停止", "Stop"), Icons.Stop, side = 17.dp, onClick = ui.player::stop); SettingsButton() } else { Glyph(Icons.Volume, look.text, 16.dp); VolumeWedge(Modifier.width(64.dp)) }
            }
        }
        Orb(orb)
    }
}

@Composable
private fun DeckNine(flat: Boolean) {
    val ui = LocalUi.current
    val look = LocalLook.current
    val status: @Composable (Modifier) -> Unit = { m ->
        Row(m.height(40.dp).background(color(0x0B1220), RoundedCornerShape(4.dp)).drawWithContent { drawContent(); drawRect(glass(0x32FFFFFF, 0x05FFFFFF), size = Size(size.width, size.height * 0.4f)) }
            .border(1.dp, color(0x394B6A), RoundedCornerShape(4.dp)).padding(horizontal = 10.dp), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Words(ui.track?.let { "${it.displayTitle}  -  ${it.displayArtist}" } ?: t("就绪", "Ready"), color(0xB6F5A8), 12.5.sp)
                if (ui.info != null) Words(ui.formatText, color(0x7D9EC9), 10.sp)
            }
            if (ui.track != null) Words("${ui.positionText} / ${Track.formatTime((ui.duration * 1000).toLong())}", color(0x88F060), 12.5.sp, Modifier.padding(start = 8.dp), bold = true)
        }
    }
    val buttons: @Composable RowScope.() -> Unit = {
        SilverMetal(t("停止", "Stop"), Icons.Stop, ui.player::stop)
        SilverMetal(t("上一首", "Previous"), Icons.Previous, ui.player::previous)
        SilverMetal(t("下一首", "Next"), Icons.Next, ui.player::next)
    }
    Box(Modifier.fillMaxWidth().windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Bottom + WindowInsetsSides.Horizontal)).padding(6.dp, 5.dp), Alignment.CenterStart) {
        Column(Modifier.fillMaxWidth().padding(start = 42.dp).clip(RoundedCornerShape(20.dp, 8.dp, 8.dp, 20.dp)).fill(look.bar).border(1.dp, color(0x465877), RoundedCornerShape(20.dp, 8.dp, 8.dp, 20.dp)).padding(start = 54.dp, end = 10.dp, top = 5.dp, bottom = 6.dp)) {
            SeekLine(Modifier.fillMaxWidth())
            if (flat) Row(verticalAlignment = Alignment.CenterVertically) { buttons(); VolumeWedge(Modifier.padding(horizontal = 6.dp)); status(Modifier.weight(1f)); ShuffleButton(); RepeatButton(); SettingsButton() }
            else {
                status(Modifier.fillMaxWidth())
                Row(Modifier.fillMaxWidth().padding(top = 4.dp), Arrangement.SpaceBetween, Alignment.CenterVertically) { buttons(); ShuffleButton(); RepeatButton(); SettingsButton() }
            }
        }
        Canvas(Modifier.size(90.dp)) {
            val r = size.minDimension / 2
            drawCircle(color(0x465877), r)
            drawCircle(look.bar, r - 1.dp.toPx())
            drawCircle(68.light, r - 3.dp.toPx(), style = Stroke(1.dp.toPx()))
            drawCircle(glass(0x3F5272, 0xD6E2F2), r - 8.dp.toPx())
        }
        Box(Modifier.size(90.dp), Alignment.Center) { Orb(70.dp) }
    }
}

@Composable
private fun SilverMetal(name: String, icon: Path, onClick: () -> Unit) {
    val look = LocalLook.current
    Press(name, onClick, Modifier.size(40.dp)) { down ->
        Canvas(Modifier.size(34.dp)) {
            val r = size.minDimension / 2
            drawCircle(color(0x3F506E), r)
            drawCircle(if (down) glass(0xFFFFFF, 0xA9C8EE) else look.pill, r - 1.dp.toPx())
            drawOval(glass(0.0 to 0xF0FFFFFF, 0.45 to 0x18FFFFFF, 1.0 to 0x00FFFFFF), Offset(r * 0.28f, r * 0.14f), Size(r * 1.44f, r * 0.8f))
            glyph(icon, SolidColor(color(0x1A2B48)), r * 0.92f)
        }
    }
}

/** Generation 10: blue metal, the play button in a round well, a green-on-navy status window. */
@Composable
private fun DeckTen(flat: Boolean) {
    val ui = LocalUi.current
    val look = LocalLook.current
    val status: @Composable (Modifier) -> Unit = { m ->
        Row(m.height(42.dp).background(color(0x0E1B38), RoundedCornerShape(5.dp)).drawWithContent { drawContent(); drawRect(glass(0x38FFFFFF, 0x08FFFFFF), size = Size(size.width, size.height * 0.4f)) }
            .border(1.dp, color(0x16284F), RoundedCornerShape(5.dp)).padding(horizontal = 10.dp), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Words(ui.track?.let { "${it.displayTitle}  -  ${it.displayArtist}" } ?: t("就绪", "Ready"), color(0xD8F5B0), 13.sp)
                if (ui.info != null) Words(ui.formatText, color(0x7FA0D8), 10.5.sp)
            }
            if (ui.track != null) Words("${ui.positionText} / ${Track.formatTime((ui.duration * 1000).toLong())}", color(0xB7F06A), 13.sp, Modifier.padding(start = 10.dp))
        }
    }
    val buttons: @Composable RowScope.() -> Unit = {
        Metal(t("停止", "Stop"), Icons.Stop, ui.player::stop)
        Metal(t("上一首", "Previous"), Icons.Previous, ui.player::previous)
        Metal(t("下一首", "Next"), Icons.Next, ui.player::next)
    }
    val band = Modifier.fill(look.bar)
    Box(Modifier.fillMaxWidth().windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Bottom + WindowInsetsSides.Horizontal)).padding(6.dp, 6.dp), Alignment.CenterStart) {
        Column(Modifier.fillMaxWidth().padding(start = 46.dp).clip(RoundedCornerShape(22.dp, 14.dp, 14.dp, 22.dp)).then(band).border(1.dp, color(0x24427F), RoundedCornerShape(22.dp, 14.dp, 14.dp, 22.dp)).padding(start = 58.dp, end = 10.dp, top = 6.dp, bottom = 6.dp)) {
            SeekLine(Modifier.fillMaxWidth())
            if (flat) Row(verticalAlignment = Alignment.CenterVertically) { buttons(); VolumeWedge(Modifier.padding(horizontal = 6.dp)); status(Modifier.weight(1f)); ShuffleButton(); RepeatButton(); SettingsButton() }
            else {
                status(Modifier.fillMaxWidth())
                Row(Modifier.fillMaxWidth().padding(top = 4.dp), Arrangement.SpaceBetween, Alignment.CenterVertically) { buttons(); ShuffleButton(); RepeatButton(); SettingsButton() }
            }
        }
        Canvas(Modifier.size(100.dp)) {
            val r = size.minDimension / 2
            drawCircle(color(0x24427F), r)
            drawCircle(look.bar, r - 1.dp.toPx())
            drawCircle(62.light, r - 3.dp.toPx(), style = Stroke(1.dp.toPx()))
            drawCircle(glass(0x22407E, 0xA9C4F0), r - 9.dp.toPx())
        }
        Box(Modifier.size(100.dp), Alignment.Center) { Orb(78.dp) }
    }
}

@Composable
private fun Metal(name: String, icon: Path, onClick: () -> Unit) {
    val look = LocalLook.current
    Press(name, onClick, Modifier.size(42.dp)) { down ->
        Canvas(Modifier.size(36.dp)) {
            val r = size.minDimension / 2
            drawCircle(color(0x1E3A74), r)
            drawCircle(if (down) glass(0xFFFFFF, 0x9FD0FF) else look.pill, r - 1.dp.toPx())
            drawOval(glass(0.0 to 0xF0FFFFFF, 0.45 to 0x20FFFFFF, 1.0 to 0x00FFFFFF), Offset(r * 0.28f, r * 0.14f), Size(r * 1.44f, r * 0.8f))
            glyph(icon, SolidColor(color(0x1D3D78)), r * 0.95f)
        }
    }
}
