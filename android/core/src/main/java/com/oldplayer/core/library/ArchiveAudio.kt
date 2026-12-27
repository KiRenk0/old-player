package com.oldplayer.core.library

import com.oldplayer.core.audio.ByteSource
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.FileInputStream
import java.io.FileNotFoundException
import java.io.IOException
import java.io.InputStream
import java.util.Base64
import java.util.zip.GZIPInputStream
import java.util.zip.ZipFile

/** Safe URI scheme for audio tracks stored inside archives: `arc://<base64url-archive-path>!<entry-path>`. */
object ArchiveUri {
    const val PREFIX = "arc://"

    fun isArchive(uri: String?): Boolean = !uri.isNullOrEmpty() && uri.startsWith(PREFIX, ignoreCase = true)

    fun isSafeEntry(entry: String?): Boolean {
        if (entry.isNullOrBlank()) return false
        val norm = entry.replace('\\', '/')
        if (norm.startsWith('/') || ':' in norm || '\u0000' in norm) return false
        val parts = norm.split('/').filter { it.isNotEmpty() }
        if (parts.isEmpty()) return false
        return parts.none { it == ".." || it.equals("__MACOSX", ignoreCase = true) }
    }

    fun make(archivePath: String, entryPath: String): String {
        require(isSafeEntry(entryPath)) { "Unsafe archive entry path: $entryPath" }
        val norm = entryPath.replace('\\', '/').trimStart('/')
        val enc = Base64.getUrlEncoder().withoutPadding().encodeToString(archivePath.toByteArray(Charsets.UTF_8))
        return "$PREFIX$enc!$norm"
    }

    fun parse(uri: String): Pair<String, String> {
        require(isArchive(uri)) { "Not an archive URI: $uri" }
        val body = uri.substring(PREFIX.length)
        val bang = body.indexOf('!')
        require(bang in 1 until body.length - 1) { "Malformed archive URI: $uri" }
        val archivePath = String(Base64.getUrlDecoder().decode(body.substring(0, bang)), Charsets.UTF_8)
        val entryPath = body.substring(bang + 1).replace('\\', '/')
        require(isSafeEntry(entryPath)) { "Unsafe archive entry in URI: $entryPath" }
        return archivePath to entryPath
    }
}

data class ArchiveEntry(val path: String, val size: Long)

/** Seekable in-memory [ByteSource] for archive audio entries. */
class ByteArrayByteSource(private val data: ByteArray) : ByteSource {
    private var pos = 0
    override fun length(): Long = data.size.toLong()
    override fun read(buffer: ByteArray, size: Int): Int {
        if (pos >= data.size) return -1
        val n = minOf(size, data.size - pos)
        if (n <= 0) return 0
        System.arraycopy(data, pos, buffer, 0, n)
        pos += n
        return n
    }
    override fun seek(offset: Long, whence: Int): Long {
        val next = when (whence) {
            0 -> offset
            1 -> pos.toLong() + offset
            2 -> data.size.toLong() + offset
            else -> return -1L
        }
        if (next < 0 || next > data.size) return -1L
        pos = next.toInt()
        return next
    }
    override fun close() {}
}

/** Read-only archive reader supporting `.zip`, `.tar`, `.tar.gz`, and `.tgz`. */
object ArchiveReader {
    private const val MAX_MEMORY_BYTES = 24L * 1024 * 1024

    fun isArchiveFile(path: String?): Boolean {
        if (path.isNullOrEmpty()) return false
        val l = path.lowercase()
        return l.endsWith(".zip") || l.endsWith(".tar") || l.endsWith(".tgz") || l.endsWith(".tar.gz")
    }

    private fun isTar(path: String): Boolean {
        val l = path.lowercase()
        return l.endsWith(".tar") || l.endsWith(".tgz") || l.endsWith(".tar.gz")
    }

    private fun isGzipTar(path: String): Boolean {
        val l = path.lowercase()
        return l.endsWith(".tgz") || l.endsWith(".tar.gz")
    }

    fun listAudio(archivePath: String): List<ArchiveEntry> =
        listEntries(archivePath)
            .filter { AudioFiles.isAudio(it.path) && !it.path.substringAfterLast('/').startsWith('.') }
            .sortedBy { it.path.lowercase() }

    fun listEntries(archivePath: String): List<ArchiveEntry> {
        val file = File(archivePath)
        if (!file.isFile) return emptyList()
        if (isTar(archivePath)) {
            FileInputStream(file).use { fis ->
                val s: InputStream = if (isGzipTar(archivePath)) GZIPInputStream(fis) else fis
                return s.use { listTar(it) }
            }
        }
        ZipFile(file).use { zf ->
            val out = mutableListOf<ArchiveEntry>()
            val en = zf.entries()
            while (en.hasMoreElements()) {
                val e = en.nextElement()
                val norm = e.name.replace('\\', '/')
                if (e.isDirectory || norm.endsWith('/') || !ArchiveUri.isSafeEntry(norm)) continue
                out.add(ArchiveEntry(norm, e.size.coerceAtLeast(0L)))
            }
            return out
        }
    }

    fun readBytes(archivePath: String, entryPath: String): ByteArray {
        require(ArchiveUri.isSafeEntry(entryPath)) { "Unsafe archive entry: $entryPath" }
        val want = entryPath.replace('\\', '/').trimStart('/')
        val file = File(archivePath)
        if (!file.isFile) throw FileNotFoundException(archivePath)
        if (isTar(archivePath)) {
            FileInputStream(file).use { fis ->
                val s: InputStream = if (isGzipTar(archivePath)) GZIPInputStream(fis) else fis
                return s.use { readTarEntry(it, want) }
            }
        }
        ZipFile(file).use { zf ->
            val en = zf.entries()
            while (en.hasMoreElements()) {
                val e = en.nextElement()
                if (e.name.replace('\\', '/').trimStart('/').equals(want, ignoreCase = true)) {
                    if (e.size > MAX_MEMORY_BYTES) throw IOException("Archive entry exceeds 24 MB memory limit")
                    return zf.getInputStream(e).use { it.readBytes() }
                }
            }
            throw FileNotFoundException("Entry not found in archive: $want")
        }
    }

    fun findBeside(archivePath: String, entryPath: String, fileNames: List<String>): ByteArray? {
        val norm = entryPath.replace('\\', '/')
        val dir = if ('/' in norm) norm.substringBeforeLast('/') + "/" else ""
        val all = try { listEntries(archivePath) } catch (_: IOException) { return null }
        for (name in fileNames) {
            val hit = all.firstOrNull { it.path.equals(dir + name, ignoreCase = true) } ?: continue
            return try { readBytes(archivePath, hit.path) } catch (_: IOException) { null }
        }
        return null
    }

    private fun listTar(stream: InputStream): List<ArchiveEntry> {
        val list = mutableListOf<ArchiveEntry>()
        val h = ByteArray(512)
        while (readExact(stream, h, 512) == 512) {
            if (h.all { it.toInt() == 0 }) break
            val (name, size, typeFlag) = parseTarHeader(h)
            val padded = (size + 511L) and 511L.inv()
            if ((typeFlag == '0' || typeFlag == '\u0000') && ArchiveUri.isSafeEntry(name) && !name.endsWith('/')) {
                list.add(ArchiveEntry(name, size))
            }
            skipExact(stream, padded)
        }
        return list
    }

    private fun readTarEntry(stream: InputStream, wanted: String): ByteArray {
        val h = ByteArray(512)
        while (readExact(stream, h, 512) == 512) {
            if (h.all { it.toInt() == 0 }) break
            val (name, size, typeFlag) = parseTarHeader(h)
            val padded = (size + 511L) and 511L.inv()
            if ((typeFlag == '0' || typeFlag == '\u0000') && name.equals(wanted, ignoreCase = true)) {
                if (size > MAX_MEMORY_BYTES) throw IOException("Archive entry exceeds 24 MB memory limit")
                val out = ByteArrayOutputStream(size.toInt().coerceAtLeast(16))
                val buf = ByteArray(8192)
                var left = size
                while (left > 0) {
                    val n = stream.read(buf, 0, minOf(buf.size.toLong(), left).toInt())
                    if (n <= 0) break
                    out.write(buf, 0, n)
                    left -= n
                }
                return out.toByteArray()
            }
            skipExact(stream, padded)
        }
        throw FileNotFoundException("Entry not found in tar archive: $wanted")
    }

    private fun parseTarHeader(h: ByteArray): Triple<String, Long, Char> {
        fun str(off: Int, len: Int): String {
            var end = off
            val lim = off + len
            while (end < lim && h[end].toInt() != 0) end++
            return String(h, off, end - off, Charsets.UTF_8)
        }
        val rawName = str(0, 100)
        val prefix = str(345, 155)
        val name = (if (prefix.isNotEmpty()) "$prefix/$rawName" else rawName).replace('\\', '/').trimStart('/')
        val size = str(124, 12).trim().let { if (it.isEmpty()) 0L else it.toLongOrNull(8) ?: 0L }.coerceAtLeast(0L)
        return Triple(name, size, h[156].toInt().toChar())
    }

    private fun readExact(s: InputStream, buf: ByteArray, count: Int): Int {
        var total = 0
        while (total < count) {
            val n = s.read(buf, total, count - total)
            if (n <= 0) break
            total += n
        }
        return total
    }

    private fun skipExact(s: InputStream, count: Long) {
        var left = count
        val buf = ByteArray(8192)
        while (left > 0) {
            val n = s.read(buf, 0, minOf(buf.size.toLong(), left).toInt())
            if (n <= 0) break
            left -= n
        }
    }
}
