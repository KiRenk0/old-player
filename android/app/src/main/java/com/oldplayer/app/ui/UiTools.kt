package com.oldplayer.app.ui

import android.os.Build
import androidx.compose.runtime.*
import com.oldplayer.core.ErrorLog
import com.oldplayer.core.audio.*
import com.oldplayer.core.audio.CheckResult
import com.oldplayer.core.library.*
import com.oldplayer.core.sources.*
import com.oldplayer.core.t
import kotlinx.coroutines.*
import java.io.IOException
import java.security.SecureRandom

// What the pages for files do, and what they remember while the phone is turned.

class DeleteWork(val songs: List<Track>) : Window

class ConvertWork(ui: Ui, val songs: List<Track>) : Window {
    var preset by mutableStateOf(ui.convertPresets().let { all -> all.find { it.name == ui.settings.convertPreset } ?: all.first() })
    var folder by mutableStateOf(ui.settings.convertFolder)
}

class TagToolsWork(val songs: List<Track>) : Window { val steps = mutableStateListOf(TagStep(TagAction.Trim, "*")) }

class MoveWork(ui: Ui, val songs: List<Track>) : Window {
    var pattern by mutableStateOf(ui.settings.movePattern)
    var copy by mutableStateOf(false)
    var folder by mutableStateOf(ui.settings.convertFolder)
}

class CheckWork(val songs: List<Track>) : Window {
    val results = mutableStateListOf<Pair<Track, CheckResult>>()
    var onlyBad by mutableStateOf(false)
    var job by mutableStateOf<Job?>(null)
}

class CompareWork(val a: Track, val b: Track) : Window {
    var result by mutableStateOf<CompareResult?>(null)
    var progress by mutableStateOf<Double?>(null)
    var start by mutableIntStateOf(0)
    var even by mutableStateOf(true)
    var showScore by mutableStateOf(false)
    /** 0 is A, 1 is B, 2 is X, -1 nothing. */
    var hears by mutableIntStateOf(-1)
    var loading by mutableStateOf(false)
    /** Counts up with every answer, because the test itself says nothing. */
    var rounds by mutableIntStateOf(0)
    var test = fresh()
    var sound: TwoSongs? = null
    var job: Job? = null
    var loadingJob: Job? = null
    var heardX by mutableStateOf(false)
    companion object { private val random = SecureRandom(); fun fresh() = AbxTest { random.nextBoolean() } }
}

class LookupWork(chosen: List<Track>) : Window {
    val songs: List<Track> = chosen.sortedWith(compareBy({ it.discNo }, { it.trackNo }, { it.uri }))
    private fun common(of: (Track) -> String) = songs.map(of).filter { it.isNotEmpty() }.groupingBy { it }.eachCount().maxByOrNull { it.value }?.key ?: ""
    var artist by mutableStateOf(common { it.albumArtist.ifEmpty { it.artist } })
    var album by mutableStateOf(common { it.album })
    var hits by mutableStateOf<List<ReleaseHit>>(emptyList())
    var release by mutableStateOf<ReleaseInfo?>(null)
    var match by mutableStateOf(IntArray(0))
    var status by mutableStateOf("")
    var busy by mutableStateOf(false)
    var onlyEmpty by mutableStateOf(false)
    var cover by mutableStateOf(true)

    fun take(r: ReleaseInfo) {
        release = r
        match = TagLookup.match(songs, r)
        val found = match.count { it >= 0 }
        status = t("${songs.size} 个文件里有 $found 个对应上了", "$found of ${songs.size} files matched")
    }

    fun changes(i: Int): Map<String, String> {
        val r = release ?: return emptyMap()
        val at = match.getOrElse(i) { -1 }
        if (at < 0) return emptyMap()
        val old = TagFields.of(songs[i])
        return TagLookup.tagsOf(r, r.tracks[at]).filter { (name, value) -> old[name].orEmpty().let { it != value && (it.isEmpty() || !onlyEmpty) } }
    }
}

fun Ui.convertPresets() = ConvertPreset.read(settings.convertPresets).let { own -> own + ConvertPreset.usual.filter { u -> own.none { it.name == u.name } } }
    .map { if (it.exists == WhenExists.Replace) it.copy(exists = WhenExists.Skip) else it }
fun Ui.isOwnPreset(name: String) = ConvertPreset.read(settings.convertPresets).any { it.name == name }
fun Ui.keepPreset(p: ConvertPreset) { settings.convertPresets = ConvertPreset.write(ConvertPreset.read(settings.convertPresets).filter { it.name != p.name } + p); settings.convertPreset = p.name }
fun Ui.forgetPreset(name: String) { settings.convertPresets = ConvertPreset.write(ConvertPreset.read(settings.convertPresets).filter { it.name != name }) }

/** What can be done with the files of these songs. */
fun Ui.fileMenu(songs: List<Track>) {
    val own = songs.filter(::editable).distinctBy { it.uri }
    menu = Menu(t("文件工具", "File tools"), listOfNotNull(
        Action(t("转换格式…", "Convert…"), Icons.Repeat) { windows.add(ConvertWork(this, songs)) },
        Action(t("批量处理标签…", "Batch tag tools…"), Icons.Tag) { windows.add(TagToolsWork(own)) }.takeIf { own.isNotEmpty() },
        Action(t("联网查找标签…", "Look up tags…"), Icons.Search) { lookup(own) }.takeIf { own.isNotEmpty() },
        Action(t("移动或复制…", "Move or copy…"), Icons.List) { windows.add(MoveWork(this, own)) }.takeIf { own.isNotEmpty() },
        Action(t("检查完整性…", "Check for damage…"), Icons.Check) { windows.add(CheckWork(songs.filter { !it.isNetwork }.distinctBy { it.uri })) }.takeIf { songs.any { !it.isNetwork } },
        Action(t("比较这两首…", "Compare these two…"), Icons.Tune) { windows.add(CompareWork(songs[0], songs[1])) }.takeIf { songs.size == 2 },
        Action(t("删除文件…", "Delete files…"), Icons.Close, danger = true) { windows.add(DeleteWork(own)) }.takeIf { own.isNotEmpty() }))
}

// ---- converting, tags, moving ------------------------------------------------------------------

private suspend fun Ui.maySave(folder: String): Boolean = Build.VERSION.SDK_INT >= 29 || folder.isNotEmpty() || mayWrite(songsOfPath())
private fun songsOfPath() = listOf(Track(uri = "/")) // older Androids ask once for all files

fun Ui.convert(w: ConvertWork, plan: List<ConvertItem>) = forever.launch {
    if (!maySave(w.folder)) return@launch
    settings.convertPreset = w.preset.name
    settings.convertFolder = w.folder
    busy(music.tools.convert(w.songs, plan, w.preset, withContext(Dispatchers.IO) { Shelves.of(context, w.folder) }, if (w.preset.effects) music.sound.now() else null))
}

fun Ui.retag(changes: List<TagChange>) = forever.launch {
    val songs = changes.map { it.track }.distinctBy { it.uri }
    if (!mayWrite(songs)) return@launch
    val by = changes.groupBy { it.track.uri }
    busy(music.tools.retag(by.map { (uri, all) -> uri to TagEdit(all.associate { it.field to it.new }) }, by.map { (uri, all) -> uri to TagEdit(all.associate { it.field to it.old }) }))
}
fun Ui.undoTags() = forever.launch { val undo = music.tools.undoTags; if (mayWrite(undo.map { Track(uri = it.first) })) busy(music.tools.retag(undo, emptyList())) }

fun Ui.move(steps: List<MoveStep>) = forever.launch { if (mayWrite(steps.filter { it.problem == null }.map { Track(uri = it.from) })) busy(music.tools.move(steps)) }
fun Ui.copyFiles(folder: String, steps: List<MoveStep>) = forever.launch {
    if (!maySave(folder)) return@launch
    settings.convertFolder = folder
    busy(music.tools.copy(steps, withContext(Dispatchers.IO) { Shelves.of(context, folder) }))
}

/** The system's own question for what lies in its index, which puts files in its bin; ours for the rest, which are gone for good. */
fun Ui.deleteFiles(songs: List<Track>) = forever.launch {
    val (indexed, others) = songs.partition { Build.VERSION.SDK_INT >= 30 && !it.uri.startsWith("content:") }
    if (indexed.isNotEmpty()) {
        val uris = withContext(Dispatchers.IO) { indexed.mapNotNull { s -> music.tags.storeUri(s.uri)?.let { s.uri to it } } }
        if (uris.size < indexed.size) music.message(t("有文件不在系统媒体库中，已跳过", "Skipped files missing from the system library"))
        for (batch in uris.chunked(1000)) {
            val approved = CompletableDeferred<Boolean>()
            writeAsks.emit(WriteAsk(batch.map { it.second }, approved, trash = true))
            if (!approved.await()) return@launch
            withContext(Dispatchers.IO) { music.db.remove(batch.map { it.first }) }
            music.reload()
            music.message(t("已移到系统回收站", "Moved to the system bin"))
        }
    }
    if (others.isEmpty()) return@launch
    menu = Menu(t("永久删除 ${others.size} 个文件？", if (others.size == 1) "Delete 1 file for good?" else "Delete ${others.size} files for good?"), listOf(
        Action(t("删除，无法恢复", "Delete; there is no way back"), Icons.Close, danger = true) {
            forever.launch { if (others.all { it.uri.startsWith("content:") } || mayWrite(others)) busy(music.tools.delete(others.map { it.uri })) }
        }))
}

// ---- checking and comparing --------------------------------------------------------------------

private fun Ui.part(song: Track): PcmSource {
    val source = if (song.isNetwork) music.files.open(song.uri) else music.files.openStrict(song.uri)
    return if (song.isCue) Passage(source, song.cueStartMs, song.cueEndMs) else source
}

fun Ui.check(w: CheckWork) {
    w.results.clear()
    w.job = scope.launch {
        val width = Dispatchers.IO.limitedParallelism((Runtime.getRuntime().availableProcessors() / 2).coerceIn(1, 4))
        try { w.songs.map { s -> async { withContext(width) { FileCheck.run({ music.files.openStrict(s.uri) }) { isActive } }?.let { w.results.add(s to it) } } }.awaitAll() } finally { w.job = null }
    }
}

fun Ui.compare(w: CompareWork) {
    w.job?.cancel()
    w.job = scope.launch {
        w.progress = 0.0
        try { w.result = withContext(Dispatchers.IO) { BitCompare.run({ part(w.a) }, { part(w.b) }, { w.progress = it }) { isActive } } }
        catch (e: IOException) { w.result = CompareResult(0, 0, 0, 0, 0, null, 0.0, e.message ?: "$e") } finally { w.progress = null }
    }
}

/** [which] as in CompareWork.hears. */
fun Ui.hear(w: CompareWork, which: Int) {
    fun choose(s: TwoSongs) { s.playsB = which == 1 || which == 2 && !w.test.xIsA; w.hears = which; if (which == 2) w.heardX = true }
    w.sound?.let { choose(it); return }
    if (w.loading) return
    player.pause()
    w.loading = true
    w.loadingJob = scope.launch {
        try {
            val s = withContext(Dispatchers.IO) { part(w.a).use { a -> part(w.b).use { b -> TwoSongs(a, b, w.start.toDouble(), w.start.toDouble(), 20, w.even) } } }
            if (w !in windows) return@launch
            w.sound = s
            choose(s)
            s.play(settings.engine.volumeLimit.toFloat()) { message -> scope.launch { if (w.sound === s) { hush(w); music.message(message) } } }
        } catch (e: IOException) { music.message(e.message ?: "$e") } finally { if (isActive) w.loading = false }
    }
}
fun hush(w: CompareWork) { w.loadingJob?.cancel(); w.loading = false; w.sound?.close(); w.sound = null; w.hears = -1 }
fun answer(w: CompareWork, saysA: Boolean) {
    if (!w.heardX || w.rounds >= 100) return
    w.heardX = false
    w.test.answer(saysA)
    // The new X must not give itself away by staying on or changing over.
    w.sound?.playsB = false
    w.hears = if (w.sound == null) -1 else 0
    w.rounds = w.test.rounds
}

// ---- looking up --------------------------------------------------------------------------------

/** The disclosure needs more room than a menu title. No request starts when the page opens. */
fun Ui.lookup(songs: List<Track>) { windows.add(LookupWork(songs)) }

private fun Ui.ask(w: LookupWork, act: suspend () -> Unit) {
    if (w.busy || !settings.tagLookup) return
    w.busy = true
    w.status = t("正在查找…", "Searching…")
    scope.launch { try { act() } catch (e: IOException) { ErrorLog.write("lookup", e.message ?: "$e", e); w.status = e.message ?: "$e" } finally { w.busy = false } }
}

private suspend fun show(w: LookupWork, hits: List<ReleaseHit>) {
    // The right number of tracks is a better sign than the order the server has them in.
    w.hits = hits.sortedByDescending { it.tracks == w.songs.size && w.songs.size > 1 }
    w.release = null
    if (hits.isEmpty()) w.status = t("没有找到", "Nothing found") else open(w, w.hits[0].id)
}
private suspend fun open(w: LookupWork, id: String) = withContext(Dispatchers.IO) { TagLookup.release(id) }?.let(w::take)

fun Ui.searchTags(w: LookupWork) = ask(w) {
    show(w, withContext(Dispatchers.IO) { if (w.album.isNotBlank()) TagLookup.search(w.artist, w.album, w.songs.size) else if (w.songs[0].title.isNotEmpty()) TagLookup.searchSong(w.artist, w.songs[0].title) else emptyList() })
}
fun Ui.openRelease(w: LookupWork, id: String) = ask(w) { open(w, id) }

fun Ui.searchBySound(w: LookupWork) {
    if (settings.acoustIdKey.isEmpty()) {
        windows.add(Window.Name(t("AcoustID 密钥", "AcoustID key"), "", t("应用密钥", "Application key"), t("在 acoustid.org 登录后可以免费申请。", "Free from acoustid.org after signing in.")) { settings.acoustIdKey = it; searchBySound(w) })
        return
    }
    ask(w) {
        // A few songs are enough to know the album; the release most of them are on comes first.
        val votes = LinkedHashMap<String, Int>()
        var best: SoundHit? = null
        for (s in w.songs.take(4)) {
            val found = withContext(Dispatchers.IO) { TagLookup.bySound(settings.acoustIdKey, music.files.open(s.uri).use { it.fingerprint(s.cueStartMs / 1000.0) }, (s.durationMs / 1000).toInt()) }
            if (best == null) best = found.firstOrNull()
            for (id in found.flatMap { it.releaseIds }.distinct()) votes[id] = (votes[id] ?: 0) + 1
            delay(350) // three questions a second are allowed
        }
        val hits = votes.entries.sortedByDescending { it.value }.take(5).mapNotNull { (id, n) -> withContext(Dispatchers.IO) { TagLookup.release(id) }?.let { ReleaseHit(it.id, it.title, it.artist, it.date, it.country, "", it.tracks.size, n) } }
        show(w, hits.ifEmpty { best?.let { withContext(Dispatchers.IO) { TagLookup.searchSong(it.artist, it.title) } } ?: emptyList() })
    }
}

fun Ui.takeTags(w: LookupWork) = forever.launch {
    if (!settings.tagLookup) return@launch
    val r = w.release ?: return@launch
    val edits = w.songs.indices.filter { w.match[it] >= 0 }.map { w.songs[it] to w.changes(it) }
    val picture = if (!w.cover) null else try { withContext(Dispatchers.IO) { TagLookup.cover(r.id) } } catch (_: IOException) { null } // the tags are worth having without it
    val todo = edits.filter { it.second.isNotEmpty() || picture != null }
    if (todo.isEmpty() || !mayWrite(todo.map { it.first })) return@launch
    busy(music.tools.retag(todo.map { (s, tags) -> s.uri to TagEdit(tags, picture) }, todo.map { (s, tags) -> TagFields.of(s).let { old -> s.uri to TagEdit(tags.keys.associateWith { old[it].orEmpty() }) } }))
    covers.forget()
}
