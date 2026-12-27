package com.oldplayer.core

import com.oldplayer.core.audio.*
import com.oldplayer.core.library.*
import kotlinx.coroutines.*
import java.io.File
import java.io.IOException
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReferenceArray

/** Work on files: converting, moving, deleting, scripts. One job at a time, along with scans; the functions return false when one is running. */
class Toolbox(private val context: android.content.Context, private val music: Music) {
    private val files get() = music.files
    val mover = FileMover(context, music.tags)

    /** The effects and equalisers in use. */
    fun scene(sound: SoundPreset?) = object : ConvertScene {
        override fun open(t: Track): PcmSource = if (t.isNetwork) files.open(t.uri) else files.openStrict(t.uri)
        override fun encoder(file: File, spec: EncodeSpec): PcmSink = AudioEncoder(file.path, spec)
        override fun reader(file: File): PcmSource = Decoder(android.os.ParcelFileDescriptor.open(file, android.os.ParcelFileDescriptor.MODE_READ_ONLY), file.name, true)
        override fun cover(t: Track) = try { files.cover(t.uri) } catch (_: IOException) { null }
        override fun lyrics(t: Track) = (if (t.id > 0) music.db.ownLyrics(t.id) else null) ?: if (t.isNetwork || t.isCue) null else try { files.open(t.uri).use { SongFiles.lyricsIn(it.tags()) } } catch (_: IOException) { null }
        override fun tags(t: Track) = music.tags.readAll(t).filterKeys { it != "LYRICS" }
        override fun write(file: File, edit: TagEdit) = music.tags.writeNew(file, edit)
        override val sound = sound
        override fun impulse(file: String, rate: Int) = music.sound.impulse(file, rate)
    }

    fun convert(songs: List<Track>, plan: List<ConvertItem>, preset: ConvertPreset, shelf: Shelf, sound: SoundPreset?) = music.work(t("正在转换…", "Converting…")) {
        val todo = plan.filter { it.problem == null }
        val converter = Converter(scene(sound), File(context.cacheDir, "convert").apply { deleteRecursively() }, shelf)
        val part = AtomicReferenceArray(Array(todo.size) { 0.0 })
        val done = AtomicInteger()
        val made = java.util.Collections.synchronizedList(ArrayList<String>())
        val troubles = java.util.Collections.synchronizedList(ArrayList<String>())
        fun progress(i: Int, v: Double) {
            part.set(i, v)
            val all = (0 until todo.size).sumOf { part.get(it) } / todo.size
            music.say(t("正在转换 ${done.get()} / ${todo.size}（${(all * 100).toInt()}%）", "Converting ${done.get()} of ${todo.size} (${(all * 100).toInt()}%)"), false)
        }
        // More at once only makes the phone hot.
        val width = Dispatchers.IO.limitedParallelism((Runtime.getRuntime().availableProcessors() / 2).coerceIn(1, 4))
        todo.mapIndexed { i, item -> async(width) {
            try {
                val r = if (preset.merge) converter.merge(item.to, songs, preset, { progress(i, it) }) { isActive } else converter.one(item, preset, { progress(i, it) }) { isActive }
                made.add(r.uri)
            } catch (e: Converter.Stopped) { ensureActive() } catch (e: IOException) { ErrorLog.write("convert", "${item.to}: ${e.message}", e); troubles.add("${item.to}：${e.message}") }
            done.incrementAndGet()
            progress(i, 1.0)
        } }.awaitAll()
        music.lookAgain()
        music.message(t("已生成 ${made.size} 个文件", if (made.size == 1) "Made 1 file" else "Made ${made.size} files") + if (troubles.isEmpty()) "" else "\n" + troubles.take(3).joinToString("\n"))
    }

    /** Writes different tags into each file. [undo] is what takes them back. */
    fun retag(edits: List<Pair<String, TagEdit>>, undo: List<Pair<String, TagEdit>>) = music.work(t("正在写入标签…", "Writing tags…")) {
        val troubles = ArrayList<String>()
        val written = HashSet<String>()
        try {
            edits.forEachIndexed { i, (uri, edit) ->
                ensureActive()
                music.say(t("正在写入标签 ${i + 1} / ${edits.size}", "Writing tags ${i + 1} of ${edits.size}"), true)
                try { music.tags.write(uri, edit); music.refresh(uri); written.add(uri) } catch (e: IOException) { troubles.add("${Track.nameOf(uri)}：${e.message}") }
            }
        } finally { undoTags = undo.filter { it.first in written } }
        music.message(if (troubles.isEmpty()) t("已写入 ${written.size} 个文件", "${written.size} files changed") else troubles.take(3).joinToString("\n"))
    }
    @Volatile var undoTags: List<Pair<String, TagEdit>> = emptyList(); private set

    /** What undoes the last batch of moves. */
    @Volatile var undoMoves: List<MoveStep> = emptyList(); private set
    fun move(steps: List<MoveStep>) = music.work(t("正在移动…", "Moving…")) {
        val undo = ArrayList<MoveStep>()
        val troubles = ArrayList<String>()
        try {
            for (s in steps) {
                if (s.problem != null) continue
                ensureActive()
                music.say(t("正在移动 ${undo.size + 1} / ${steps.size}", "Moving ${undo.size + 1} of ${steps.size}"), true)
                val before = mover.placeOf(s.from)
                try {
                    val now = mover.move(s.from, s.to)
                    music.db.rename(s.from, now)
                    if (before != null) undo.add(0, MoveStep(now, before))
                } catch (e: IOException) { troubles.add("${Track.nameOf(s.from)}：${e.message}") }
            }
        } finally { undoMoves = undo }
        music.message(if (troubles.isEmpty()) t("已移动 ${undo.size} 首", if (undo.size == 1) "1 song moved" else "${undo.size} songs moved") else troubles.take(3).joinToString("\n"))
    }

    @Volatile private var copies: List<CopyReceipt> = emptyList()
    val undoCopies get() = copies.map { it.path }

    /** Use the paths in the preview. The shelf checks them again when it creates each new file. */
    fun copy(steps: List<MoveStep>, shelf: Shelf) = music.work(t("正在复制…", "Copying…")) {
        val desk = File(context.cacheDir, "copy").apply { mkdirs() }
        val made = ArrayList<CopyReceipt>()
        val troubles = ArrayList<String>()
        val todo = steps.filter { it.problem == null }
        try {
            for ((i, step) in todo.withIndex()) {
                ensureActive()
                music.say(t("正在复制 ${i + 1} / ${todo.size}", "Copying ${i + 1} of ${todo.size}"), true)
                val temp = File.createTempFile("copy-", ".part", desk)
                try {
                    val from = files.descriptor(step.from, "r") ?: throw IOException(t("无法读取文件", "The file cannot be read"))
                    android.os.ParcelFileDescriptor.AutoCloseInputStream(from).use { input -> temp.outputStream().use { input.copyTo(it) } }
                    val hash = temp.inputStream().checksum()
                    ensureActive()
                    val uri = shelf.put(step.to, temp, false)
                    made.add(CopyReceipt(shelf, step.to, uri, hash))
                } catch (e: IOException) { troubles.add("${step.to}：${e.message}") } catch (e: SecurityException) { troubles.add("${step.to}：${e.message}") } finally { temp.delete() }
            }
        } finally { if (made.isNotEmpty()) copies = made }
        music.lookAgain()
        music.message(t("已复制 ${made.size} 首", "Copied ${made.size}") + if (troubles.isEmpty()) "" else "\n" + troubles.take(3).joinToString("\n"))
    }

    fun undoCopy() = music.work(t("正在撤销复制…", "Undoing copies…")) {
        val left = copies.toMutableList()
        val count = left.size
        try {
            for (item in copies) {
                ensureActive()
                try { item.undo(); left.remove(item) }
                catch (_: IOException) { } catch (_: SecurityException) { }
            }
        } finally { copies = left }
        music.lookAgain()
        music.message(t("已撤销 ${count - left.size} 个副本，保留 ${left.size} 个", "Removed ${count - left.size} copies, kept ${left.size}"))
    }

    /** For files the system does not ask about itself. */
    fun delete(uris: List<String>) = music.work(t("正在删除…", "Deleting…")) {
        val troubles = ArrayList<String>()
        val gone = ArrayList<String>()
        for (uri in uris) { ensureActive(); try { mover.delete(uri); gone.add(uri) } catch (e: IOException) { troubles.add("${Track.nameOf(uri)}：${e.message}") } }
        music.db.remove(gone)
        music.message(if (troubles.isEmpty()) t("已删除 ${gone.size} 个文件", if (gone.size == 1) "1 file deleted" else "${gone.size} files deleted") else troubles.take(3).joinToString("\n"))
    }
}
