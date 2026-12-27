package com.oldplayer.core.library

import android.content.Context
import android.net.Uri
import android.os.Environment
import android.provider.DocumentsContract
import android.provider.DocumentsContract.Document
import android.provider.MediaStore
import com.oldplayer.core.sources.MediaSource
import com.oldplayer.core.sources.SourceUri
import kotlinx.coroutines.*
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger

/** @property locked protected downloads that were seen and left out, counted by the id of their streaming client */
data class ScanResult(val added: Int, val removed: Int, val failed: List<String>, val locked: Map<String, Int>)

/** Finds songs through the system's media index and in folders the user picked. Never writes to them. */
class LibraryScanner(private val context: Context, private val db: LibraryDb, private val files: SongFiles) {
    private class Found(val uri: String, val name: String, val folder: String, val size: Long, var modified: Long)

    /** New files in the excluded folders of [rules] are not read. Known ones stay, with their ratings. */
    suspend fun scan(folders: List<String>, useIndex: Boolean, rules: LibraryRules, progress: (Int, Int) -> Unit): ScanResult = withContext(Dispatchers.IO) {
        val audio = LinkedHashMap<String, Found>()
        val cues = ArrayList<Found>()
        val locked = HashMap<String, String>()
        val lost = ArrayList<String>()
        val treePaths = ArrayList<String>()
        for (folder in folders) try {
            walk(Uri.parse(folder), audio, cues, locked)
            pathOf(DocumentsContract.getTreeDocumentId(Uri.parse(folder)))?.let { treePaths.add(it) }
        } catch (e: Exception) {
            if (e is CancellationException) throw e
            lost.add(folder) // card removed or permission withdrawn: keep what is known
        }
        // A picked folder gives more (lyric files, covers, rare formats), so it wins over the index.
        if (useIndex) for (f in index()) if (treePaths.none { f.uri.startsWith("$it/") }) audio[f.uri] = f

        val sheets = mapCues(cues, audio)
        for ((uri, sheet) in sheets) audio[uri]!!.let { it.modified = maxOf(it.modified, sheet.first) }
        val known = db.fingerprints()
        val todo = audio.values.filter { f -> known[f.uri]?.let { it != f.size to f.modified } ?: !rules.excludes(f.uri) }
        val failed = java.util.Collections.synchronizedList(ArrayList<String>())
        val done = AtomicInteger()
        val batch = ArrayList<Track>()
        progress(0, todo.size)
        val width = Dispatchers.IO.limitedParallelism(4)
        coroutineScope {
            for (f in todo) launch(width) {
                try {
                    val tracks = load(f, sheets[f.uri]?.second)
                    synchronized(batch) { batch.addAll(tracks); if (batch.size >= 100) { db.upsert(batch); batch.clear() } }
                } catch (e: Exception) { if (e is CancellationException) throw e; failed.add("${f.name}：${e.message}") }
                progress(done.incrementAndGet(), todo.size)
            }
        }
        db.upsert(batch)
        // Without permission the index looks empty; that must not empty the library.
        val gone = known.keys.filter { u -> !u.startsWith("src://") && !ArchiveUri.isArchive(u) && u !in audio && lost.none { u.startsWith(it) } && (useIndex || u.startsWith("content:")) }
        db.remove(gone)
        ScanResult(todo.size - failed.size, gone.size, failed, locked.values.groupingBy { it }.eachCount())
    }

    /** Reads what a server has. Returns how many songs are new and how many are gone. Blocks. */
    fun scanSource(source: MediaSource, cancelled: AtomicBoolean, progress: (Int) -> Unit): Pair<Int, Int> {
        val prefix = SourceUri.make(source.id, "")
        val known = db.fingerprints().filterKeys { it.startsWith(prefix) }
        val seen = HashSet<String>()
        val batch = ArrayList<Track>()
        var fresh = 0
        source.walk(known, cancelled) { uri, track ->
            seen.add(uri)
            if (seen.size % 25 == 0) progress(seen.size)
            if (track == null) return@walk
            if (uri !in known) fresh++
            batch.add(track)
            if (batch.size >= 100) { db.upsert(batch); batch.clear() }
        }
        db.upsert(batch)
        // Reached the end without an error, so anything not seen is really gone from the server.
        val gone = known.keys - seen
        db.remove(gone)
        return fresh to gone.size
    }

    /** Reads one song again after it was changed here. */
    fun refresh(uri: String) {
        var size = 0L
        var modified = 0L
        if (uri.startsWith("content:")) context.contentResolver.query(Uri.parse(uri), arrayOf(Document.COLUMN_SIZE, Document.COLUMN_LAST_MODIFIED), null, null, null)?.use { if (it.moveToFirst()) { size = it.getLong(0); modified = it.getLong(1) } }
        else java.io.File(uri).let { size = it.length(); modified = it.lastModified() / 1000 * 1000 }
        db.upsert(load(Found(uri, Track.nameOf(uri), "", size, modified), null))
    }

    private fun load(f: Found, sheet: CueSheet?): List<Track> {
        val file = files.open(f.uri).use { SongFiles.read(it, Track(uri = f.uri, size = f.size, modifiedAt = f.modified), f.name) }
        if (sheet == null) return listOf(file)
        return sheet.tracks.map { c ->
            val start = (c.start * 1000).toLong()
            val end = c.end?.let { (it * 1000).toLong() } ?: file.durationMs
            file.copy(
                title = c.title.ifEmpty { "Track %02d".format(c.number) }, artist = c.artist.ifEmpty { file.artist }, album = sheet.album.ifEmpty { file.album },
                albumArtist = sheet.albumArtist.ifEmpty { file.albumArtist }, genre = sheet.genre.ifEmpty { file.genre }, year = if (sheet.year > 0) sheet.year else file.year,
                trackNo = c.number, cueStartMs = start, cueEndMs = end, durationMs = end - start,
                // Whole-file gain is the album's gain once the file is split.
                trackGain = null, trackPeak = null, albumGain = file.albumGain ?: file.trackGain, albumPeak = file.albumPeak ?: file.trackPeak,
            )
        }
    }

    private fun walk(tree: Uri, audio: MutableMap<String, Found>, cues: MutableList<Found>, locked: MutableMap<String, String>) {
        val waiting = ArrayDeque(listOf(DocumentsContract.getTreeDocumentId(tree)))
        val seen = HashSet<String>()
        while (waiting.isNotEmpty()) {
            val folder = waiting.removeFirst()
            if (!seen.add(folder)) continue
            context.contentResolver.query(DocumentsContract.buildChildDocumentsUriUsingTree(tree, folder),
                arrayOf(Document.COLUMN_DOCUMENT_ID, Document.COLUMN_DISPLAY_NAME, Document.COLUMN_MIME_TYPE, Document.COLUMN_SIZE, Document.COLUMN_LAST_MODIFIED), null, null, null)?.use { c ->
                while (c.moveToNext()) {
                    val id = c.getString(0)
                    val name = c.getString(1) ?: continue
                    if (c.getString(2) == Document.MIME_TYPE_DIR) { if (!name.startsWith('.')) waiting.add(id); continue }
                    val isCue = name.endsWith(".cue", true)
                    if (!isCue && !AudioFiles.isAudio(name)) {
                        StreamingDownloads.lockedBy(name)?.let { locked[id] = it.id } // by document, because picked folders may lie inside each other
                        continue
                    }
                    val f = Found(DocumentsContract.buildDocumentUriUsingTree(tree, id).toString(), name, folder, c.getLong(3), c.getLong(4))
                    if (isCue) cues.add(f) else audio[f.uri] = f
                }
            }
        }
    }

    private fun index(): List<Found> {
        val all = ArrayList<Found>()
        @Suppress("DEPRECATION") val columns = arrayOf(MediaStore.Audio.Media.DATA, MediaStore.Audio.Media.SIZE, MediaStore.Audio.Media.DATE_MODIFIED, MediaStore.Audio.Media.DURATION)
        context.contentResolver.query(MediaStore.Audio.Media.EXTERNAL_CONTENT_URI, columns, "${MediaStore.Audio.Media.IS_MUSIC} != 0", null, null)?.use { c ->
            while (c.moveToNext()) {
                val path = c.getString(0) ?: continue
                val name = path.substringAfterLast('/')
                if (AudioFiles.isAudio(name)) all.add(Found(path, name, path.substringBeforeLast('/'), c.getLong(1), c.getLong(2) * 1000))
            }
        }
        return all
    }

    private fun mapCues(cues: List<Found>, audio: Map<String, Found>): Map<String, Pair<Long, CueSheet>> {
        val byFolder = audio.values.groupBy { it.folder }
        val map = HashMap<String, Pair<Long, CueSheet>>()
        for (cue in cues) {
            val text = try { context.contentResolver.openInputStream(Uri.parse(cue.uri))?.use { it.readBytes() } } catch (_: Exception) { null } ?: continue
            val sheet = CueSheet.parse(TextFile.decode(text))
            val here = byFolder[cue.folder] ?: continue
            for ((file, tracks) in sheet.tracks.groupBy { it.file }) {
                if (tracks.size < 2) continue // one track per file: the file's own tags are better
                val name = file.substringAfterLast('/').substringAfterLast('\\')
                fun bare(s: String) = s.substringBeforeLast('.')
                // Sheets often still say .wav after the album was converted, so fall back to matching names.
                val target = here.firstOrNull { it.name.equals(name, true) } ?: here.firstOrNull { bare(it.name).equals(bare(name), true) }
                    ?: here.firstOrNull { bare(it.name).equals(bare(cue.name), true) } ?: continue
                map.putIfAbsent(target.uri, cue.modified to sheet.copy(tracks = tracks))
            }
        }
        return map
    }

    companion object {
        /** "primary:Music/x" -> /storage/emulated/0/Music/x */
        fun pathOf(documentId: String): String? {
            val volume = documentId.substringBefore(':')
            val rest = documentId.substringAfter(':', "")
            val root = if (volume == "primary") Environment.getExternalStorageDirectory().path else if (':' in documentId) "/storage/$volume" else return null
            return "$root/$rest".trimEnd('/')
        }
    }
}
