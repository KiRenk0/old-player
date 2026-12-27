package com.oldplayer.app.skins

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.*
import androidx.compose.foundation.layout.*
import androidx.compose.runtime.*
import androidx.compose.ui.*
import androidx.compose.ui.geometry.*
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.*
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.*
import com.oldplayer.app.ui.*
import com.oldplayer.app.ui.Window
import com.oldplayer.core.PlaceMemory
import com.oldplayer.core.audio.*
import com.oldplayer.core.library.Track
import com.oldplayer.core.t
import kotlinx.coroutines.delay

/** The chain of effects from first to last, and what is kept of it. */
@Composable
fun EffectsPage() {
    val ui = LocalUi.current
    val sound = ui.music.sound
    val s = ui.settings
    val version by sound.changes.collectAsState()
    val device by sound.device.collectAsState()
    LaunchedEffect(Unit) { sound.look() }
    var chain by remember(version) { mutableStateOf(sound.effects) }
    val presets = remember(version) { sound.presets }
    val now = remember(version, presets) { sound.now().let { n -> presets.firstOrNull { it.matches(n) }?.name } }
    fun change(at: Int, to: EffectSpec, keep: Boolean = true) { chain = chain.toMutableList().also { it[at] = to }; sound.setEffects(chain, keep) }
    fun rearrange(act: MutableList<EffectSpec>.() -> Unit) = sound.setEffects(chain.toMutableList().apply(act))
    fun saveAs() { ui.windows.add(Window.Name(t("存为音效预设", "Save as sound preset"), now ?: "", t("名称", "Name"), t("同名的预设会被替换。", "A preset of the same name is replaced.")) { sound.keep(it) }) }

    PageFrame(t("音效", "Effects")) {
        Block(note = t("预设包含下面整条链和两个均衡器。切换到指定了预设的设备时自动换用。", "A preset holds the chain below and both equalisers. It comes on by itself with the device it is chosen for.")) {
            GoRow(t("预设", "Preset"), now ?: t("自定义", "Custom")) {
                ui.menu = Menu(t("预设", "Preset"), presets.map { p -> Action(p.name, on = p.name == now) { sound.use(p) } } + listOfNotNull(
                    Action(t("把现在的音效存为预设…", "Save the present sound…"), Icons.Plus) { saveAs() },
                    now?.let { Action(t("删除“$it”", "Delete “$it”"), Icons.Close, danger = true) { sound.delete(it) } }))
            }
            if (device.id.isNotEmpty()) PickRow(t("用“${device.name}”播放时换用", "When playing on “${device.name}”, use"), sound.presetFor(device),
                listOf<Pair<String?, String>>(null to t("不自动切换", "No change")) + presets.map { it.name to it.name }) { sound.usePresetFor(device, it) }
        }
        chain.forEachIndexed { i, e ->
            key(e.kind, i) {
                val on = when (e.kind) { EffectKind.Equalizer -> s.eqOn; EffectKind.Parametric -> s.peqOn; else -> e.on }
                Block {
                    SwitchRow(e.kind.title, on) { v ->
                        when (e.kind) {
                            EffectKind.Equalizer -> { s.eqOn = v; ui.player.engine.setEqualizer(v, s.eqPreamp.toDouble(), s.eqGains); sound.changes.value++ }
                            EffectKind.Parametric -> { ui.music.applyPeq(v, s.peqName, s.peqPreamp.toDouble(), ui.music.loadPeqBands()); sound.changes.value++ }
                            else -> change(i, e.copy(on = v))
                        }
                    }
                    if (e.kind.isFixed) GoRow(t("调节…", "Set it…")) { ui.windows.add(Window.Equalizer) }
                    else if (e.on) {
                        if (e.kind == EffectKind.Convolution) GoRow(t("脉冲响应", "Impulse response"),
                            if (e.file.isEmpty()) t("还没有选择，不起作用", "none chosen, does nothing") else if (sound.hasImpulse(e.file)) e.file else t("找不到 ${e.file}", "${e.file} is missing")) { ui.impulseFor = i; ui.wish(Wish.PickImpulse) }
                        for (v in e.kind.values) {
                            if (v.isSwitch) SwitchRow(v.label, e[v.name] >= 0.5) { change(i, e.with(v.name, if (it) 1.0 else 0.0)) }
                            else SlideRow(v, chain[i][v.name], { x -> change(i, chain[i].with(v.name, x), false) }) { sound.setEffects(chain) }
                        }
                        if (e.kind == EffectKind.Channels) GoRow(t("合成单声道", "Make it mono")) { change(i, e.with("width", 0.0)) }
                    }
                    Row(Modifier.fillMaxWidth().padding(horizontal = 4.dp)) {
                        WordButton(t("上移", "Up"), "${e.kind.title}: ${t("上移", "Move up")}", i > 0) { rearrange { add(i - 1, removeAt(i)) } }
                        WordButton(t("下移", "Down"), "${e.kind.title}: ${t("下移", "Move down")}", i < chain.size - 1) { rearrange { add(i + 1, removeAt(i)) } }
                        Spacer(Modifier.weight(1f))
                        if (!e.kind.isFixed) WordButton(t("移除", "Remove"), "${e.kind.title}: ${t("移除", "Remove")}", true) { rearrange { removeAt(i) } }
                    }
                }
            }
        }
        BigButton(t("添加效果…", "Add an effect…"), chain.size < EffectBook.MOST) {
            ui.menu = Menu(t("添加效果", "Add an effect"), EffectKind.entries.filter { !it.isFixed }.map { k -> Action(k.title) { rearrange { add(EffectSpec(k)) } } })
        }
        Words(t("声音从上到下依次经过这些效果。比特完美输出不经过这里。", "The sound passes these from top to bottom. Bit-perfect output does not pass here."), LocalDress.current.note, 12.sp, Modifier.padding(8.dp), lines = 4)
    }
}

@Composable
private fun WordButton(text: String, spoken: String, enabled: Boolean, onClick: () -> Unit) {
    val d = LocalDress.current
    Press(spoken, { if (enabled) onClick() }) { down -> Words(text, (if (enabled) d.value else d.dim).copy(alpha = if (down || !enabled) 0.5f else 1f), 14.sp, Modifier.padding(10.dp, 11.dp)) }
}

/** A setting on a line, with its figure. A double tap brings the usual value back. */
@Composable
private fun SlideRow(v: EffectValue, value: Double, onMove: (Double) -> Unit, onDone: () -> Unit) {
    val d = LocalDress.current
    val move by rememberUpdatedState(onMove)
    val done by rememberUpdatedState(onDone)
    fun step(x: Double) = (Math.round(x / v.step) * v.step).coerceIn(v.least, v.most)
    val text = "%.2f".format(java.util.Locale.ROOT, value).trimEnd('0').trimEnd('.') + if (v.unit == "%" || v.unit.startsWith(":")) v.unit else " ${v.unit}"
    Column(Modifier.fillMaxWidth().underline(d.line).padding(12.dp, 7.dp, 12.dp, 3.dp)) {
        Row(Modifier.clearAndSetSemantics { }) {
            Words(v.label, d.text, 14.sp, Modifier.weight(1f))
            Words(text, d.value, 13.5.sp, align = TextAlign.End)
        }
        Canvas(Modifier.fillMaxWidth().height(32.dp)
            .semantics { contentDescription = v.label; stateDescription = text; progressBarRangeInfo = ProgressBarRangeInfo(value.toFloat(), v.least.toFloat()..v.most.toFloat()); setProgress { move(step(it.toDouble())); done(); true } }
            .pointerInput(v) { detectTapGestures(onDoubleTap = { move(v.usual); done() }) }
            .pointerInput(v) {
                val pad = 12.dp.toPx()
                detectHorizontalDragGestures(onDragEnd = { done() }, onDragCancel = { done() }) { c, _ ->
                    c.consume()
                    move(step(v.least + ((c.position.x - pad) / (size.width - 2 * pad)).coerceIn(0f, 1f) * (v.most - v.least)))
                }
            }) {
            val pad = 12.dp.toPx()
            val h = 5.dp.toPx()
            val x = pad + (size.width - 2 * pad) * ((value - v.least) / (v.most - v.least)).toFloat()
            val top = center.y - h / 2
            drawRoundRect(glass(0x30343A, 0x70767E), Offset(pad, top), Size(size.width - 2 * pad, h), CornerRadius(h / 2))
            drawRoundRect(d.lit, Offset(pad, top), Size(x - pad, h), CornerRadius(h / 2))
            val r = 9.dp.toPx()
            drawCircle(38.dark, r, Offset(x, center.y + 1.5.dp.toPx()))
            drawCircle(Brush.verticalGradient(0f to Color.White, 1f to color(0xB8C0CA), startY = center.y - r, endY = center.y + r), r, Offset(x, center.y))
            drawCircle(60.dark, r, Offset(x, center.y), style = Stroke(1.dp.toPx()))
        }
    }
}

/** How songs follow each other, where they begin, and what happens to the sound on its way. */
@Composable
fun PlaybackPage() {
    val ui = LocalUi.current
    val s = ui.settings
    val sound = ui.music.sound
    var changes by remember { mutableIntStateOf(0) }
    val engine = remember(changes) { s.engine }
    fun set(e: EngineSettings) { s.engine = e; ui.player.apply(e); changes++ }
    PageFrame(t("播放", "Playback")) {
        Block(t("衔接", "Between songs"), t("跳过静音会缩短歌曲开头、结尾和中间的长段静音。", "Skipping silence shortens long silence at the beginning, at the end and within songs.")) {
            PickRow(t("歌曲之间的过渡", "Between songs"), if (engine.smartMix) -1.0 else engine.crossfadeSeconds, listOf(-1, 0, 2, 4, 6, 8, 12).map { it.toDouble() to if (it < 0) t("智能过渡（按节拍、调性和人声）", "Smart (by beat, key and voice)") else if (it == 0) t("关闭（无缝衔接）", "Off (gapless)") else t("$it 秒", "$it s") }) { set(engine.copy(crossfadeSeconds = maxOf(0.0, it), smartMix = it < 0)) }
            SwitchRow(t("同一张专辑里前后相接的歌曲不淡化", "Not between songs of an album that follow each other"), engine.smartCrossfade) { set(engine.copy(smartCrossfade = it)) }
            PickRow(t("暂停、停止和跳转时淡入淡出", "Fade when pausing, stopping and jumping"), engine.fadeMs, listOf(0, 100, 200, 300, 500, 1000, 2000).map { it to if (it == 0) t("关闭", "Off") else t("${it / 1000.0} 秒", "${it / 1000.0} s") }) { set(engine.copy(fadeMs = it)) }
            SwitchRow(t("跳过静音", "Skip silence"), engine.skipSilence) { set(engine.copy(skipSilence = it)) }
        }
        Block(t("速度、音高和音量", "Speed, pitch and volume")) {
            GoRow(t("播放速度（不变调）", "Playback speed (pitch preserved)"), "${engine.playbackSpeed}x") { ui.speedMenu { changes++ } }
            GoRow(t("音高（不变速）", "Pitch (speed preserved)"), Ui.pitchText(engine.pitchSemitones)) { ui.pitchMenu { changes++ } }
            PickRow(t("音量上限", "Volume limit"), (engine.volumeLimit * 100).let { Math.round(it).toInt() }, (100 downTo 30 step 10).map { it to if (it == 100) t("不限制", "No limit") else "$it%" }) { set(engine.copy(volumeLimit = it / 100.0)) }
        }
        val loop by sound.loopText.collectAsState("")
        Block(t("位置", "Places"), t("播放跟随光标：在转盘皮肤里，转盘停在哪首歌上，下一首就放哪首；在其他皮肤里，多选时只勾选一首，下一首就放它。",
            "Playback follows the cursor: with the click wheel, the song it rests on is next. In other skins, the only song you tick while selecting is next.")) {
            PickRow(t("从上次停下的地方接着播放", "Go on where a song was left"), ui.player.remember.also { changes }, listOf(PlaceMemory.Off to t("关闭", "Off"), PlaceMemory.Long to t("20 分钟以上的歌曲", "Songs of 20 minutes and more"), PlaceMemory.All to t("所有歌曲", "All songs"))) { sound.setPlaces(it); changes++ }
            SwitchRow(t("播放跟随光标", "Playback follows the cursor"), remember(changes) { s.followCursor }) { sound.setFollowCursor(it); changes++ }
            GoRow(t("片段循环 (A-B)", "Repeat a passage (A-B)"), loop) { ui.loopMenu() }
            GoRow(t("书签", "Bookmarks")) { ui.windows.add(Window.Bookmarks) }
        }
        val path by produceState(emptyList<String>()) { while (true) { value = sound.path(); delay(1000) } }
        Block(t("信号路径", "Signal path")) { Words(path.joinToString("\n"), LocalDress.current.text, 13.sp, Modifier.padding(12.dp, 9.dp), lines = 30) }
    }
}

@Composable
fun BookmarksPage() {
    val ui = LocalUi.current
    val sound = ui.music.sound
    val changes by ui.music.changes.collectAsState()
    val songs = remember(changes, ui.tracks) {
        val byId = ui.tracks.associateBy { it.id }
        ui.music.db.bookmarks().groupBy { it.trackId }.mapNotNull { (id, marks) -> byId[id]?.let { it to marks.sortedBy { b -> b.positionMs } } }.sortedWith(compareBy(ui.order) { it.first.displayTitle })
    }
    PageFrame(t("书签", "Bookmarks")) {
        val own = ui.track?.takeIf { it.id > 0 }
        if (own != null) BigButton(t("在“${own.displayTitle}”的 ${ui.positionText} 加书签", "Bookmark “${own.displayTitle}” at ${ui.positionText}")) { sound.addBookmark() }
        if (songs.isEmpty()) Words(t("还没有书签。播放歌曲时可以在这里加。", "No bookmarks yet. You can add one here while a song plays."), LocalDress.current.note, 14.sp, Modifier.padding(8.dp, 14.dp), lines = 3)
        for ((song, marks) in songs) Block("${song.displayTitle} · ${song.displayArtist}") {
            for (b in marks) GoRow(Track.formatTime(b.positionMs), b.name) {
                ui.menu = Menu("${song.displayTitle} ${Track.formatTime(b.positionMs)}", listOf(
                    Action(t("从这里播放", "Play from here"), Icons.Play) { sound.open(b) },
                    Action(t("改名…", "Rename…"), Icons.Tag) { ui.windows.add(Window.Name(t("书签名称", "Name of the bookmark"), b.name) { sound.rename(b, it) }) },
                    Action(t("删除", "Delete"), Icons.Close, danger = true) { sound.delete(b) }))
            }
        }
    }
}
