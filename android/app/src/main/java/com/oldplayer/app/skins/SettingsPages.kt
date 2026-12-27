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
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.*
import com.oldplayer.app.ui.*
import com.oldplayer.app.ui.Window
import com.oldplayer.core.audio.*
import com.oldplayer.core.library.LibraryScanner
import com.oldplayer.core.sources.SourceKind
import com.oldplayer.core.t
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONArray
import java.io.IOException
import kotlin.math.roundToInt

/** Everything takes effect at once; there is no separate apply step. */
@Composable
fun SettingsPage() {
    val ui = LocalUi.current
    val s = ui.settings
    // Settings are plain values, so what this page changes it also counts, and the count redraws the rows.
    var changes by remember { mutableIntStateOf(0) }
    val sources = remember(changes, ui.scanning) { ui.music.sources.all }
    fun changed(act: () -> Unit) { act(); changes++ }
    PageFrame(t("设置", "Settings")) {
        val engine = remember(changes) { s.engine }
        fun set(e: EngineSettings) = changed { s.engine = e; ui.player.apply(e) }
        Block(t("声音", "Sound"), t("当前输出：", "Output now: ") + ui.output.ifEmpty { t("没有在播放", "nothing playing") } + "\n" +
            t("比特完美需要 Android 14 以上、USB 解码器和厂商支持，此时均衡器、响度平衡和软件音量都不起作用。尚未在真实 USB 解码器上验证。",
              "Bit-perfect needs Android 14, a USB DAC and support by the maker of the phone. Equaliser, loudness levelling and software volume are then bypassed. Not yet verified on a real USB DAC.")) {
            PickRow(t("输出方式", "Output"), engine.output, listOf(OutputMode.Standard to t("标准（系统混音）", "Standard (system mixer)"), OutputMode.Source to t("跟随歌曲采样率", "Follow the song's rate"), OutputMode.BitPerfect to t("USB 比特完美", "USB bit-perfect"), OutputMode.UsbDirect to t("自有 USB 音频驱动 (UAC1/UAC2)", "Direct USB audio driver (UAC1/UAC2)"))) { set(engine.copy(output = it)) }
            GoRow(t("USB 音频直通驱动状态…", "USB DAC driver status…")) { ui.windows.add(Window.UsbDac) }
            GoRow(t("均衡器", "Equaliser"), if (s.eqOn) t("开", "On") else t("关", "Off")) { ui.windows.add(Window.Equalizer) }
            GoRow(t("音效", "Effects"), remember(changes, ui.windows.size) { ui.music.sound.effects.count { it.on && !it.kind.isFixed } }.let { if (it == 0) t("关", "Off") else t("$it 个", "$it") }) { ui.windows.add(Window.Effects) }
            PickRow(t("响度平衡", "Loudness levelling"), engine.replayGain, listOf(ReplayGainMode.Off to t("关闭", "Off"), ReplayGainMode.Track to t("按单曲", "By song"), ReplayGainMode.Album to t("按专辑", "By album"), ReplayGainMode.Auto to t("自动（连续播放专辑时按专辑）", "Automatic (by album within albums)"))) { set(engine.copy(replayGain = it)) }
            PickRow(t("响度前级", "Levelling preamp"), engine.replayGainPreampDb, (-6..6).map { it.toDouble() to "${if (it > 0) "+" else ""}$it dB" }) { set(engine.copy(replayGainPreampDb = it)) }
            GoRow(t("计算没有响度信息的歌曲", "Measure songs without loudness data"), ui.tracks.count { it.trackGain == null && !it.isNetwork }.let { if (it == 0) t("没有", "none") else "$it" }) { ui.measure(ui.tracks.filter { it.trackGain == null }) }
            GoRow(t("播放：衔接、速度、音高、书签…", "Playback: joins, speed, pitch, bookmarks…")) { ui.windows.add(Window.Playback) }
            GoRow(t("睡眠定时器", "Sleep timer"), ui.sleepText, onClick = ui::sleepMenu)
        }
        Block(t("歌词", "Lyrics"), t("开启在线查找后，正在播放歌曲的标题和艺术家会发送到 lrclib.net。", "With online lookup on, title and artist of the song being played are sent to lrclib.net.")) {
            SwitchRow(t("歌词下显示读音（罗马音、拼音等，本机生成）", "Pronunciation under the lyrics, made on this device"), ui.showReading) { ui.setLines(reading = it) }
            SwitchRow(t("歌词下显示翻译", "Translation under the lyrics"), ui.showTranslation) { ui.setLines(translation = it) }
            SwitchRow(t("中文歌词也标拼音", "Pinyin for Chinese lyrics too"), ui.chineseReading) { ui.setLines(chinese = it) }
            SwitchRow(t("本地没有歌词时在线查找", "Look online when there are none here"), s.onlineLyrics) { v -> changed { s.onlineLyrics = v; if (v) ui.lyricsAgain() } }
            SwitchRow(t("专辑没有封面时在线查找封面", "Look up missing album covers online"), s.onlineCovers) { v -> changed { s.onlineCovers = v; if (v) ui.covers.forget() } }
            val hasTrack = ui.track != null
            if (hasTrack) PickRow(t("当前歌曲歌词时间", "Song lyric timing"), ui.lyricOffsetMs, (-6..6).map { it * 250 to if (it == 0) t("不调整", "None") else if (it > 0) t("提前 ${it * 0.25} 秒", "${it * 0.25} s earlier") else t("推后 ${-it * 0.25} 秒", "${-it * 0.25} s later") }) { changed { ui.setLyricOffset(it) } }
            else GoRow(t("歌词时间调整", "Timing"), t("未播放歌曲", "No song"), onClick = null)
            GoRow(t("歌词外观、状态栏和蓝牙歌词…", "Lyric look, status bar and Bluetooth lyrics…")) { ui.windows.add(Window.LyricLooks) }
            if (hasTrack) GoRow(t("编辑和打轴…", "Edit and time…")) { ui.track?.let(ui::editLyrics) }
            if (ui.lyrics.lines.isNotEmpty()) GoRow(t("歌词分享图…", "Lyrics as a picture…")) { ui.track?.let(ui::lyricCard) }
            SwitchRow(t("悬浮歌词，显示在其他应用上面", "Floating lyrics above other apps"), s.floatingLyrics && ui.floating.allowed) { v -> changed { s.floatingLyrics = v; if (v && !ui.floating.allowed) ui.wish(Wish.AllowOverlay) else ui.floating.update() } }
            SwitchRow(t("锁定悬浮歌词，触摸会穿过它", "Lock it, touches go through"), s.floatingLocked) { v -> changed { s.floatingLocked = v; ui.floating.update() } }
            PickRow(t("悬浮歌词字号", "Floating text size"), s.floatingSize, listOf(16, 19, 22, 26, 30, 36).map { it to "$it" }) { changed { s.floatingSize = it; ui.floating.update() } }
            SwitchRow(t("唱歌：实时分离人声", "Sing: separate the vocals while playing"), ui.singEnabled) { ui.setSing(it) }
            PickRow(t("人声音量", "Volume of the vocals"), (ui.vocalLevel * 20).roundToInt() * 5, (0..100 step 5).map { it to "$it%" }) { ui.setSing(ui.singEnabled, it / 100f) }
            GoRow(t("Selfie Sing：对着镜头唱，录成短片…", "Selfie Sing: sing to the camera and record a clip…")) { ui.openSelfieSing() }
        }
        Block(t("文件和标签", "Files and tags"), t("联网查找标签时，把艺术家、专辑和歌名发送到 musicbrainz.org；声纹识别把声纹和时长发送到 acoustid.org，密钥要自己申请。", "Looking up tags sends artist, album and song names to musicbrainz.org; recognising by sound sends a fingerprint and the length to acoustid.org and needs a key of your own.")) {
            SwitchRow(t("允许联网查找标签", "Allow looking up tags online"), s.tagLookup) { v -> changed { s.tagLookup = v } }
            FieldRow(t("AcoustID 密钥", "AcoustID key"), s.acoustIdKey) { v -> changed { s.acoustIdKey = v.trim() } }
            SwitchRow(t("计算响度后也写入文件标签", "Write measured loudness into the files as well"), s.gainInFiles) { v -> changed { s.gainInFiles = v } }
            GoRow(t("检查全部本地文件…", "Check all files on the phone…")) { ui.windows.add(CheckWork(ui.tracks.filter { !it.isNetwork }.distinctBy { it.uri })) }
        }
        Block(t("音乐文件夹", "Music folders"), t("自己选的文件夹能读到更多内容，例如歌词文件、CUE 和少见的格式。点一下可以移除，里面的文件不会被删除。", "Folders you pick give access to more, such as lyric files, CUE sheets and rare formats. Tap one to remove it from the library; its files stay.")) {
            SwitchRow(t("使用系统的音乐列表", "Use the system's music list"), s.useIndex) { v -> changed { s.useIndex = v; ui.music.rescan(true) } }
            for (f in remember(changes, ui.scanning) { s.folders }) {
                val name = remember(f) { try { LibraryScanner.pathOf(android.provider.DocumentsContract.getTreeDocumentId(android.net.Uri.parse(f))) } catch (_: IllegalArgumentException) { null } ?: f }
                GoRow(name) { ui.menu = Menu(name.substringAfterLast('/'), listOf(Action(t("从曲库移除", "Remove from library"), Icons.Close, danger = true) { changed { s.folders -= f; ui.music.rescan(true) } })) }
            }
            GoRow(t("添加文件夹…", "Add a folder…")) { ui.askForFolder() }
            GoRow(t("导入流媒体下载的歌曲…", "Import streaming downloads…")) { ui.windows.add(Window.Streaming) }
            GoRow(t("曲库显示…", "Library display…")) { ui.windows.add(Window.Rules) }
            GoRow(t("重新扫描", "Scan again"), ui.scanning ?: "") { ui.music.rescan(true) }
        }
        Block(t("网络曲库", "Network libraries"), t("服务器只在手动重新扫描时读取。密码用手机的密钥库加密后保存。", "Servers are only read when you scan by hand. Passwords are encrypted with the phone's key store.")) {
            for (c in sources) GoRow(c.name, c.kind.title) { ui.menu = Menu(c.name, listOf(Action(t("移除", "Remove"), Icons.Close, danger = true) { changed { ui.music.removeSource(c.id) } })) }
            GoRow(t("添加…", "Add…")) { ui.windows.add(Window.AddSource) }
            PickRow(t("缓存上限", "Cache limit"), s.cacheLimitMb, listOf(256, 512, 1024, 2048, 4096, 8192).map { it to if (it < 1024) "$it MB" else "${it / 1024} GB" }) { changed { s.cacheLimitMb = it; ui.forever.launch(Dispatchers.IO) { ui.music.sources.trimCache() } } }
        }
        Block(t("插件", "Plugins"), t("插件可以增加可视化效果、均衡器预设、歌词来源和歌曲菜单里的命令。只安装你信任的插件。", "Plugins add visualisations, equaliser presets, sources of lyrics and commands in the song menu. Install only those you trust.")) {
            for (p in ui.plugins.all) GoRow(p.manifest.name.toString(), when { !p.enabled -> t("关", "Off"); p.trouble.isNotEmpty() -> t("出错", "Failed"); else -> t("开", "On") }) { ui.windows.add(Window.AboutPlugin(p.manifest.id)) }
            GoRow(t("安装插件…", "Install a plugin…")) { ui.wish(Wish.PickPlugin) }
            GoRow(t("浏览插件列表…", "Browse plugin catalog…")) { ui.windows.add(Window.PluginCatalog) }
            GoRow(t("怎样编写插件", "How to write one")) { ui.music.openPage(com.oldplayer.core.Updates.PLUGIN_GUIDE) }
        }
        Block(t("外观", "Appearance")) {
            GoRow(t("皮肤", "Skin"), ui.skin.title, onClick = ui::skinMenu)
            GoRow(t("可视化效果", "Visualisation"), ui.viz.fullName, onClick = ui::vizMenu)
            PickRow(t("可视化画质", "Visualisation quality"), ui.vizLowRes, listOf(false to t("高清", "High definition (HD)"), true to t("低清（复古 / 省电）", "Low definition (retro / light)"))) { changed { ui.setVizLowRes(it) } }
            PickRow("语言 / Language", s.language, listOf("" to t("跟随手机", "Same as the phone"), "zh" to "中文", "en" to "English")) { changed { ui.speak(it) } }
            GoRow(t("仪表、布局与可选外观…", "Meters, layout & appearance…")) { ui.windows.add(Window.Appearance) }
        }
        Block(t("车载界面 (CarLife / Android Auto)", "Car interface (CarLife / Android Auto)"),
            t("车载模式不是独立皮肤：连接百度 CarLife、Carlink/CarWith、HiCar、Android Auto 或系统车机模式时，会自动启用与当前所选皮肤风格一致的大按钮车载播放界面。切换皮肤后车载界面同步变换风格。",
              "Car Mode is not a separate skin: when Baidu CarLife, Carlink/CarWith, HiCar, Android Auto, or Android car mode connects, it automatically launches a driving-safe UI matched to your currently selected skin.")) {
            SwitchRow(t("连接车机 / CarLife 时自动启用车载界面", "Auto-launch car UI on CarLife / car connect"), s.autoCarMode) { v -> changed { s.autoCarMode = v } }
            GoRow(t("预览当前皮肤的车载界面", "Preview car UI for current skin"), if (ui.inCarMode) t("退出预览", "Exit") else ui.skin.title) {
                if (ui.inCarMode) ui.exitCarMode() else { ui.enterCarMode(); ui.back() }
            }
        }
        Block(t("曲库工具与备份", "Library tools & backup"), t("在线封面开启后，专辑名和艺术家会发送到 musicbrainz.org 和 coverartarchive.org。", "When online covers are on, album and artist names are sent to musicbrainz.org and coverartarchive.org.")) {
            GoRow(t("听歌年报", "Year in Music")) { ui.windows.add(Window.YearReport) }
            GoRow(t("投送到设备 (DLNA / Chromecast)", "Cast to device (DLNA / Chromecast)")) { ui.windows.add(Window.Cast) }
            GoRow(t("网络电台与播客…", "Radio & Podcasts…")) { ui.windows.add(Window.RadioPodcast) }
            GoRow(t("UPnP / DLNA 媒体库与接收端…", "UPnP / DLNA Media & Renderer…")) { ui.windows.add(Window.UpnpBrowse) }
            GoRow(t("局域网遥控与曲库共享…", "LAN Remote & Library Share…")) { ui.windows.add(Window.LanRemote) }
            GoRow("ListenBrainz…", if (s.listenBrainzEnabled) t("开", "On") else t("关", "Off")) { ui.windows.add(Window.ListenBrainz) }
            GoRow(t("画中画迷你模式", "Picture-in-picture")) { ui.wish(Wish.EnterPip) }
            GoRow(t("WebDAV 跨设备同步…", "WebDAV sync…")) { ui.windows.add(Window.WebDavSync) }
            GoRow(t("Last.fm 听歌统计与记录…", "Last.fm scrobbling & stats…"), if (s.lastFmEnabled) t("开", "On") else t("关", "Off")) { ui.windows.add(Window.LastFm) }
            GoRow(t("新建智能播放列表…", "New smart playlist…")) { ui.windows.add(Window.SmartPlaylistEdit(null)) }
            GoRow(t("导入 M3U 播放列表…", "Import M3U playlist…")) { ui.wish(Wish.ImportM3u) }
            GoRow(t("查找重复歌曲…", "Find duplicate songs…")) { ui.windows.add(Window.Duplicates) }
            GoRow(t("导出备份…", "Export backup…")) { ui.wish(Wish.ExportBackup) }
            GoRow(t("恢复备份…", "Restore backup…")) { ui.wish(Wish.ImportBackup) }
        }
        Block(t("关于", "About"), note = t("自动检查更新默认关闭。开启后，启动时仅向 api.github.com 查询最新版本号，不发送个人或曲库信息。", "Auto update check is off by default. When enabled, queries api.github.com on startup for the latest version number; no personal or library data is sent.")) {
            GoRow(t("版本", "Version"), com.oldplayer.app.BuildConfig.VERSION_NAME, onClick = null)
            GoRow(t("错误日志", "Error log")) { ui.windows.add(Window.ErrorLogView) }
            SwitchRow(t("启动时自动检查更新", "Auto-check for updates on launch"), s.autoCheckUpdates) { v -> changed { s.autoCheckUpdates = v } }
            GoRow(t("检查更新", "Check for updates"), ui.updater.status, onClick = ui.updater::tap)
            GoRow(t("第三方软件许可", "Third-party licences")) { ui.windows.add(Window.Licences) }
        }
    }
}

// ---- equaliser ---------------------------------------------------------------------------------

private class EqPreset(val name: String, val gains: DoubleArray)

@Composable
fun EqualizerPage() {
    val ui = LocalUi.current
    val s = ui.settings
    val d = LocalDress.current
    var on by remember { mutableStateOf(s.eqOn) }
    var levels by remember { mutableStateOf(listOf(s.eqPreamp.toDouble()) + s.eqGains.toList()) } // preamp first, then the ten bands
    val presets = remember(ui.english, ui.plugins) {
        val all = JSONArray(ui.context.assets.open("eq-presets.json").use { it.readBytes().decodeToString() })
        (0 until all.length()).map { all.getJSONObject(it) }.map { o -> EqPreset(t(o.getString("zh"), o.getString("en")), o.getJSONArray("gains").let { g -> DoubleArray(g.length()) { g.getDouble(it) } }) } + ui.music.plugins.eqPresets.map { EqPreset(it.name.toString(), it.gains) }
    }
    fun apply(keep: Boolean) {
        ui.player.engine.setEqualizer(on, levels[0], levels.drop(1).toDoubleArray())
        if (keep) { s.eqOn = on; s.eqPreamp = levels[0].toFloat(); s.eqGains = levels.drop(1).toDoubleArray() }
    }
    PageFrame(t("均衡器", "Equaliser")) {
        Block {
            SwitchRow(t("启用", "On"), on) { on = it; apply(true) }
            GoRow(t("预设", "Preset"), presets.firstOrNull { it.gains.toList() == levels.drop(1) }?.name ?: t("自定义", "Custom")) {
                ui.menu = Menu(t("预设", "Preset"), presets.map { p -> Action(p.name, on = p.gains.toList() == levels.drop(1)) {
                    levels = listOf(-maxOf(0.0, p.gains.max())) + p.gains.toList() // leave room for the boost
                    on = true
                    apply(true)
                } })
            }
        }
        Block(note = t("双击推子归零。提升频段时把前级调低一些，可以避免触发限幅。", "Double-tap a fader to centre it. Lower the preamp when you raise bands, so the limiter stays out of it.")) {
            Row(Modifier.fillMaxWidth().padding(6.dp, 12.dp)) {
                levels.forEachIndexed { i, v ->
                    val f = if (i == 0) 0.0 else Equalizer.FREQUENCIES[i - 1]
                    val name = if (i == 0) t("前级", "Pre") else if (f >= 1000) "${(f / 1000).toInt()}k" else "${f.toInt()}"
                    Column(Modifier.weight(1f), horizontalAlignment = Alignment.CenterHorizontally) {
                        Words(if (v == 0.0) "0" else "%+.1f".format(v).removeSuffix(".0"), d.value, 10.sp)
                        Fader(name, v, on, Modifier.fillMaxWidth().height(210.dp), { levels = levels.toMutableList().also { l -> l[i] = it }; apply(false) }) { apply(true) }
                        Words(name, d.text, 10.5.sp, align = TextAlign.Center)
                    }
                }
            }
        }
        val peqChanges by ui.music.changes.collectAsState()
        var peqOn by remember(peqChanges) { mutableStateOf(s.peqOn) }
        val peqBands = remember(peqChanges) { ui.music.loadPeqBands() }
        Block(t("参数均衡器 / AutoEq", "Parametric EQ / AutoEq"),
            if (peqBands.isEmpty()) t("导入 EqualizerAPO / AutoEq 的 ParametricEQ.txt 耳机校正文件。", "Import an EqualizerAPO / AutoEq ParametricEQ.txt headphone profile.")
            else t("当前：${s.peqName}（${peqBands.size} 个频段，前级 ${s.peqPreamp} dB）", "Profile: ${s.peqName} (${peqBands.size} bands, preamp ${s.peqPreamp} dB)")) {
            SwitchRow(t("启用参数均衡器", "Enable parametric EQ"), peqOn) { v ->
                peqOn = v
                ui.music.applyPeq(v, s.peqName, s.peqPreamp.toDouble(), peqBands)
            }
            GoRow(t("导入 AutoEq 参数文件 (.txt)…", "Import AutoEq file (.txt)…")) { ui.wish(Wish.ImportAutoEq) }
            if (peqBands.isNotEmpty()) GoRow(t("清除当前参数配置", "Clear profile"), danger = true) {
                peqOn = false
                ui.music.applyPeq(false, "", 0.0, emptyList())
                ui.music.changes.value++
            }
        }
    }
}

/** From -12 to +12 dB in half-decibel steps. */
@Composable
private fun Fader(name: String, value: Double, lit: Boolean, modifier: Modifier, onMove: (Double) -> Unit, onDone: () -> Unit) {
    val d = LocalDress.current
    val now by rememberUpdatedState(value)
    val move by rememberUpdatedState(onMove)
    val done by rememberUpdatedState(onDone)
    fun step(db: Double) = (Math.round(db * 2) / 2.0).coerceIn(-12.0, 12.0)
    Canvas(modifier.semantics { contentDescription = name; stateDescription = "$value dB"; progressBarRangeInfo = ProgressBarRangeInfo(value.toFloat(), -12f..12f); setProgress { move(step(it.toDouble())); done(); true } }
        .pointerInput(Unit) { detectTapGestures(onDoubleTap = { move(0.0); done() }) }
        .pointerInput(Unit) {
            var at = 0.0
            detectVerticalDragGestures({ at = now }, onDragEnd = { done() }, onDragCancel = { done() }) { c, dy -> c.consume(); at = (at - dy / (size.height - 28.dp.toPx()) * 24).coerceIn(-12.0, 12.0); move(step(at)) }
        }) {
        val pad = 14.dp.toPx()
        val w = 5.dp.toPx()
        val y = pad + (size.height - 2 * pad) * (0.5f - value.toFloat() / 24)
        drawLine(d.line, Offset(0f, center.y), Offset(size.width, center.y), 1.dp.toPx())
        drawRoundRect(glass(0x30343A, 0x70767E), Offset(center.x - w / 2, pad), Size(w, size.height - 2 * pad), CornerRadius(w / 2))
        if (lit) drawRect(d.accent, Offset(center.x - w / 4, minOf(y, center.y)), Size(w / 2, kotlin.math.abs(y - center.y)))
        val knob = Size(minOf(size.width - 3.dp.toPx(), 24.dp.toPx()), 17.dp.toPx())
        val at = Offset(center.x - knob.width / 2, y - knob.height / 2)
        val r = CornerRadius(3.dp.toPx())
        drawRoundRect(38.dark, at + Offset(0f, 1.5.dp.toPx()), knob, r)
        drawRoundRect(Brush.verticalGradient(0f to Color.White, 0.48f to color(0xC4CAD2), 0.52f to color(0x9EA6B0), 1f to color(0xE4E8EC), startY = at.y, endY = at.y + knob.height), at, knob, r)
        drawRoundRect(60.dark, at, knob, r, style = Stroke(1.dp.toPx()))
        drawRect(if (lit) d.accent else Color.Gray, Offset(at.x + 3.dp.toPx(), y - 1.dp.toPx()), Size(knob.width - 6.dp.toPx(), 2.dp.toPx()))
    }
}

// ---- servers -----------------------------------------------------------------------------------

@Composable
fun AddSourcePage() {
    val ui = LocalUi.current
    val d = LocalDress.current
    var kind by remember { mutableStateOf(SourceKind.WebDav) }
    var name by remember { mutableStateOf("") }
    var address by remember { mutableStateOf("") }
    var user by remember { mutableStateOf("") }
    var password by remember { mutableStateOf("") }
    var status by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    PageFrame(t("添加网络曲库", "Add a network library")) {
        Block(note = when {
            kind == SourceKind.Smb -> t("没有用户名时以访客身份连接。域账户写成 域\\用户名。", "Without a user name you connect as a guest. Write domain accounts as domain\\user.")
            address.trim().startsWith("http://") -> t("http 地址不加密，适合自己家里的网络。在外面使用时请换成 https。", "http is not encrypted. That is fine at home; use https elsewhere.")
            else -> null
        }) {
            PickRow(t("类型", "Kind"), kind, SourceKind.entries.map { it to it.title }) { kind = it; status = "" }
            FieldRow(t("地址", "Address"), address, when (kind) { SourceKind.WebDav -> "https://server/dav/music"; SourceKind.Subsonic -> "https://server:4533"; SourceKind.Smb -> "smb://server/music"; SourceKind.Jellyfin, SourceKind.Emby -> "http://server:8096"; SourceKind.Ftp -> "ftp://server/music"; SourceKind.Sftp -> "sftp://server/music" }, keys = KeyboardType.Uri) { address = it }
            FieldRow(t("用户名", "User"), user, t("可以留空", "optional")) { user = it }
            FieldRow(t("密码", "Password"), password, secret = true) { password = it }
            FieldRow(t("名称", "Name"), name, t("可以留空", "optional")) { name = it }
        }
        BigButton(if (busy) t("正在连接…", "Connecting…") else t("连接并添加", "Connect and add"), !busy && address.isNotBlank()) {
            busy = true
            status = ""
            scope.launch {
                try { withContext(Dispatchers.IO) { ui.music.addSource(kind, name, address, user, password) }; ui.back() }
                catch (e: IOException) { status = e.message ?: "$e" } finally { busy = false }
            }
        }
        if (status.isNotEmpty()) Words(status, if (d.phone) Color.White else d.text, 14.sp, Modifier.padding(8.dp).semantics { liveRegion = LiveRegionMode.Polite }, lines = 5)
    }
}

@Composable
fun LicencesPage() {
    val ui = LocalUi.current
    val d = LocalDress.current
    val parts = remember { try { ui.context.assets.open("licences.txt").use { it.readBytes().decodeToString() } } catch (_: IOException) { "" }.replace("\r", "").split("\n\n") }
    PageFrame(t("第三方软件许可", "Third-party licences")) { Block { for (p in parts) Words(p, d.text, 12.sp, Modifier.padding(12.dp, 6.dp), lines = 400) } }
}
