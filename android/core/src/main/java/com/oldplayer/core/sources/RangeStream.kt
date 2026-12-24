package com.oldplayer.core.sources

import com.oldplayer.core.t
import com.oldplayer.core.audio.ByteSource
import com.oldplayer.core.audio.ReadCancelled
import okhttp3.Call
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import java.io.File
import java.io.FileNotFoundException
import java.io.IOException
import java.io.RandomAccessFile
import java.nio.ByteBuffer
import java.security.MessageDigest
import java.util.concurrent.*
import java.util.concurrent.atomic.AtomicBoolean

/** The server answered, and the answer was no. Asking again would not help. */
class RefusedException(message: String) : IOException(message)

internal object Net {
    /** Threads for requests under way. They never wait for each other, so any number may run. */
    val pool: ExecutorService = Executors.newCachedThreadPool { Thread(it, "network").apply { isDaemon = true } }

    fun client(): OkHttpClient = OkHttpClient.Builder().connectTimeout(10, TimeUnit.SECONDS).readTimeout(15, TimeUnit.SECONDS).writeTimeout(15, TimeUnit.SECONDS).build()

    /** Turns a refusal into words the user can act on. */
    fun check(r: Response) {
        if (r.isSuccessful) return
        throw when (r.code) {
            401, 403 -> RefusedException(t("用户名或密码不正确，或没有访问权限", "Wrong user name or password, or no permission"))
            404, 410 -> RefusedException(t("服务器上找不到这个地址或文件", "The server does not have this address or file"))
            405, 501 -> RefusedException(t("这个地址不提供这种服务", "This address does not offer this service"))
            416 -> RefusedException(t("服务器上的文件是空的", "The file on the server is empty"))
            else -> IOException(t("服务器返回错误 ${r.code}", "The server returned error ${r.code}"))
        }
    }

    /** Waits for [f], but lets go as soon as [cancelled] is set. */
    fun <T> await(f: Future<T>, cancelled: () -> Boolean): T {
        while (true) {
            if (cancelled()) throw ReadCancelled()
            try { return f.get(40, TimeUnit.MILLISECONDS) }
            catch (_: TimeoutException) { }
            catch (e: ExecutionException) { throw when (val c = e.cause) { is IOException -> c; is java.util.concurrent.CancellationException -> ReadCancelled(); else -> IOException(c?.message ?: c.toString(), c) } }
        }
    }
}

/**
 * Seekable view of an HTTP resource, read in blocks by range request. Playback keeps the blocks on disk, so seeking back
 * or replaying costs nothing, and fetches a little ahead. Tag scanning keeps them in memory only. A port of HttpRangeStream.cs.
 *
 * @param cacheFolder null keeps everything in memory.
 * @param ahead how many blocks to fetch before they are asked for.
 */
class RangeStream(private val http: OkHttpClient, private val request: () -> Request.Builder, cacheKey: String, cacheFolder: File?, private val ahead: Int = 0,
    private val cancelled: AtomicBoolean = AtomicBoolean()) : ByteSource {
    private val blocks = HashMap<Long, Future<*>>() // here already, or on the way
    private val memory = HashMap<Long, ByteArray>()
    private val calls = HashSet<Call>()
    private val base = cacheFolder?.let { it.mkdirs(); File(it, MessageDigest.getInstance("SHA-256").digest(cacheKey.toByteArray()).take(16).joinToString("") { b -> "%02x".format(b) }) }
    private val disk = base?.let { RandomAccessFile(it.path + ".dat", "rw").channel }
    @Volatile private var closed = false
    private var stamp = ""
    private var size = 0L
    private var position = 0L

    init {
        try {
            val (known, have) = base?.let(::readMap) ?: ("" to emptyList())
            Net.await(Net.pool.submit { first(known, have) }, ::over)
            base?.let { File(it.path + ".dat").setLastModified(System.currentTimeMillis()) }
        } catch (e: Throwable) {
            closed = true
            hangUp()
            disk?.close()
            throw e
        }
    }

    private fun over() = closed || cancelled.get()

    private fun <T> ask(range: LongRange, use: (Response) -> T): T {
        val call = http.newCall(request().header("Range", "bytes=${range.first}-${range.last}").header("Accept-Encoding", "identity").build())
        synchronized(calls) { calls.add(call) }
        try {
            if (over()) throw ReadCancelled()
            return call.execute().use(use)
        } finally { synchronized(calls) { calls.remove(call) } }
    }

    private fun <T> patiently(work: () -> T): T {
        var attempt = 1
        while (true) {
            try { return work() } catch (e: IOException) {
                if (over()) throw ReadCancelled()
                if (e is RefusedException || attempt == ATTEMPTS) throw if (e is java.io.InterruptedIOException) IOException(t("网络连接超时", "The network connection timed out")) else e
            }
            Thread.sleep(300L * attempt++)
        }
    }

    /** The first answer tells length and version, and brings the first block along unless it is cached. */
    private fun first(known: String, have: List<Long>) = patiently {
        ask(0L..if (0L in have) 0L else BLOCK - 1L) { r ->
            Net.check(r)
            // Subsonic reports errors as a normal answer with a text body.
            val type = r.header("Content-Type").orEmpty().substringBefore(';').trim().lowercase()
            if (type in setOf("application/json", "application/xml", "text/xml", "text/html")) throw RefusedException(t("服务器没有返回这首歌的内容", "The server did not send this song"))
            val whole = r.code != 206
            size = if (whole) r.body.contentLength() else r.header("Content-Range")?.substringAfterLast('/')?.toLongOrNull() ?: throw IOException(t("服务器没有说明文件长度", "The server did not tell the file's length"))
            stamp = "$size|${r.header("ETag") ?: r.header("Last-Modified").orEmpty()}"
            if (stamp == known) synchronized(blocks) { for (b in have) blocks[b] = DONE }
            val input = r.body.byteStream()
            if (!whole) {
                if (0L !in have) keep(0, input.exactly(minOf(BLOCK.toLong(), size).toInt()))
            } else if (size <= 0 || blocks.size.toLong() != (size + BLOCK - 1) / BLOCK) {
                // The server ignores ranges, so take the whole file once and serve seeks from the cache.
                var total = 0L
                var b = 0L
                while (true) {
                    val data = ByteArray(BLOCK)
                    var n = 0
                    while (n < BLOCK) { if (over()) throw ReadCancelled(); val k = input.read(data, n, BLOCK - n); if (k < 0) break; n += k }
                    if (n > 0) keep(b++, data.copyOf(n))
                    total += n
                    if (n < BLOCK) break
                }
                if (size >= 0 && total != size) throw IOException(t("文件没有下载完整", "The file was not downloaded completely"))
                size = total
            }
        }
    }

    private fun java.io.InputStream.exactly(count: Int): ByteArray {
        val data = ByteArray(count)
        var n = 0
        while (n < count) { val k = read(data, n, count - n); if (k < 0) throw IOException(t("连接中断", "The connection broke off")); n += k }
        return data
    }

    private fun keep(block: Long, data: ByteArray) {
        if (disk != null) { val b = ByteBuffer.wrap(data); var at = block * BLOCK; while (b.hasRemaining()) at += disk.write(b, at) }
        else synchronized(memory) { memory[block] = data }
        synchronized(blocks) { if (blocks[block] == null) blocks[block] = DONE }
    }

    private fun need(block: Long): Future<*> = synchronized(blocks) {
        blocks[block]?.takeUnless { it.isDone && failed(it) } ?: Net.pool.submit { fetch(block) }.also { blocks[block] = it }
    }
    private fun failed(f: Future<*>) = try { f.get(); false } catch (_: Exception) { true }

    private fun fetch(block: Long) = patiently {
        val from = block * BLOCK
        val to = minOf(size, from + BLOCK) - 1
        ask(from..to) { r ->
            Net.check(r)
            if (r.code != 206 || r.header("Content-Range")?.substringAfter("bytes ")?.substringBefore('-')?.trim()?.toLongOrNull() != from) throw IOException(t("服务器没有按要求返回文件片段", "The server did not send the requested part of the file"))
            keep(block, r.body.byteStream().exactly((to - from + 1).toInt()))
        }
    }

    override fun length() = size

    override fun seek(offset: Long, whence: Int): Long {
        val to = when (whence) { 0 -> offset; 1 -> position + offset; else -> size + offset }
        if (to < 0) throw IOException(t("位置无效", "Invalid position"))
        position = to
        return to
    }

    override fun read(buffer: ByteArray, size: Int): Int {
        if (position >= this.size || size <= 0) return 0
        val block = position / BLOCK
        val wanted = need(block)
        for (i in 1..ahead) if ((block + i) * BLOCK < this.size) need(block + i)
        Net.await(wanted, ::over)
        val from = (position - block * BLOCK).toInt()
        val n = minOf(size.toLong(), minOf((block + 1) * BLOCK, this.size) - position).toInt()
        if (disk != null) {
            val b = ByteBuffer.wrap(buffer, 0, n)
            while (b.hasRemaining()) if (disk.read(b, position + b.position()) < 0) throw IOException(t("缓存文件不完整", "The cached file is incomplete"))
        } else synchronized(memory) { memory[block]!! }.copyInto(buffer, 0, from, from + n)
        position += n
        return n
    }

    private fun hangUp() = synchronized(calls) { calls.toList() }.forEach { it.cancel() }

    override fun close() {
        if (closed) return
        closed = true
        hangUp()
        if (disk == null) return
        try {
            val have = synchronized(blocks) { blocks.filterValues { it.isDone && !failed(it) }.keys.toSet() }
            val (now, others) = readMap(base!!) // a cover may have been read from the same file meanwhile
            File(base.path + ".map").writeText((listOf(stamp) + (have + if (now == stamp) others else emptyList()).sorted()).joinToString("\n"))
        } catch (_: IOException) { } // only costs fetching it again
        disk.close()
    }

    companion object {
        private const val BLOCK = 256 * 1024
        private const val ATTEMPTS = 3
        private val DONE: Future<*> = CompletableFuture.completedFuture(null)

        /** First line is the version of the file on the server, then one block number a line. */
        private fun readMap(base: File): Pair<String, List<Long>> = try {
            val lines = File(base.path + ".map").readLines()
            lines[0] to lines.drop(1).map { it.toLong() }
        } catch (_: IOException) { "" to emptyList() } catch (_: RuntimeException) { "" to emptyList() }

        /** Deletes the least recently used songs until the folder fits. */
        fun trim(folder: File, most: Long) {
            var total = 0L
            for (f in folder.listFiles { f -> f.name.endsWith(".dat") }.orEmpty().sortedByDescending { it.lastModified() }) {
                val base = File(f.path.removeSuffix(".dat"))
                total += minOf(f.length(), readMap(base).second.size.toLong() * BLOCK)
                if (total > most) { f.delete(); File(base.path + ".map").delete() }
            }
        }
    }
}
