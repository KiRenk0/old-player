package com.oldplayer.core.library

import com.oldplayer.core.t
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.security.MessageDigest

internal fun InputStream.checksum(): ByteArray = use { stream ->
    val hash = MessageDigest.getInstance("SHA-256")
    val block = ByteArray(65536)
    while (true) {
        val n = stream.read(block)
        if (n < 0) break
        hash.update(block, 0, n)
    }
    hash.digest()
}

internal fun InputStream.verify(file: File) {
    if (!checksum().contentEquals(file.inputStream().checksum())) throw IOException(t("副本与原文件不一致", "The copy differs from the original"))
}

/** Only discard the exact document we created. Reusing the file name is not enough. */
internal class CopyReceipt(val shelf: Shelf, val path: String, val uri: String, val digest: ByteArray) {
    fun undo() {
        if (!shelf.discard(path, uri, digest)) throw IOException(t("副本已更改或已移走，已保留", "The copy changed or moved and was kept"))
    }
}

internal fun validatePath(path: String) {
    if (path.split('/').any { it.isBlank() || it == "." || it == ".." || '\\' in it || '\u0000' in it }) throw IOException(t("文件名无效", "Invalid file name"))
}

/** Documents cannot be replaced atomically. Keep the original and the verified edit until a read back succeeds.
 * Restore only an interrupted write, never a later edit another program has made. */
internal class TagJournal(private val copy: File) {
    private val original = File(copy.path + ".original")
    private val note = File(copy.path + ".for")
    fun begin(read: () -> InputStream) {
        read().use { from -> original.outputStream().use { out -> from.copyTo(out); out.fd.sync() } }
        original.copyTo(copy)
    }
    fun commit(uri: String, read: () -> InputStream, write: (File) -> Unit) {
        copy.outputStreamForSync()
        read().verify(original)
        val pending = File(note.path + ".tmp")
        pending.outputStream().use { it.write(uri.toByteArray()); it.fd.sync() }
        if (!pending.renameTo(note)) throw IOException(t("无法保存恢复记录", "Cannot save the recovery record"))
        try {
            write(copy)
            read().verify(copy)
            note.delete()
        } catch (failure: Exception) {
            try { recover(read, write) } catch (retry: Exception) { failure.addSuppressed(retry) }
            throw failure
        }
    }
    private fun File.outputStreamForSync() = java.io.FileOutputStream(this, true).use { it.fd.sync() }
    fun recover(read: () -> InputStream, write: (File) -> Unit) {
        if (!copy.isFile) return
        val now = read().checksum()
        if (!now.contentEquals(copy.inputStream().checksum()) && (!original.isFile || !now.contentEquals(original.inputStream().checksum()))) {
            // Old journals have only the edited copy. A failed restore can also leave a prefix of the original.
            if (!read().prefixOf(copy) && (!original.isFile || !read().prefixOf(original))) return
            val good = if (original.isFile) original else copy
            write(good)
            read().verify(good)
        }
        note.delete()
    }
    private fun InputStream.prefixOf(file: File): Boolean = buffered().use { actual ->
        file.inputStream().buffered().use { allowed ->
            while (true) {
                val byte = actual.read()
                if (byte < 0) break
                if (allowed.read() != byte) return false
            }
            true
        }
    }
    fun clean() { if (!note.exists()) { original.delete(); copy.delete(); File(note.path + ".tmp").delete() } }
}
