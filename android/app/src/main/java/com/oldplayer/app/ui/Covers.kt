package com.oldplayer.app.ui

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.util.LruCache
import androidx.compose.runtime.*
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import com.oldplayer.core.library.OnlineCovers
import com.oldplayer.core.library.SongFiles
import com.oldplayer.core.library.Track
import kotlinx.coroutines.*
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import java.io.File
import java.security.MessageDigest

/** Cover pictures in three sizes. The middle one is kept on disk, because digging it out of a song is slow. */
class Covers(context: Context, private val files: SongFiles, private val onlineEnabled: () -> Boolean = { false }, private val pluginCover: suspend (Track) -> ByteArray? = { null }) {
    private val folder = File(context.cacheDir, "covers").apply { mkdirs() }
    private val onlineFolder = File(context.cacheDir, "online-covers")
    private val memory = object : LruCache<String, ImageBitmap>((Runtime.getRuntime().maxMemory() / 6 / 1024).toInt()) {
        override fun sizeOf(key: String, value: ImageBitmap) = value.width * value.height * 4 / 1024 + 1
    }
    private val gate = Semaphore(3)

    private fun key(t: Track, size: Int) = "$size ${t.modifiedAt} ${t.uri}"
    fun ready(t: Track, size: Int): ImageBitmap? = memory[key(t, size)]
    fun forget() = memory.evictAll()
    fun put(t: Track, size: Int, image: ImageBitmap) { memory.put(key(t, size), image) }

    suspend fun load(t: Track, size: Int): ImageBitmap? = ready(t, size) ?: gate.withPermit {
        ready(t, size) ?: withContext(Dispatchers.IO) {
            val saved = File(folder, MessageDigest.getInstance("SHA-1").digest(key(t, 0).toByteArray()).joinToString("") { "%02x".format(it) })
            val image = if (saved.exists() && (size <= MIDDLE || saved.length() == 0L)) saved.readBytes().let { if (it.isEmpty()) null else decode(it, size) }
            else {
                var data = try { files.cover(t.uri) } catch (_: java.io.IOException) { return@withContext null } // the server is away; ask again another time
                if (data == null) data = pluginCover(t)
                if (data == null && onlineEnabled() && t.album.isNotEmpty()) data = OnlineCovers.find(t, onlineFolder)
                val whole = data?.let { decode(it, maxOf(size, MIDDLE)) }
                if (whole != null || !onlineEnabled()) {
                    if (!saved.exists()) saved.outputStream().use { o -> whole?.let { shrink(it, MIDDLE).compress(Bitmap.CompressFormat.JPEG, 90, o) } }
                }
                whole?.let { shrink(it, size) }
            }
            image?.asImageBitmap()?.also { put(t, size, it) }
        }
    }

    private fun decode(data: ByteArray, size: Int): Bitmap? {
        val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(data, 0, data.size, o)
        if (o.outWidth <= 0) return null
        o.inSampleSize = maxOf(1, Integer.highestOneBit(maxOf(1, minOf(o.outWidth, o.outHeight) / size)))
        o.inJustDecodeBounds = false
        return BitmapFactory.decodeByteArray(data, 0, data.size, o)?.let { shrink(it, size) }
    }

    private fun shrink(b: Bitmap, size: Int): Bitmap {
        val side = minOf(b.width, b.height)
        if (side <= size) return b
        return Bitmap.createScaledBitmap(b, b.width * size / side, b.height * size / side, true)
    }

    /** Pictures of songs that changed on disk are found under a new name; the old ones go when the folder grows large. */
    fun trim() {
        val all = folder.listFiles() ?: return
        var total = all.sumOf { it.length() }
        if (total > 200_000_000) for (f in all.sortedBy { it.lastModified() }) { total -= f.length(); f.delete(); if (total < 150_000_000) break }
    }

    companion object { const val SMALL = 168; const val MIDDLE = 480; const val LARGE = 1080 }
}

@Composable
fun rememberCover(track: Track?, size: Int): ImageBitmap? {
    val covers = LocalUi.current.covers
    if (track == null) return null
    val image by produceState(covers.ready(track, size) ?: covers.ready(track, Covers.MIDDLE), track.uri, track.modifiedAt, size) {
        value = covers.ready(track, size)
        if (value == null) { delay(60); value = covers.load(track, size) } // rows flying past during a scroll are not worth reading
    }
    return image
}
