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
fun TagsPage(songs: List<Track>) {
    val ui = LocalUi.current
    val d = LocalDress.current
    val touched = remember { mutableStateMapOf<String, String>() }
    var noCover by remember { mutableStateOf(false) }
    var lyrics by remember { mutableStateOf("") }
    LaunchedEffect(Unit) {
        ui.picked = null
        if (songs.size == 1) lyrics = withContext(Dispatchers.IO) { ui.music.files.lyrics(songs[0]) } ?: ""
    }
    val new = ui.picked
    val image = remember(new) { new?.let { b -> BitmapFactory.decodeByteArray(b, 0, b.size, BitmapFactory.Options().apply { inSampleSize = if (b.size > 2_000_000) 4 else 1 }) }?.asImageBitmap() }
    val ready = touched.isNotEmpty() || image != null || noCover
    PageFrame(t("编辑标签", "Edit tags"), if (ready) t("保存", "Save") to {
        ui.saveTags(songs, TagEdit(touched.toMap(), if (noCover) ByteArray(0) else if (image != null) new else null))
        ui.back()
    } else null) {
        Block(note = if (songs.size == 1) Track.nameOf(songs[0].uri) else t("${songs.size} 个文件。没有改动的项目会保持各文件原来的值。", "${songs.size} files. Fields you leave alone keep each file's own value.")) {
            Row(Modifier.fillMaxWidth().underline(d.line).padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(96.dp).border(1.dp, 38.dark)) {
                    if (image != null || noCover) Canvas(Modifier.fillMaxSize()) { sleeve(image, Offset.Zero, size) } else Cover(songs[0], Covers.MIDDLE, Modifier.fillMaxSize())
                }
                Column(Modifier.weight(1f).padding(start = 12.dp)) {
                    BigButton(t("选择封面…", "Choose a cover…")) { noCover = false; ui.wish(Wish.PickImage) }
                    BigButton(t("去掉封面", "Remove the cover"), danger = true) { ui.picked = null; noCover = true }
                }
            }
            @Composable fun field(key: String, label: String, keys: KeyboardType = KeyboardType.Text, value: (Track) -> String) {
                val values = remember { songs.map(value).distinct().take(2) }
                FieldRow(label, touched[key] ?: values.singleOrNull() ?: "", if (values.size > 1 && key !in touched) t("各文件不同", "different in each file") else "", keys = keys) { touched[key] = it }
            }
            val number = KeyboardType.Number
            field(TagEdit.TITLE, t("标题", "Title")) { it.title }
            field(TagEdit.ARTIST, t("艺术家", "Artist")) { it.artist }
            field(TagEdit.ALBUM, t("专辑", "Album")) { it.album }
            field(TagEdit.ALBUM_ARTIST, t("专辑艺术家", "Album artist")) { it.albumArtist }
            field(TagEdit.GENRE, t("流派", "Genre")) { it.genre }
            field(TagEdit.COMPOSER, t("作曲", "Composer")) { it.composer }
            field(TagEdit.YEAR, t("年份", "Year"), number) { if (it.year > 0) "${it.year}" else "" }
            field(TagEdit.TRACK, t("音轨号", "Track"), number) { if (it.trackNo > 0) "${it.trackNo}" else "" }
            field(TagEdit.DISC, t("碟号", "Disc"), number) { if (it.discNo > 0) "${it.discNo}" else "" }
            if (songs.size == 1) FieldRow(t("歌词", "Lyrics"), touched[TagEdit.LYRICS] ?: lyrics, tall = true) { touched[TagEdit.LYRICS] = it }
        }
        Words(t("多个艺术家之间用“ / ”隔开。修改先写进副本，确认还能播放后才替换原文件。", "Separate several artists with \" / \". Changes go into a copy first, which replaces the file only once it is known to play."), d.note, 12.sp, Modifier.padding(horizontal = 8.dp), lines = 4)
    }
}

private val patterns = listOf("{track} {title}", "{track} - {artist} - {title}", "{artist} - {title}", "{disc}-{track} {title}", "{title}")

/** Shows every new name before anything is renamed. */
@Composable
fun RenamePage(songs: List<Track>) {
    val ui = LocalUi.current
    val d = LocalDress.current
    var pattern by remember { mutableStateOf(patterns[0]) }
    val steps = remember(pattern) { TagWriter.plan(songs, pattern) }
    val good = steps.count { it.problem == null }
    PageFrame(t("按标签改文件名", "Rename from tags")) {
        Block(note = t("可用的项目：{track} {disc} {title} {artist} {album} {year}。旁边的歌词文件不会一起改名。", "You can use {track} {disc} {title} {artist} {album} {year}. Lyric files beside the songs keep their names.")) {
            FieldRow(t("格式", "Pattern"), pattern) { pattern = it }
            PickRow(t("常用格式", "Common patterns"), pattern, patterns.map { it to it }) { pattern = it }
        }
        BigButton(t("改名 $good 个文件", "Rename $good files"), good > 0) { ui.rename(songs, steps); ui.back() }
        if (ui.music.undoNames.isNotEmpty()) BigButton(t("撤销上次改名（${ui.music.undoNames.size} 个）", "Undo the last renaming (${ui.music.undoNames.size})")) { val undo = ui.music.undoNames; val from = undo.map { it.from }.toSet(); ui.rename(ui.tracks.filter { it.uri in from }, undo); ui.back() }
        Spacer(Modifier.height(10.dp))
        Block(t("预览", "Preview"), if (steps.isEmpty()) t("文件名已经符合这个格式", "The names already look like this") else null) {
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
    PageFrame(w.title, if (text.isNotBlank()) t("完成", "Done") to { w.done(text.trim()); ui.back() } else null) { Block { FieldRow(t("名称", "Name"), text) { text = it } } }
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

    LaunchedEffect(editingId) {
        if (editingId != null) {
            val sp = withContext(Dispatchers.IO) { ui.music.db.smartPlaylists().firstOrNull { it.id == editingId } } ?: return@LaunchedEffect
            val spec = SmartSpec.parse(sp.rulesJson)
            name = sp.name
            matchAll = spec.matchAll
            sortBy = spec.sortBy
            sortDesc = spec.sortDesc
            limit = spec.limit.toString()
            rules = spec.rules.ifEmpty { listOf(SmartRule("rating", ">=", "4")) }
        }
    }

    val spec = SmartSpec(matchAll, rules.filter { it.value.isNotBlank() }, sortBy, sortDesc, limit.toIntOrNull()?.coerceAtLeast(0) ?: 0)
    val previewCount = remember(spec, ui.tracks) { SmartPlaylistEngine.evaluate(ui.tracks, spec).size }

    PageFrame(
        if (editingId == null) t("新建智能播放列表", "New smart playlist") else t("编辑智能播放列表", "Edit smart playlist"),
        if (name.isNotBlank()) t("保存", "Save") to {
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
                if (rules.size > 1) GoRow(t("删除此条件", "Remove rule"), danger = true) {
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
