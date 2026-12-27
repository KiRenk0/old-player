package com.oldplayer.app.skins

import android.graphics.BitmapFactory
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.runtime.*
import androidx.compose.ui.*
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.*
import com.oldplayer.app.ui.*
import com.oldplayer.app.ui.Window
import com.oldplayer.core.library.*
import com.oldplayer.core.t
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/** Edits one or many files. Only fields the user touched are written. */
@Composable
fun TagsPage(w: Window.Tags) {
    val songs = w.songs
    val ui = LocalUi.current
    val d = LocalDress.current
    val touched = w.edits
    var lyrics by remember { mutableStateOf("") }
    LaunchedEffect(Unit) {
        if (!w.opened) { ui.picked = null; w.opened = true }
        if (songs.size == 1) lyrics = withContext(Dispatchers.IO) { ui.music.files.lyrics(songs[0]) } ?: ""
    }
    val new = ui.picked
    val image = remember(new) { new?.let { b -> BitmapFactory.decodeByteArray(b, 0, b.size, BitmapFactory.Options().apply { inSampleSize = if (b.size > 2_000_000) 4 else 1 }) }?.asImageBitmap() }
    val ready = touched.isNotEmpty() || image != null || w.noCover
    PageFrame(t("编辑标签", "Edit tags"), if (ready) t("保存", "Save") to {
        ui.saveTags(songs, TagEdit(touched.toMap(), if (w.noCover) ByteArray(0) else if (image != null) new else null))
        ui.back()
    } else null) {
        Block(note = if (songs.size == 1) Track.nameOf(songs[0].uri) else t("${songs.size} 个文件。没有改动的项目会保持各文件原来的值。", "${songs.size} files. Fields you leave alone keep each file's own value.")) {
            Row(Modifier.fillMaxWidth().underline(d.line).padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(96.dp).border(1.dp, 38.dark)) {
                    if (image != null || w.noCover) Canvas(Modifier.fillMaxSize()) { sleeve(image, Offset.Zero, size) } else Cover(songs[0], Covers.MIDDLE, Modifier.fillMaxSize())
                }
                Column(Modifier.weight(1f).padding(start = 12.dp)) {
                    BigButton(t("选择封面…", "Choose a cover…")) { w.noCover = false; ui.wish(Wish.PickImage) }
                    BigButton(t("去掉封面", "Remove the cover"), danger = true) { ui.picked = null; w.noCover = true }
                }
            }
            @Composable fun field(key: String, label: String, keys: KeyboardType = KeyboardType.Text, value: (Track) -> String) {
                val values = remember(key) { songs.map(value).distinct().take(2) }
                FieldRow(label, touched[key] ?: values.singleOrNull() ?: "", if (values.size > 1 && key !in touched) t("各文件不同", "different in each file") else "", keys = keys) { touched[key] = it }
            }
            val number = KeyboardType.Number
            field(TagEdit.TITLE, t("标题", "Title")) { it.title }
            field(TagEdit.ARTIST, t("艺术家", "Artist")) { it.artist }
            field(TagEdit.ALBUM, t("专辑", "Album")) { it.album }
            field(TagEdit.ALBUM_ARTIST, t("专辑艺术家", "Album artist")) { it.albumArtist }
            field(TagEdit.GENRE, t("流派", "Genre")) { it.genre }
            field(TagEdit.COMPOSER, t("作曲", "Composer")) { it.composer }
            field(TagEdit.YEAR, t("日期", "Date")) { it.tags["DATE"] ?: if (it.year > 0) "${it.year}" else "" }
            field(TagEdit.TRACK, t("音轨号", "Track"), number) { if (it.trackNo > 0) "${it.trackNo}" else "" }
            field(TagEdit.DISC, t("碟号", "Disc"), number) { if (it.discNo > 0) "${it.discNo}" else "" }
            for (name in w.extras) field(name, name) { it.tags[name].orEmpty() }
            GoRow(t("添加自定义字段…", "Add a custom field…")) {
                val used = w.extras + listOf(TagEdit.TITLE, TagEdit.ARTIST, TagEdit.ALBUM, TagEdit.ALBUM_ARTIST, TagEdit.YEAR, TagEdit.TRACK, TagEdit.DISC, TagEdit.COMPOSER, TagEdit.GENRE, TagEdit.LYRICS)
                ui.windows.add(Window.Name(t("添加字段", "Add a field"), "", t("字段名", "Field"), "MOOD, LABEL, COMMENT…", check = { text ->
                    val key = TagFields.nameOf(text)
                    when {
                        key in used -> t("字段已存在", "That field already exists")
                        !TagFields.valid(key) -> t("字段名只能使用字母、数字、空格、下划线和连字符", "Use letters, digits, spaces, underscores and hyphens")
                        else -> null
                    }
                }) { w.extras.add(TagFields.nameOf(it)) })
            }
            if (songs.size == 1) FieldRow(t("歌词", "Lyrics"), touched[TagEdit.LYRICS] ?: lyrics, tall = true) { touched[TagEdit.LYRICS] = it }
        }
        Words(t("多个艺术家之间用“ / ”隔开。修改先写进副本，确认还能播放后才替换原文件。", "Separate several artists with \" / \". Changes go into a copy first, which replaces the file only once it is known to play."), d.note, 12.sp, Modifier.padding(horizontal = 8.dp), lines = 4)
    }
}

private val patterns = listOf("{track} {title}", "{track} - {artist} - {title}", "{artist} - {title}", "{disc}-{track} {title}", "{title}", "[%tracknumber%. ]%title%")

/** Shows every new name before anything is renamed. */
@Composable
fun RenamePage(songs: List<Track>) {
    val ui = LocalUi.current
    val d = LocalDress.current
    var pattern by remember { mutableStateOf(patterns[0]) }
    // A pattern that is still being typed may make no sense yet.
    val (steps, problem) = remember(pattern) { try { TagWriter.plan(songs, pattern) to null } catch (e: PatternException) { emptyList<RenameStep>() to e.message } }
    val good = steps.count { it.problem == null }
    PageFrame(t("按标签改文件名", "Rename from tags")) {
        Block(note = t("可用的项目：{track} {disc} {title} {artist} {album} {year}，或标题格式，例如 [%tracknumber%. ]%title%。旁边的歌词文件不会一起改名。", "You can use {track} {disc} {title} {artist} {album} {year}, or title formatting such as [%tracknumber%. ]%title%. Lyric files beside the songs keep their names.")) {
            FieldRow(t("格式", "Pattern"), pattern) { pattern = it }
            PickRow(t("常用格式", "Common patterns"), pattern, patterns.map { it to it }) { pattern = it }
        }
        BigButton(t("改名 $good 个文件", "Rename $good files"), good > 0) { ui.rename(songs, steps); ui.back() }
        if (ui.music.undoNames.isNotEmpty()) BigButton(t("撤销上次改名（${ui.music.undoNames.size} 个）", "Undo the last renaming (${ui.music.undoNames.size})")) { val undo = ui.music.undoNames; val from = undo.map { it.from }.toSet(); ui.rename(ui.music.tracks.value.orEmpty().filter { it.uri in from }, undo); ui.back() }
        Spacer(Modifier.height(10.dp))
        Block(t("预览", "Preview"), if (problem != null) "⚠ $problem" else if (steps.isEmpty()) t("文件名已经符合这个格式", "The names already look like this") else null) {
            for (s in steps.take(300)) Column(Modifier.fillMaxWidth().underline(d.line).padding(12.dp, 7.dp)) {
                Words(Track.nameOf(s.from), d.dim, 12.sp)
                Words(s.name + (s.problem?.let { "  ⚠ $it" } ?: ""), if (s.problem == null) d.text else color(0xC8372A), 14.sp, lines = 2)
            }
            if (steps.size > 300) Words(t("还有 ${steps.size - 300} 个", "${steps.size - 300} more"), d.dim, 12.sp, Modifier.padding(12.dp))
        }
    }
}

@Composable
fun NamePage(w: Window.Name) {
    val ui = LocalUi.current
    var text by remember { mutableStateOf(w.text) }
    val problem = remember(text) { if (text.isBlank()) null else w.check?.invoke(text.trim()) }
    PageFrame(w.title, if (text.isNotBlank() && problem == null) t("完成", "Done") to { w.done(text.trim()); ui.back() } else null) { Block(note = problem?.let { "⚠ $it" } ?: w.note) { FieldRow(w.label ?: t("名称", "Name"), text, tall = w.tall) { text = it } } }
}

@Composable
fun SmartPlaylistPage(editingId: Long?) {
    val ui = LocalUi.current
    val d = LocalDress.current
    var name by remember { mutableStateOf("") }
    var matchAll by remember { mutableStateOf(true) }
    var sortBy by remember { mutableStateOf("") }
    var sortDesc by remember { mutableStateOf(false) }
    var limit by remember { mutableStateOf("0") }
    var rules by remember { mutableStateOf(listOf(SmartRule("rating", ">=", "4"))) }
    var query by remember { mutableStateOf("") }

    LaunchedEffect(editingId) {
        if (editingId != null) {
            val sp = withContext(Dispatchers.IO) { ui.music.db.smartPlaylists().firstOrNull { it.id == editingId } } ?: return@LaunchedEffect
            val spec = SmartSpec.parse(sp.rulesJson)
            name = sp.name
            matchAll = spec.matchAll
            sortBy = spec.sortBy
            sortDesc = spec.sortDesc
            limit = spec.limit.toString()
            query = spec.query
            rules = spec.rules.ifEmpty { if (spec.query.isBlank()) listOf(SmartRule("rating", ">=", "4")) else emptyList() }
        }
    }

    val spec = SmartSpec(matchAll, rules.filter { it.value.isNotBlank() }, sortBy, sortDesc, limit.toIntOrNull()?.coerceAtLeast(0) ?: 0, query.trim())
    val problem = remember(query, ui.tracks) { TrackQuery.parse(query.trim(), TrackQuery.namesIn(ui.tracks)).error }
    val previewCount = remember(spec, ui.tracks) { SmartPlaylistEngine.evaluate(ui.tracks, spec).size }

    PageFrame(
        if (editingId == null) t("新建智能播放列表", "New smart playlist") else t("编辑智能播放列表", "Edit smart playlist"),
        if (name.isNotBlank() && problem == null) t("保存", "Save") to {
            val json = spec.toJson()
            ui.forever.launch(Dispatchers.IO) {
                if (editingId == null) ui.music.db.createSmartPlaylist(name.trim(), json)
                else ui.music.db.updateSmartPlaylist(editingId, name.trim(), json)
                ui.music.changes.update { it + 1 }
            }
            ui.back()
        } else null,
    ) {
        Block(t("快速预设", "Quick presets")) {
            for (preset in SmartPlaylistPresets.all) {
                GoRow(t(preset.zh, preset.en)) {
                    name = t(preset.zh, preset.en)
                    matchAll = preset.spec.matchAll
                    sortBy = preset.spec.sortBy
                    sortDesc = preset.spec.sortDesc
                    limit = preset.spec.limit.toString()
                    rules = preset.spec.rules
                    query = preset.spec.query
                }
            }
        }
        Block(t("基本设置", "General"), t("当前匹配 $previewCount 首歌曲", "$previewCount matching songs now")) {
            FieldRow(t("名称", "Name"), name) { name = it }
            PickRow(t("匹配方式", "Match"), matchAll, listOf(true to t("符合全部条件", "All rules"), false to t("符合任意条件", "Any rule"))) { matchAll = it }
            PickRow(t("排序", "Sort"), sortBy, listOf(
                "" to t("默认", "Default"), "title" to t("标题", "Title"), "artist" to t("艺术家", "Artist"),
                "year" to t("年份", "Year"), "added" to t("添加时间", "Date added"), "plays" to t("播放次数", "Plays"), "rating" to t("星级", "Rating"),
            )) { sortBy = it }
            SwitchRow(t("降序", "Descending"), sortDesc) { sortDesc = it }
            FieldRow(t("上限（0 不限）", "Limit (0 = all)"), limit, keys = KeyboardType.Number) { limit = it }
        }
        Block(t("查询", "Search"), problem?.let { "⚠ $it" } ?: t("可以留空。歌曲要同时符合查询和下面的条件，例如：genre HAS rock AND play_count GREATER 5 SORT BY %year%", "May be empty. Songs must match this and the rules below, for example: genre HAS rock AND play_count GREATER 5 SORT BY %year%")) {
            FieldRow(t("查询", "Search"), query) { query = it }
        }
        rules.forEachIndexed { idx, r ->
            val numeric = SmartPlaylistEngine.isNumeric(r.field)
            val ops = if (numeric) SmartPlaylistEngine.numericOps else SmartPlaylistEngine.textOps
            Block(t("条件 ${idx + 1}", "Rule ${idx + 1}")) {
                PickRow(t("字段", "Field"), r.field, SmartPlaylistEngine.fields.map { it.field to t(it.zh, it.en) }) { f ->
                    val newOp = if (SmartPlaylistEngine.isNumeric(f)) ">=" else "contains"
                    rules = rules.toMutableList().also { it[idx] = r.copy(field = f, op = newOp) }
                }
                PickRow(t("比较", "Operator"), r.op, ops) { op ->
                    rules = rules.toMutableList().also { it[idx] = r.copy(op = op) }
                }
                FieldRow(t("值", "Value"), r.value, keys = if (numeric) KeyboardType.Number else KeyboardType.Text) { v ->
                    rules = rules.toMutableList().also { it[idx] = r.copy(value = v) }
                }
                if (rules.size > 1 || query.isNotBlank()) GoRow(t("删除此条件", "Remove rule"), danger = true) {
                    rules = rules.toMutableList().also { it.removeAt(idx) }
                }
            }
        }
        BigButton(t("添加条件", "Add rule")) { rules = rules + SmartRule("genre", "contains", "") }
        if (editingId != null) BigButton(t("删除智能列表", "Delete smart playlist"), danger = true) {
            ui.forever.launch(Dispatchers.IO) { ui.music.db.deleteSmartPlaylist(editingId); ui.music.changes.update { it + 1 } }
            ui.open(null)
            ui.back()
        }
    }
}

@Composable
fun DuplicatesPage() {
    val ui = LocalUi.current
    val d = LocalDress.current
    val groups = remember(ui.tracks) { DuplicateFinder.find(ui.tracks) }
    PageFrame(t("查找重复歌曲", "Find duplicates")) {
        if (groups.isEmpty()) {
            Block { Words(t("没有找到重复歌曲", "No duplicate songs found"), d.dim, 15.sp, Modifier.padding(16.dp)) }
        } else {
            Words(t("找到 ${groups.size} 组重复歌曲", "Found ${groups.size} duplicate groups"), d.note, 13.sp, Modifier.padding(8.dp, 0.dp, 8.dp, 10.dp))
            for (g in groups) {
                Block("${g.recommended.displayTitle} — ${g.recommended.displayArtist}", g.reason) {
                    for (song in g.tracks) {
                        val keep = song === g.recommended
                        val meta = listOfNotNull(
                            song.codec.uppercase().takeIf { it.isNotEmpty() },
                            "${song.bitDepth} bit".takeIf { song.bitDepth > 0 },
                            "${song.sampleRate / 1000.0} kHz".takeIf { song.sampleRate > 0 },
                            "${song.bitRate} kbps".takeIf { song.bitRate > 0 },
                            song.durationText,
                            if (keep) t("推荐保留", "Keep") else null,
                        ).joinToString(" · ")
                        GoRow(meta, Track.nameOf(song.uri)) {
                            ui.menu = Menu(song.displayTitle, listOf(
                                Action(t("播放", "Play"), Icons.Play) { ui.play(listOf(song), 0) },
                                Action(t("从曲库移除", "Remove from library"), Icons.Close, danger = true) { ui.removeFromLibrary(song) },
                            ))
                        }
                    }
                }
            }
        }
    }
}

/** Leads to the folders where QQ Music, NetEase and others keep downloads. Android lets the user, not the app, open them. */
@Composable
fun StreamingPage() {
    val ui = LocalUi.current
    val counts = remember(ui.tracks) { ui.tracks.filter { !it.isNetwork }.groupingBy { StreamingDownloads.placeOf(android.net.Uri.decode(it.uri))?.id }.eachCount() }
    PageFrame(t("流媒体下载", "Streaming downloads")) {
        Block(t("选择软件", "Choose the app"), t("点一个软件，会在它常用的下载位置打开文件夹选择器，再点“使用此文件夹”。如果位置不对，请在那个软件的设置里查看下载目录。文件留在原处，不会被移动或修改。",
            "Tap an app: the folder picker opens where it usually keeps downloads, then tap “Use this folder”. If that is not the place, look up the download folder in that app's settings. Files stay where they are, unchanged.")) {
            for (app in StreamingDownloads.apps.filter { it.places.isNotEmpty() }) {
                val n = counts[app.id] ?: 0
                GoRow(app.name, if (n > 0) t("曲库里有 $n 首", if (n == 1) "1 song here" else "$n songs here") else "") {
                    val storage = android.os.Environment.getExternalStorageDirectory()
                    ui.askForFolder(app.places.firstOrNull { java.io.File(storage, it).isDirectory } ?: app.places[0])
                }
            }
            GoRow(t("其他文件夹…", "Another folder…")) { ui.askForFolder() }
        }
        Block(t("哪些能播放", "What can be played"), t("Old Player 不解密任何文件。扫描时遇到加密文件，会告诉你有多少个、来自哪个软件。",
            "Old Player decrypts nothing. When a scan meets protected files, it tells you how many there are and which app they belong to.")) {
            GoRow(t("可以播放", "Playable"), "MP3, FLAC, M4A, OGG…", onClick = null)
            GoRow(t("只能在原来的软件里播放", "Only in their own app"), "ncm, mflac, mgg, kgm, kwm…", onClick = null)
            GoRow("YouTube Music", t("离线内容读不到；导出的歌曲可以", "Offline songs are out of reach; exported ones work"), onClick = null)
        }
    }
}

@Composable
fun ErrorLogPage() {
    val ui = LocalUi.current
    val d = LocalDress.current
    var text by remember { mutableStateOf(com.oldplayer.core.ErrorLog.readAll()) }
    PageFrame(t("错误日志", "Error log")) {
        Block(note = t("日志仅保存在本机，不会自动发送。只有在你点击“分享日志”后才会交给其他应用。", "Logs stay on this phone and are never sent automatically. They only leave the app when you tap Share.")) {
            Words(text.ifBlank { t("暂无错误记录。", "No errors recorded yet.") }, d.text, 11.5.sp, Modifier.padding(12.dp), lines = 200)
        }
        BigButton(t("分享日志", "Share log"), text.isNotBlank()) {
            val send = android.content.Intent(android.content.Intent.ACTION_SEND).apply {
                type = "text/plain"
                putExtra(android.content.Intent.EXTRA_SUBJECT, "Old Player error log")
                putExtra(android.content.Intent.EXTRA_TEXT, text)
                addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK)
            }
            ui.context.startActivity(android.content.Intent.createChooser(send, t("分享错误日志", "Share error log")).addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK))
        }
        BigButton(t("清空日志", "Clear log"), text.isNotBlank(), danger = true) {
            com.oldplayer.core.ErrorLog.clear()
            text = ""
        }
    }
}

@Composable
fun YearReportPage() {
    val ui = LocalUi.current
    val d = LocalDress.current
    val thisYear = remember { java.util.Calendar.getInstance().get(java.util.Calendar.YEAR) }
    var years by remember { mutableStateOf(listOf(thisYear)) }
    var selectedYear by remember { mutableIntStateOf(thisYear) }
    var preview by remember { mutableStateOf<android.graphics.Bitmap?>(null) }

    LaunchedEffect(selectedYear) {
        withContext(Dispatchers.IO) {
            val av = ui.music.db.availableYears().toMutableList().apply { if (thisYear !in this) add(0, thisYear) }
            val data = com.oldplayer.core.library.YearReport.build(ui.music.db, selectedYear)
            val bmp = YearReportRenderer.render(data)
            withContext(Dispatchers.Main) { years = av; preview = bmp }
        }
    }

    PageFrame(t("听歌年报", "Year in Music")) {
        Block {
            PickRow(t("年份", "Year"), selectedYear, years.map { it to "$it" }) { selectedYear = it }
        }
        preview?.let { bmp ->
            androidx.compose.foundation.Image(
                bmp.asImageBitmap(), t("听歌年报预览", "Year in Music preview"),
                Modifier.fillMaxWidth().padding(vertical = 10.dp).height(460.dp),
            )
            BigButton(t("保存为 PNG 图片…", "Save PNG image…")) {
                ui.saveYearReport(YearReportRenderer.toPng(bmp), selectedYear)
            }
        }
    }
}

@Composable
fun CastPage() {
    val ui = LocalUi.current
    val d = LocalDress.current
    var devices by remember { mutableStateOf<List<com.oldplayer.core.cast.CastDevice>>(emptyList()) }
    var active by remember { mutableStateOf<com.oldplayer.core.cast.CastDevice?>(null) }
    var status by remember { mutableStateOf(t("点击“搜索设备”查找局域网中的 DLNA 或 Chromecast 设备。", "Tap Scan to find DLNA or Chromecast devices on your LAN.")) }
    var manualIp by remember { mutableStateOf("") }
    var scanning by remember { mutableStateOf(false) }
    val server = remember { com.oldplayer.core.cast.CastMediaServer() }
    val chromecast = remember { com.oldplayer.core.cast.ChromecastCaster() }
    val scope = rememberCoroutineScope()
    DisposableEffect(Unit) { onDispose { chromecast.close(); server.close() } }

    PageFrame(t("投送到设备", "Cast to device")) {
        Block(note = t("仅在点击搜索时扫描局域网；会临时开启随机令牌 HTTP 服务供设备读取当前歌曲。", "Scans your LAN only when you tap Scan. Starts a temporary token-protected local HTTP server for the current song.")) {
            FieldRow(t("手动 IP", "Manual IP"), manualIp, "192.168.1.50") { manualIp = it }
            if (manualIp.isNotBlank()) GoRow(t("添加 Chromecast", "Add Chromecast"), manualIp.trim()) {
                val ip = manualIp.trim()
                devices = devices + com.oldplayer.core.cast.CastDevice("cast:$ip", "Chromecast ($ip)", com.oldplayer.core.cast.CastKind.Chromecast, ip)
                manualIp = ""
            }
        }
        BigButton(if (scanning) t("正在搜索…", "Scanning…") else t("搜索设备", "Scan"), !scanning) {
            scanning = true
            status = t("正在搜索局域网设备…", "Scanning LAN…")
            scope.launch(Dispatchers.IO) {
                val found = com.oldplayer.core.cast.DlnaCaster.discover(2500) + com.oldplayer.core.cast.ChromecastCaster.discover(2500)
                withContext(Dispatchers.Main) {
                    devices = found
                    scanning = false
                    status = if (found.isEmpty()) t("未找到设备，可手动输入 IP。", "No devices found. Try entering an IP manually.") else t("找到 ${found.size} 台设备。", "Found ${found.size} device(s).")
                }
            }
        }
        Words(status, d.note, 12.5.sp, Modifier.padding(8.dp, 6.dp), lines = 4)
        if (devices.isNotEmpty()) Block(t("可用设备", "Available devices")) {
            for (dev in devices) GoRow(dev.name, "${dev.kind.name} · ${dev.address}") {
                val track = ui.track
                if (track == null) { status = t("当前没有歌曲", "No song selected"); return@GoRow }
                if (track.isNetwork) { status = t("目前仅支持投送本地歌曲", "Only local songs can be cast"); return@GoRow }
                status = t("正在投送到 ${dev.name}…", "Casting to ${dev.name}…")
                scope.launch(Dispatchers.IO) {
                    try {
                        val size = try { ui.context.contentResolver.openAssetFileDescriptor(android.net.Uri.parse(track.uri), "r")?.use { it.length } ?: 0L } catch (_: Exception) { java.io.File(track.uri).let { if (it.exists()) it.length() else 0L } }
                        val url = server.setTrack(Track.nameOf(track.uri), size) {
                            if (track.uri.startsWith("content:")) ui.context.contentResolver.openInputStream(android.net.Uri.parse(track.uri))!! else java.io.FileInputStream(track.uri)
                        }
                        ui.player.pause()
                        if (dev.kind == com.oldplayer.core.cast.CastKind.Dlna) com.oldplayer.core.cast.DlnaCaster.castTrack(dev, url, track)
                        else chromecast.castTrack(dev, url, track)
                        withContext(Dispatchers.Main) { active = dev; status = t("正在 ${dev.name} 上播放", "Playing on ${dev.name}") }
                    } catch (e: Exception) {
                        withContext(Dispatchers.Main) { status = t("投送失败：${e.message}", "Cast failed: ${e.message}") }
                    }
                }
            }
        }
        active?.let { dev ->
            Block(t("远程控制", "Remote control")) {
                GoRow(t("暂停", "Pause")) { scope.launch(Dispatchers.IO) { try { if (dev.kind == com.oldplayer.core.cast.CastKind.Dlna) com.oldplayer.core.cast.DlnaCaster.pause(dev) else chromecast.pause() } catch (_: Exception) {} } }
                GoRow(t("继续播放", "Resume")) { scope.launch(Dispatchers.IO) { try { if (dev.kind == com.oldplayer.core.cast.CastKind.Dlna) com.oldplayer.core.cast.DlnaCaster.resume(dev) else chromecast.resume() } catch (_: Exception) {} } }
                GoRow(t("停止投送", "Stop"), danger = true) { scope.launch(Dispatchers.IO) { try { if (dev.kind == com.oldplayer.core.cast.CastKind.Dlna) com.oldplayer.core.cast.DlnaCaster.stop(dev) else chromecast.stop() } catch (_: Exception) {}; withContext(Dispatchers.Main) { active = null } } }
            }
        }
    }
}

@Composable
fun WebDavSyncPage() {
    val ui = LocalUi.current
    val d = LocalDress.current
    val s = ui.settings
    var url by remember { mutableStateOf(s.syncUrl) }
    var user by remember { mutableStateOf(s.syncUser) }
    var password by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    var status by remember { mutableStateOf(if (s.lastSyncAt > 0) t("上次同步完成", "Previously synced") else t("将播放列表、喜欢、评分和播放次数同步到你自己的 WebDAV 目录。", "Syncs playlists, favorites, ratings and play counts via your own WebDAV folder.")) }
    val scope = rememberCoroutineScope()

    PageFrame(t("WebDAV 跨设备同步", "WebDAV sync")) {
        Block(note = t("密码用手机密钥库加密保存，不经过任何第三方服务器。", "Passwords are stored encrypted with the phone's key store. Nothing passes through our servers.")) {
            FieldRow(t("目录地址", "Folder URL"), url, "https://server/dav/oldplayer-sync", keys = KeyboardType.Uri) { url = it }
            FieldRow(t("用户名", "User"), user) { user = it }
            FieldRow(t("密码", "Password"), password, secret = true) { password = it }
        }
        BigButton(if (busy) t("正在同步…", "Syncing…") else t("立即同步", "Sync now"), !busy && url.isNotBlank()) {
            busy = true
            status = t("正在同步…", "Syncing…")
            scope.launch(Dispatchers.IO) {
                try {
                    val r = ui.music.syncWebDav(url.trim(), user.trim(), password)
                    withContext(Dispatchers.Main) {
                        status = t("同步完成：${r.tracksMerged} 首曲目、${r.playlistsMerged} 个列表、${r.historyAdded} 条记录", "Synced: ${r.tracksMerged} tracks, ${r.playlistsMerged} playlists, ${r.historyAdded} history rows")
                    }
                } catch (e: Exception) {
                    com.oldplayer.core.ErrorLog.write("sync", e.message ?: "$e", e)
                    withContext(Dispatchers.Main) { status = t("同步失败：${e.message}", "Sync failed: ${e.message}") }
                } finally {
                    withContext(Dispatchers.Main) { busy = false }
                }
            }
        }
        Words(status, d.note, 12.5.sp, Modifier.padding(8.dp, 6.dp), lines = 4)
    }
}

@Composable
fun LastFmPage() {
    val ui = LocalUi.current
    val d = LocalDress.current
    val s = ui.settings
    var enabled by remember { mutableStateOf(s.lastFmEnabled) }
    var nowPlaying by remember { mutableStateOf(s.lastFmNowPlaying) }
    var apiKey by remember { mutableStateOf(s.lastFmApiKey) }
    var apiSecret by remember { mutableStateOf("") }
    var username by remember { mutableStateOf(s.lastFmUsername) }
    var password by remember { mutableStateOf("") }
    var sessionKey by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    var status by remember { mutableStateOf("") }
    val pendingCount = remember(ui.music.changes.collectAsState().value) { ui.music.lastFm.pendingCount }
    val scope = rememberCoroutineScope()

    PageFrame("Last.fm") {
        Block(note = t(
            "开启后，歌曲标题、艺术家、专辑与播放时间会发送到 ws.audioscrobbler.com。可在 last.fm/api/account/create 申请 API Key。密码仅用于登录获取 Session Key，不会保存；API Secret 和 Session Key 使用手机密钥库加密保存。",
            "When enabled, song title, artist, album and timestamp are sent to ws.audioscrobbler.com. Create an API key at last.fm/api/account/create. Your password is only sent once to obtain a session key and is never stored; API Secret and Session Key are encrypted with the phone's key store.",
        )) {
            SwitchRow(t("启用 Last.fm 听歌记录", "Enable Last.fm scrobbling"), enabled) { enabled = it }
            SwitchRow(t("同时同步“正在播放”状态", "Also send “Now playing”"), nowPlaying) { nowPlaying = it }
            FieldRow("API Key", apiKey, "", keys = KeyboardType.Ascii) { apiKey = it }
            FieldRow("API Secret", apiSecret, if (s.lastFmApiSecret.isNotEmpty()) t("已保存（留空保留）", "Saved (blank keeps)") else "", secret = true) { apiSecret = it }
            FieldRow(t("用户名", "Username"), username) { username = it }
            FieldRow(t("密码（登录用）", "Password (sign-in)"), password, secret = true) { password = it }
            FieldRow("Session Key", sessionKey, if (s.lastFmSessionKey.isNotEmpty()) t("已保存（留空保留）", "Saved (blank keeps)") else "", secret = true) { sessionKey = it }
        }
        BigButton(t("保存设置", "Save settings"), !busy) {
            ui.music.saveLastFm(enabled, nowPlaying, apiKey, apiSecret, username, sessionKey)
            apiSecret = ""
            sessionKey = ""
            status = t("Last.fm 设置已保存。", "Last.fm settings saved.")
        }
        BigButton(if (busy) t("正在登录…", "Signing in…") else t("登录获取会话", "Sign in"), !busy) {
            busy = true
            status = t("正在登录 Last.fm…", "Signing in to Last.fm…")
            scope.launch(Dispatchers.IO) {
                try {
                    val (_, resolved) = ui.music.signInLastFm(apiKey, apiSecret, username, password)
                    withContext(Dispatchers.Main) {
                        username = resolved
                        apiSecret = ""
                        password = ""
                        sessionKey = ""
                        status = t("已登录 Last.fm：$resolved", "Signed in to Last.fm: $resolved")
                    }
                } catch (e: Exception) {
                    com.oldplayer.core.ErrorLog.write("lastfm", e.message ?: "$e", e)
                    withContext(Dispatchers.Main) { status = t("登录失败：${e.message}", "Sign-in failed: ${e.message}") }
                } finally {
                    withContext(Dispatchers.Main) { busy = false }
                }
            }
        }
        Block(t("队列与账号", "Queue & account")) {
            GoRow(t("待补发记录", "Queued scrobbles"), "$pendingCount") {
                if (busy) return@GoRow
                busy = true
                scope.launch(Dispatchers.IO) {
                    try {
                        val r = ui.music.flushLastFm()
                        withContext(Dispatchers.Main) {
                            status = if (!r.error.isNullOrEmpty()) t("补发失败：${r.error}", "Flush failed: ${r.error}")
                            else t("已补发 ${r.submitted} 条，待发 ${r.remaining} 条", "Submitted ${r.submitted}, ${r.remaining} pending")
                        }
                    } finally { withContext(Dispatchers.Main) { busy = false } }
                }
            }
            GoRow(t("退出登录并清除密钥", "Sign out & clear credentials"), danger = true) {
                ui.music.signOutLastFm()
                enabled = false
                apiSecret = ""
                username = ""
                password = ""
                sessionKey = ""
                status = t("已退出 Last.fm 登录", "Signed out of Last.fm")
            }
        }
        if (status.isNotEmpty()) Words(status, d.note, 12.5.sp, Modifier.padding(8.dp, 6.dp), lines = 4)
    }
}
