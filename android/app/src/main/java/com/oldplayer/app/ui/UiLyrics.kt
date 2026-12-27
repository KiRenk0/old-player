package com.oldplayer.app.ui

import android.content.ActivityNotFoundException
import android.content.ClipData
import android.content.Intent
import android.graphics.Bitmap
import androidx.core.content.FileProvider
import com.oldplayer.core.ErrorLog
import com.oldplayer.core.library.TagEdit
import com.oldplayer.core.library.Track
import com.oldplayer.core.lyrics.LyricEditor
import com.oldplayer.core.lyrics.LyricWriter
import com.oldplayer.core.t
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.IOException

fun Ui.lyricMenu() {
    val song = track ?: return
    val look = lyricLook
    menu = Menu(t("歌词", "Lyrics"), listOfNotNull(
        Action(t("编辑和打轴…", "Edit and time…"), Icons.Tag) { editLyrics(song) },
        Action(t("做成分享图…", "Make a picture to share…"), Icons.Camera) { lyricCard(song) }.takeIf { lyrics.lines.isNotEmpty() },
        Action(t("显示翻译", "Show translations"), on = look.translation) { lookLyrics(look.copy(translation = !look.translation)) },
        Action(t("显示音译", "Show transliterations"), on = look.roman) { lookLyrics(look.copy(roman = !look.roman)) },
        Action(t("外观和显示位置…", "Look and places…"), Icons.Tune) { windows.add(Window.LyricLooks) }))
}

fun Ui.editLyrics(song: Track) {
    // The listener's shift is worked into the times.
    val e = LyricEditor(lyrics)
    if (lyrics.synced && lyricOffsetMs != 0) e.moveAll(-lyricOffsetMs)
    windows.add(Window.LyricEdit(song, e.document()))
}

fun Ui.lyricCard(song: Track) { windows.add(Window.LyricCard(song, lyrics, if (lyrics.synced) lyrics.indexAt(lyricMs()).coerceAtLeast(0) else 0)) }

/** What can be done with one line of the editor. */
fun Ui.lineMenu(w: Window.LyricEdit, i: Int) {
    val l = w.editor.lines.getOrNull(i) ?: return
    val here = track?.id == w.song.id
    menu = Menu(l.text, listOfNotNull(
        l.start?.let { at -> Action(t("从这里播放", "Play from here"), Icons.Play) { (at / 1000.0 - 0.3).coerceAtLeast(0.0).let { if (here) player.seek(it) else player.playAll(listOf(w.song), 0, it) } } },
        Action(t("从这一行开始打轴", "Time from this line"), Icons.Clock) { w.change { select(i) } },
        Action(t("修改文字、音译、翻译…", "Change words, transliteration, translation…"), Icons.Tag) { windows.add(Window.LyricLineEdit(w, i)) },
        l.start?.let { Action(t("提前 100 毫秒", "100 ms earlier"), Icons.Rewind) { w.change { move(i, -100) } } },
        l.start?.let { Action(t("推后 100 毫秒", "100 ms later"), Icons.Forward) { w.change { move(i, 100) } } },
        Action(t("在下面加一行…", "Add a line below…"), Icons.Plus) { windows.add(Window.Name(t("新的一行", "A new line"), "", t("歌词", "Words")) { text -> w.change { insert(i + 1, text) } }) },
        Action(t("删除这一行", "Delete this line"), Icons.Close, danger = true) { w.change { remove(i) } }))
}

private fun lrc(w: Window.LyricEdit) = LyricWriter.lrc(w.editor.document(), true, listOf("ti" to w.song.title, "ar" to w.song.artist, "al" to w.song.album))

/** Where edited lyrics go. The library comes first, because no file is touched. */
fun Ui.keepMenu(w: Window.LyricEdit) {
    if (!w.editor.canSave) {
        music.message(if (w.editor.lines.isEmpty()) t("没有歌词可以保存", "There are no lyrics to save") else t("有些行还没有时间。请标完，或者清除全部时间。", "Some lines have no time. Time them all, or clear all times."))
        return
    }
    val song = w.song
    forever.launch {
        val own = withContext(Dispatchers.IO) { music.db.ownLyrics(song.id) != null }
        menu = Menu(t("保存歌词", "Save the lyrics"), listOfNotNull(
            Action(t("保存到曲库（不改动文件）", "In the library (no file is touched)"), Icons.Check) { store(w) { music.db.setOwnLyrics(song.id, lrc(w)) } }.takeIf { song.id > 0 },
            Action(t("导出 .lrc 文件…", "Export an .lrc file…"), Icons.Lyrics) {
                lyricsToExport = lrc(w)
                pendingExportName = (if (song.isNetwork || song.isCue) song.displayTitle.replace('/', '_') else Track.nameOf(song.uri).substringBeforeLast('.')) + ".lrc"
                w.dirty = false
                wish(Wish.ExportLyrics)
            },
            Action(t("写进歌曲标签", "Into the tags of the song"), Icons.Tag) { w.dirty = false; saveTags(listOf(song), TagEdit(mapOf(TagEdit.LYRICS to lrc(w)))) }.takeIf { editable(song) },
            Action(t("恢复原来的歌词", "Back to the original lyrics"), Icons.Close, danger = true) { store(w) { music.db.deleteOwnLyrics(song.id) } }.takeIf { own }))
    }
}

/** The times have the listener's shift in them already, so it goes. */
private fun Ui.store(w: Window.LyricEdit, change: () -> Unit) = forever.launch {
    withContext(Dispatchers.IO) { change(); music.db.setLyricOffset(w.song.id, 0) }
    w.dirty = false
    windows.remove(w)
    if (track?.id == w.song.id) { setLyricOffset(0); lyricsAgain() }
    music.message(t("歌词已更新", "Lyrics updated"))
}

fun Ui.finishExportLyrics(open: () -> java.io.OutputStream?) = forever.launch(Dispatchers.IO) {
    try {
        (open() ?: throw IOException(t("无法写入文件", "Cannot write file"))).use { it.write(lyricsToExport.toByteArray()) }
        music.message(t("歌词已导出", "Lyrics exported"))
    } catch (e: IOException) { ErrorLog.write("lyrics", e.message ?: "$e", e); music.message(t("导出失败：${e.message}", "Export failed: ${e.message}")) }
}

// ---- pictures ----------------------------------------------------------------------------------

private fun png(b: Bitmap) = ByteArrayOutputStream().also { b.compress(Bitmap.CompressFormat.PNG, 100, it) }.toByteArray()

fun Ui.savePicture(b: Bitmap, name: String) = forever.launch {
    pendingYearReportPng = withContext(Dispatchers.Default) { png(b) }
    pendingExportName = name.map { if (it in "\\/:*?\"<>|") '_' else it }.joinToString("")
    wish(Wish.ExportYearReport)
}

fun Ui.sharePicture(b: Bitmap, title: String) = forever.launch {
    try {
        val file = withContext(Dispatchers.IO) { File(context.cacheDir, "shared").apply { mkdirs() }.resolve("lyrics.png").also { it.writeBytes(png(b)) } }
        val uri = FileProvider.getUriForFile(context, "${context.packageName}.files", file)
        val send = Intent(Intent.ACTION_SEND).setType("image/png").putExtra(Intent.EXTRA_STREAM, uri).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        send.clipData = ClipData.newRawUri(null, uri) // the chooser shows a preview
        context.startActivity(Intent.createChooser(send, title).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_GRANT_READ_URI_PERMISSION))
    } catch (e: IOException) { music.message(e.message ?: "$e") } catch (e: ActivityNotFoundException) { music.message(e.message ?: "$e") }
}
