package com.oldplayer.core.library

import android.content.ContentUris
import android.content.ContentValues
import android.content.Context
import android.net.Uri
import android.os.Build
import android.os.ParcelFileDescriptor
import android.provider.DocumentsContract
import android.provider.MediaStore
import com.kyant.taglib.Picture
import com.kyant.taglib.TagLib
import com.oldplayer.core.audio.Decoder
import com.oldplayer.core.audio.ReplayGain
import com.oldplayer.core.t
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.util.Locale
import java.util.UUID

/** Null fields are left as they are; empty ones are removed. An empty cover array removes the cover. */
class TagEdit(val fields: Map<String, String>, val cover: ByteArray? = null) {
    companion object {
        const val TITLE = "TITLE"; const val ARTIST = "ARTIST"; const val ALBUM = "ALBUM"; const val ALBUM_ARTIST = "ALBUMARTIST"; const val GENRE = "GENRE"
        const val COMPOSER = "COMPOSER"; const val YEAR = "DATE"; const val TRACK = "TRACKNUMBER"; const val DISC = "DISCNUMBER"; const val LYRICS = "LYRICS"
        private val PEOPLE = setOf(ARTIST, ALBUM_ARTIST, GENRE, COMPOSER)
        private val XIPH = setOf("flac", "ogg", "oga", "opus", "spx")

        fun gainTags(g: ReplayGain): Map<String, String> = buildMap {
            fun put(name: String, v: Double?, form: String) { if (v != null) put(name, form.format(Locale.ROOT, v)) }
            put("REPLAYGAIN_TRACK_GAIN", g.trackDb, "%.2f dB"); put("REPLAYGAIN_TRACK_PEAK", g.trackPeak, "%.6f")
            put("REPLAYGAIN_ALBUM_GAIN", g.albumDb, "%.2f dB"); put("REPLAYGAIN_ALBUM_PEAK", g.albumPeak, "%.6f")
        }

        /** Everywhere but in Vorbis comments the number of tracks is part of the track's own number: "3/12". [now] is what the file says. */
        fun counted(edit: Map<String, String>, now: Map<String, String>, ending: String): Map<String, String> {
            val all = LinkedHashMap(edit)
            for ((number, total) in listOf(TRACK to "TOTALTRACKS", DISC to "TOTALDISCS")) {
                if (number !in edit && total !in edit) continue
                all.remove(total)
                if (ending.lowercase() in XIPH) { edit[total]?.let { all[if (number == TRACK) "TRACKTOTAL" else "DISCTOTAL"] = it }; continue }
                val old = now[number].orEmpty()
                val n = edit[number] ?: old.substringBefore('/')
                val of = edit[total] ?: old.substringAfter('/', "")
                all[number] = if (of.isEmpty() || of == "0") n else "${n.ifEmpty { "0" }}/$of"
            }
            return all
        }
        fun values(key: String, text: String): Array<String> = (if (key in PEOPLE) text.split(" / ") else listOf(text)).map { it.trim() }.filter { it.isNotEmpty() }.toTypedArray()
    }
}

class RenameStep(val from: String, val name: String, val problem: String?)

/**
 * Changes song files. The edit is made on a copy inside the app, the copy is checked to still play, and only then is its
 * content put into the song. Should that last step be cut short, the good copy is still there and is used at the next start.
 */
class TagWriter(private val context: Context, private val files: SongFiles) {
    private val desk = File(context.filesDir, "tagwork")

    /** Blocks. */
    @Synchronized fun write(uri: String, edit: TagEdit) {
        desk.mkdirs()
        val copy = File(desk, "${UUID.randomUUID()}.${Track.nameOf(uri).substringAfterLast('.')}")
        val journal = TagJournal(copy)
        try {
            journal.begin { input(uri) }
            change(copy, edit)
            files.openStrict(uri).use { source ->
                Decoder(ParcelFileDescriptor.open(copy, ParcelFileDescriptor.MODE_READ_ONLY), copy.name, true).use { edited ->
                    verifySamples(source, edited)
                }
            }
            // Ask for the way in before leaving the note: without permission nothing has been touched and nothing needs finishing.
            files.descriptor(target(uri), "rw")?.close() ?: throw IOException(t("没有写入这个文件的权限", "No permission to change this file"))
            journal.commit(uri, { input(uri) }) { replace(uri, it) }
        } catch (e: SecurityException) { throw IOException(t("没有写入这个文件的权限", "No permission to change this file"), e) }
        finally { journal.clean() }
    }

    /** A valid first frame alone would miss edits that truncated the end of a song. */
    private fun verifySamples(source: Decoder, edited: Decoder) {
        fun failed(): Nothing = throw IOException(t("写入标签后音频校验未通过，已保留原文件", "Audio verification failed. The original was kept."))
        if (source.info.codec != edited.info.codec || source.outputChannels != edited.outputChannels ||
            source.outputRate != edited.outputRate || source.info.bitDepth != edited.info.bitDepth) failed()
        val a = FloatArray(8192 * source.outputChannels)
        val b = FloatArray(a.size)
        var any = false
        while (true) {
            val n = source.read(a)
            if (n != edited.read(b) || source.damage != 0 || edited.damage != 0) failed()
            if (n == 0) break
            for (i in 0 until n) if (a[i] != b[i]) failed()
            any = true
        }
        if (!any) failed()
    }

    /** Tags for a file that was just made and that nobody has yet. No copy is needed for those. */
    fun writeNew(file: File, edit: TagEdit) = change(file, edit)

    /** Everything a file says, long values included, for handing it on to another file. */
    fun readAll(track: Track): Map<String, String> {
        val tags = TagFields.of(track)
        if (track.isNetwork || track.isCue) return tags
        try {
            val map = files.descriptor(track.uri, "r")?.use { TagLib.getMetadata(it.dup().detachFd(), false)?.propertyMap } ?: return tags
            for ((name, value) in TagSet.from(map.flatMap { (k, all) -> all.map { k to it } }, true).items) tags[name] = value
        } catch (_: IOException) { } catch (_: SecurityException) { } // what the library knows has to do
        return tags
    }

    private fun change(copy: File, edit: TagEdit) {
        ParcelFileDescriptor.open(copy, ParcelFileDescriptor.MODE_READ_WRITE).use { file ->
            val map = TagLib.getMetadata(file.dup().detachFd(), false)?.propertyMap ?: throw IOException(t("这种格式的标签不支持改写", "Tags of this format cannot be changed"))
            for ((key, text) in TagEdit.counted(edit.fields, map.mapValues { it.value.firstOrNull().orEmpty() }, copy.extension)) {
                val old = map.keys.filter { TagSet.nameOf(it) == TagSet.nameOf(key) }
                old.forEach { map.remove(it) }
                TagEdit.values(key, text).let { if (it.isNotEmpty()) map[key] = it }
            }
            if (edit.fields.isNotEmpty() && !TagLib.savePropertyMap(file.dup().detachFd(), map)) throw IOException(t("标签没有写入", "The tags could not be written"))
            if (edit.cover != null) {
                val png = edit.cover.size > 4 && edit.cover[0] == 0x89.toByte() && edit.cover[1] == 'P'.code.toByte()
                val pictures = if (edit.cover.isEmpty()) emptyArray() else arrayOf(Picture(edit.cover, "", "Front Cover", if (png) "image/png" else "image/jpeg"))
                if (!TagLib.savePictures(file.dup().detachFd(), pictures)) throw IOException(t("封面没有写入", "The cover could not be written"))
            }
        }
    }

    private fun input(uri: String) = ParcelFileDescriptor.AutoCloseInputStream(files.descriptor(uri, "r") ?: throw IOException(t("无法读取文件", "The file cannot be read")))

    private fun replace(uri: String, copy: File) {
        val out = files.descriptor(target(uri), "rwt") ?: throw IOException(t("没有写入这个文件的权限", "No permission to change this file"))
        out.use { file -> FileOutputStream(file.fileDescriptor).let { o -> copy.inputStream().use { it.copyTo(o) }; o.flush(); file.fileDescriptor.sync() } }
        val now = files.descriptor(uri, "r")?.use { it.statSize }
        if (now != copy.length()) throw IOException(t("写入中断。完好的副本已保留，下次启动时会再试", "Writing was cut short. The good copy is kept and will be tried again at the next start"))
    }

    /** Finishes what an earlier run could not. */
    @Synchronized fun recover() {
        for (note in desk.listFiles { f -> f.name.endsWith(".for") }.orEmpty()) {
            val copy = File(note.path.removeSuffix(".for"))
            try {
                val journal = TagJournal(copy)
                val uri = note.readText()
                journal.recover({ input(uri) }) { replace(uri, it) }
                journal.clean()
            } catch (_: IOException) { } catch (_: SecurityException) { } catch (_: IllegalArgumentException) { }
        }
    }

    /** Songs known by path are written through the media store, which is where the user's permission counts. */
    private fun target(uri: String) = if (uri.startsWith("content:") || Build.VERSION.SDK_INT < 30) uri else storeUri(uri)?.toString() ?: uri

    fun storeUri(path: String): Uri? = context.contentResolver.query(MediaStore.Audio.Media.EXTERNAL_CONTENT_URI, arrayOf(MediaStore.Audio.Media._ID), "${MediaStore.Audio.Media.DATA}=?", arrayOf(path), null)
        ?.use { if (it.moveToFirst()) ContentUris.withAppendedId(MediaStore.Audio.Media.EXTERNAL_CONTENT_URI, it.getLong(0)) else null }

    // ---- names ---------------------------------------------------------------------------------

    /** Blocks. Returns the song's new uri. */
    fun rename(uri: String, name: String): String {
        try {
            if (uri.startsWith("content:")) return DocumentsContract.renameDocument(context.contentResolver, Uri.parse(uri), name)?.toString() ?: throw IOException(t("没有改名", "Not renamed"))
            val to = File(File(uri).parentFile, name)
            if (to.exists() && !to.path.equals(uri, true)) throw IOException(t("目标已存在", "That name is taken"))
            if (Build.VERSION.SDK_INT < 30) { if (!File(uri).renameTo(to)) throw IOException(t("没有改名", "Not renamed")); return to.path }
            val store = storeUri(uri) ?: throw IOException(t("系统的媒体库里没有这个文件", "The system does not list this file"))
            context.contentResolver.update(store, ContentValues().apply { put(MediaStore.Audio.Media.DISPLAY_NAME, name) }, null, null)
            if (!to.exists()) throw IOException(t("没有改名", "Not renamed"))
            return to.path
        } catch (e: SecurityException) { throw IOException(t("没有写入这个文件的权限", "No permission to change this file"), e) }
        catch (e: IllegalStateException) { throw IOException(t("没有改名", "Not renamed"), e) } catch (e: IllegalArgumentException) { throw IOException(t("没有改名", "Not renamed"), e) }
        catch (e: UnsupportedOperationException) { throw IOException(t("这个位置不支持改名", "Files here cannot be renamed"), e) }
    }

    companion object {
        /** What [pattern] would make of the names, to be looked at before anything happens. A %pattern% that makes no sense is a PatternException. */
        fun plan(tracks: List<Track>, pattern: String): List<RenameStep> {
            val taken = HashSet<String>()
            val format = if (TitleFormat.isPattern(pattern)) TitleFormat.parse(pattern) else null
            return tracks.filter { !it.isNetwork && !it.isCue }.mapNotNull { s ->
                val old = Track.nameOf(s.uri)
                // A song without a number loses the number and what separates it from the rest.
                val mine = if (s.trackNo > 0) pattern else Regex("\\{track\\}[\\s._-]*").replace(pattern, "")
                val bare = if (format != null) clean(format.apply(s)) else clean(Regex("\\{(track|disc|title|artist|album|year)\\}").replace(mine) { m ->
                    when (m.groupValues[1]) { "track" -> "%02d".format(s.trackNo); "disc" -> "${maxOf(1, s.discNo)}"; "title" -> s.displayTitle; "artist" -> s.displayArtist; "album" -> s.displayAlbum; else -> if (s.year > 0) "${s.year}" else "" }
                })
                val name = "$bare.${old.substringAfterLast('.')}"
                if (name == old) null else RenameStep(s.uri, name, if (bare.isEmpty()) t("文件名为空", "Empty name") else if (!taken.add("${Track.folderOf(s.uri)}/$name".lowercase())) t("与另一首重名", "Same as another song") else null)
            }
        }

        private fun clean(name: String) = name.map { if (it in "\\/:*?\"<>|" || it.code < 32) '_' else it }.joinToString("").trim().trimEnd('.').take(120).trimEnd()
    }
}
