package com.oldplayer.app.skins

import android.content.Intent
import android.content.IntentFilter
import android.os.BatteryManager
import androidx.activity.compose.BackHandler
import androidx.compose.animation.*
import androidx.compose.animation.core.*
import androidx.compose.foundation.*
import androidx.compose.foundation.gestures.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.*
import androidx.compose.ui.*
import androidx.compose.ui.draw.*
import androidx.compose.ui.geometry.*
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.*
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.*
import androidx.compose.ui.text.*
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.*
import com.oldplayer.app.ui.*
import com.oldplayer.app.viz.VizView
import com.oldplayer.core.RepeatMode
import com.oldplayer.core.library.Track
import com.oldplayer.core.t
import kotlinx.coroutines.*
import kotlin.math.max
import kotlin.math.roundToInt

private enum class Layer { Menu, Now, Flow, Words, Viz }
private class Entry(val text: String, val leads: Boolean = false, val cover: Track? = null, val value: (() -> String)? = null, val go: () -> Unit)
private class Screen(val title: () -> String, val wide: Boolean, val entries: List<Entry>) { var index by mutableIntStateOf(0) }

/** What the little computer inside the device knows. */
private class Pod(val ui: Ui, val scope: CoroutineScope) {
    val screens = mutableStateListOf<Screen>()
    var layer by mutableStateOf(Layer.Menu)
    var deeper by mutableStateOf(true)
    var scrubbing by mutableStateOf(false)
    var volumeShown by mutableStateOf(false)
    var clicks by mutableStateOf(ui.settings.wheelClicks)
    var flowSongIndex by mutableIntStateOf(0)
    val flow = FlowState()
    private var hiding: Job? = null
    private var seeking: Job? = null

    init { screens.add(main()); if (ui.playing) layer = Layer.Now }

    fun show(to: Layer, forward: Boolean = true) {
        deeper = forward
        scrubbing = false
        if (to == Layer.Flow) {
            val idx = ui.track?.let { now -> ui.albums.indexOfFirst { a -> a.tracks.any { it.id == now.id } } } ?: -1
            scope.launch {
                if (idx >= 0) flow.jump(idx) else flow.snapClosed()
            }
        }
        layer = to
    }
    fun push(s: Screen) { screens.add(s); show(Layer.Menu) }
    private fun screen(title: () -> String, wide: Boolean, entries: List<Entry>) = push(Screen(title, wide, entries))

    private fun main() = Screen({ "Old Player" }, false, listOf(
        Entry("Cover Flow", true) { show(Layer.Flow) },
        Entry(t("音乐", "Music"), true) { music() },
        Entry(t("随机播放歌曲", "Shuffle Songs")) { ui.shuffleAll(); show(Layer.Now) },
        Entry(t("效果", "Effects"), true) { screen({ t("效果", "Effects") }, true, listOf(
            Entry(if (ui.vizLowRes) t("画质：低清（切换高清）", "Quality: Low-res (switch to HD)") else t("画质：高清（切换低清）", "Quality: HD (switch to Low-res)")) { ui.setVizLowRes(!ui.vizLowRes); show(Layer.Viz) },
        ) + ui.effects.map { p -> Entry(p.fullName) { ui.show(p); show(Layer.Viz) } }) },
        Entry(t("歌词", "Lyrics"), true) { show(Layer.Words) },
        Entry(t("设置", "Settings"), true) { settings() },
        Entry(t("正在播放", "Now Playing"), true) { show(Layer.Now) }))

    private fun music() = screen({ t("音乐", "Music") }, false,
        listOf(Section.Playlists, Section.Artists, Section.Albums, Section.Genres).map { s -> Entry(s.title, true) { later { val all = ui.groups(s, ui.tracks); { groups(s, all) } } } } +
            Entry(t("歌曲", "Songs"), true) { later { val all = ui.allSongs(); { songs(t("歌曲", "Songs"), all) } } } +
            Entry(t("最近播放", "Recently Played"), true) { later { val all = ui.recent(100); { songs(t("最近播放", "Recently Played"), all) } } } +
            Entry(t("最近添加", "Recently Added"), true) { later { val all = ui.tracks.sortedByDescending { it.addedAt }; { songs(t("最近添加", "Recently Added"), all) } } } +
            Entry(t("我喜欢的", "Favorites"), true) { later { val all = ui.tracks.filter { it.rating >= 4 }.sortedByDescending { it.rating }; { songs(t("我喜欢的", "Favorites"), all) } } } +
            Entry(t("更多视图", "More Views"), true) { screen({ t("更多视图", "More Views") }, false, Section.further.map { s -> Entry(s.title, true) { if (s == Section.Folders) folders(null) else later { val all = ui.groups(s, ui.tracks); { groups(s, all) } } } }) })

    private fun folders(open: Group?): Unit = later {
        val all = ui.shelf.folders(open, ui.tracks)
        if (all == null) ({ songs(open!!.title, open.tracks) }) else ({ screen({ open?.title ?: Section.Folders.title }, true, all.map { g -> Entry(g.title, true, g.cover) { if (g.folder == null) songs(open?.title ?: g.title, g.tracks) else folders(g) } }) })
    }

    /** Sorting thousands of names must not hold up the wheel. */
    private fun later(work: () -> () -> Unit) { scope.launch { withContext(Dispatchers.Default) { work() }() } }

    private fun groups(s: Section, all: List<Group>) = screen({ s.title }, s != Section.Albums, all.map { g -> Entry(g.title, true, g.cover) { open(s, g) } })
    private fun open(s: Section, g: Group) {
        val albums = if (s != Section.Playlists && s != Section.Albums) ui.groups(Section.Albums, g.tracks) else emptyList()
        if (albums.size < 2) songs(g.title, g.tracks)
        else screen({ g.title }, false, listOf(Entry(t("全部歌曲", "All Songs"), true, g.cover) { songs(g.title, g.tracks) }) + albums.map { a -> Entry(a.title, true, a.cover) { songs(a.title, a.tracks) } })
    }
    fun songs(title: String, all: List<Track>) = screen({ title }, true, all.mapIndexed { i, s -> Entry(s.displayTitle, cover = s) { ui.play(all, i); show(Layer.Now) } })

    private fun settings() = screen({ t("设置", "Settings") }, true, listOf(
        Entry(t("随机播放", "Shuffle"), value = { if (ui.shuffle) t("开", "On") else t("关", "Off") }) { ui.player.setShuffle(!ui.shuffle) },
        Entry(t("重复", "Repeat"), value = { when (ui.repeat) { RepeatMode.All -> t("全部", "All"); RepeatMode.One -> t("一首", "One"); else -> t("关", "Off") } }) { ui.cycleRepeat() },
        Entry(t("滴答声", "Clicker"), value = { if (clicks) t("开", "On") else t("关", "Off") }) { clicks = !clicks; ui.settings.wheelClicks = clicks },
        Entry(t("歌词读音", "Pronunciation"), value = { if (ui.showReading) t("开", "On") else t("关", "Off") }) { ui.setLines(reading = !ui.showReading) },
        Entry(t("歌词翻译", "Translation"), value = { if (ui.showTranslation) t("开", "On") else t("关", "Off") }) { ui.setLines(translation = !ui.showTranslation) },
        Entry(t("唱歌", "Sing"), value = { if (ui.singEnabled) t("开", "On") else t("关", "Off") }) { ui.setSing(!ui.singEnabled) },
        Entry(t("人声音量", "Vocals"), value = { "${(ui.vocalLevel * 100).roundToInt()}%" }) { ui.setSing(ui.singEnabled, if (ui.vocalLevel > 0.95f) 0f else ((ui.vocalLevel * 5).roundToInt() + 1) / 5f) },
        Entry("Selfie Sing") { ui.openSelfieSing() },
        Entry(t("播放速度", "Playback speed"), value = { "${ui.settings.engine.playbackSpeed}x" }) { ui.speedMenu() },
        Entry(t("音高", "Pitch"), value = { Ui.pitchText(ui.settings.engine.pitchSemitones) }) { ui.pitchMenu() },
        Entry(t("片段循环", "Repeat A-B"), true) { ui.loopMenu() },
        Entry(t("书签", "Bookmarks"), true) { ui.windows.add(Window.Bookmarks) },
        Entry(t("睡眠定时器", "Sleep timer"), value = { ui.sleepText }) { ui.sleepMenu() },
        Entry(t("播放队列", "Queues"), true) { ui.shelf.queues() },
        Entry(t("歌曲信息", "Song Info"), true) { ui.track?.let { ui.windows.add(Window.Info(it)) } },
        Entry(t("画中画迷你模式", "Picture-in-picture")) { ui.wish(Wish.EnterPip) },
        Entry(t("皮肤", "Skin"), true) { screen({ t("皮肤", "Skin") }, true, Skin.entries.map { s -> Entry(s.title) { ui.wear(s) } }) },
        Entry(t("重新扫描音乐", "Scan for Music")) { ui.music.rescan(true) },
        Entry(t("声音与更多…", "Sound and More…")) { ui.openSettings() }))

    // ---- wheel ---------------------------------------------------------------------------------

    fun turned(steps: Int) {
        when {
            layer == Layer.Menu -> screens.last().let {
                it.index = (it.index + steps).coerceIn(0, max(0, it.entries.size - 1))
                it.entries.getOrNull(it.index)?.let { e -> if (!e.leads && e.cover != null) ui.player.setCursor(e.cover) } // a song
            }
            layer == Layer.Flow -> {
                if (flow.flipped) {
                    val tracks = ui.albums.getOrNull(flow.index)?.tracks.orEmpty()
                    if (tracks.isNotEmpty()) flowSongIndex = (flowSongIndex + steps).coerceIn(0, tracks.size - 1)
                } else scope.launch { flow.go(flow.index + steps) }
            }
            layer == Layer.Now && scrubbing -> {
                // Show the place at once, but let the wheel come to rest before the song jumps there.
                val to = (ui.progress + steps * 0.01f).coerceIn(0f, 1f)
                ui.preview(to)
                seeking?.cancel()
                seeking = scope.launch { delay(180); ui.seekTo(to) }
            }
            else -> {
                ui.setLoudness(ui.volume + steps * 0.02f)
                volumeShown = true
                hiding?.cancel()
                hiding = scope.launch { delay(1600); volumeShown = false }
            }
        }
    }

    fun held(k: WheelKey) {
        if (k == WheelKey.Menu) { while (screens.size > 1) screens.removeAt(screens.size - 1); show(Layer.Menu, false) }
        else if (k == WheelKey.PlayPause) ui.player.stop()
    }

    val atTop get() = layer == Layer.Menu && screens.size == 1
    fun pressed(k: WheelKey) {
        when (k) {
            WheelKey.PlayPause -> ui.player.toggle()
            WheelKey.Next -> if (layer == Layer.Viz) ui.nextViz(1) else ui.player.next()
            WheelKey.Previous -> if (layer == Layer.Viz) ui.nextViz(-1) else ui.player.previous()
            WheelKey.Menu -> {
                if (layer == Layer.Flow && flow.flipped) { scope.launch { flow.flipClose() }; return }
                if (!atTop) { if (layer == Layer.Menu) screens.removeAt(screens.size - 1); show(Layer.Menu, false) }
            }
            // Like the original: each press shows the next side of what is playing.
            WheelKey.Centre -> when (layer) {
                Layer.Menu -> screens.last().let { it.entries.getOrNull(it.index)?.go() }
                Layer.Flow -> {
                    val album = ui.albums.getOrNull(flow.index) ?: return
                    if (flow.flipped) {
                        val tracks = album.tracks
                        if (tracks.isNotEmpty()) {
                            ui.play(tracks, flowSongIndex.coerceIn(0, tracks.size - 1))
                            scope.launch { flow.snapClosed() }
                            show(Layer.Now)
                        }
                    } else {
                        flowSongIndex = 0
                        scope.launch { flow.flipOpen() }
                    }
                }
                Layer.Now -> if (!scrubbing && ui.track != null) scrubbing = true else { scrubbing = false; layer = Layer.Words }
                Layer.Words -> layer = Layer.Viz
                Layer.Viz -> layer = Layer.Now
            }
        }
    }
}

/** The whole phone becomes a pocket player, run by its wheel. */
@Composable
fun IpodSkin() {
    val ui = LocalUi.current
    val pod = remember { Pod(ui, ui.forever) }
    BackHandler(!pod.atTop) { pod.pressed(WheelKey.Menu) }
    BoxWithConstraints(Modifier.fillMaxSize().drawBehind {
        drawRect(Brush.linearGradient(0f to color(0xE9ECEF), 0.3f to color(0xC9CED4), 0.55f to color(0xD8DCE1), 1f to color(0xA9B0B8)))
    }.safeDrawingPadding()) {
        val upright = maxHeight > maxWidth
        val wheel: @Composable (Modifier) -> Unit = { ClickWheel(pod.clicks, it, pod::turned, pod::held, pod::pressed) }
        if (upright) {
            val glass = minOf((maxWidth - 24.dp) * 0.80f, maxHeight * 0.46f)
            Column(Modifier.fillMaxSize().padding(12.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                Display(pod, Modifier.fillMaxWidth().widthIn(max = 520.dp).height(glass))
                Box(Modifier.weight(1f).fillMaxWidth(), Alignment.Center) { wheel(Modifier.fillMaxSize(0.92f).aspectRatio(1f).sizeIn(maxWidth = 420.dp, maxHeight = 420.dp)) }
            }
        } else Row(Modifier.fillMaxSize().padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
            Display(pod, Modifier.weight(1f).fillMaxHeight())
            Box(Modifier.weight(0.9f).fillMaxHeight(), Alignment.Center) { wheel(Modifier.fillMaxSize(0.94f).aspectRatio(1f)) }
        }
        Toast(Modifier.align(Alignment.Center))
    }
}

@Composable
private fun Display(pod: Pod, modifier: Modifier) = Box(modifier.clip(RoundedCornerShape(10.dp)).background(color(0x0B0C0E)).border(1.dp, 38.dark, RoundedCornerShape(10.dp)).padding(7.dp)) {
    BoxWithConstraints(Modifier.fillMaxSize().clipToBounds().background(Color.White)) {
        // Laid out as the 284-unit wide screen of the desktop version, then enlarged to fit.
        val real = LocalDensity.current
        val scale = minOf(maxWidth.value / 284f, maxHeight.value / 200f).coerceIn(1f, 1.9f)
        CompositionLocalProvider(LocalDensity provides Density(real.density * scale, 1f)) {
            Column(Modifier.fillMaxSize()) {
                if (pod.layer != Layer.Flow && pod.layer != Layer.Viz) StatusStrip(pod)
                AnimatedContent(pod.layer to pod.screens.last(), Modifier.weight(1f).fillMaxWidth(), {
                    val way = if (pod.deeper) 1 else -1
                    if (initialState.first != Layer.Menu && targetState.first != Layer.Menu) EnterTransition.None togetherWith ExitTransition.None
                    else slideInHorizontally(tween(220)) { it * way } togetherWith slideOutHorizontally(tween(220)) { -it * way }
                }, label = "screen") { (layer, screen) ->
                    when (layer) {
                        Layer.Menu -> MenuLayer(pod, screen)
                        Layer.Now -> NowLayer(pod)
                        Layer.Flow -> FlowLayer(pod)
                        Layer.Words -> LyricsView(Color.White, 18.sp, Modifier.fillMaxSize().background(Color.Black), tools = false)
                        Layer.Viz -> VizView(Modifier.fillMaxSize()) { pod.pressed(WheelKey.Centre) }
                    }
                }
            }
        }
        // Shine across the glass.
        Canvas(Modifier.fillMaxSize()) {
            drawPath(Path().apply { lineTo(size.width, 0f); lineTo(size.width * 0.53f, size.height); lineTo(0f, size.height); close() }, Brush.linearGradient(listOf(12.light, 2.light), Offset.Zero, Offset(size.width * 0.6f, size.height * 0.6f)))
        }
    }
}

@Composable
private fun StatusStrip(pod: Pod) {
    val ui = pod.ui
    Box(Modifier.fillMaxWidth().height(21.dp).fill(glass(0.0 to 0xFBFCFD, 0.5 to 0xDDE1E6, 0.51 to 0xC9CFD6, 1.0 to 0xD6DBE1)).underline(color(0x7E8791)).padding(horizontal = 7.dp)) {
        if (ui.track != null) Glyph(if (ui.playing) Icons.Play else Icons.Pause, color(0x2B78D2), 12.dp, Modifier.align(Alignment.CenterStart))
        Words(when (pod.layer) { Layer.Menu -> pod.screens.last().title(); Layer.Now -> t("正在播放", "Now Playing"); else -> ui.track?.displayTitle ?: t("歌词", "Lyrics") }, color(0x1C1F24), 12.5.sp,
            Modifier.align(Alignment.Center).padding(horizontal = 26.dp), bold = true, align = TextAlign.Center)
        val context = LocalContext.current
        val charge by produceState(1f) {
            while (true) {
                val b = context.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))
                if (b != null) value = b.getIntExtra(BatteryManager.EXTRA_LEVEL, 100) / b.getIntExtra(BatteryManager.EXTRA_SCALE, 100).toFloat()
                delay(30_000)
            }
        }
        Canvas(Modifier.align(Alignment.CenterEnd).size(23.dp, 10.dp)) {
            val ink = color(0x4A5058)
            val w = 20.dp.toPx()
            drawRect(ink, Offset(w, size.height * 0.3f), Size(2.dp.toPx(), size.height * 0.4f))
            drawRoundRect(ink, size = Size(w, size.height), cornerRadius = CornerRadius(1.5f.dp.toPx()), style = Stroke(1.dp.toPx()))
            drawRect(if (charge < 0.15f) glass(0xF08A7A, 0xC8321E) else glass(0xB6EE8A, 0x4FB51E), Offset(1.5f.dp.toPx(), 1.5f.dp.toPx()), Size((w - 3.dp.toPx()) * charge.coerceAtLeast(0.08f), size.height - 3.dp.toPx()))
        }
    }
}

@Composable
private fun MenuLayer(pod: Pod, screen: Screen) = Row(Modifier.fillMaxSize().background(Color.White)) {
    PodList(pod, screen, Modifier.weight(1f).fillMaxHeight().drawWithContent { drawContent(); if (!screen.wide) drawRect(Brush.horizontalGradient(listOf(Color.Transparent, 22.dark), size.width - 5.dp.toPx(), size.width), Offset(size.width - 5.dp.toPx(), 0f)) })
    if (!screen.wide) {
        // The picture beside the menu wanders slowly.
        val wander = rememberInfiniteTransition("drift")
        val zoom by wander.animateFloat(1.05f, 1.4f, infiniteRepeatable(tween(17_000, easing = FastOutSlowInEasing), androidx.compose.animation.core.RepeatMode.Reverse), "zoom")
        val move by wander.animateFloat(-22f, 22f, infiniteRepeatable(tween(13_000, easing = FastOutSlowInEasing), androidx.compose.animation.core.RepeatMode.Reverse), "move")
        BoxWithConstraints(Modifier.weight(1f).fillMaxHeight().clipToBounds().background(color(0x101216)), Alignment.Center) {
            Cover(screen.entries.getOrNull(screen.index)?.cover ?: pod.ui.track ?: pod.ui.tracks.firstOrNull(), Covers.MIDDLE,
                Modifier.requiredSize(maxOf(maxWidth, maxHeight)).graphicsLayer { scaleX = zoom; scaleY = zoom; translationX = move.dp.toPx() })
        }
    }
}

private val bar = glass(0.0 to 0x74BEF6, 0.5 to 0x2F86E0, 0.51 to 0x1C6CCC, 1.0 to 0x2E88E4)

/** Rows of text with a glossy blue bar. Only what fits is drawn, so thousands of songs cost nothing. A finger on the glass works too. */
@Composable
private fun PodList(pod: Pod, screen: Screen, modifier: Modifier) {
    val measurer = rememberTextMeasurer(64)
    var top by remember(screen) { mutableIntStateOf(0) }
    BoxWithConstraints(modifier.clipToBounds()) {
        val rows = max(1, (maxHeight.value / 21.6f).toInt())
        val height = maxHeight / rows
        val count = screen.entries.size
        top = top.coerceIn(max(0, screen.index - rows + 1), screen.index).coerceIn(0, max(0, count - rows))
        if (count == 0) { Words(t("没有内容", "Nothing here"), Color.Gray, 13.sp, Modifier.align(Alignment.Center)); return@BoxWithConstraints }
        val scrolls = count > rows
        Canvas(Modifier.fillMaxSize().semantics {
            contentDescription = screen.entries[screen.index].let { e -> e.text + (e.value?.invoke()?.let { ", $it" } ?: "") }
            liveRegion = LiveRegionMode.Polite
            onClick { pod.pressed(WheelKey.Centre); true }
        }.pointerInput(screen, rows) {
            val row = size.height / rows.toFloat()
            coroutineScope {
                launch { detectTapGestures { p -> (top + (p.y / row).toInt()).let { if (it < count) { screen.index = it; pod.pressed(WheelKey.Centre) } } } }
                launch { var rest = 0f; detectVerticalDragGestures({ rest = 0f }) { c, d -> c.consume(); rest -= d; val n = (rest / row).toInt(); if (n != 0) { rest -= n * row; pod.turned(n) } } }
            }
        }) {
            val h = height.toPx()
            val right = size.width - if (scrolls) 9.dp.toPx() else 0f
            for (i in top until minOf(count, top + rows)) translate(0f, (i - top) * h) {
                val e = screen.entries[i]
                val on = i == screen.index
                if (on) clipRect(0f, 0f, right, h) { drawRect(Brush.verticalGradient(0f to color(0x74BEF6), 0.5f to color(0x2F86E0), 0.51f to color(0x1C6CCC), 1f to color(0x2E88E4), endY = h)) }
                val ink = if (on) Color.White else Color.Black
                fun text(s: String, room: Float) = measurer.measure(s, TextStyle(ink, 13.sp, FontWeight.SemiBold), TextOverflow.Ellipsis, maxLines = 1, constraints = Constraints(maxWidth = max(10, room.toInt())))
                var end = right - 8.dp.toPx()
                val value = e.value?.invoke()
                if (value != null) { val v = text(value, 120.dp.toPx()); end -= v.size.width; drawText(v, topLeft = Offset(end, (h - v.size.height) / 2)); end -= 6.dp.toPx() }
                else if (e.leads) { end -= 9.dp.toPx(); glyph(Icons.Chevron, SolidColor(if (on) Color.White else Color.Gray), 12.dp.toPx(), Offset(end - 1.dp.toPx(), h / 2 - 6.dp.toPx())); end -= 4.dp.toPx() }
                val words = text(e.text, end - 8.dp.toPx())
                drawText(words, topLeft = Offset(8.dp.toPx(), (h - words.size.height) / 2))
            }
            if (scrolls) {
                drawRect(color(0xE4E8EC), Offset(right, 0f), Size(9.dp.toPx(), size.height))
                val length = max(14.dp.toPx(), size.height * rows / count)
                drawRoundRect(Brush.horizontalGradient(listOf(color(0x8CC4F4), color(0x2B7AD6)), right, size.width), Offset(right + 1.5f.dp.toPx(), (size.height - length) * top / max(1, count - rows) + 1), Size(6.dp.toPx(), length - 2), CornerRadius(3.dp.toPx()))
            }
        }
    }
}

@Composable
private fun NowLayer(pod: Pod) {
    val ui = pod.ui
    Column(Modifier.fillMaxSize().background(Color.White).padding(12.dp, 10.dp, 12.dp, 8.dp)) {
        Row(Modifier.weight(1f)) {
            ReflectedCover(ui.track, Modifier.fillMaxHeight().aspectRatio(1 / 1.22f, true).widthIn(max = 125.dp).graphicsLayer { rotationY = 9f; cameraDistance = 9f }, size = Covers.MIDDLE)
            Column(Modifier.weight(1f).padding(start = 12.dp, top = 6.dp)) {
                Words(ui.track?.displayTitle ?: t("没有在播放", "Nothing playing"), Color.Black, 13.5.sp, bold = true, lines = 2)
                Words(ui.track?.displayArtist ?: "", color(0x303338), 12.sp, Modifier.padding(top = 5.dp))
                Words(ui.track?.displayAlbum ?: "", color(0x5A6068), 12.sp, Modifier.padding(top = 3.dp))
                if (ui.queue.isNotEmpty()) { val n = ui.queue.indexOf(ui.current) + 1; Words(t("第 $n 首，共 ${ui.queue.size} 首", "$n of ${ui.queue.size}"), color(0x8A9098), 11.sp, Modifier.padding(top = 8.dp)) }
            }
        }
        val share = if (pod.volumeShown) ui.volume else ui.progress
        Canvas(Modifier.fillMaxWidth().height(14.dp)) {
            drawRoundRect(glass(0xC4CAD1, 0xF4F6F8), cornerRadius = CornerRadius(2.dp.toPx()))
            drawRoundRect(color(0x7E8791), cornerRadius = CornerRadius(2.dp.toPx()), style = Stroke(1.dp.toPx()))
            if (pod.scrubbing && !pod.volumeShown) {
                val r = size.height / 2
                val x = r + (size.width - 2 * r) * share
                val diamond = Path().apply { moveTo(x - r, r); lineTo(x, 0f); lineTo(x + r, r); lineTo(x, 2 * r); close() }
                drawPath(diamond, color(0x2B6FC0))
                drawPath(diamond, Color.White, style = Stroke(1.dp.toPx()))
            } else drawRect(glass(0.0 to 0x8FCBF8, 0.5 to 0x3C92E6, 0.51 to 0x2478D2, 1.0 to 0x4FA6EE), Offset(1.dp.toPx(), 1.dp.toPx()), Size((size.width - 2.dp.toPx()) * share, size.height - 2.dp.toPx()))
        }
        Row(Modifier.fillMaxWidth().padding(top = 3.dp)) {
            Words(if (pod.volumeShown) t("音量", "Volume") else ui.positionText, color(0x303338), 11.5.sp, Modifier.weight(1f), bold = true)
            Words(if (pod.volumeShown) "${Math.round(ui.volume * 100)}%" else ui.remainingText, color(0x303338), 11.5.sp, bold = true)
        }
    }
}

@Composable
private fun FlowLayer(pod: Pod) = Column(Modifier.fillMaxSize().background(Color.Black)) {
    CoverFlow(
        items = pod.ui.albums,
        state = pod.flow,
        modifier = Modifier.weight(1f).fillMaxWidth(),
        flipAspect = 1.45f,
        backContent = { album, _ ->
            Column(Modifier.fillMaxSize().background(Color.White).border(1.dp, color(0x68707A))) {
                Column(Modifier.fillMaxWidth().fill(glass(0.0 to 0xFFFFFF, 1.0 to 0xD9DFE7)).underline(color(0xA6B0BC)).padding(6.dp, 3.dp)) {
                    Words(album.title, color(0x14181E), 11.5.sp, bold = true)
                    Words(album.subtitle, color(0x58606A), 10.sp)
                }
                val listState = androidx.compose.foundation.lazy.rememberLazyListState()
                LaunchedEffect(pod.flowSongIndex) {
                    if (album.tracks.isNotEmpty()) listState.scrollToItem(pod.flowSongIndex.coerceIn(0, album.tracks.size - 1))
                }
                androidx.compose.foundation.lazy.LazyColumn(Modifier.weight(1f).fillMaxWidth(), listState) {
                    items(album.tracks.size) { i ->
                        val t = album.tracks[i]
                        val on = i == pod.flowSongIndex
                        Row(
                            Modifier.fillMaxWidth().height(21.dp)
                                .then(if (on) Modifier.fill(bar) else Modifier.background(Color.White))
                                .clickable {
                                    pod.flowSongIndex = i
                                    pod.ui.play(album.tracks, i)
                                    pod.scope.launch { pod.flow.snapClosed() }
                                    pod.show(Layer.Now)
                                }
                                .padding(horizontal = 6.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Words(t.displayTitle, if (on) Color.White else Color.Black, 11.sp, Modifier.weight(1f), bold = true)
                            Words(t.durationText, if (on) Color.White else color(0x58606A), 10.sp, Modifier.padding(start = 6.dp))
                        }
                    }
                }
            }
        },
    ) { pod.pressed(WheelKey.Centre) }
    val a = pod.ui.albums.getOrNull(pod.flow.index)
    Column(Modifier.fillMaxWidth().graphicsLayer { alpha = (1f - pod.flow.flipProgress * 2.2f).coerceIn(0f, 1f) }) {
        Words(a?.title ?: "", Color.White, 12.5.sp, Modifier.fillMaxWidth().padding(horizontal = 10.dp), bold = true, align = TextAlign.Center)
        Words(a?.subtitle ?: "", color(0xB0B6BE), 11.5.sp, Modifier.fillMaxWidth().padding(10.dp, 0.dp, 10.dp, 6.dp), align = TextAlign.Center)
    }
}
