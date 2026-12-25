package com.oldplayer.core

import java.io.File
import java.io.IOException
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/** Local-only error log with size cap and user-controlled sharing. Never sends anything over the network. */
object ErrorLog {
    private const val MAX_BYTES = 512L * 1024
    private const val KEEP_BYTES = 256 * 1024
    private val lock = Any()
    @Volatile var file: File? = null; private set

    fun init(path: File) = synchronized(lock) {
        file = path
        path.parentFile?.mkdirs()
    }

    fun write(category: String, message: String, error: Throwable? = null) {
        val target = file ?: return
        val time = SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.US).format(Date())
        val entry = buildString {
            append("[$time] [$category] $message\n")
            if (error != null) append(error.stackTraceToString()).append('\n')
            append('\n')
        }
        synchronized(lock) {
            try {
                if (target.exists() && target.length() > MAX_BYTES) {
                    val bytes = target.readBytes()
                    var start = maxOf(0, bytes.size - KEEP_BYTES)
                    while (start < bytes.size && bytes[start] != '\n'.code.toByte()) start++
                    if (start < bytes.size) start++
                    target.writeBytes(bytes.copyOfRange(start, bytes.size))
                }
                target.appendText(entry)
            } catch (_: IOException) { }
        }
    }

    fun readAll(): String {
        val target = file ?: return ""
        return synchronized(lock) {
            try { if (target.exists()) target.readText() else "" } catch (_: IOException) { "" }
        }
    }

    fun clear() {
        val target = file ?: return
        synchronized(lock) {
            try { if (target.exists()) target.delete() } catch (_: IOException) { }
        }
    }
}
