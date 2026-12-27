package com.oldplayer.app.skins

import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.*
import androidx.compose.ui.*
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.*
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.semantics.*
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.*
import com.oldplayer.app.ui.*
import com.oldplayer.app.ui.Window
import com.oldplayer.core.lyrics.*
import com.oldplayer.core.t
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import kotlin.math.abs

/** How lyrics look, and where else they are shown. */
@Composable
fun LyricLookPage() {
    val ui = LocalUi.current
    val s = ui.settings
    val look = ui.lyricLook
    var changes by remember { mutableIntStateOf(0) }
    fun percent(v: Float) = if (v == 1f) t("原来的", "Usual") else "${Math.round(v * 100)}%"
    PageFrame(t("歌词外观和显示", "Lyrics: look and places")) {
        Block(t("外观", "Look"), t("读音优先用歌词文件里自带的音译，没有时在本机生成。", "Pronunciation comes from the lyrics where they have it, and is made on this device otherwise.")) {
            PickRow(t("字号", "Size"), look.scale, listOf(0.7f, 0.8f, 0.9f, 1f, 1.15f, 1.3f, 1.5f, 1.75f).map { it to percent(it) }) { ui.lookLyrics(look.copy(scale = it)) }
            PickRow(t("字体", "Font"), look.font, listOf("" to t("原来的", "Usual"), "serif" to t("衬线（宋体）", "Serif"), "sans-serif-condensed" to t("窄体", "Condensed"), "monospace" to t("等宽", "Monospace"), "casual" to t("手写", "Casual"), "cursive" to t("花体", "Cursive"))) { ui.lookLyrics(look.copy(font = it)) }
            PickRow(t("行距", "Spacing"), look.spacing, listOf(0.5f, 0.75f, 1f, 1.5f, 2f, 2.5f).map { it to percent(it) }) { ui.lookLyrics(look.copy(spacing = it)) }
            PickRow(t("对齐", "Alignment"), look.centered, listOf(false to t("靠左", "Left"), true to t("居中", "Centred"))) { ui.lookLyrics(look.copy(centered = it)) }
            SwitchRow(t("显示翻译", "Show translations"), look.translation) { ui.lookLyrics(look.copy(translation = it)) }
            SwitchRow(t("显示读音", "Show pronunciation"), look.roman) { ui.lookLyrics(look.copy(roman = it)) }
            SwitchRow(t("其他行模糊", "Blur the other lines"), look.blur) { ui.lookLyrics(look.copy(blur = it)) }
            SwitchRow(t("长音发光", "Glow on held notes"), look.glow) { ui.lookLyrics(look.copy(glow = it)) }
        }
        Block(t("状态栏歌词", "On the status bar"), t("用小字显示在手机顶部的状态栏上，触摸会穿过它。需要“显示在其他应用上面”的权限。应用全屏时也会显示。", "Small, on the bar at the top of the phone. Touches go through. Needs the right to appear above other apps, and stays when an app fills the screen.")) {
            SwitchRow(t("在状态栏显示歌词", "Show lyrics on the status bar"), remember(changes, ui.windows.size) { s.statusLyrics && ui.floating.allowed }) { v ->
                s.statusLyrics = v
                if (v && !ui.floating.allowed) ui.wish(Wish.AllowOverlay)
                ui.status.update()
                changes++
            }
            PickRow(t("位置", "Place"), remember(changes) { s.statusLyricsPlace }, listOf(0 to t("左边，时钟旁", "Left, beside the clock"), 1 to t("中间", "Middle"), 2 to t("右边，电量旁", "Right, beside the battery"))) { s.statusLyricsPlace = it; ui.status.update(); changes++ }
        }
        Block(t("通知、蓝牙和锁屏", "Notification, Bluetooth and lock screen"), t("这些地方只认标题和艺术家，所以歌词要占用其中一项。车机、耳机和手表会看到变化的内容。", "These only know a title and an artist, so the lyrics take the place of one. Cars, headsets and watches then see it change.")) {
            PickRow(t("正在唱的一行", "The line being sung"), ui.sessionWords, listOf(SessionWords.Off to t("不发送", "Not sent"), SessionWords.Title to t("代替标题", "In place of the title"), SessionWords.Artist to t("代替艺术家", "In place of the artist"))) { ui.sendWords(it) }
        }
    }
}

/** Changes lyrics and times them along with the song. */
@Composable
fun LyricEditPage(w: Window.LyricEdit) {
    val ui = LocalUi.current
    val d = LocalDress.current
    val e = w.editor
    w.version // everything below is looked at again whenever it changes
    val here = ui.track?.let { it.id == w.song.id && it.uri == w.song.uri } == true
    fun act(what: LyricEditor.() -> Unit) = w.change(what)
    val list = rememberLazyListState()
    LaunchedEffect(e.line, e.lines.size) { if (e.lines.isNotEmpty()) list.animateScrollToItem((e.line - 2).coerceIn(0, e.lines.size - 1)) }
    PageFrame(t("编辑歌词", "Edit lyrics"), t("完成", "Done") to { ui.keepMenu(w) }) {
        Words(w.song.displayTitle, d.head, 15.sp, Modifier.padding(8.dp, 0.dp, 8.dp, 6.dp), bold = true)
        // ---- the line the next tap is for
        Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(d.round)).background(d.card).border(1.dp, d.edge, RoundedCornerShape(d.round)).padding(12.dp)) {
            val now = e.lines.getOrNull(e.line)
            if (e.lines.isEmpty()) Words(t("还没有歌词。点下面的“粘贴歌词”开始。", "No lyrics yet. Begin with “Paste lyrics” below."), d.dim, 14.sp, lines = 3)
            else if (now == null) Words(t("全部标完了", "All lines are timed"), d.text, 18.sp, bold = true)
            else {
                val words = if (!e.byWord) listOf(now.text) else if (e.word > 0) now.words.map { it.text } else remember(now.text) { LyricLine(0, 0, now.text, emptyList(), null).karaokeWords().map { it.text } }
                androidx.compose.foundation.text.BasicText(androidx.compose.ui.text.buildAnnotatedString {
                    words.forEachIndexed { i, x -> pushStyle(androidx.compose.ui.text.SpanStyle(if (e.byWord && i < e.word) d.dim else if (e.byWord && i == e.word) d.accent else d.text)); append(x); pop() }
                }, style = androidx.compose.ui.text.TextStyle(d.text, 19.sp, androidx.compose.ui.text.font.FontWeight.Bold))
            }
            val at by produceState("", here) { while (true) { value = if (here) time((ui.exactPosition() * 1000).toInt()) else ""; delay(50) } }
            Row(Modifier.fillMaxWidth().padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                Press(t("退 3 秒", "Back 3 seconds"), { if (here) ui.player.seek((ui.exactPosition() - 3).coerceAtLeast(0.0)) }, Modifier.size(46.dp)) { Glyph(Icons.Rewind, d.value, 20.dp) }
                Press(t("播放或暂停", "Play or pause"), { if (here) ui.player.toggle() else ui.player.playAll(listOf(w.song)) }, Modifier.size(46.dp)) { Glyph(if (here && ui.playing) Icons.Pause else Icons.Play, d.value, 22.dp) }
                Press(t("进 3 秒", "On 3 seconds"), { if (here) ui.player.seek(ui.exactPosition() + 3) }, Modifier.size(46.dp)) { Glyph(Icons.Forward, d.value, 20.dp) }
                Words(at, d.text, 14.sp, Modifier.weight(1f).padding(start = 8.dp))
                Press(t("撤销", "Undo"), { w.undo() }) { down -> Words(t("撤销", "Undo"), (if (e.canUndo) d.value else d.dim).copy(alpha = if (down) 0.5f else 1f), 14.sp, Modifier.padding(10.dp, 12.dp)) }
            }
        }
        Row(Modifier.fillMaxWidth().padding(top = 6.dp), Arrangement.spacedBy(8.dp)) {
            Box(Modifier.weight(2f)) { BigButton(t("打点", "Tap"), here && ui.playing && e.line < e.lines.size) { act { tap((ui.exactPosition() * 1000).toInt()) } } }
            Box(Modifier.weight(1f)) { BigButton(t("唱完", "End"), here && ui.playing) { act { stop((ui.exactPosition() * 1000).toInt()) } } }
        }
        Words(if (!here) t("现在放的是别的歌，按播放回到这首。", "Another song is playing. Press play to come back to this one.")
            else if (e.missing in 1 until e.lines.size) t("唱到这一行时按“打点”。还有 ${e.missing} 行没有时间。", "Press Tap when the line is sung. ${e.missing} lines have no time yet.")
            else t("唱到这一行时按“打点”，后面有间奏时按“唱完”。", "Press Tap when the line is sung, and End when a rest follows."), d.note, 12.sp, Modifier.padding(8.dp, 5.dp, 8.dp, 10.dp), lines = 3)
        Block {
            SwitchRow(t("逐字打轴", "Time each word"), e.byWord) { act { setByWord(it) } }
            GoRow(t("粘贴歌词…", "Paste lyrics…")) { ui.windows.add(Window.Name(t("粘贴歌词", "Paste lyrics"), "", t("歌词", "Lyrics"), t("每行一句，可以带时间。会换掉现在的歌词，可以撤销。", "One line each, with or without times. It takes the place of the present lyrics and can be undone."), tall = true) { text -> act { replace(text) } }) }
            GoRow(t("全部提前或推后…", "Move all lines…")) { ui.menu = Menu(t("移动全部歌词", "Move all lines"), listOf(-500, -100, 100, 500).map { by -> Action(if (by < 0) t("提前 ${-by} 毫秒", "${-by} ms earlier") else t("推后 $by 毫秒", "$by ms later")) { act { moveAll(by) } } } +
                Action(t("清除全部时间", "Clear all times"), Icons.Close, danger = true) { act { clear() } }) }
        }
        Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(d.round)).background(d.card).border(1.dp, d.edge, RoundedCornerShape(d.round))) {
            LazyColumn(Modifier.fillMaxWidth().heightIn(max = (LocalConfiguration.current.screenHeightDp * 0.6f).dp), list) {
                itemsIndexed(e.lines) { i, l ->
                    Press(null, { ui.lineMenu(w, i) }, Modifier.fillMaxWidth(), chosen = (i == e.line).takeIf { it }) { down ->
                        Row(Modifier.fillMaxWidth().then(if (down) Modifier.fill(d.pressed) else Modifier).underline(d.line).padding(10.dp, 10.dp), verticalAlignment = Alignment.CenterVertically) {
                            Box(Modifier.width(16.dp)) { if (i == e.line) Glyph(Icons.Play, d.accent, 11.dp) }
                            Words(l.start?.let(::time) ?: "–", if (l.start == null) d.dim else d.value, 12.sp, Modifier.width(62.dp))
                            Column(Modifier.weight(1f)) {
                                Words(l.text, if (down && d.phone) Color.White else d.text, 14.5.sp, Modifier.fillMaxWidth(), align = if (l.right) TextAlign.End else TextAlign.Start)
                                val under = listOf(l.roman, l.translation).filter { it.isNotEmpty() }.joinToString(" / ").replace('\n', ' ')
                                if (under.isNotEmpty()) Words(under, d.dim, 12.sp, Modifier.fillMaxWidth(), align = if (l.right) TextAlign.End else TextAlign.Start)
                            }
                            if (l.words.size > 1) Words(t("逐字", "words"), d.dim, 10.sp, Modifier.padding(start = 6.dp))
                        }
                    }
                }
            }
        }
        Spacer(Modifier.height(20.dp))
    }
}

private fun time(ms: Int) = "%d:%02d.%02d".format(java.util.Locale.ROOT, ms / 60000, ms / 1000 % 60, ms / 10 % 100)

/** The texts of one line. */
@Composable
fun LyricLinePage(w: Window.LyricLineEdit) {
    val ui = LocalUi.current
    val l = w.of.editor.lines.getOrNull(w.line)
    var text by remember { mutableStateOf(l?.text ?: "") }
    var roman by remember { mutableStateOf(l?.roman ?: "") }
    var translation by remember { mutableStateOf(l?.translation ?: "") }
    var right by remember { mutableStateOf(l?.right ?: false) }
    PageFrame(t("这一行", "This line"), t("完成", "Done") to {
        w.of.change { setText(w.line, text); setExtras(w.line, translation, roman, right) }
        ui.back()
    }) {
        Block(note = t("改了歌词以后，逐字的时间要重新标。", "After the words have changed, the times of the words have to be set again.")) {
            FieldRow(t("歌词", "Words"), text) { text = it }
            FieldRow(t("音译", "Spoken"), roman, t("可以留空", "optional")) { roman = it }
            FieldRow(t("翻译", "Translation"), translation, t("可以留空", "optional")) { translation = it }
            SwitchRow(t("第二位歌手（靠右）", "Second singer (at the right)"), right) { right = it }
        }
    }
}

/** A picture of some lines to keep or to send. */
@Composable
fun LyricCardPage(w: Window.LyricCard) {
    val ui = LocalUi.current
    val d = LocalDress.current
    val doc = w.lyrics
    val cover = rememberCover(w.song, Covers.LARGE)
    val picture by produceState<android.graphics.Bitmap?>(null, w.chosen, w.style, w.extras, cover) {
        val lines = w.chosen.sorted().map { doc.lines[it] }
        value = if (lines.isEmpty()) null else withContext(Dispatchers.Default) {
            LyricCard.render(w.song, cover?.asAndroidBitmap(), lines, w.style, ui.lyricLook.copy(translation = w.extras, roman = w.extras))
        }
    }
    PageFrame(t("歌词分享图", "Lyrics as a picture")) {
        picture?.let { b ->
            Image(b.asImageBitmap(), t("图片预览", "Preview"), Modifier.fillMaxWidth().heightIn(max = 420.dp).padding(bottom = 10.dp))
            Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(8.dp)) {
                Box(Modifier.weight(1f)) { BigButton(t("分享…", "Share…")) { ui.sharePicture(b, w.song.displayTitle) } }
                Box(Modifier.weight(1f)) { BigButton(t("保存…", "Save…")) { ui.savePicture(b, "${w.song.displayTitle} - ${w.song.displayArtist}.png") } }
            }
        }
        Block(note = t("点选要放进图片的歌词，最多 ${LyricCard.MOST} 行。", "Choose the lines for the picture, ${LyricCard.MOST} at the most.")) {
            PickRow(t("样式", "Style"), w.style, listOf(LyricCard.Style.Cover to t("封面", "Cover"), LyricCard.Style.Dark to t("深色", "Dark"), LyricCard.Style.Light to t("浅色", "Light"))) { w.style = it }
            SwitchRow(t("带翻译和音译", "With translation and transliteration"), w.extras) { w.extras = it }
        }
        Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(d.round)).background(d.card).border(1.dp, d.edge, RoundedCornerShape(d.round))) {
            val list = rememberLazyListState(w.chosen.minOrNull() ?: 0)
            LazyColumn(Modifier.fillMaxWidth().heightIn(max = 360.dp), list) {
                items(doc.lines.indices.toList()) { i ->
                    val on = i in w.chosen
                    Press(null, { w.pick(i) }, Modifier.fillMaxWidth(), chosen = on) {
                        Row(Modifier.fillMaxWidth().then(if (on) Modifier.background(d.accent.copy(alpha = 0.18f)) else Modifier).underline(d.line).padding(12.dp, 10.dp), verticalAlignment = Alignment.CenterVertically) {
                            Words(doc.lines[i].text, d.text, 14.5.sp, Modifier.weight(1f), lines = 2)
                            if (on) Glyph(Icons.Check, d.accent, 14.dp)
                        }
                    }
                }
            }
        }
        Spacer(Modifier.height(20.dp))
    }
}
