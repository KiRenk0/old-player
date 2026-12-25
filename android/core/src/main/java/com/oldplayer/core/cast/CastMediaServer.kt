package com.oldplayer.core.cast

import java.io.Closeable
import java.io.InputStream
import java.net.Inet4Address
import java.net.NetworkInterface
import java.net.ServerSocket
import java.net.Socket
import java.security.SecureRandom
import kotlin.concurrent.thread

/** Ephemeral LAN HTTP server with random per-session token paths and Range support for DLNA/Chromecast. */
class CastMediaServer : Closeable {
    private val server = ServerSocket(0)
    private val token = ByteArray(16).also { SecureRandom().nextBytes(it) }.joinToString("") { "%02x".format(it) }
    @Volatile private var openStream: (() -> InputStream)? = null
    @Volatile private var length = 0L
    @Volatile private var contentType = "application/octet-stream"
    @Volatile private var closed = false

    val port: Int get() = server.localPort

    init {
        thread(isDaemon = true, name = "cast-http") {
            while (!closed) {
                val socket = try { server.accept() } catch (_: Exception) { break }
                thread(isDaemon = true) { handle(socket) }
            }
        }
    }

    fun setTrack(fileName: String, length: Long, open: () -> InputStream): String {
        this.openStream = open
        this.length = length
        this.contentType = mimeTypeFor(fileName)
        return "http://${localLanIp()}:$port/$token/${java.net.URLEncoder.encode(fileName, "UTF-8").replace("+", "%20")}"
    }

    private fun handle(socket: Socket) = socket.use { s ->
        try {
            val input = s.getInputStream()
            val output = s.getOutputStream()
            val reqLine = readLine(input) ?: return
            val parts = reqLine.split(' ')
            if (parts.size < 2) return
            val method = parts[0].uppercase()
            val path = parts[1]
            var rangeHeader: String? = null
            while (true) {
                val line = readLine(input)
                if (line.isNullOrEmpty()) break
                if (line.startsWith("Range:", ignoreCase = true)) rangeHeader = line.substring(6).trim()
            }
            val opener = openStream
            if (!path.startsWith("/$token/") || opener == null) {
                output.write("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n".toByteArray())
                return
            }
            val range = parseRange(rangeHeader, length)
            val start = range?.first ?: 0L
            val end = range?.second ?: maxOf(0L, length - 1)
            val sendLen = if (length > 0) end - start + 1 else -1L
            val headers = buildString {
                append(if (range != null) "HTTP/1.1 206 Partial Content\r\n" else "HTTP/1.1 200 OK\r\n")
                append("Content-Type: $contentType\r\n")
                append("Accept-Ranges: bytes\r\n")
                if (range != null) append("Content-Range: bytes $start-$end/$length\r\n")
                if (sendLen >= 0) append("Content-Length: $sendLen\r\n")
                append("Connection: close\r\n\r\n")
            }
            output.write(headers.toByteArray())
            if (method == "HEAD") return
            opener().use { stream ->
                var toSkip = start
                while (toSkip > 0) {
                    val skipped = stream.skip(toSkip)
                    if (skipped <= 0) break
                    toSkip -= skipped
                }
                val buf = ByteArray(64 * 1024)
                var remaining = if (sendLen >= 0) sendLen else Long.MAX_VALUE
                while (remaining > 0 && !closed) {
                    val n = stream.read(buf, 0, minOf(buf.size.toLong(), remaining).toInt())
                    if (n <= 0) break
                    output.write(buf, 0, n)
                    if (sendLen >= 0) remaining -= n
                }
            }
        } catch (_: Exception) { }
    }

    private fun readLine(input: InputStream): String? {
        val out = ArrayList<Byte>(128)
        while (out.size < 4096) {
            val b = input.read()
            if (b < 0) return if (out.isEmpty()) null else String(out.toByteArray(), Charsets.US_ASCII)
            if (b == '\n'.code) break
            if (b != '\r'.code) out.add(b.toByte())
        }
        return String(out.toByteArray(), Charsets.US_ASCII)
    }

    override fun close() {
        closed = true
        try { server.close() } catch (_: Exception) { }
    }

    companion object {
        fun mimeTypeFor(name: String) = when (name.substringAfterLast('.', "").lowercase()) {
            "mp3" -> "audio/mpeg"
            "flac" -> "audio/flac"
            "m4a", "mp4", "aac" -> "audio/mp4"
            "ogg", "oga", "opus" -> "audio/ogg"
            "wav" -> "audio/wav"
            "aif", "aiff" -> "audio/aiff"
            "wma" -> "audio/x-ms-wma"
            else -> "application/octet-stream"
        }

        fun parseRange(header: String?, total: Long): Pair<Long, Long>? {
            if (header.isNullOrBlank() || !header.startsWith("bytes=", ignoreCase = true) || total <= 0) return null
            val spec = header.substring(6).substringBefore(',').trim()
            val dash = spec.indexOf('-')
            if (dash < 0) return null
            val a = spec.substring(0, dash).trim()
            val b = spec.substring(dash + 1).trim()
            if (a.isEmpty()) {
                val suffix = b.toLongOrNull() ?: return null
                return if (suffix > 0) maxOf(0L, total - suffix) to (total - 1) else null
            }
            val start = a.toLongOrNull() ?: return null
            if (start < 0 || start >= total) return null
            val end = b.toLongOrNull()?.coerceAtMost(total - 1) ?: (total - 1)
            return if (end >= start) start to end else null
        }

        fun localLanIp(): String = try {
            NetworkInterface.getNetworkInterfaces().toList()
                .filter { it.isUp && !it.isLoopback }
                .flatMap { it.inetAddresses.toList() }
                .firstOrNull { it is Inet4Address && !it.isLoopbackAddress }?.hostAddress ?: "127.0.0.1"
        } catch (_: Exception) { "127.0.0.1" }
    }
}
