package com.oldplayer.core.library

import android.content.ContentValues
import android.content.Context
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.DocumentsContract
import android.provider.MediaStore
import com.oldplayer.core.t
import java.io.File
import java.io.IOException

/** [to] is a path below the folder the song's library lies in. A problem means the song stays where it is. */
data class MoveStep(val from: String, val to: String, val problem: String? = null)

/** Moves songs into folders named after their tags, and deletes them. The system decides what may be touched; ask it first. */
class FileMover(private val context: Context, private val tags: TagWriter) {
    private val storage = Environment.getExternalStorageDirectory().path

    /** Where a song's library begins: the folder the user picked, or the phone's music folder. */
    private fun rootOf(uri: String) = if (uri.startsWith("content:")) DocumentsContract.getTreeDocumentId(Uri.parse(uri)) else "$storage/${Environment.DIRECTORY_MUSIC}"

    /** The path below that folder, or null when the song lies elsewhere. */
    fun placeOf(uri: String): String? = try {
        (if (uri.startsWith("content:")) DocumentsContract.getDocumentId(Uri.parse(uri)) else uri).let { at -> rootOf(uri).let { root -> if (at.startsWith("$root/")) at.substring(root.length + 1) else if (root.endsWith(':') && at.startsWith(root)) at.substring(root.length) else null } }
    } catch (_: IllegalArgumentException) { null }

    fun plan(songs: List<Track>, pattern: String) = plan(songs, pattern, ::placeOf) { song, path ->
        if (song.startsWith("content:")) TreeShelf(context, Uri.parse(song)).has(path) else File("$storage/${Environment.DIRECTORY_MUSIC}", path).exists()
    }

    /** Blocks. Returns the song's new uri. */
    fun move(uri: String, to: String): String {
        try {
            validatePath(to)
            if (uri.startsWith("content:")) return moveDocument(Uri.parse(uri), to)
            val target = File("$storage/${Environment.DIRECTORY_MUSIC}", to)
            if (target.exists()) throw IOException(t("目标已存在", "The file already exists"))
            if (Build.VERSION.SDK_INT < 30) {
                target.parentFile?.mkdirs()
                java.nio.file.Files.move(File(uri).toPath(), target.toPath())
                // The system's index follows: without this the song would be there twice at the next scan.
                android.media.MediaScannerConnection.scanFile(context, arrayOf(uri, target.path), null, null)
                return target.path
            }
            val row = tags.storeUri(uri) ?: throw IOException(t("系统的媒体库里没有这个文件", "The system does not list this file"))
            context.contentResolver.update(row, ContentValues().apply {
                put(MediaStore.Audio.Media.RELATIVE_PATH, "${Environment.DIRECTORY_MUSIC}/" + to.substringBeforeLast('/', "").let { if (it.isEmpty()) "" else "$it/" })
                put(MediaStore.Audio.Media.DISPLAY_NAME, to.substringAfterLast('/'))
            }, null, null)
            if (!target.exists()) throw IOException(t("没有移动", "Not moved"))
            return target.path
        } catch (e: SecurityException) { throw IOException(t("没有写入这个文件的权限", "No permission to change this file"), e) }
        catch (e: IllegalStateException) { throw IOException(t("没有移动", "Not moved"), e) } catch (e: IllegalArgumentException) { throw IOException(t("没有移动", "Not moved"), e) }
        catch (e: UnsupportedOperationException) { throw IOException(t("这个位置不支持移动", "Files here cannot be moved"), e) }
    }

    private fun moveDocument(song: Uri, to: String): String {
        val resolver = context.contentResolver
        val tree = DocumentsContract.buildTreeDocumentUri(song.authority, DocumentsContract.getTreeDocumentId(song))
        val shelf = TreeShelf(context, tree)
        if (shelf.has(to)) throw IOException(t("目标已存在", "The file already exists"))
        val old = DocumentsContract.getDocumentId(song)
        val above = DocumentsContract.buildDocumentUriUsingTree(song, old.substringBeforeLast('/', old.substringBefore(':') + ":"))
        val folder = shelf.folder(to.substringBeforeLast('/', ""), true) ?: throw IOException(t("无法创建文件夹", "The folder could not be made"))
        val same = DocumentsContract.getDocumentId(above) == DocumentsContract.getDocumentId(folder)
        if (!same && shelf.has((to.substringBeforeLast('/', "") + "/" + Track.nameOf(song.toString())).trimStart('/'))) throw IOException(t("目标已存在", "The file already exists"))
        val moved = if (same) song
            else DocumentsContract.moveDocument(resolver, song, above, folder) ?: throw IOException(t("没有移动", "Not moved"))
        val name = to.substringAfterLast('/')
        // If a provider cannot rename after moving, keep the actual destination so undo still works.
        val named = if (Track.nameOf(moved.toString()) == name) moved else try { DocumentsContract.renameDocument(resolver, moved, name) ?: moved }
            catch (e: IOException) { if (same) throw e else moved }
            catch (e: RuntimeException) { if (same) throw e else moved }
        if (same && named == song && !placeOf(song.toString()).equals(to)) throw IOException(t("没有改名", "Not renamed"))
        // The answer may be a document without its tree, which could not be opened after the next start.
        return DocumentsContract.buildDocumentUriUsingTree(tree, DocumentsContract.getDocumentId(named)).toString()
    }

    /** Blocks. For documents, and for all files on older Androids; the media store has a question of its own for the rest. */
    fun delete(uri: String) {
        try {
            if (uri.startsWith("content:")) { if (!DocumentsContract.deleteDocument(context.contentResolver, Uri.parse(uri))) throw IOException(t("没有删除", "Not deleted")) }
            else { if (!File(uri).delete()) throw IOException(t("没有删除", "Not deleted")); android.media.MediaScannerConnection.scanFile(context, arrayOf(uri), null, null) }
        } catch (e: SecurityException) { throw IOException(t("没有删除这个文件的权限", "No permission to delete this file"), e) }
        catch (e: IllegalArgumentException) { throw IOException(t("没有删除", "Not deleted"), e) } catch (e: IllegalStateException) { throw IOException(t("没有删除", "Not deleted"), e) } catch (e: java.io.FileNotFoundException) { throw IOException(t("文件已经不在了", "The file is gone already"), e) }
    }

    companion object {
        fun copyPlan(songs: List<Track>, pattern: String, shelf: Shelf): List<MoveStep> {
            val format = TitleFormat.parse(pattern)
            val used = HashSet<String>()
            return songs.filter { !it.isNetwork && !it.isCue }.distinctBy { it.uri }.map { s ->
                val name = FileNames.build(s, format)
                val to = name + "." + Track.nameOf(s.uri).substringAfterLast('.')
                val problem = when {
                    name.isEmpty() -> t("文件名为空", "The name is empty")
                    !used.add(to.lowercase()) -> t("与另一首重名", "Same name as another song")
                    shelf.has(to) -> t("目标已存在", "The file already exists")
                    else -> null
                }
                MoveStep(s.uri, to, problem)
            }
        }

        /** [placeOf] gives a song's path in its library, [taken] says whether there is a file at another one. */
        fun plan(songs: List<Track>, pattern: String, placeOf: (String) -> String?, taken: (String, String) -> Boolean): List<MoveStep> {
            val format = TitleFormat.parse(pattern)
            val used = HashSet<String>()
            return songs.filter { !it.isNetwork }.distinctBy { it.uri }.mapNotNull { s ->
                if (s.isCue) return@mapNotNull MoveStep(s.uri, "", t("整轨文件和它的 CUE 要一起手动移动", "A file with a CUE sheet has to be moved by hand, together with it"))
                val name = FileNames.build(s, format)
                val to = name + "." + Track.nameOf(s.uri).substringAfterLast('.')
                val now = placeOf(s.uri) ?: return@mapNotNull MoveStep(s.uri, to, t("不在音乐文件夹里，请先把所在文件夹加入曲库", "Not in the music folder; add its folder to the library first"))
                if (now == to) return@mapNotNull null
                MoveStep(s.uri, to, if (name.isEmpty()) t("文件名为空", "The name is empty") else if (!used.add(to.lowercase())) t("与另一首重名", "Same name as another song")
                    else if (!now.equals(to, true) && taken(s.uri, to)) t("目标已存在", "The file already exists") else null)
            }
        }
    }
}
