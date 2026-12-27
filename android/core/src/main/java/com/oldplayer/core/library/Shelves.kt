package com.oldplayer.core.library

import android.content.ContentValues
import android.content.Context
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.DocumentsContract
import android.provider.MediaStore
import androidx.annotation.RequiresApi
import com.oldplayer.core.t
import java.io.File
import java.io.IOException

/** Places for new files. */
object Shelves {
    const val USUAL = "Old Player"

    /** [folder] is a folder the user picked, or empty for Music/Old Player. */
    fun of(context: Context, folder: String): Shelf = when {
        folder.isNotEmpty() -> TreeShelf(context, Uri.parse(folder))
        Build.VERSION.SDK_INT >= 29 -> MediaShelf(context, USUAL)
        else -> FolderShelf(File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_MUSIC), USUAL))
    }

    fun nameOf(folder: String): String = if (folder.isEmpty()) "${t("音乐", "Music")}/$USUAL" else try { DocumentsContract.getTreeDocumentId(Uri.parse(folder)).substringAfter(':').ifEmpty { "/" } } catch (_: IllegalArgumentException) { folder }

    internal fun typeOf(name: String) = when (name.substringAfterLast('.', "").lowercase()) {
        "flac" -> "audio/flac"; "m4a" -> "audio/mp4"; "mp3" -> "audio/mpeg"; "wav" -> "audio/x-wav"; "opus", "ogg" -> "audio/ogg"; "wv" -> "audio/x-wavpack"; else -> "application/octet-stream"
    }
}

/** A plain folder, for older Androids and tests. */
class FolderShelf(private val root: File) : Shelf {
    private fun destination(path: String): File {
        validatePath(path)
        val dest = File(root, path)
        if (!dest.canonicalFile.toPath().startsWith(root.canonicalFile.toPath())) throw IOException(t("超出目标文件夹", "Outside the destination folder"))
        return dest
    }
    override fun has(path: String) = destination(path).exists()
    override fun discard(path: String, uri: String, digest: ByteArray): Boolean {
        val file = destination(path)
        return file.path == uri && file.isFile && file.inputStream().checksum().contentEquals(digest) && file.delete()
    }
    override fun put(path: String, file: File, replace: Boolean): String {
        val to = destination(path)
        if (to.exists()) throw IOException(t("目标已存在", "The file already exists"))
        to.parentFile?.mkdirs()
        val part = File.createTempFile(".op-", ".part", to.parentFile)
        try {
            file.inputStream().use { from -> part.outputStream().use { out -> from.copyTo(out); out.fd.sync() } }
            part.inputStream().verify(file)
            java.nio.file.Files.move(part.toPath(), to.toPath())
        } finally { part.delete() }
        return to.path
    }
}

/** The phone's own music folder. New files need no permission there. */
@RequiresApi(29)
class MediaShelf(private val context: Context, private val folder: String) : Shelf {
    override val supportsCue get() = false
    private val table = MediaStore.Audio.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY)
    private fun place(path: String) = "${Environment.DIRECTORY_MUSIC}/$folder/" + path.substringBeforeLast('/', "").let { if (it.isEmpty()) "" else "$it/" }

    private fun find(path: String): Uri? = context.contentResolver.query(table, arrayOf(MediaStore.Audio.Media._ID), "${MediaStore.Audio.Media.RELATIVE_PATH}=? AND ${MediaStore.Audio.Media.DISPLAY_NAME}=?",
        arrayOf(place(path), path.substringAfterLast('/')), null)?.use { if (it.moveToFirst()) Uri.withAppendedPath(table, "${it.getLong(0)}") else null }

    private fun file(path: String) = File(Environment.getExternalStorageDirectory(), place(path) + path.substringAfterLast('/'))
    override fun has(path: String) = file(path).exists() || find(path) != null
    override fun discard(path: String, uri: String, digest: ByteArray): Boolean {
        val row = find(path) ?: return false
        return row.toString() == uri && context.contentResolver.openInputStream(row)?.checksum().contentEquals(digest) && context.contentResolver.delete(row, null, null) == 1
    }

    override fun put(path: String, file: File, replace: Boolean): String {
        validatePath(path)
        val type = Shelves.typeOf(path)
        // The system keeps other kinds of files out of the music folder.
        if (!type.startsWith("audio/")) throw IOException(t("系统不允许在音乐文件夹里保存 ${path.substringAfterLast('/')}，请改选一个文件夹", "The system does not allow ${path.substringAfterLast('/')} in the music folder; choose another folder"))
        val resolver = context.contentResolver
        try {
            if (has(path)) throw IOException(t("目标已存在", "The file already exists"))
            val row = resolver.insert(table, ContentValues().apply {
                put(MediaStore.Audio.Media.DISPLAY_NAME, path.substringAfterLast('/')); put(MediaStore.Audio.Media.RELATIVE_PATH, place(path)); put(MediaStore.Audio.Media.MIME_TYPE, type); put(MediaStore.Audio.Media.IS_PENDING, 1)
            }) ?: throw IOException(t("没有写入", "Could not be written"))
            var good = false
            try {
                (resolver.openFileDescriptor(row, "w") ?: throw IOException(t("没有写入", "Could not be written"))).use { out ->
                    java.io.FileOutputStream(out.fileDescriptor).let { o -> file.inputStream().use { it.copyTo(o) }; o.flush(); out.fileDescriptor.sync() }
                    if (out.statSize != file.length()) throw IOException(t("没有写完整", "Not all of it was written"))
                }
                resolver.openInputStream(row)?.verify(file) ?: throw IOException(t("无法校验副本", "Cannot verify the copy"))
                if (resolver.update(row, ContentValues().apply { put(MediaStore.Audio.Media.IS_PENDING, 0) }, null, null) != 1) throw IOException(t("没有写入", "Could not be written"))
                good = true
            } finally { if (!good) resolver.delete(row, null, null) }
            return row.toString()
        } catch (e: SecurityException) { throw IOException(t("没有写入的权限", "No permission to write there"), e) } catch (e: IllegalArgumentException) { throw IOException(e.message, e) } catch (e: IllegalStateException) { throw IOException(e.message, e) }
    }
}

/** A folder the user picked, on the phone, a card or anywhere else that hands out documents. */
class TreeShelf(private val context: Context, private val tree: Uri) : Shelf {
    private val resolver get() = context.contentResolver
    private val root get() = DocumentsContract.buildDocumentUriUsingTree(tree, DocumentsContract.getTreeDocumentId(tree))

    private fun child(folder: Uri, name: String): Uri? {
        val list = DocumentsContract.buildChildDocumentsUriUsingTree(tree, DocumentsContract.getDocumentId(folder))
        resolver.query(list, arrayOf(DocumentsContract.Document.COLUMN_DOCUMENT_ID, DocumentsContract.Document.COLUMN_DISPLAY_NAME), null, null, null)?.use {
            while (it.moveToNext()) if (it.getString(1).equals(name, true)) return DocumentsContract.buildDocumentUriUsingTree(tree, it.getString(0))
        }
        return null
    }

    // Looking through the same folder for every song of an album takes long on slow providers.
    private val folders = HashMap<String, Uri>()
    @Synchronized fun folder(path: String, make: Boolean): Uri? {
        if (path.isEmpty()) return root
        folders[path]?.let { return it }
        val above = folder(path.substringBeforeLast('/', ""), make) ?: return null
        val name = path.substringAfterLast('/')
        return (child(above, name) ?: if (make) DocumentsContract.createDocument(resolver, above, DocumentsContract.Document.MIME_TYPE_DIR, name) else null)?.also { folders[path] = it }
    }

    fun find(path: String): Uri? = tidy { folder(path.substringBeforeLast('/', ""), false)?.let { child(it, path.substringAfterLast('/')) } }
    override fun has(path: String) = find(path) != null
    override fun discard(path: String, uri: String, digest: ByteArray): Boolean = tidy {
        val row = find(path) ?: return@tidy false
        row.toString() == uri && resolver.openInputStream(row)?.checksum().contentEquals(digest) && DocumentsContract.deleteDocument(resolver, row)
    }

    override fun put(path: String, file: File, replace: Boolean): String = tidy {
        validatePath(path)
        val folder = folder(path.substringBeforeLast('/', ""), true) ?: throw IOException(t("无法创建文件夹", "The folder could not be made"))
        val name = path.substringAfterLast('/')
        if (child(folder, name) != null) throw IOException(t("目标已存在", "The file already exists"))
        // A neutral type, or the provider may add an ending of its own.
        val made = DocumentsContract.createDocument(resolver, folder, "application/octet-stream", name) ?: throw IOException(t("没有写入", "Could not be written"))
        var good = false
        try {
            (resolver.openFileDescriptor(made, "w") ?: throw IOException(t("没有写入", "Could not be written"))).use { out ->
                java.io.FileOutputStream(out.fileDescriptor).let { o -> file.inputStream().use { it.copyTo(o) }; o.flush() }
            }
            resolver.openInputStream(made)?.verify(file) ?: throw IOException(t("无法校验副本", "Cannot verify the copy"))
            if (child(folder, name) != made) throw IOException(t("系统更改了文件名", "The provider changed the name"))
            good = true
        } finally { if (!good) try { DocumentsContract.deleteDocument(resolver, made) } catch (_: IOException) { } catch (_: SecurityException) { } }
        made.toString()
    }

    private fun <T> tidy(act: () -> T): T = try { act() } catch (e: SecurityException) { throw IOException(t("没有这个文件夹的权限，请重新选择", "This folder may not be used any more; choose it again"), e) }
        catch (e: IllegalArgumentException) { throw IOException(e.message, e) } catch (e: IllegalStateException) { throw IOException(e.message, e) } catch (e: UnsupportedOperationException) { throw IOException(t("这个位置不支持写入", "Files cannot be written there"), e) }
}
