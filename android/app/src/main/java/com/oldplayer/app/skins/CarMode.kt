package com.oldplayer.app.skins

import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.*
import androidx.compose.ui.*
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.*
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.*
import com.oldplayer.app.ui.*
import com.oldplayer.core.RepeatMode
import com.oldplayer.core.library.Track
import com.oldplayer.core.t
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

private enum class CarTab(val zh: String, val en: String, val icon: () -> Path) {
    Now("播放", "Now", { Icons.Play }),
    Queue("队列", "Queue", { Icons.List }),
    Recent("最近", "Recent", { Icons.Clock }),
    Favorites("喜欢", "Favs", { Icons.Star }),
    Library("曲库", "Library", { Icons.Disc });
    val title get() = t(zh, en)
}

private enum class CarLibTab(val zh: String, val en: String, val section: Section) {
    Albums("专辑", "Albums", Section.Albums),
    Artists("艺术家", "Artists", Section.Artists),
    Playlists("播放列表", "Playlists", Section.Playlists);
    val title get() = t(zh, en)
}

private val CarBgTop = color(0x0A0D12)
private val CarBgBottom = color(0x121822)
private val CarCard = Color(0xEB161D29)
private val CarCardBorder = Color(0x1AFFFFFF)
private val CarSurface = Color(0x12FFFFFF)
private val CarAccent = color(0x45A6FF)
private val CarAccentInk = color(0x08101A)
private val CarGold = color(0xFFBE3B)
private val CarText = color(0xF5F8FC)
private val CarDim = color(0x9FB0C7)

/** High-contrast, driving-safe CarLife / Car Mode dashboard drawn purely with Compose primitives. */
@Composable
fun CarModeScreen() {
    val ui = LocalUi.current
    var activeTab by remember { mutableStateOf(CarTab.Now) }
    var libTab by remember { mutableStateOf(CarLibTab.Albums) }
    var openedGroup by remember { mutableStateOf<Group?>(null) }

    BoxWithConstraints(
        Modifier
            .fillMaxSize()
            .background(Brush.linearGradient(listOf(CarBgTop, CarBgBottom)))
            .windowInsetsPadding(WindowInsets.safeDrawing),
    ) {
        val wide = maxWidth >= 640.dp
        if (wide) {
            Row(
                Modifier.fillMaxSize().padding(14.dp),
                horizontalArrangement = Arrangement.spacedBy(14.dp),
            ) {
                CarLeftDock(
                    activeTab = activeTab,
                    onSelect = { tab ->
                        activeTab = tab
                        if (tab != CarTab.Library) openedGroup = null
                    },
                    onSettings = ui::openSettings,
                    onExit = ui::exitCarMode,
                )
                CarNowPlayingCard(
                    modifier = Modifier.weight(0.46f).fillMaxHeight(),
                )
                CarRightPane(
                    activeTab = activeTab,
                    libTab = libTab,
                    openedGroup = openedGroup,
                    onSelectLibTab = { libTab = it; openedGroup = null },
                    onOpenGroup = { openedGroup = it },
                    onCloseGroup = { openedGroup = null },
                    modifier = Modifier.weight(0.54f).fillMaxHeight(),
                )
            }
        } else {
            Column(
                Modifier.fillMaxSize().padding(12.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                CarPortraitHeader(
                    activeTab = activeTab,
                    onSelect = { tab ->
                        activeTab = tab
                        if (tab != CarTab.Library) openedGroup = null
                    },
                    onExit = ui::exitCarMode,
                )
                if (activeTab == CarTab.Now) {
                    CarNowPlayingCard(
                        modifier = Modifier.weight(1f).fillMaxWidth(),
                        portrait = true,
                    )
                } else {
                    CarRightPane(
                        activeTab = activeTab,
                        libTab = libTab,
                        openedGroup = openedGroup,
                        onSelectLibTab = { libTab = it; openedGroup = null },
                        onOpenGroup = { openedGroup = it },
                        onCloseGroup = { openedGroup = null },
                        modifier = Modifier.weight(1f).fillMaxWidth(),
                    )
                    CarCompactMiniBar()
                }
            }
        }
    }
}

@Composable
private fun CarLeftDock(
    activeTab: CarTab,
    onSelect: (CarTab) -> Unit,
    onSettings: () -> Unit,
    onExit: () -> Unit,
) {
    Column(
        Modifier
            .width(88.dp)
            .fillMaxHeight()
            .clip(RoundedCornerShape(18.dp))
            .background(CarCard)
            .border(1.dp, CarCardBorder, RoundedCornerShape(18.dp))
            .padding(8.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        for (tab in CarTab.entries) {
            val selected = activeTab == tab
            Press(tab.title, { onSelect(tab) }, Modifier.fillMaxWidth().height(60.dp)) { down ->
                Column(
                    Modifier
                        .fillMaxSize()
                        .clip(RoundedCornerShape(14.dp))
                        .background(if (selected) CarAccent else if (down) Color(0x28FFFFFF) else Color(0x0DFFFFFF)),
                    verticalArrangement = Arrangement.Center,
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    Glyph(tab.icon(), if (selected) CarAccentInk else CarDim, 20.dp)
                    Spacer(Modifier.height(4.dp))
                    Words(tab.title, if (selected) CarAccentInk else CarDim, 12.sp, bold = true)
                }
            }
        }
        Spacer(Modifier.weight(1f))
        Press(t("设置", "Settings"), onSettings, Modifier.fillMaxWidth().height(50.dp)) { down ->
            Box(
                Modifier
                    .fillMaxSize()
                    .clip(RoundedCornerShape(14.dp))
                    .background(if (down) Color(0x28FFFFFF) else Color(0x0DFFFFFF)),
                Alignment.Center,
            ) {
                Glyph(Icons.Tune, CarDim, 20.dp)
            }
        }
        Press(t("退出车载", "Exit Car Mode"), onExit, Modifier.fillMaxWidth().height(52.dp)) { down ->
            Column(
                Modifier
                    .fillMaxSize()
                    .clip(RoundedCornerShape(14.dp))
                    .background(if (down) Color(0x36FFFFFF) else Color(0x1CFFFFFF)),
                verticalArrangement = Arrangement.Center,
                horizontalAlignment = Alignment.CenterHorizontally,
            ) {
                Glyph(Icons.Close, CarText, 16.dp)
                Spacer(Modifier.height(2.dp))
                Words(t("退出", "Exit"), CarText, 11.sp, bold = true)
            }
        }
    }
}

@Composable
private fun CarPortraitHeader(
    activeTab: CarTab,
    onSelect: (CarTab) -> Unit,
    onExit: () -> Unit,
) {
    Row(
        Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        for (tab in CarTab.entries) {
            val selected = activeTab == tab
            Press(tab.title, { onSelect(tab) }, Modifier.weight(1f).height(52.dp)) { down ->
                Column(
                    Modifier
                        .fillMaxSize()
                        .clip(RoundedCornerShape(12.dp))
                        .background(if (selected) CarAccent else if (down) Color(0x28FFFFFF) else CarCard)
                        .border(1.dp, if (selected) Color.Transparent else CarCardBorder, RoundedCornerShape(12.dp)),
                    verticalArrangement = Arrangement.Center,
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    Glyph(tab.icon(), if (selected) CarAccentInk else CarText, 16.dp)
                    Spacer(Modifier.height(2.dp))
                    Words(tab.title, if (selected) CarAccentInk else CarText, 11.sp, bold = true)
                }
            }
        }
        Press(t("退出车载", "Exit Car Mode"), onExit, Modifier.size(46.dp, 52.dp)) { down ->
            Box(
                Modifier
                    .fillMaxSize()
                    .clip(RoundedCornerShape(12.dp))
                    .background(if (down) Color(0x28FFFFFF) else CarCard)
                    .border(1.dp, CarCardBorder, RoundedCornerShape(12.dp)),
                Alignment.Center,
            ) {
                Glyph(Icons.Close, CarText, 18.dp)
            }
        }
    }
}

@Composable
private fun CarNowPlayingCard(modifier: Modifier, portrait: Boolean = false) {
    val ui = LocalUi.current
    val track = ui.track
    val isFav = (track?.rating ?: 0) >= 4
    val codec = ui.info?.codec?.uppercase()?.takeIf { it.isNotEmpty() } ?: track?.codec?.uppercase().orEmpty()

    Column(
        modifier
            .clip(RoundedCornerShape(18.dp))
            .background(CarCard)
            .border(1.dp, CarCardBorder, RoundedCornerShape(18.dp))
            .padding(20.dp),
        verticalArrangement = Arrangement.SpaceBetween,
    ) {
        Spacer(Modifier.height(2.dp))

        if (portrait) {
            Column(
                Modifier.fillMaxWidth(),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(14.dp),
            ) {
                Cover(
                    track,
                    Covers.LARGE,
                    Modifier
                        .size(240.dp)
                        .clip(RoundedCornerShape(20.dp))
                        .border(1.dp, Color(0x24FFFFFF), RoundedCornerShape(20.dp)),
                )
                Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Words(
                        track?.displayTitle ?: "Old Player",
                        CarText,
                        24.sp,
                        bold = true,
                        lines = 2,
                        align = TextAlign.Center,
                    )
                    Words(
                        track?.let { "${it.displayArtist} · ${it.displayAlbum}" }
                            ?: t("请从曲库选择歌曲", "Select a song from Library"),
                        CarDim,
                        15.sp,
                        lines = 2,
                        align = TextAlign.Center,
                    )
                    if (codec.isNotEmpty()) {
                        Box(
                            Modifier
                                .clip(RoundedCornerShape(10.dp))
                                .background(Color(0x2845A6FF))
                                .padding(horizontal = 10.dp, vertical = 3.dp),
                        ) {
                            Words(codec, CarAccent, 12.sp, bold = true)
                        }
                    }
                }
            }
        } else {
            Row(
                Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(16.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Cover(
                    track,
                    Covers.LARGE,
                    Modifier
                        .size(124.dp)
                        .clip(RoundedCornerShape(16.dp))
                        .border(1.dp, Color(0x24FFFFFF), RoundedCornerShape(16.dp)),
                )
                Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Words(
                        track?.displayTitle ?: "Old Player",
                        CarText,
                        23.sp,
                        bold = true,
                        lines = 2,
                    )
                    Words(
                        track?.let { "${it.displayArtist} · ${it.displayAlbum}" }
                            ?: t("请从右侧曲库选择歌曲", "Select a song from the library"),
                        CarDim,
                        15.sp,
                        lines = 2,
                    )
                    if (codec.isNotEmpty()) {
                        Box(
                            Modifier
                                .clip(RoundedCornerShape(10.dp))
                                .background(Color(0x2845A6FF))
                                .padding(horizontal = 10.dp, vertical = 3.dp),
                        ) {
                            Words(codec, CarAccent, 12.sp, bold = true)
                        }
                    }
                }
            }
        }

        Column(Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            SeekSlide(Modifier.fillMaxWidth().height(34.dp), inset = 10.dp) { share, held ->
                val trackH = 10.dp.toPx()
                val cy = size.height / 2f
                val pad = 10.dp.toPx()
                val usable = (size.width - pad * 2).coerceAtLeast(1f)
                val fillW = usable * share
                drawRoundRect(
                    Color(0x24FFFFFF),
                    Offset(pad, cy - trackH / 2f),
                    Size(usable, trackH),
                    CornerRadius(trackH / 2f, trackH / 2f),
                )
                drawRoundRect(
                    CarAccent,
                    Offset(pad, cy - trackH / 2f),
                    Size(fillW, trackH),
                    CornerRadius(trackH / 2f, trackH / 2f),
                )
                val knobR = if (held) 11.dp.toPx() else 9.dp.toPx()
                drawCircle(CarText, knobR, Offset(pad + fillW, cy))
            }
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Words(ui.positionText, CarDim, 13.sp, bold = true)
                Words(track?.let { Track.formatTime(it.durationMs) } ?: "0:00", CarDim, 13.sp, bold = true)
            }
        }

        Row(
            Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Press(
                if (isFav) t("取消喜欢", "Unfavorite") else t("喜欢", "Favorite"),
                ui::toggleFavoriteCurrent,
                Modifier.size(54.dp),
            ) { down ->
                Box(
                    Modifier
                        .fillMaxSize()
                        .clip(CircleShape)
                        .background(if (down) Color(0x28FFFFFF) else Color(0x10FFFFFF)),
                    Alignment.Center,
                ) {
                    Glyph(Icons.Star, if (isFav) CarGold else CarDim, 24.dp)
                }
            }

            Row(
                horizontalArrangement = Arrangement.spacedBy(12.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Press(t("上一首", "Previous"), ui.player::previous, Modifier.size(58.dp)) { down ->
                    Box(
                        Modifier
                            .fillMaxSize()
                            .clip(CircleShape)
                            .background(if (down) Color(0x30FFFFFF) else Color(0x14FFFFFF)),
                        Alignment.Center,
                    ) {
                        Glyph(Icons.Previous, CarText, 24.dp)
                    }
                }

                Press(
                    if (ui.playing) t("暂停", "Pause") else t("播放", "Play"),
                    ui.player::toggle,
                    Modifier.size(72.dp),
                ) { down ->
                    Box(
                        Modifier
                            .fillMaxSize()
                            .clip(CircleShape)
                            .background(if (down) color(0x72BEFF) else CarAccent),
                        Alignment.Center,
                    ) {
                        Glyph(if (ui.playing) Icons.Pause else Icons.Play, CarAccentInk, 30.dp, Modifier.offset(x = if (ui.playing) 0.dp else 1.5.dp))
                    }
                }

                Press(t("下一首", "Next"), ui.player::next, Modifier.size(58.dp)) { down ->
                    Box(
                        Modifier
                            .fillMaxSize()
                            .clip(CircleShape)
                            .background(if (down) Color(0x30FFFFFF) else Color(0x14FFFFFF)),
                        Alignment.Center,
                    ) {
                        Glyph(Icons.Next, CarText, 24.dp)
                    }
                }
            }

            Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                Press(
                    t("随机播放", "Shuffle"),
                    { ui.player.setShuffle(!ui.shuffle) },
                    Modifier.size(50.dp, 34.dp),
                ) { down ->
                    Box(
                        Modifier
                            .fillMaxSize()
                            .clip(RoundedCornerShape(10.dp))
                            .background(if (ui.shuffle) Color(0x2E45A6FF) else if (down) Color(0x24FFFFFF) else Color(0x10FFFFFF)),
                        Alignment.Center,
                    ) {
                        Glyph(Icons.Shuffle, if (ui.shuffle) CarAccent else CarDim, 18.dp)
                    }
                }
                Press(
                    t("循环模式", "Repeat"),
                    ui::cycleRepeat,
                    Modifier.size(50.dp, 34.dp),
                ) { down ->
                    Box(
                        Modifier
                            .fillMaxSize()
                            .clip(RoundedCornerShape(10.dp))
                            .background(if (ui.repeat != RepeatMode.Off) Color(0x2E45A6FF) else if (down) Color(0x24FFFFFF) else Color(0x10FFFFFF)),
                        Alignment.Center,
                    ) {
                        Glyph(
                            if (ui.repeat == RepeatMode.One) Icons.RepeatOne else Icons.Repeat,
                            if (ui.repeat != RepeatMode.Off) CarAccent else CarDim,
                            18.dp,
                        )
                    }
                }
            }
        }

        Spacer(Modifier.height(2.dp))
    }
}

@Composable
private fun CarRightPane(
    activeTab: CarTab,
    libTab: CarLibTab,
    openedGroup: Group?,
    onSelectLibTab: (CarLibTab) -> Unit,
    onOpenGroup: (Group) -> Unit,
    onCloseGroup: () -> Unit,
    modifier: Modifier,
) {
    val ui = LocalUi.current

    Column(
        modifier
            .clip(RoundedCornerShape(18.dp))
            .background(CarCard)
            .border(1.dp, CarCardBorder, RoundedCornerShape(18.dp)),
    ) {
        when (activeTab) {
            CarTab.Now -> {
                Row(
                    Modifier.fillMaxWidth().underline(CarCardBorder).padding(horizontal = 16.dp, vertical = 12.dp),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Words(t("歌词", "Lyrics"), CarText, 18.sp, bold = true)
                    Press(t("随机播放全部", "Shuffle All"), { ui.shuffleAll() }, Modifier.height(40.dp)) { down ->
                        Row(
                            Modifier
                                .fillMaxHeight()
                                .clip(RoundedCornerShape(12.dp))
                                .background(if (down) Color(0x3845A6FF) else Color(0x2245A6FF))
                                .padding(horizontal = 14.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            Glyph(Icons.Shuffle, CarAccent, 16.dp)
                            Words(t("随机播放全部", "Shuffle All"), CarAccent, 14.sp, bold = true)
                        }
                    }
                }
                LyricsView(
                    active = CarText,
                    idle = Color(0x70C8D6E8),
                    size = 21.sp,
                    modifier = Modifier.weight(1f).fillMaxWidth().padding(horizontal = 8.dp),
                    adjust = false,
                )
            }

            CarTab.Queue -> {
                CarPaneHeader(t("播放队列 (${ui.queue.size})", "Queue (${ui.queue.size})"))
                if (ui.queue.isEmpty()) {
                    CarEmptyBox(t("播放队列为空", "Queue is empty"))
                } else {
                    LazyColumn(
                        Modifier.weight(1f).fillMaxWidth(),
                        contentPadding = PaddingValues(12.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        items(ui.queue, key = { it.key }) { entry ->
                            val isCurrent = entry.key == ui.current?.key
                            CarTrackRow(entry.track, isCurrent, ui.playing) { ui.player.playEntry(entry) }
                        }
                    }
                }
            }

            CarTab.Recent -> {
                val recentList by produceState(initialValue = emptyList<Track>(), key1 = ui.tracks.size, key2 = ui.current?.key) {
                    value = withContext(Dispatchers.IO) { ui.recent(60) }
                }
                CarPaneHeader(t("最近播放", "Recently played"))
                CarTrackList(recentList, ui.track?.id, ui.playing) { list, idx -> ui.play(list, idx) }
            }

            CarTab.Favorites -> {
                val favs = remember(ui.tracks) {
                    ui.tracks.filter { it.rating >= 4 }.sortedByDescending { it.rating }
                }
                CarPaneHeader(t("我喜欢的 (${favs.size})", "Favorites (${favs.size})"))
                CarTrackList(favs, ui.track?.id, ui.playing) { list, idx -> ui.play(list, idx) }
            }

            CarTab.Library -> {
                CarLibraryPane(
                    libTab = libTab,
                    openedGroup = openedGroup,
                    onSelectLibTab = onSelectLibTab,
                    onOpenGroup = onOpenGroup,
                    onCloseGroup = onCloseGroup,
                )
            }
        }
    }
}

@Composable
private fun CarPaneHeader(title: String) {
    Box(Modifier.fillMaxWidth().underline(CarCardBorder).padding(horizontal = 16.dp, vertical = 14.dp)) {
        Words(title, CarText, 18.sp, bold = true)
    }
}

@Composable
private fun ColumnScope.CarEmptyBox(text: String) {
    Box(Modifier.weight(1f).fillMaxWidth(), Alignment.Center) {
        Words(text, CarDim, 17.sp, bold = true, align = TextAlign.Center)
    }
}

@Composable
private fun ColumnScope.CarTrackList(
    tracks: List<Track>,
    currentId: Long?,
    playing: Boolean,
    onPlay: (List<Track>, Int) -> Unit,
) {
    if (tracks.isEmpty()) {
        CarEmptyBox(t("暂无歌曲", "No songs"))
        return
    }
    LazyColumn(
        Modifier.weight(1f).fillMaxWidth(),
        contentPadding = PaddingValues(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        itemsIndexed(tracks, key = { idx, tr -> "${tr.id}-${tr.cueStartMs}-$idx" }) { idx, track ->
            CarTrackRow(track, track.id == currentId, playing) {
                onPlay(tracks, idx)
            }
        }
    }
}

@Composable
private fun CarTrackRow(track: Track, isCurrent: Boolean, playing: Boolean, onClick: () -> Unit) {
    Press(track.displayTitle, onClick, Modifier.fillMaxWidth().heightIn(min = 64.dp), chosen = isCurrent) { down ->
        Row(
            Modifier
                .fillMaxWidth()
                .clip(RoundedCornerShape(14.dp))
                .background(if (isCurrent) Color(0x2645A6FF) else if (down) Color(0x1EFFFFFF) else CarSurface)
                .padding(horizontal = 12.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Cover(track, Covers.SMALL, Modifier.size(48.dp).clip(RoundedCornerShape(10.dp)))
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Words(track.displayTitle, if (isCurrent) CarAccent else CarText, 17.sp, bold = true)
                Words(track.displayArtist, CarDim, 14.sp)
            }
            if (isCurrent) {
                Glyph(if (playing) Icons.Speaker else Icons.Pause, CarAccent, 18.dp)
            }
            Words(Track.formatTime(track.durationMs), CarDim, 13.sp, bold = true)
        }
    }
}

@Composable
private fun ColumnScope.CarLibraryPane(
    libTab: CarLibTab,
    openedGroup: Group?,
    onSelectLibTab: (CarLibTab) -> Unit,
    onOpenGroup: (Group) -> Unit,
    onCloseGroup: () -> Unit,
) {
    val ui = LocalUi.current
    if (openedGroup != null) {
        Row(
            Modifier.fillMaxWidth().underline(CarCardBorder).padding(12.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Press(t("返回", "Back"), onCloseGroup, Modifier.height(44.dp)) { down ->
                Row(
                    Modifier
                        .fillMaxHeight()
                        .clip(RoundedCornerShape(12.dp))
                        .background(if (down) Color(0x2AFFFFFF) else Color(0x16FFFFFF))
                        .padding(horizontal = 14.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    Glyph(Icons.Back, CarText, 18.dp)
                    Words(t("返回", "Back"), CarText, 15.sp, bold = true)
                }
            }
            Words(openedGroup.title, CarText, 18.sp, Modifier.weight(1f), bold = true)
            if (openedGroup.tracks.isNotEmpty()) {
                Press(t("播放全部", "Play All"), { ui.play(openedGroup.tracks, 0) }, Modifier.height(44.dp)) { down ->
                    Row(
                        Modifier
                            .fillMaxHeight()
                            .clip(RoundedCornerShape(12.dp))
                            .background(if (down) color(0x72BEFF) else CarAccent)
                            .padding(horizontal = 14.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Glyph(Icons.Play, CarAccentInk, 16.dp)
                        Words(t("播放全部", "Play All"), CarAccentInk, 14.sp, bold = true)
                    }
                }
            }
        }
        CarTrackList(openedGroup.tracks, ui.track?.id, ui.playing) { list, idx -> ui.play(list, idx) }
    } else {
        Row(
            Modifier.fillMaxWidth().underline(CarCardBorder).padding(12.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            for (tab in CarLibTab.entries) {
                val selected = libTab == tab
                Press(tab.title, { onSelectLibTab(tab) }, Modifier.weight(1f).height(44.dp)) { down ->
                    Box(
                        Modifier
                            .fillMaxSize()
                            .clip(RoundedCornerShape(12.dp))
                            .background(if (selected) CarAccent else if (down) Color(0x28FFFFFF) else Color(0x10FFFFFF)),
                        Alignment.Center,
                    ) {
                        Words(tab.title, if (selected) CarAccentInk else CarText, 15.sp, bold = true)
                    }
                }
            }
        }
        val groups by produceState(initialValue = emptyList<Group>(), key1 = libTab, key2 = ui.tracks) {
            value = withContext(Dispatchers.Default) { ui.groups(libTab.section, ui.tracks) }
        }
        if (groups.isEmpty()) {
            CarEmptyBox(t("暂无内容", "Empty"))
        } else {
            LazyColumn(
                Modifier.weight(1f).fillMaxWidth(),
                contentPadding = PaddingValues(12.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                items(groups, key = { "${libTab.name}:${it.playlist ?: it.smartPlaylist ?: it.title}" }) { g ->
                    Press(g.title, { onOpenGroup(g) }, Modifier.fillMaxWidth().heightIn(min = 68.dp)) { down ->
                        Row(
                            Modifier
                                .fillMaxWidth()
                                .clip(RoundedCornerShape(14.dp))
                                .background(if (down) Color(0x20FFFFFF) else CarSurface)
                                .padding(horizontal = 12.dp, vertical = 8.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            Cover(g.cover, Covers.SMALL, Modifier.size(52.dp).clip(RoundedCornerShape(10.dp)))
                            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                Words(g.title, CarText, 17.sp, bold = true)
                                Words(g.subtitle, CarDim, 14.sp)
                            }
                            Glyph(Icons.Chevron, CarDim, 18.dp)
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun CarCompactMiniBar() {
    val ui = LocalUi.current
    val track = ui.track
    Row(
        Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(16.dp))
            .background(CarCard)
            .border(1.dp, CarCardBorder, RoundedCornerShape(16.dp))
            .padding(horizontal = 12.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Cover(track, Covers.SMALL, Modifier.size(46.dp).clip(RoundedCornerShape(8.dp)))
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Words(track?.displayTitle ?: "Old Player", CarText, 15.sp, bold = true)
            Words(track?.displayArtist.orEmpty(), CarDim, 13.sp)
        }
        Press(t("上一首", "Previous"), ui.player::previous, Modifier.size(44.dp)) {
            Glyph(Icons.Previous, CarText, 22.dp)
        }
        Press(if (ui.playing) t("暂停", "Pause") else t("播放", "Play"), ui.player::toggle, Modifier.size(48.dp)) {
            Box(Modifier.fillMaxSize().clip(CircleShape).background(CarAccent), Alignment.Center) {
                Glyph(if (ui.playing) Icons.Pause else Icons.Play, CarAccentInk, 22.dp, Modifier.offset(x = if (ui.playing) 0.dp else 1.dp))
            }
        }
        Press(t("下一首", "Next"), ui.player::next, Modifier.size(44.dp)) {
            Glyph(Icons.Next, CarText, 22.dp)
        }
    }
}
