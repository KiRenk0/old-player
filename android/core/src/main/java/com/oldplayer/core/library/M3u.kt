package com.oldplayer.core.library

import java.net.URI
import kotlin.math.abs
import kotlin.math.roundToInt

data class M3uEntry(val pathOrUri: String, val titleHint: String?, val artistHint: String?, val durationSeconds: Int?)

object M3u {
    fun export(tracks: List<Track>): String = buildString {
        appendLine("#EXTM3U")
        for (t in tracks) {
            val secs = if (t.durationMs > 0) (t.durationMs / 1000.0).roundToInt() else -1
            val label = if (t.artist.isNotEmpty()) "${t.artist} - ${t.displayTitle}" else t.displayTitle
            appendLine("#EXTINF:$secs,$label")
            appendLine(t.uri)
        }
    }

    fun parse(bytes: ByteArray): List<M3uEntry> = parse(TextFile.decode(bytes))

    fun parse(text: String): List<M3uEntry> {
        val entries = ArrayList<M3uEntry>()
        var title: String? = null
        var artist: String? = null
        var duration: Int? = null
        for (raw in text.split('\r', '\n')) {
            val line = raw.trim()
            if (line.isEmpty()) continue
            if (line.startsWith("#EXTINF:", ignoreCase = true)) {
                val body = line.substring("#EXTINF:".length)
                val comma = body.indexOf(',')
                if (comma >= 0) {
                    duration = body.substring(0, comma).trim().toIntOrNull()?.takeIf { it >= 0 }
                    val info = body.substring(comma + 1).trim()
                    val dash = info.indexOf(" - ")
                    if (dash > 0) {
                        artist = info.substring(0, dash).trim()
                        title = info.substring(dash + 3).trim()
                    } else {
                        artist = null
                        title = info
                    }
                }
                continue
            }
            if (line.startsWith('#')) continue
            entries.add(M3uEntry(line, title, artist, duration))
            title = null; artist = null; duration = null
        }
        return entries
    }

    fun match(entries: List<M3uEntry>, library: List<Track>): Pair<List<Track>, Int> {
        val byUri = HashMap<String, Track>()
        val byFile = HashMap<String, MutableList<Track>>()
        val byArtistTitle = HashMap<String, MutableList<Track>>()
        val byTitle = HashMap<String, MutableList<Track>>()

        for (t in library) {
            byUri.putIfAbsent(t.uri.replace('\\', '/').lowercase(), t)
            val name = fileNameOf(t.uri).lowercase()
            if (name.isNotEmpty()) byFile.getOrPut(name) { ArrayList() }.add(t)
            if (t.title.isNotEmpty()) {
                val tt = t.title.trim().lowercase()
                byTitle.getOrPut(tt) { ArrayList() }.add(t)
                if (t.artist.isNotEmpty()) byArtistTitle.getOrPut("${t.artist.trim().lowercase()}\u001f$tt") { ArrayList() }.add(t)
            }
        }

        val matched = ArrayList<Track>()
        for (e in entries) {
            val raw = unwrapFileUri(e.pathOrUri)
            val norm = raw.replace('\\', '/').lowercase()
            var hit: Track? = byUri[norm]
            if (hit == null) {
                val name = fileNameOf(raw).lowercase()
                val candidates = if (name.isNotEmpty()) byFile[name] else null
                if (!candidates.isNullOrEmpty()) hit = pickByDuration(candidates, e.durationSeconds)
            }
            if (hit == null && !e.titleHint.isNullOrBlank()) {
                val tt = e.titleHint.trim().lowercase()
                val aa = e.artistHint?.trim()?.lowercase()
                val list = if (!aa.isNullOrEmpty()) byArtistTitle["$aa\u001f$tt"] else null
                hit = if (!list.isNullOrEmpty()) pickByDuration(list, e.durationSeconds)
                else byTitle[tt]?.let { pickByDuration(it, e.durationSeconds) }
            }
            if (hit != null) matched.add(hit)
        }
        return matched to entries.size
    }

    private fun pickByDuration(list: List<Track>, seconds: Int?): Track =
        if (list.size == 1 || seconds == null || seconds <= 0) list[0]
        else list.minBy { abs(it.durationMs / 1000.0 - seconds) }

    private fun unwrapFileUri(value: String): String {
        if (!value.startsWith("file://", ignoreCase = true)) return value
        return try { URI(value).path ?: value } catch (_: Exception) { value }
    }

    private fun fileNameOf(path: String): String {
        val decoded = if (path.startsWith("content:")) Track.nameOf(path) else path
        val s = decoded.replace('\\', '/')
        return s.substringAfterLast('/')
    }
}
