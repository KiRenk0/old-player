package com.oldplayer.app.skins

import androidx.compose.foundation.layout.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.oldplayer.app.ui.*
import com.oldplayer.app.ui.Window
import com.oldplayer.core.audio.CheckVerdict
import com.oldplayer.core.audio.FileFormat
import com.oldplayer.core.audio.ReplayGainMode
import com.oldplayer.core.library.*
import com.oldplayer.core.t
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import java.util.Locale
import kotlin.math.log10

private const val SHOWN = 200

/** Two lines about one file: what it is and what becomes of it. */
@Composable
private fun FromTo(from: String, to: String, problem: String?) {
    val d = LocalDress.current
    Column(Modifier.fillMaxWidth().underline(d.line).padding(12.dp, 7.dp)) {
        Words(from, d.dim, 12.sp)
        Words(to, d.text, 14.sp, lines = 5)
        if (problem != null) Words("⚠ $problem", color(0xC8372A), 13.sp, lines = 5)
    }
}
@Composable private fun More(n: Int) { if (n > SHOWN) Words(t("还有 ${n - SHOWN} 个", "${n - SHOWN} more"), LocalDress.current.dim, 12.sp, Modifier.padding(12.dp)) }
private fun quality(q: String) = when (q.firstOrNull()) { null -> "—"; 'L' -> t("压缩级别 ${q.drop(1)}", "Compression ${q.drop(1)}"); 'V' -> "VBR $q"; 'Q' -> t("质量 ${q.drop(1)}", "Quality ${q.drop(1)}"); else -> "$q kbps" }

@Composable
private fun FolderRow(folder: String, choose: (String) -> Unit) {
    val ui = LocalUi.current
    GoRow(t("保存到", "Save in"), Shelves.nameOf(folder)) {
        ui.menu = Menu(t("保存到", "Save in"), listOf(
            Action(Shelves.nameOf(""), Icons.Note, on = folder.isEmpty()) { choose("") },
            Action(t("选择文件夹…", "Choose a folder…"), Icons.List, on = folder.isNotEmpty()) { ui.onShelf = choose; ui.wish(Wish.PickShelf) }))
    }
}

@Composable
fun ConvertPage(w: ConvertWork) {
    val ui = LocalUi.current
    val p = w.preset
    // Looking whether names are taken may ask a card or a server.
    val folder = w.folder
    var plan by remember(p, folder) { mutableStateOf<List<ConvertItem>>(emptyList()) }
    var problem by remember(p, folder) { mutableStateOf<String?>(null) }
    LaunchedEffect(p, folder) {
        delay(200)
        try {
            plan = withContext(Dispatchers.IO) {
                val shelf = Shelves.of(ui.context, folder)
                if (p.merge && !shelf.supportsCue) throw PatternException(t("合并前请先选择保存 CUE 的文件夹", "Choose a folder before merging with a CUE sheet"))
                Converter.plan(w.songs, p, shelf::has)
            }
        } catch (e: PatternException) { problem = e.message }
        catch (e: java.io.IOException) { problem = e.message }
        catch (_: SecurityException) { problem = t("请重新选择文件夹", "Choose the folder again") }
    }
    val ready = plan.count { it.problem == null }
    PageFrame(t("转换格式", "Convert")) {
        Block(t("预设", "Preset")) {
            val all = ui.convertPresets()
            PickRow(t("预设", "Preset"), p.name, (all.map { it.name } + p.name).distinct().map { it to it }) { name -> all.find { it.name == name }?.let { w.preset = it } }
            GoRow(t("把现在的设置保存为预设…", "Keep these settings as a preset…")) { ui.windows.add(Window.Name(t("保存预设", "Keep preset"), p.name) { name -> w.preset = w.preset.copy(name = name); ui.keepPreset(w.preset) }) }
            if (ui.isOwnPreset(p.name)) GoRow(t("删除这个预设", "Delete this preset"), danger = true) { ui.forgetPreset(p.name); w.preset = ui.convertPresets().first() }
        }
        Block(t("格式", "Format")) {
            PickRow(t("格式", "Format"), p.format, FileFormat.entries.map { it to it.shown }) { w.preset = p.copy(format = it, quality = "", bits = if (p.bits in it.bits) p.bits else 0) }
            if (p.format.qualities.size > 1) PickRow(t("质量", "Quality"), p.format.quality(p.quality), p.format.qualities.map { it to quality(it) }) { w.preset = p.copy(quality = it) }
            if (p.format.isLossless) PickRow(t("位深", "Bit depth"), p.bits, listOf(0 to t("同原文件", "As in the source")) + p.format.bits.map { it to if (it == 32) t("32 位浮点", "32-bit float") else t("$it 位", "$it-bit") }) { w.preset = p.copy(bits = it) }
            PickRow(t("采样率", "Sample rate"), p.rate, listOf(0 to t("同原文件", "As in the source")) + listOf(44100, 48000, 88200, 96000, 176400, 192000).filter { p.format.fitRate(it) == it }.map { it to "${"%.1f".format(Locale.ROOT, it / 1000.0).removeSuffix(".0")} kHz" }) { w.preset = p.copy(rate = it) }
            PickRow(t("声道", "Channels"), p.channels, listOf(0 to t("同原文件", "As in the source"), 2 to t("立体声", "Stereo"), 1 to t("单声道", "Mono"))) { w.preset = p.copy(channels = it) }
        }
        Block(t("内容", "Contents")) {
            SwitchRow(t("标签和歌词", "Tags and lyrics"), p.tags) { w.preset = p.copy(tags = it) }
            SwitchRow(t("封面", "Cover"), p.cover) { w.preset = p.copy(cover = it) }
            SwitchRow(t("应用当前的音效和均衡器", "Apply the effects and equalisers in use"), p.effects) { w.preset = p.copy(effects = it) }
            PickRow(t("调整响度", "Even out loudness"), p.gain, listOf(ReplayGainMode.Off to t("不调整", "As it is"), ReplayGainMode.Track to t("按单曲", "By song"), ReplayGainMode.Album to t("按专辑", "By album"))) { w.preset = p.copy(gain = it) }
            if (w.songs.size > 1 || p.merge) SwitchRow(t("合并为一个文件，并生成 CUE", "One file for all, with a CUE sheet"), p.merge) { w.preset = p.copy(merge = it) }
        }
        Block(t("文件", "Files"), problem?.let { "⚠ $it" } ?: t("标题格式，“/”分出文件夹，例如 %album artist%/%album%/%tracknumber% %title%。CUE 只能保存到自己选的文件夹。", "Title formatting; “/” makes folders, such as %album artist%/%album%/%tracknumber% %title%. CUE sheets need a folder of your own choice.")) {
            FolderRow(w.folder) { w.folder = it }
            if (!p.merge) FieldRow(t("文件名", "File name"), p.pattern) { w.preset = p.copy(pattern = it) }
            PickRow(t("已有同名文件", "Existing files"), p.exists, listOf(WhenExists.Skip to t("跳过", "Skip"), WhenExists.Number to t("加编号", "Number"))) { w.preset = p.copy(exists = it) }
        }
        BigButton(t("转换为 $ready 个文件", if (ready == 1) "Make 1 file" else "Make $ready files"), ready > 0) { if (w.preset == p && w.folder == folder) { ui.convert(w, plan); ui.back() } }
        Words(t("转换后会读回检查，无损格式逐位核对。请在转换结束前保持应用打开。", "Every new file is read back and checked, lossless ones bit for bit. Keep the app open until it is done."), LocalDress.current.note, 12.sp, Modifier.padding(8.dp), lines = 4)
        Block(t("预览", "Preview")) {
            if (p.merge) plan.singleOrNull()?.let { FromTo("CUE", it.to.substringBeforeLast('.') + ".cue", it.problem) }
            for (i in plan.take(SHOWN)) FromTo(if (p.merge) t("${w.songs.size} 首歌曲", "${w.songs.size} songs") else "${i.track.displayTitle} – ${i.track.displayArtist}", i.to, i.problem)
            More(plan.size)
        }
    }
}

private val actions get() = listOf(TagAction.Set to t("设为", "Set"), TagAction.Guess to t("从文件名读取", "Read from file name"), TagAction.Replace to t("替换文字", "Replace text"), TagAction.Number to t("自动编号", "Number"),
    TagAction.Case to t("改大小写", "Change case"), TagAction.Trim to t("整理空格", "Tidy spaces"), TagAction.Remove to t("删除字段", "Remove field"), TagAction.Keep to t("只保留这些字段", "Keep only these fields"))

@Composable
fun TagToolsPage(w: TagToolsWork) {
    val ui = LocalUi.current
    val steps = w.steps.toList()
    val (changes, problem) = remember(steps) { try { TagScript.run(w.songs, steps) to null } catch (e: PatternException) { emptyList<TagChange>() to e.message } }
    val files = changes.map { it.track.uri }.distinct().size
    PageFrame(t("批量处理标签", "Batch tag tools"), if (files > 0) t("写入", "Write") to { ui.retag(changes); ui.back() } else null) {
        Block(note = t("按顺序处理 ${w.songs.size} 个文件。字段填 * 表示全部字段。", "Works through the steps for ${w.songs.size} files. A field of * means all of them.")) {
            GoRow(t("使用保存的脚本…", "Use a saved script…"), "${ui.settings.tagScripts.size}") {
                val all = ui.settings.tagScripts
                ui.menu = Menu(t("脚本", "Scripts"), all.keys.sorted().map { name -> Action(name, Icons.Lyrics) { w.steps.clear(); w.steps.addAll(TagScript.read(all.getValue(name))) } } +
                    all.keys.sorted().map { name -> Action(t("删除“$name”", "Delete “$name”"), Icons.Close, danger = true) { ui.settings.tagScripts = all - name } })
            }
            GoRow(t("保存这个脚本…", "Keep this script…")) { ui.windows.add(Window.Name(t("保存脚本", "Keep script"), "") { ui.settings.tagScripts = ui.settings.tagScripts + (it to TagScript.write(w.steps)) }) }
            if (ui.music.tools.undoTags.isNotEmpty()) GoRow(t("撤销上次写入（${ui.music.tools.undoTags.size} 个文件）", "Undo the last writing (${ui.music.tools.undoTags.size} files)")) { ui.undoTags(); ui.back() }
        }
        steps.forEachIndexed { i, s ->
            Block(t("第 ${i + 1} 步", "Step ${i + 1}")) {
                fun set(n: TagStep) { w.steps[i] = n }
                PickRow(t("动作", "Action"), s.action, actions) { a ->
                    set(TagStep(a, when (a) { TagAction.Trim, TagAction.Case, TagAction.Replace -> "*"; TagAction.Number -> TagFields.TRACK; else -> if (s.field == "*" || s.field.isEmpty()) TagFields.TITLE else s.field },
                        when (a) { TagAction.Guess -> "%artist% - %title%"; TagAction.Number -> "1"; TagAction.Set -> "%title%"; TagAction.Keep -> "TITLE; ARTIST; ALBUM; ALBUMARTIST; TRACKNUMBER; DISCNUMBER; DATE; GENRE"; else -> "" },
                        when (a) { TagAction.Case -> "title"; TagAction.Number -> "album"; else -> "" }))
                }
                if (s.action != TagAction.Guess && s.action != TagAction.Keep) {
                    FieldRow(t("字段", "Field"), s.field) { set(s.copy(field = it)) }
                    PickRow(t("常用字段", "Common fields"), TagFields.nameOf(s.field), (if (s.action == TagAction.Set || s.action == TagAction.Number) emptyList() else listOf("*" to t("全部字段", "All fields"))) + TagFields.known.map { it to it }) { set(s.copy(field = it)) }
                }
                when (s.action) {
                    TagAction.Set -> FieldRow(t("内容", "Text"), s.text, "%title%") { set(s.copy(text = it)) }
                    TagAction.Guess -> FieldRow(t("文件名格式", "Pattern"), s.text, "%artist%/%album%/%tracknumber% - %title%") { set(s.copy(text = it)) }
                    TagAction.Keep -> FieldRow(t("字段", "Fields"), s.text) { set(s.copy(text = it)) }
                    TagAction.Replace -> { FieldRow(t("查找", "Find"), s.text) { set(s.copy(text = it)) }; FieldRow(t("替换为", "Replace with"), s.with) { set(s.copy(with = it)) } }
                    TagAction.Number -> {
                        FieldRow(t("从几开始", "Start at"), s.text, keys = KeyboardType.Number) { set(s.copy(text = it)) }
                        PickRow(t("重新编号", "Start over"), s.with, listOf("" to t("不重新开始", "Never"), "album" to t("每张专辑", "For each album"), "disc" to t("每张碟", "For each disc"))) { set(s.copy(with = it)) }
                    }
                    TagAction.Case -> PickRow(t("改成", "Into"), s.with, listOf("title" to t("每个词首字母大写", "Every Word"), "first" to t("只有第一个字母大写", "First letter only"), "upper" to t("全部大写", "ALL CAPITALS"), "lower" to t("全部小写", "all small"))) { set(s.copy(with = it)) }
                    else -> { }
                }
                if (i > 0) GoRow(t("上移", "Move up")) { w.steps.add(i - 1, w.steps.removeAt(i)) }
                GoRow(t("删除这一步", "Remove this step"), danger = true) { w.steps.removeAt(i) }
            }
        }
        BigButton(t("添加步骤", "Add a step")) { w.steps.add(TagStep(TagAction.Set, TagFields.TITLE, "%title%")) }
        Block(t("预览", "Preview"), problem?.let { "⚠ $it" } ?: if (changes.isEmpty()) t("没有需要改动的标签", "No tags would change") else t("$files 个文件，${changes.size} 处改动", "${changes.size} changes in $files files")) {
            for (c in changes.take(SHOWN)) FromTo("${Track.nameOf(c.track.uri)} · ${c.field}: ${c.old.ifEmpty { "—" }}", c.new.ifEmpty { t("（删除）", "(removed)") }, null)
            More(changes.size)
        }
    }
}

@Composable
fun MovePage(w: MoveWork) {
    val ui = LocalUi.current
    val pattern = w.pattern
    val copy = w.copy
    val folder = w.folder
    var steps by remember(pattern, copy, folder) { mutableStateOf<List<MoveStep>>(emptyList()) }
    var problem by remember(pattern, copy, folder) { mutableStateOf<String?>(null) }
    LaunchedEffect(pattern, copy, folder) {
        delay(200)
        try { steps = withContext(Dispatchers.IO) {
            if (copy) FileMover.copyPlan(w.songs, pattern, Shelves.of(ui.context, folder)) else ui.music.tools.mover.plan(w.songs, pattern)
        } } catch (e: PatternException) { problem = e.message }
        catch (e: java.io.IOException) { problem = e.message }
        catch (_: SecurityException) { problem = t("请重新选择文件夹", "Choose the folder again") }
    }
    val good = steps.count { it.problem == null }
    PageFrame(t("移动或复制文件", "Move or copy files")) {
        Block(note = problem?.let { "⚠ $it" } ?: if (w.copy) t("副本放进选定的文件夹，原文件不动。", "Copies go into the folder you choose; the originals stay.")
            else t("歌曲在它所在的曲库文件夹里移动：系统音乐列表里的歌在“音乐”文件夹内，自己选的文件夹里的歌留在那个文件夹内。旁边的歌词和封面图片不会一起移动。", "Songs move within the folder of their library: those from the system's list inside Music, the others inside the folder you picked. Lyric and picture files beside them stay.")) {
            FieldRow(t("路径格式", "Path pattern"), w.pattern) { w.pattern = it }
            SwitchRow(t("复制，保留原文件", "Copy and keep the originals"), w.copy) { w.copy = it }
            if (w.copy) FolderRow(w.folder) { w.folder = it }
        }
        val action = if (copy) t("复制 $good 首", "Copy $good") else t("移动 $good 首", "Move $good")
        BigButton(action, good > 0) {
            if (w.pattern == pattern && w.copy == copy && w.folder == folder) {
                ui.settings.movePattern = pattern
                if (copy) ui.copyFiles(folder, steps) else ui.move(steps)
                ui.back()
            }
        }
        val copies = ui.music.tools.undoCopies
        if (copies.isNotEmpty() && copy) BigButton(t("撤销上次复制（${copies.size} 首）", "Undo last copy (${copies.size})")) {
            ui.menu = Menu(t("仅移除内容未改动的副本", "Only unchanged copies will be removed"), listOf(
                Action(t("撤销复制", "Undo copy"), Icons.Close, danger = true) { ui.busy(ui.music.tools.undoCopy()); ui.back() }))
        }
        val undo = ui.music.tools.undoMoves
        if (undo.isNotEmpty() && !w.copy) BigButton(t("撤销上次移动（${undo.size} 首）", "Undo the last move (${undo.size})")) { ui.move(undo); ui.back() }
        Block(t("预览", "Preview"), if (steps.isEmpty() && problem == null) t("文件已经在该在的位置", "The files are where they should be") else null) {
            for (s in steps.take(SHOWN)) FromTo(ui.music.tools.mover.placeOf(s.from) ?: Track.plain(s.from), s.to.ifEmpty { Track.nameOf(s.from) }, s.problem)
            More(steps.size)
        }
    }
}

@Composable
fun CheckPage(w: CheckWork) {
    val ui = LocalUi.current
    DisposableEffect(w) { onDispose { if (w !in ui.windows) w.job?.cancel() } }
    val bad = w.results.count { it.second.verdict != CheckVerdict.Good }
    PageFrame(t("检查文件完整性", "Check files")) {
        Block(note = t("完整解码每个文件，不改动它们。FLAC 还会核对文件内的 MD5；其他格式只能发现无法解码或缺失的部分。", "Decodes every file completely and changes none. FLAC files are also compared with the MD5 inside them; in other formats only parts that do not decode or are missing can be found.")) {
            GoRow(t("已检查", "Checked"), "${w.results.size} / ${w.songs.size}", onClick = null)
            GoRow(t("有问题", "With problems"), "$bad", onClick = null)
            SwitchRow(t("只显示有问题的", "Only those with problems"), w.onlyBad) { w.onlyBad = it }
        }
        if (w.job != null) BigButton(t("停止", "Stop")) { w.job?.cancel() } else BigButton(t("开始检查", "Start")) { ui.check(w) }
        Block(t("结果", "Results")) {
            val shown = w.results.filter { !w.onlyBad || it.second.verdict != CheckVerdict.Good }
            for ((s, r) in shown.sortedBy { it.second.verdict == CheckVerdict.Good }.take(SHOWN)) {
                val verdict = when (r.verdict) { CheckVerdict.Good -> t("完好", "Good"); CheckVerdict.Damaged -> t("损坏", "Damaged"); CheckVerdict.Short -> t("不完整", "Cut short"); CheckVerdict.Unreadable -> t("无法读取", "Unreadable") }
                FromTo(Track.nameOf(s.uri), if (r.verdict == CheckVerdict.Good) listOf(verdict, r.detail).filter { it.isNotEmpty() }.joinToString(" · ") else verdict, r.detail.takeIf { r.verdict != CheckVerdict.Good })
            }
            More(shown.size)
        }
    }
}

@Composable
fun ComparePage(w: CompareWork) {
    val ui = LocalUi.current
    val d = LocalDress.current
    DisposableEffect(w) { onDispose { if (w !in ui.windows) { hush(w); w.job?.cancel() } } }
    fun about(s: Track) = "${s.displayTitle} – ${s.displayArtist}" to listOfNotNull(s.codec.ifEmpty { null }, "${s.bitDepth} bit".takeIf { s.bitDepth > 0 }, "${s.sampleRate / 1000.0} kHz".takeIf { s.sampleRate > 0 }, "${s.bitRate} kbps".takeIf { s.bitRate > 0 }).joinToString(" · ")
    PageFrame(t("比较两首歌曲", "Compare two songs")) {
        Block { for ((name, s) in listOf("A" to w.a, "B" to w.b)) about(s).let { (title, facts) -> FromTo("$name · $facts", title, null) } }
        Block(t("逐位比较", "Bit for bit")) {
            val r = w.result
            val text = w.progress?.let { t("正在比较 ${(it * 100).toInt()}%", "Comparing ${(it * 100).toInt()}%") } ?: when {
                r == null -> t("还没有比较", "Not compared yet")
                r.problem != null -> r.problem!!
                r.same -> t("完全相同：${r.compared} 个采样逐一相等。", "Identical: all ${r.compared} samples are the same.")
                r.sameMusic && r.offset != 0 -> t("声音相同，但 B 比 A ${if (r.offset > 0) "晚" else "早"}开始 ${kotlin.math.abs(r.offset)} 个采样。", "The music is the same, but B starts ${kotlin.math.abs(r.offset)} samples ${if (r.offset > 0) "later" else "earlier"} than A.")
                r.sameMusic -> t("声音相同，但长度不同：${r.framesA} 和 ${r.framesB} 个采样。", "The music is the same, but the lengths differ: ${r.framesA} and ${r.framesB} samples.")
                else -> "%.1f".format(Locale.ROOT, 20 * log10(maxOf(r.peak, 1e-9))).let { db -> Track.formatTime(((r.firstAt ?: 0.0) * 1000).toLong()).let { at ->
                    t("不同：${r.compared} 个采样里有 ${r.different} 个不相等，第一处在 $at，最大相差 $db dBFS。", "Different: ${r.different} of ${r.compared} samples, first at $at, by up to $db dBFS.") } }
            }
            Words(text, d.text, 14.sp, Modifier.padding(12.dp), lines = 5)
        }
        BigButton(t("开始比较", "Compare"), w.progress == null) { hush(w); ui.compare(w) }
        Block(t("盲听测试 (ABX)", "Blind test (ABX)"), t("X 随机是 A 或 B。随时切换着听，再判断 X 是哪一个，至少做 10 轮。靠猜的机会低于 5% 时，才能说确实听得出区别。", "X is A or B, by chance. Switch between them as you like and say which one it is, for ten rounds or more. Only when guessing would do as well less than 5% of the time is there a difference you can hear.")) {
            val last = (minOf(w.a.durationMs, w.b.durationMs) / 1000 - 5).toInt().coerceAtLeast(0)
            PickRow(t("从这里开始", "Start at"), w.start, (0..last step maxOf(5, last / 20)).map { it to Track.formatTime(it * 1000L) }) { w.start = it; hush(w) }
            SwitchRow(t("让两首一样响", "Make both equally loud"), w.even) { w.even = it; hush(w) }
            SwitchRow(t("显示成绩（建议做完再看）", "Show the score (better at the end)"), w.showScore) { w.showScore = it }
            GoRow(t("完成的轮数", "Rounds done"), "${w.rounds}" + if (!w.showScore || w.rounds == 0) "" else "%.1f".format(Locale.ROOT, w.test.chance * 100).let { t("，对 ${w.test.right}，猜中的机会 $it%", ", ${w.test.right} right, by chance $it%") }, onClick = null)
        }
        Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(8.dp)) {
            for ((i, name) in listOf("A", "B", "X").withIndex()) Box(Modifier.weight(1f)) { BigButton(if (w.hears == i) "▶ $name" else name, !w.loading) { ui.hear(w, i) } }
        }
        Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(8.dp)) {
            Box(Modifier.weight(1f)) { BigButton(t("X 就是 A", "X is A"), w.heardX && w.rounds < 100) { answer(w, true) } }
            Box(Modifier.weight(1f)) { BigButton(t("X 就是 B", "X is B"), w.heardX && w.rounds < 100) { answer(w, false) } }
        }
        BigButton(t("停止播放", "Stop"), w.hears >= 0 || w.loading) { hush(w) }
        BigButton(t("重新开始测试", "Start the test over"), w.rounds > 0) { w.test = CompareWork.fresh(); w.rounds = 0; w.heardX = false; hush(w) }
    }
}

@Composable
fun LookupPage(w: LookupWork) {
    val ui = LocalUi.current
    var allowed by remember(w) { mutableStateOf(ui.settings.tagLookup || w.release != null) }
    if (!allowed) {
        PageFrame(t("联网查找标签", "Look up tags")) {
            Block(t("将发送什么", "What is sent")) {
                Words(t("查找时会把艺术家、专辑和歌名发给 musicbrainz.org，封面来自 coverartarchive.org。按声纹识别时，声纹和时长会发送到 acoustid.org，不发送音频。可以在设置里关闭。",
                    "Search sends artist, album and title to musicbrainz.org. Covers come from coverartarchive.org. Recognition sends a fingerprint and duration to acoustid.org. Audio stays on this device. You can disable lookup in Settings."), LocalDress.current.text, 15.sp, Modifier.padding(12.dp), lines = 20)
            }
            BigButton(t("同意并开启", "Agree and switch on")) { ui.settings.tagLookup = true; allowed = true }
        }
        return
    }
    val r = w.release
    PageFrame(t("联网查找标签", "Look up tags"), if (r != null && !w.busy && w.match.any { it >= 0 }) t("写入", "Write") to { ui.takeTags(w); ui.back() } else null) {
        Block(note = w.status.ifEmpty { t("从 MusicBrainz 查找。专辑留空时按第一首歌的标题查找。", "Searches MusicBrainz. Without an album it goes by the title of the first song.") }) {
            FieldRow(t("艺术家", "Artist"), w.artist) { w.artist = it }
            FieldRow(t("专辑", "Album"), w.album) { w.album = it }
        }
        BigButton(t("查找", "Search"), !w.busy) { ui.searchTags(w) }
        BigButton(t("按声纹识别", "Recognise by sound"), !w.busy) { ui.searchBySound(w) }
        if (w.hits.isNotEmpty()) Block(t("找到的版本", "Releases found")) {
            for (h in w.hits) GoRow((if (h.id == r?.id) "✓ " else "") + "${h.title} – ${h.artist}", listOf(h.date, h.country, h.format, if (h.tracks > 0) t("${h.tracks} 首", "${h.tracks} tracks") else "").filter { it.isNotEmpty() }.joinToString(" · ")) { ui.openRelease(w, h.id) }
        }
        if (r != null) {
            Block(t("写入什么", "What to write")) {
                SwitchRow(t("只补空缺的标签", "Only fill in what is missing"), w.onlyEmpty) { w.onlyEmpty = it }
                SwitchRow(t("也写入封面", "Cover as well"), w.cover) { w.cover = it }
            }
            Block(t("预览", "Preview")) {
                w.songs.take(SHOWN).forEachIndexed { i, s ->
                    val track = r.tracks.getOrNull(w.match.getOrElse(i) { -1 })
                    FromTo(Track.nameOf(s.uri), if (track == null) t("（没有对应的曲目）", "(no track like it)") else "${track.disc}-${"%02d".format(track.no)} ${track.title}  ·  " + w.changes(i).keys.joinToString(", ").ifEmpty { t("没有改动", "no changes") }, null)
                }
            }
        }
    }
}


@Composable
fun DeletePage(w: DeleteWork) {
    val ui = LocalUi.current
    val d = LocalDress.current
    PageFrame(t("删除文件", "Delete files")) {
        Block(t("请核对以下文件", "Review these files"), t("系统媒体库的回收站需要系统确认。其他文件会被永久删除。", "Android asks before moving indexed files to the bin. Other files are deleted permanently.")) {
            for (song in w.songs) {
                val trash = android.os.Build.VERSION.SDK_INT >= 30 && !song.uri.startsWith("content:")
                Column(Modifier.fillMaxWidth().underline(d.line).padding(12.dp, 7.dp)) {
                    Words(Track.plain(song.uri), d.text, 14.sp, lines = 12)
                    Words(if (trash) t("系统回收站", "System bin") else t("永久删除", "Delete permanently"), d.dim, 12.sp)
                }
            }
        }
        BigButton(t("确认删除 ${w.songs.size} 个文件…", "Confirm deletion (${w.songs.size})…"), danger = true) { ui.back(); ui.deleteFiles(w.songs) }
    }
}
