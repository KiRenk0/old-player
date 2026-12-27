package com.oldplayer.app.skins

import androidx.activity.compose.BackHandler
import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.tween
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.grid.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.*
import androidx.compose.ui.draw.*
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.*
import com.oldplayer.app.ui.*
import com.oldplayer.app.ui.Window
import com.oldplayer.core.RepeatMode
import com.oldplayer.core.library.Track
import com.oldplayer.core.plugins.SkinTheme
import com.oldplayer.core.t
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/**
 * What a skin brings to the car. The arrangement is the same for all, so that nobody has to search while driving: the cover fills the
 * room as soft light, nothing stands in a box, and the skin gives the colours, the letters, the slider and the play button.
 */
private class CarLook(
    /** Lies over the blurred cover. */
    val wash: Brush,
    val ink: Color,
    val accent: Color,
    val fill: Brush,
    val play: Brush,
    val playInk: Color,
    val pale: Boolean = false,
    /** Winamp's screen is black, whatever is playing. */
    val cover: Boolean = true,
    val corner: Dp = 12.dp,
    val mono: Boolean = false,
    /** Thin, large letters and a hairline slider. */
    val light: Boolean = false,
    val mirror: Boolean = false,
    val ring: Color? = null,
) {
    val dim = ink.copy(alpha = if (pale) 0.68f else 0.66f)
    val faint = ink.copy(alpha = 0.14f)
    val square = corner < 4.dp && !mirror
}

private fun hex(s: String, otherwise: Color) = try { Color(android.graphics.Color.parseColor(s)) } catch (_: IllegalArgumentException) { otherwise }

private fun carLook(skin: Skin, theme: SkinTheme?): CarLook {
    if (theme != null) {
        val accent = hex(theme.accent, Color.White)
        val frame = hex(theme.frame, Color.Black)
        val deep = lerp(frame, Color.Black, 0.45f)
        return CarLook(Brush.verticalGradient(listOf(deep.copy(alpha = 0.55f), deep.copy(alpha = 0.88f))), Color.White, accent, SolidColor(accent), SolidColor(accent),
            if (accent.luminance() > 0.4f) Color.Black else Color.White, corner = if (skin == Skin.Winamp || skin == Skin.Zune) 2.dp else 12.dp)
    }
    return when (skin) {
        Skin.Wmp9 -> CarLook(glass(0.0 to 0xD9E3EAF5, 0.55 to 0xE0C3CFE1, 1.0 to 0xF0A3B2CA), color(0x13264A), color(0x1F4FA8), WmpLook.Nine.fill, WmpLook.Nine.body, Color.White, pale = true, ring = color(0xF4F8FE))
        Skin.Wmp10 -> CarLook(glass(0.0 to 0x7A3E64AC, 0.5 to 0xA8274687, 1.0 to 0xE0132650), Color.White, color(0xB9F26A), WmpLook.Ten.fill, WmpLook.Ten.body, Color.White, ring = color(0xC9DAF6))
        Skin.Wmp11 -> CarLook(glass(0.0 to 0x5C0B1116, 0.5 to 0x8C070A0D, 1.0 to 0xE0040506), color(0xF2F7FA), color(0x6FDDF5), WmpLook.Eleven.fill, WmpLook.Eleven.body, Color.White, ring = color(0x8CA2AF))
        Skin.Wmp12 -> CarLook(glass(0.0 to 0xCFF4F9FE, 0.5 to 0xD9E2EEF9, 1.0 to 0xECC9DDF0), color(0x12304C), color(0x1C69BE), WmpLook.Twelve.fill, WmpLook.Twelve.body, Color.White, pale = true, ring = Color.White)
        Skin.Winamp -> CarLook(glass(0.0 to 0x1B1F24, 0.5 to 0x0A0D0B, 1.0 to 0x050705), color(0x39FF6A), color(0x39FF6A), SolidColor(color(0x39FF6A)), glass(0x39FF6A, 0x1FB84A), color(0x04140A), cover = false, corner = 2.dp, mono = true)
        Skin.Zune -> CarLook(Brush.linearGradient(listOf(Color(0x8C09090B), Color(0xE609090B))), Color.White, color(0xFF4F8B), Brush.horizontalGradient(listOf(color(0xE52E71), color(0xFF7A4A))), SolidColor(color(0xE52E71)), Color.White, corner = 0.dp, light = true)
        Skin.Iphone -> CarLook(glass(0.0 to 0x52000000, 0.5 to 0x85000000, 1.0 to 0xE6000000), Color.White, color(0x5FB2FF), glass(0.0 to 0xA9D8FF, 0.5 to 0x3E96F0, 1.0 to 0x1767CE), glass(0.0 to 0xFFFFFF, 0.5 to 0xE4E8EE, 0.51 to 0xCDD3DB, 1.0 to 0xE6EAEF), color(0x15181C), corner = 6.dp, mirror = true)
        Skin.Ipod -> CarLook(glass(0.0 to 0xE6FFFFFF, 0.5 to 0xEBF1F4F8, 1.0 to 0xF5D3DAE3), color(0x14181E), color(0x1764CB), glass(0.0 to 0x8AD0FF, 0.5 to 0x2C89F0, 1.0 to 0x1562C4), glass(0.0 to 0xFFFFFF, 1.0 to 0xDDE3EB), color(0x2A313B), pale = true, corner = 2.dp, mirror = true, ring = color(0xB4BDC9))
    }
}

private enum class CarPage(val zh: String, val en: String) { Playing("正在播放", "Now playing"), Library("曲库", "Library"), Queue("待播", "Up next"); val title get() = t(zh, en) }
private enum class CarShelf(val zh: String, val en: String) { Recent("最近", "Recent"), Favourites("喜欢", "Favourites"), Albums("专辑", "Albums"), Artists("艺术家", "Artists"), Playlists("播放列表", "Playlists"); val title get() = t(zh, en) }

/** Letters and buttons grow with the screen: a dashboard is read from further away than a phone. */
private class CarFit(val look: CarLook, val k: Float) {
    fun dp(v: Int) = (v * k).dp
    fun sp(v: Int) = (v * k).sp
}
private val LocalFit = staticCompositionLocalOf<CarFit> { error("no car screen") }

@Composable
private fun CarWords(text: String, color: Color, size: Int, modifier: Modifier = Modifier, bold: Boolean = false, lines: Int = 1, align: TextAlign = TextAlign.Start) {
    val fit = LocalFit.current
    val weight = if (fit.look.light) FontWeight.Light else if (bold) FontWeight.Bold else FontWeight.Medium
    BasicText(text, modifier, TextStyle(color, fit.sp(size), weight, fontFamily = if (fit.look.mono) FontFamily.Monospace else null, textAlign = align), overflow = TextOverflow.Ellipsis, maxLines = lines)
}

@Composable
private fun clock(): String {
    fun now() = SimpleDateFormat("H:mm", Locale.getDefault()).format(Date())
    var text by remember { mutableStateOf(now()) }
    LaunchedEffect(Unit) { while (true) { delay(60_000 - System.currentTimeMillis() % 60_000); text = now() } }
    return text
}

/** The screen for the car, in the clothes of the chosen skin. Not a skin itself. */
@Composable
fun CarModeScreen() {
    val ui = LocalUi.current
    val look = remember(ui.skin, ui.customTheme) { carLook(ui.skin, ui.customTheme) }
    var page by rememberSaveable { mutableStateOf(CarPage.Playing) }
    var shelf by rememberSaveable { mutableStateOf(CarShelf.Albums) }
    var opened by remember { mutableStateOf<Group?>(null) }
    BackHandler(page != CarPage.Playing) { if (page == CarPage.Library && opened != null) opened = null else page = CarPage.Playing }

    BoxWithConstraints(Modifier.fillMaxSize().background(if (look.pale) Color.White else Color.Black)) {
        val wide = maxWidth > maxHeight
        val fit = remember(look, maxWidth, maxHeight) { CarFit(look, (minOf(maxWidth, maxHeight) / 411.dp).coerceIn(0.86f, 1.7f)) }
        Backdrop(look, ui.track)
        CompositionLocalProvider(LocalFit provides fit) {
            val go = { p: CarPage -> if (p == CarPage.Library && page == p) opened = null; page = p }
            val content = @Composable { modifier: Modifier ->
                when (page) {
                    CarPage.Playing -> if (wide) PlayingWide(modifier) else PlayingTall(modifier)
                    CarPage.Library -> Library(shelf, { shelf = it; opened = null }, opened, { opened = it }, modifier)
                    CarPage.Queue -> Songs(ui.queue.map { it.track }, ui.queue.indexOfFirst { it.key == ui.current?.key }, t("待播清单是空的", "Nothing up next"), modifier) { ui.player.playEntry(ui.queue[it]) }
                }
            }
            if (wide) Row(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.safeDrawing)) {
                Rail(page, go)
                Column(Modifier.weight(1f).fillMaxHeight().padding(end = fit.dp(24))) {
                    content(Modifier.weight(1f).fillMaxWidth())
                    if (page == CarPage.Playing) { Position(); Transport(Modifier.fillMaxWidth().padding(bottom = fit.dp(12))) } else MiniBar { page = CarPage.Playing }
                }
            } else Column(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.safeDrawing)) {
                Column(Modifier.weight(1f).fillMaxWidth().padding(horizontal = fit.dp(20))) {
                    content(Modifier.weight(1f).fillMaxWidth())
                    if (page == CarPage.Playing) { Position(); Transport(Modifier.fillMaxWidth().padding(vertical = fit.dp(8))) } else MiniBar { page = CarPage.Playing }
                }
                Tabs(page, go)
            }
        }
    }
}

/** The cover as light in the room. It changes slowly with the song. */
@Composable
private fun Backdrop(look: CarLook, track: Track?) {
    val cover = if (look.cover) rememberCover(track, Covers.SMALL) else null
    val soft by produceState<ImageBitmap?>(null, cover, look) { value = cover?.let { withContext(Dispatchers.Default) { blurred(it.asAndroidBitmap(), if (look.pale) 1f else 0.8f).asImageBitmap() } } }
    Crossfade(soft, Modifier.fillMaxSize(), tween(900), "cover") { image ->
        Canvas(Modifier.fillMaxSize()) {
            if (image != null) {
                val side = size.maxDimension * 1.15f
                drawImage(image, dstOffset = IntOffset(((size.width - side) / 2).toInt(), ((size.height - side) / 2).toInt()), dstSize = IntSize(side.toInt(), side.toInt()), filterQuality = FilterQuality.High)
            } else if (look.cover) drawRect(Brush.radialGradient(listOf(look.accent.copy(alpha = 0.55f), Color.Transparent), Offset(size.width * 0.25f, 0f), size.maxDimension * 0.9f)) // no cover: the skin's own light
        }
    }
    Box(Modifier.fillMaxSize().fill(look.wash))
}

@Composable
private fun PageIcon(page: CarPage, tint: Color, side: Dp) = Glyph(when (page) { CarPage.Playing -> Icons.Note; CarPage.Library -> Icons.Disc; CarPage.Queue -> Icons.List }, tint, side)

@Composable
private fun NavButton(name: String, chosen: Boolean?, onClick: () -> Unit, modifier: Modifier = Modifier, icon: @Composable (Color) -> Unit) {
    val fit = LocalFit.current
    val look = fit.look
    Press(name, onClick, modifier.size(fit.dp(60)), chosen = chosen) { down ->
        Box(Modifier.size(fit.dp(50)).clip(RoundedCornerShape(if (look.square) look.corner else fit.dp(14))).background(if (down || chosen == true) look.faint else Color.Transparent), Alignment.Center) {
            icon(if (chosen == true) look.accent else look.ink.copy(alpha = 0.8f))
        }
    }
}

@Composable
private fun MoreButton() {
    val ui = LocalUi.current
    val fit = LocalFit.current
    NavButton(t("更多", "More"), null, {
        ui.menu = Menu(ui.carConnectionLabel, listOfNotNull(
            Action(t("均衡器", "Equaliser")) { ui.windows.add(Window.Equalizer) },
            if (ui.lyricsHaveMore) Action(t("读音和翻译", "Pronunciation and translation")) { ui.linesMenu() } else null,
            Action(t("皮肤", "Skin")) { ui.skinMenu() },
            Action(t("设置", "Settings")) { ui.openSettings() },
            Action(t("退出车载界面", "Leave the car screen")) { ui.exitCarMode() },
        ))
    }) { Glyph(Icons.Dots, it, fit.dp(24)) }
}

@Composable
private fun Rail(page: CarPage, go: (CarPage) -> Unit) {
    val fit = LocalFit.current
    Column(Modifier.width(fit.dp(84)).fillMaxHeight().padding(vertical = fit.dp(14)), horizontalAlignment = Alignment.CenterHorizontally) {
        CarWords(clock(), fit.look.ink, 17, bold = true)
        Spacer(Modifier.weight(1f))
        for (p in CarPage.entries) NavButton(p.title, p == page, { go(p) }) { PageIcon(p, it, fit.dp(26)) }
        Spacer(Modifier.weight(1f))
        MoreButton()
    }
}

@Composable
private fun Tabs(page: CarPage, go: (CarPage) -> Unit) {
    val fit = LocalFit.current
    Row(Modifier.fillMaxWidth().padding(bottom = fit.dp(6)), Arrangement.SpaceEvenly, Alignment.CenterVertically) {
        for (p in CarPage.entries) NavButton(p.title, p == page, { go(p) }) { PageIcon(p, it, fit.dp(26)) }
        MoreButton()
    }
}

@Composable
private fun Sleeve(modifier: Modifier) {
    val look = LocalFit.current.look
    val track = LocalUi.current.track
    if (look.mirror) ReflectedCover(track, modifier, floor = 0.16f)
    else Cover(track, Covers.LARGE, modifier.shadow(if (look.mono) 0.dp else 22.dp, RoundedCornerShape(look.corner)).clip(RoundedCornerShape(look.corner))
        .then(if (look.mono) Modifier.border(1.dp, look.ink.copy(alpha = 0.5f)) else Modifier))
}

@Composable
private fun Title(size: Int, align: TextAlign = TextAlign.Start) {
    val ui = LocalUi.current
    val fit = LocalFit.current
    val track = ui.track
    CarWords(track?.displayTitle ?: t("还没有选歌", "Nothing playing"), fit.look.ink, if (fit.look.light) size + 6 else size, Modifier.fillMaxWidth(), bold = true, lines = if (align == TextAlign.Start) 2 else 1, align = align)
    Spacer(Modifier.height(fit.dp(3)))
    CarWords(track?.let { listOf(it.displayArtist, it.displayAlbum).filter(String::isNotEmpty).joinToString(" — ") } ?: t("从曲库里挑一首", "Pick a song from the library"), fit.look.dim, 17, Modifier.fillMaxWidth(), align = align)
}

@Composable
private fun PlayingWide(modifier: Modifier) = BoxWithConstraints(modifier) {
    val fit = LocalFit.current
    val look = fit.look
    val ui = LocalUi.current
    val room = maxHeight - fit.dp(30)
    val side = minOf(if (look.mirror) room / 1.16f else room, maxWidth * 0.42f)
    Row(Modifier.fillMaxSize().padding(top = fit.dp(20), bottom = fit.dp(10)), Arrangement.spacedBy(fit.dp(30)), Alignment.CenterVertically) {
        Sleeve(Modifier.size(side, if (look.mirror) side * 1.16f else side))
        if (ui.lyrics.lines.isEmpty()) Column(Modifier.weight(1f)) { Title(34) }
        else Column(Modifier.weight(1f).fillMaxHeight()) {
            Title(25)
            Spacer(Modifier.height(fit.dp(8)))
            LyricsView(look.ink, fit.sp(21), Modifier.weight(1f).fillMaxWidth().offset(x = (-16).dp), tools = false) // level with the title
        }
    }
}

@Composable
private fun PlayingTall(modifier: Modifier) = BoxWithConstraints(modifier) {
    val fit = LocalFit.current
    val look = fit.look
    val lyrics = LocalUi.current.lyrics.lines.isNotEmpty()
    val side = minOf(maxWidth * if (lyrics) 0.72f else 0.88f, maxHeight * if (lyrics) 0.46f else 0.66f)
    Column(Modifier.fillMaxSize().padding(top = fit.dp(16)), if (lyrics) Arrangement.Top else Arrangement.Center, Alignment.CenterHorizontally) {
        Sleeve(Modifier.size(side, if (look.mirror) side * 1.16f else side))
        Spacer(Modifier.height(fit.dp(if (look.mirror) 6 else 20)))
        Title(25, TextAlign.Center)
        if (lyrics) { Spacer(Modifier.height(fit.dp(10))); LyricsView(look.ink, fit.sp(20), Modifier.weight(1f).fillMaxWidth(), tools = false) }
    }
}

private fun DrawScope.slider(look: CarLook, share: Float, held: Boolean) {
    val high = (if (look.light) 3.dp else if (look.mono) 8.dp else 5.dp).toPx() * if (held) 1.6f else 1f
    val round = if (look.mono || look.light) CornerRadius.Zero else CornerRadius(high / 2)
    val top = (size.height - high) / 2
    drawRoundRect(look.ink.copy(alpha = 0.2f), Offset(0f, top), Size(size.width, high), round)
    if (share > 0f) drawRoundRect(look.fill, Offset(0f, top), Size(size.width * share, high), round)
    val x = size.width * share
    if (look.mono) drawRect(look.ink, Offset(x - 3.dp.toPx(), size.height / 2 - 9.dp.toPx()), Size(6.dp.toPx(), 18.dp.toPx()))
    else drawCircle(if (look.pale) look.accent else Color.White, (if (held) 11.dp else 7.dp).toPx(), Offset(x, size.height / 2))
}

@Composable
private fun Position() {
    val ui = LocalUi.current
    val fit = LocalFit.current
    Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(fit.dp(12)), Alignment.CenterVertically) {
        CarWords(ui.positionText, fit.look.dim, 14, Modifier.widthIn(min = fit.dp(38)))
        SeekSlide(Modifier.weight(1f).height(fit.dp(36))) { share, held -> slider(fit.look, share, held) }
        CarWords(ui.track?.let { Track.formatTime(it.durationMs) } ?: "0:00", fit.look.dim, 14, Modifier.widthIn(min = fit.dp(38)), align = TextAlign.End)
    }
}

@Composable
private fun Key(name: String, icon: Path, onClick: () -> Unit, side: Int, width: Int = 60, tint: Color = LocalFit.current.look.ink, chosen: Boolean? = null) {
    val fit = LocalFit.current
    Press(name, onClick, Modifier.size(fit.dp(width), fit.dp(60)), chosen = chosen) { down ->
        Box(Modifier.size(fit.dp(minOf(width, 56))).clip(CircleShape).background(if (down) fit.look.faint else Color.Transparent), Alignment.Center) { Glyph(icon, tint, fit.dp(side)) }
    }
}

@Composable
private fun PlayKey(size: Int) {
    val ui = LocalUi.current
    val fit = LocalFit.current
    val look = fit.look
    val shape = if (look.mono) RoundedCornerShape(4.dp) else CircleShape
    Press(if (ui.playing) t("暂停", "Pause") else t("播放", "Play"), ui.player::toggle, Modifier.size(fit.dp(size))) { down ->
        Box(Modifier.fillMaxSize().shadow(if (look.light || look.mono) 0.dp else 8.dp, shape).clip(shape).background(look.play).then(if (look.ring != null) Modifier.border(fit.dp(2), look.ring, shape) else Modifier).background(if (down) 20.dark else Color.Transparent), Alignment.Center) {
            // The triangle's weight lies left of its middle.
            Glyph(if (ui.playing) Icons.Pause else Icons.Play, look.playInk, fit.dp(size * 42 / 100), if (ui.playing) Modifier else Modifier.offset(x = fit.dp(1)))
        }
    }
}

@Composable
private fun Transport(modifier: Modifier) = BoxWithConstraints(modifier) {
    val ui = LocalUi.current
    val look = LocalFit.current.look
    val quiet = look.ink.copy(alpha = 0.62f)
    val loved = (ui.track?.rating ?: 0) >= 4
    val speed = ui.settings.engine.playbackSpeed
    val w = ((maxWidth / LocalFit.current.dp(1) - 74) / 6).toInt().coerceIn(40, 60) // seven keys fit on an upright phone too
    Row(Modifier.fillMaxWidth(), Arrangement.SpaceBetween, Alignment.CenterVertically) {
        Key(t("喜欢", "Favourite"), Icons.Star, ui::toggleFavoriteCurrent, 25, w, if (loved) look.accent else quiet, loved)
        Key(t("随机播放", "Shuffle"), Icons.Shuffle, { ui.player.setShuffle(!ui.shuffle) }, 24, w, if (ui.shuffle) look.accent else quiet, ui.shuffle)
        Key(t("上一首", "Previous"), Icons.Previous, ui.player::previous, 34, w)
        PlayKey(74)
        Key(t("下一首", "Next"), Icons.Next, ui.player::next, 34, w)
        Key(t("循环模式", "Repeat"), if (ui.repeat == RepeatMode.One) Icons.RepeatOne else Icons.Repeat, ui::cycleRepeat, 24, w, if (ui.repeat != RepeatMode.Off) look.accent else quiet, ui.repeat != RepeatMode.Off)
        Press(t("播放速度", "Playback speed"), ui::cyclePlaybackSpeed, Modifier.size(LocalFit.current.dp(w), LocalFit.current.dp(60))) { CarWords((if (speed % 1.0 == 0.0) "${speed.toInt()}" else "$speed") + "×", if (speed == 1.0) quiet else look.accent, 18, bold = true) }
    }
}

/** What is playing, under the lists. */
@Composable
private fun MiniBar(open: () -> Unit) {
    val ui = LocalUi.current
    val fit = LocalFit.current
    val look = fit.look
    Row(Modifier.fillMaxWidth().padding(vertical = fit.dp(8)), verticalAlignment = Alignment.CenterVertically) {
        Press(CarPage.Playing.title, open, Modifier.weight(1f)) {
            Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(fit.dp(14)), Alignment.CenterVertically) {
                Cover(ui.track, Covers.SMALL, Modifier.size(fit.dp(56)).clip(RoundedCornerShape(minOf(look.corner, 8.dp))))
                Column(Modifier.weight(1f)) {
                    CarWords(ui.track?.displayTitle ?: t("还没有选歌", "Nothing playing"), look.ink, 18, bold = true)
                    CarWords(ui.track?.displayArtist.orEmpty(), look.dim, 15)
                }
            }
        }
        Key(t("上一首", "Previous"), Icons.Previous, ui.player::previous, 28)
        PlayKey(58)
        Key(t("下一首", "Next"), Icons.Next, ui.player::next, 28)
    }
}

@Composable
private fun Nothing(text: String, modifier: Modifier) = Box(modifier, Alignment.Center) { CarWords(text, LocalFit.current.look.dim, 20) }

/** The ends of a list melt away instead of being cut. */
private fun Modifier.meltingEnds(soft: Dp) = graphicsLayer { compositingStrategy = CompositingStrategy.Offscreen }.drawWithContent {
    drawContent()
    val s = soft.toPx() / size.height
    drawRect(Brush.verticalGradient(0f to Color.Transparent, s to Color.Black, 1 - s to Color.Black, 1f to Color.Transparent), blendMode = BlendMode.DstIn)
}

@Composable
private fun Entry(title: String, subtitle: String, cover: Track?, round: Boolean, on: Boolean, side: @Composable () -> Unit, onClick: () -> Unit) {
    val fit = LocalFit.current
    val look = fit.look
    Press(title, onClick, Modifier.fillMaxWidth(), chosen = on.takeIf { it }) { down ->
        Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(minOf(look.corner, 12.dp))).background(if (down) look.faint else Color.Transparent).padding(fit.dp(6)), Arrangement.spacedBy(fit.dp(14)), Alignment.CenterVertically) {
            Cover(cover, Covers.SMALL, Modifier.size(fit.dp(54)).clip(if (round) CircleShape else RoundedCornerShape(minOf(look.corner, 8.dp))))
            Column(Modifier.weight(1f)) {
                CarWords(title, if (on) look.accent else look.ink, 18, bold = true)
                CarWords(subtitle, look.dim, 15)
            }
            side()
        }
    }
}

@Composable
private fun Songs(songs: List<Track>, current: Int, empty: String, modifier: Modifier, play: (Int) -> Unit) {
    if (songs.isEmpty()) return Nothing(empty, modifier)
    val fit = LocalFit.current
    val state = rememberLazyGridState((current - 1).coerceAtLeast(0))
    LazyVerticalGrid(GridCells.Adaptive(fit.dp(300)), modifier.meltingEnds(fit.dp(18)), state, PaddingValues(vertical = fit.dp(18)), horizontalArrangement = Arrangement.spacedBy(fit.dp(16)), verticalArrangement = Arrangement.spacedBy(fit.dp(4))) {
        items(songs.size) { i ->
            val s = songs[i]
            Entry(s.displayTitle, s.displayArtist, s, false, i == current, { CarWords(Track.formatTime(s.durationMs), fit.look.dim, 14) }) { play(i) }
        }
    }
}

@Composable
private fun Chip(text: String, on: Boolean, icon: Path? = null, onClick: () -> Unit) {
    val fit = LocalFit.current
    val look = fit.look
    val shape = if (look.square) RoundedCornerShape(look.corner) else CircleShape
    Press(text, onClick, Modifier.height(fit.dp(46)), chosen = on) { down ->
        Row(Modifier.fillMaxHeight().clip(shape).background(if (on) look.ink else if (down) look.ink.copy(alpha = 0.28f) else look.faint).padding(horizontal = fit.dp(18)), Arrangement.spacedBy(fit.dp(8)), Alignment.CenterVertically) {
            val ink = if (!on) look.ink else if (look.pale) Color.White else color(0x101215)
            icon?.let { Glyph(it, ink, fit.dp(17)) }
            CarWords(text, ink, 16, bold = true)
        }
    }
}

@Composable
private fun Library(shelf: CarShelf, choose: (CarShelf) -> Unit, opened: Group?, open: (Group?) -> Unit, modifier: Modifier) = Column(modifier) {
    val ui = LocalUi.current
    val fit = LocalFit.current
    val rest = Modifier.weight(1f).fillMaxWidth()
    fun at(songs: List<Track>) = songs.indexOfFirst { it.id == ui.track?.id && it.uri == ui.track?.uri }
    if (opened != null) {
        Row(Modifier.fillMaxWidth().padding(top = fit.dp(12)), Arrangement.spacedBy(fit.dp(10)), Alignment.CenterVertically) {
            Key(t("返回", "Back"), Icons.Back, { open(null) }, 26)
            Column(Modifier.weight(1f)) {
                CarWords(opened.title, fit.look.ink, 22, bold = true)
                CarWords(opened.subtitle, fit.look.dim, 15)
            }
            if (opened.tracks.isNotEmpty()) {
                Chip(t("播放", "Play"), true, Icons.Play) { ui.play(opened.tracks, 0) }
                Chip(t("随机", "Shuffle"), false, Icons.Shuffle) { ui.shuffleAll(opened.tracks) }
            }
        }
        Songs(opened.tracks, at(opened.tracks), t("这里还没有歌曲", "No songs here"), rest) { ui.play(opened.tracks, it) }
        return@Column
    }
    Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(top = fit.dp(14)), Arrangement.spacedBy(fit.dp(8))) { for (s in CarShelf.entries) Chip(s.title, s == shelf) { choose(s) } }
    when (shelf) {
        CarShelf.Recent -> {
            val songs by produceState<List<Track>?>(null, ui.tracks, ui.current?.key) { value = withContext(Dispatchers.IO) { ui.recent(60) } }
            songs?.let { list -> Songs(list, at(list), t("还没有听过歌", "Nothing played yet"), rest) { ui.play(list, it) } }
        }
        CarShelf.Favourites -> {
            val songs = remember(ui.tracks) { ui.tracks.filter { it.rating >= 4 }.sortedByDescending { it.rating } }
            Songs(songs, at(songs), t("点播放页的星星来收藏", "Tap the star while a song plays"), rest) { ui.play(songs, it) }
        }
        else -> {
            val section = when (shelf) { CarShelf.Albums -> Section.Albums; CarShelf.Artists -> Section.Artists; else -> Section.Playlists }
            val groups by produceState<List<Group>?>(null, section, ui.tracks) { value = null; value = withContext(Dispatchers.Default) { ui.groups(section, ui.tracks) } }
            val list = groups ?: return@Column
            if (list.isEmpty()) return@Column Nothing(if (shelf == CarShelf.Playlists) t("还没有播放列表", "No playlists yet") else t("曲库里还没有歌曲", "The library is empty"), rest)
            val albums = shelf == CarShelf.Albums
            LazyVerticalGrid(GridCells.Adaptive(fit.dp(if (albums) 128 else 300)), rest.meltingEnds(fit.dp(18)), contentPadding = PaddingValues(vertical = fit.dp(18)),
                horizontalArrangement = Arrangement.spacedBy(fit.dp(18)), verticalArrangement = Arrangement.spacedBy(fit.dp(if (albums) 16 else 4))) {
                items(list.size) { i ->
                    val g = list[i]
                    if (!albums) Entry(g.title, g.subtitle, g.cover, shelf == CarShelf.Artists, false, { Glyph(Icons.Chevron, fit.look.dim, fit.dp(18)) }) { open(g) }
                    else Press(g.title, { open(g) }, Modifier.fillMaxWidth()) { down ->
                        Column(Modifier.fillMaxWidth().alpha(if (down) 0.6f else 1f)) {
                            Cover(g.cover, Covers.MIDDLE, Modifier.fillMaxWidth().aspectRatio(1f).clip(RoundedCornerShape(minOf(fit.look.corner, 10.dp))))
                            Spacer(Modifier.height(fit.dp(7)))
                            CarWords(g.title, fit.look.ink, 16, bold = true)
                            CarWords(g.subtitle, fit.look.dim, 14)
                        }
                    }
                }
            }
        }
    }
}
