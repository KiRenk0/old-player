package com.oldplayer.core.sources

import com.oldplayer.core.audio.ByteSource
import com.oldplayer.core.library.Track
import com.oldplayer.core.t
import okhttp3.Request
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.net.Socket
import java.net.URI
import java.util.concurrent.atomic.AtomicBoolean

object ExtraSourceParsers {
    private val ftpUnixRegex = Regex("^[d-]\\S+\\s+\\d+\\s+\\S+\\s+\\S+\\s+(\\d+)\\s+\\w+\\s+\\d+\\s+[\\d:]+\\s+(.+)$")

    fun parseJellyfinItems(json: String, sourceId: String): List<Track> {
        val root = JSONObject(json)
        val arr = root.optJSONArray("Items") ?: return emptyList()
        val out = mutableListOf<Track>()
        for (i in 0 until arr.length()) {
            val el = arr.getJSONObject(i)
            val id = el.optString("Id").takeIf { it.isNotEmpty() } ?: continue
            val artistsArr = el.optJSONArray("Artists")
            val artist = if (artistsArr != null) (0 until artistsArr.length()).map { artistsArr.optString(it) }.filter { it.isNotEmpty() }.joinToString(", ") else ""
            out.add(
                Track(
                    uri = SourceUri.make(sourceId, "item/$id"),
                    title = el.optString("Name"),
                    artist = artist,
                    albumArtist = el.optString("AlbumArtist", artist),
                    album = el.optString("Album"),
                    trackNo = el.optInt("IndexNumber", 0),
                    discNo = el.optInt("ParentIndexNumber", 0),
                    year = el.optInt("ProductionYear", 0),
                    durationMs = el.optLong("RunTimeTicks", 0L) / 10_000L,
                    codec = el.optString("Container").uppercase(),
                ),
            )
        }
        return out
    }

    fun parseFtpUnixList(text: String): List<RemoteEntry> {
        val out = mutableListOf<RemoteEntry>()
        for (raw in text.lines()) {
            val line = raw.trimEnd('\r')
            if (line.length < 10) continue
            val isDir = line[0] == 'd'
            if (!isDir && line[0] != '-') continue
            val m = ftpUnixRegex.find(line) ?: continue
            val name = m.groupValues[2].trim()
            if (name == "." || name == "..") continue
            val size = if (isDir) 0L else m.groupValues[1].toLongOrNull() ?: 0L
            out.add(RemoteEntry(name, isDir, size, 0L))
        }
        return out
    }

    fun parseFtpMlsd(text: String): List<RemoteEntry> {
        val out = mutableListOf<RemoteEntry>()
        for (raw in text.lines()) {
            val line = raw.trim('\r', '\n')
            val sp = line.indexOf(' ')
            if (sp <= 0) continue
            val facts = line.substring(0, sp)
            val name = line.substring(sp + 1).trim()
            if (name.isEmpty() || name == "." || name == "..") continue
            var isDir = false
            var size = 0L
            for (part in facts.split(';')) {
                val eq = part.indexOf('=')
                if (eq <= 0) continue
                val k = part.substring(0, eq).lowercase()
                val v = part.substring(eq + 1)
                if (k == "type") isDir = v.equals("dir", true)
                else if (k == "size") size = v.toLongOrNull() ?: 0L
            }
            if (isDir) size = 0L
            out.add(RemoteEntry(name, isDir, size, 0L))
        }
        return out
    }
}

class JellyfinSource(private val config: SourceConfig, private val token: String, private val cache: File?) : MediaSource {
    override val id: String = config.id
    private val http = Net.client()
    private val root = config.address.trimEnd('/')

    override fun test() {
        val req = Request.Builder().url("$root/System/Info/Public").build()
        http.newCall(req).execute().use { if (!it.isSuccessful) throw RefusedException(t("连接失败 (${it.code})", "Connection failed (${it.code})")) }
    }

    override fun walk(known: Map<String, Pair<Long, Long>>, cancelled: AtomicBoolean, found: (String, Track?) -> Unit) {
        val url = "$root/Items?IncludeItemTypes=Audio&Recursive=true&Fields=Artists,AlbumArtist,Album,ProductionYear,RunTimeTicks,Container&Limit=5000"
        val req = Request.Builder().url(url).header("X-Emby-Token", token).build()
        http.newCall(req).execute().use { resp ->
            if (!resp.isSuccessful) throw RefusedException(t("读取曲库失败 (${resp.code})", "Failed to load library (${resp.code})"))
            val body = resp.body.string()
            for (tr in ExtraSourceParsers.parseJellyfinItems(body, id)) found(tr.uri, tr)
        }
    }

    override fun open(path: String, cancelled: AtomicBoolean): ByteSource {
        val itemId = path.removePrefix("item/")
        val req = Request.Builder().url("$root/Audio/$itemId/stream?static=true&api_key=$token")
        return RangeStream(http, { Request.Builder().url("$root/Audio/$itemId/stream?static=true&api_key=$token") }, "$id-$itemId", cache, 4, cancelled)
    }

    override fun cover(path: String): ByteArray? {
        val itemId = path.removePrefix("item/")
        return try {
            val req = Request.Builder().url("$root/Items/$itemId/Images/Primary?maxWidth=600").header("X-Emby-Token", token).build()
            http.newCall(req).execute().use { if (it.isSuccessful) it.body.bytes() else null }
        } catch (_: IOException) { null }
    }

    override fun lyrics(path: String): String? = null
    override fun close() {}
}

class SftpSource(private val config: SourceConfig) : MediaSource {
    override val id: String = config.id
    override fun test() {
        val uri = URI(if ("://" in config.address) config.address else "sftp://${config.address}")
        val port = if (uri.port > 0) uri.port else 22
        Socket(uri.host, port).use { sock ->
            sock.soTimeout = 5000
            val banner = sock.getInputStream().bufferedReader().readLine() ?: ""
            if (!banner.startsWith("SSH-2.0-")) throw IOException(t("目标端口不是 SSH/SFTP 服务", "Target port did not return an SSH-2.0 banner"))
        }
    }
    override fun walk(known: Map<String, Pair<Long, Long>>, cancelled: AtomicBoolean, found: (String, Track?) -> Unit) {}
    override fun open(path: String, cancelled: AtomicBoolean): ByteSource = throw IOException(t("当前版本仅校验 SFTP SSH-2.0 握手，请使用 WebDAV/Jellyfin/SMB", "This build validates SSH-2.0 handshakes only; use WebDAV/Jellyfin/SMB for playback"))
    override fun cover(path: String): ByteArray? = null
    override fun lyrics(path: String): String? = null
    override fun close() {}
}
