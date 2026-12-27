package com.oldplayer.core.library

import com.oldplayer.core.t
import android.content.Context
import android.net.Uri
import android.os.ParcelFileDescriptor
import android.provider.DocumentsContract
import com.oldplayer.core.audio.Decoder
import com.oldplayer.core.audio.DecoderException
import com.oldplayer.core.sources.SourceBook
import com.oldplayer.core.sources.SourceUri
import java.io.File
import java.io.FileNotFoundException
import java.io.IOException
import java.util.concurrent.atomic.AtomicBoolean

/** Opens songs and the files beside them, whether they are plain paths or documents of a folder the user picked. */
class SongFiles(private val context: Context, private val sources: SourceBook) {
    /** Setting [cancelled] frees whoever waits for the network. */
    fun open(uri: String, cancelled: AtomicBoolean = AtomicBoolean()): Decoder {
        if (uri.startsWith("src://")) return sources.decoder(uri, cancelled)
        if (ArchiveUri.isArchive(uri)) {
            val (arc, entry) = ArchiveUri.parse(uri)
            val bytes = ArchiveReader.readBytes(arc, entry)
            return Decoder.open(ByteArrayByteSource(bytes), Track.nameOf(entry))
        }
        val file = try { descriptor(uri, "r") } catch (_: SecurityException) { null } catch (_: FileNotFoundException) { null }
        return Decoder(file ?: throw DecoderException(t("文件已不存在，或没有权限读取", "The file is gone, or may not be read")), Track.nameOf(uri))
    }

    /** Looks at every checksum there is. */
    fun openStrict(uri: String): Decoder {
        val file = try { descriptor(uri, "r") } catch (_: SecurityException) { null } catch (_: FileNotFoundException) { null }
        return Decoder(file ?: throw DecoderException(t("文件已不存在，或没有权限读取", "The file is gone, or may not be read")), Track.nameOf(uri), true)
    }

    fun descriptor(uri: String, mode: String): ParcelFileDescriptor? =
        if (uri.startsWith("content:")) context.contentResolver.openFileDescriptor(Uri.parse(uri), mode)
        else ParcelFileDescriptor.open(File(uri), ParcelFileDescriptor.parseMode(mode))

    /** A file in the same folder, or null. Paths only reach media files on recent Androids; picked folders reach all. */
    fun beside(uri: String, name: String): ByteArray? = try {
        if (uri.startsWith("content:")) {
            val song = Uri.parse(uri)
            val id = DocumentsContract.getDocumentId(song)
            val other = DocumentsContract.buildDocumentUriUsingTree(song, id.substringBeforeLast('/', id.substringBefore(':') + ":").let { if (it.endsWith(':')) it + name else "$it/$name" })
            context.contentResolver.openInputStream(other)?.use { it.readBytes() }
        } else File(File(uri).parentFile, name).takeIf { it.isFile }?.readBytes()
    } catch (_: IOException) { null } catch (_: SecurityException) { null } catch (_: IllegalArgumentException) { null }

    /** Null when the song has none; an IOException means the server could not be asked. */
    fun cover(uri: String): ByteArray? {
        if (uri.startsWith("src://")) return SourceUri.parse(uri).let { (id, path) -> sources.source(id).cover(path) }
        if (ArchiveUri.isArchive(uri)) {
            val (arc, entry) = ArchiveUri.parse(uri)
            try { open(uri).use { d -> d.picture()?.let { return it } } } catch (_: IOException) { }
            return ArchiveReader.findBeside(arc, entry, listOf("cover.jpg", "folder.jpg", "front.jpg", "cover.png", "Cover.jpg", "Folder.jpg"))
        }
        try { open(uri).use { d -> d.picture()?.let { return it } } } catch (_: IOException) { }
        for (name in listOf("cover.jpg", "folder.jpg", "front.jpg", "cover.png", "Cover.jpg", "Folder.jpg")) beside(uri, name)?.let { return it }
        return null
    }

    /** A lyric file beside the song wins over lyrics inside its tags. */
    fun lyrics(t: Track): String? {
        if (t.isNetwork) return try { SourceUri.parse(t.uri).let { (id, path) -> sources.source(id).lyrics(path) } } catch (_: IOException) { null }
        if (ArchiveUri.isArchive(t.uri)) {
            val (arc, entry) = ArchiveUri.parse(t.uri)
            val base = Track.nameOf(entry).substringBeforeLast('.')
            val names = listOfNotNull(base, t.title.takeIf { it.isNotEmpty() && '/' !in it }).distinct()
            val candidates = names.flatMap { n -> listOf("ttml", "spl", "lrc", "srt", "txt").map { "$n.$it" } }
            ArchiveReader.findBeside(arc, entry, candidates)?.let { return TextFile.decode(it) }
            return try { open(t.uri).use { lyricsIn(it.tags()) } } catch (_: IOException) { null }
        }
        val base = Track.nameOf(t.uri).substringBeforeLast('.')
        // Tracks cut from one file look for "Title.lrc" or "Artist - Title.lrc" instead.
        val names = listOfNotNull(base.takeIf { !t.isCue }, t.title.takeIf { it.isNotEmpty() && '/' !in it }, "${t.artist} - ${t.title}".takeIf { t.artist.isNotEmpty() && '/' !in it }).distinct()
        for (name in names) for (ext in listOf("ttml", "spl", "lrc", "srt", "txt")) beside(t.uri, "$name.$ext")?.let { return TextFile.decode(it) }
        if (t.isCue) return null
        return try { open(t.uri).use { lyricsIn(it.tags()) } } catch (_: IOException) { null }
    }

    companion object {
        fun lyricsIn(tags: Map<String, String>) = tags.entries.firstOrNull { it.key.startsWith("lyrics") || it.key == "unsyncedlyrics" || it.key == "unsynced lyrics" }?.value

        /** Completes [track] with what the file says about itself. */
        fun read(d: Decoder, track: Track, name: String): Track {
            val tags = d.tags()
            fun text(vararg keys: String) = keys.firstNotNullOfOrNull { tags[it] }?.takeIf { '\uFFFD' !in it } ?: ""
            fun people(vararg keys: String) = text(*keys).split(';', '\u0000').map { it.trim() }.filter { it.isNotEmpty() }.distinct().joinToString(" / ")
            fun number(vararg keys: String) = text(*keys).trimStart().takeWhile { it.isDigit() }.toIntOrNull() ?: 0
            fun gain(key: String) = tags[key]?.substringBefore(' ')?.toDoubleOrNull()
            val ext = name.substringAfterLast('.', "").uppercase()
            val i = d.info
            return track.copy(
                title = text("title").ifEmpty { track.title.ifEmpty { name.substringBeforeLast('.') } }, artist = people("artist").ifEmpty { track.artist },
                album = text("album").ifEmpty { track.album }, albumArtist = people("album_artist", "albumartist", "album artist"),
                genre = people("genre"), composer = people("composer"), year = number("date", "year", "originaldate"),
                trackNo = number("track", "tracknumber"), discNo = number("disc", "discnumber"), durationMs = Math.round(i.seconds * 1000),
                codec = if (ext in setOf("M4A", "MP4", "M4B", "MKA", "")) i.codec.uppercase() else ext, sampleRate = i.sampleRate, bitDepth = i.bitDepth,
                channels = i.channels, bitRate = (i.bitRate / 1000).toInt(), trackGain = gain("replaygain_track_gain"), trackPeak = gain("replaygain_track_peak"),
                albumGain = gain("replaygain_album_gain"), albumPeak = gain("replaygain_album_peak"), tags = TagSet.from(tags.map { it.key to it.value }),
            )
        }
    }
}
