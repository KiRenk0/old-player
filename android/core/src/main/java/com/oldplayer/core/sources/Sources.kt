package com.oldplayer.core.sources

import com.oldplayer.core.t
import com.oldplayer.core.audio.ByteSource
import com.oldplayer.core.audio.Decoder
import com.oldplayer.core.audio.DecoderException
import com.oldplayer.core.audio.ReadCancelled
import com.oldplayer.core.library.*
import okhttp3.Credentials
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONException
import org.json.JSONObject
import java.io.Closeable
import java.io.File
import java.io.IOException
import java.security.MessageDigest
import java.security.SecureRandom
import java.time.ZonedDateTime
import java.time.format.DateTimeFormatter
import java.time.format.DateTimeParseException
import java.util.concurrent.atomic.AtomicBoolean
import javax.xml.parsers.DocumentBuilderFactory

enum class SourceKind(val title: String) { WebDav("WebDAV"), Subsonic("Subsonic / Navidrome"), Smb("SMB"), Jellyfin("Jellyfin"), Emby("Emby"), Ftp("FTP"), Sftp("SFTP") }

/** A saved connection. [secret] is the password as encrypted by [Secrets]. */
data class SourceConfig(val id: String, val kind: SourceKind, val name: String, val address: String, val user: String, val secret: String) {
    override fun toString() = name // never the password, not even encrypted
}

class RemoteEntry(val path: String, val isFolder: Boolean, val size: Long, val modified: Long) { val name get() = path.substringAfterLast('/') }

/** A place with songs. Everything here blocks, so call it from a background thread. */
interface MediaSource : Closeable {
    val id: String
    /** Throws with a readable message when the address or login is wrong. */
    fun test()
    /** Reports everything playable. Files that match [known] (size and time by uri) come without a track. */
    fun walk(known: Map<String, Pair<Long, Long>>, cancelled: AtomicBoolean, found: (String, Track?) -> Unit)
    /** Seekable bytes; the decoder reads them exactly like a local file. */
    fun open(path: String, cancelled: AtomicBoolean = AtomicBoolean()): ByteSource
    fun cover(path: String): ByteArray?
    fun lyrics(path: String): String?
}

object SourceUri {
    fun make(id: String, path: String) = "src://$id/${path.trimStart('/')}"
    fun parse(uri: String) = uri.removePrefix("src://").let { it.substringBefore('/') to it.substringAfter('/') }
}

/** Reads what a song says about itself. Tests, which have no native code, bring their own. */
typealias TagReader = (ByteSource, Track, String) -> Track

/** Sources made of folders and files: the tags are read from the songs, a part of each at a time. */
abstract class FolderSource(final override val id: String, private val read: TagReader) : MediaSource {
    abstract fun list(path: String): List<RemoteEntry>
    /** For a quick look inside; leaves nothing on disk. */
    protected abstract fun peek(path: String, cancelled: AtomicBoolean): ByteSource
    /** A small file as a whole, or null if there is none. */
    protected abstract fun fetch(path: String): ByteArray?

    override fun test() { list("") }

    override fun walk(known: Map<String, Pair<Long, Long>>, cancelled: AtomicBoolean, found: (String, Track?) -> Unit) {
        val folders = ArrayDeque(listOf(""))
        val seen = HashSet<String>()
        while (folders.isNotEmpty()) {
            if (cancelled.get()) throw ReadCancelled()
            val folder = folders.removeFirst()
            if (!seen.add(folder) || folder.count { it == '/' } > 30) continue // links may form a circle
            val entries = try { list(folder) } catch (e: RefusedException) { if (folder.isEmpty()) throw e; continue } // a private folder inside an open one
            val fresh = ArrayList<RemoteEntry>()
            for (e in entries) {
                if (e.isFolder) { if (!e.name.startsWith('.')) folders.add(e.path); continue }
                if (!AudioFiles.isAudio(e.name)) continue
                val uri = SourceUri.make(id, e.path)
                if (known[uri] == e.size to e.modified) found(uri, null) else fresh.add(e)
            }
            for (few in fresh.chunked(4)) few.map { e -> Net.pool.submit<Track> { tags(e, cancelled) } }.forEach { f -> Net.await(f, cancelled::get).let { found(it.uri, it) } }
        }
    }

    private fun tags(e: RemoteEntry, cancelled: AtomicBoolean): Track {
        val bare = Track(uri = SourceUri.make(id, e.path), title = e.name.substringBeforeLast('.'), album = e.path.substringBeforeLast('/', "").substringAfterLast('/'),
            codec = e.name.substringAfterLast('.').uppercase(), size = e.size, modifiedAt = e.modified)
        return try { read(peek(e.path, cancelled), bare, e.name) }
        catch (_: DecoderException) { bare }
        // Playable by name for now. No size and time means the next scan tries again.
        catch (_: IOException) { bare.copy(size = 0, modifiedAt = 0) }
    }

    override fun cover(path: String): ByteArray? {
        try { Decoder.open(peek(path, AtomicBoolean()), path.substringAfterLast('/')).use { d -> d.picture()?.let { return it } } } catch (_: DecoderException) { }
        for (name in listOf("cover.jpg", "folder.jpg", "cover.png")) fetch(beside(path, name))?.let { return it }
        return null
    }

    override fun lyrics(path: String): String? {
        for (ext in listOf("ttml", "spl", "lrc", "srt")) fetch("${path.substringBeforeLast('.')}.$ext")?.let { return TextFile.decode(it) }
        return try { Decoder.open(peek(path, AtomicBoolean()), path.substringAfterLast('/')).use { SongFiles.lyricsIn(it.tags()) } } catch (_: DecoderException) { null }
    }

    private fun beside(path: String, name: String) = if ('/' in path) "${path.substringBeforeLast('/')}/$name" else name

    companion object { val TAGS: TagReader = { stream, track, name -> Decoder.open(stream, name).use { SongFiles.read(it, track, name) } } }
}

class WebDavSource(config: SourceConfig, password: String, private val cache: File?, read: TagReader = TAGS) : FolderSource(config.id, read) {
    private val http: OkHttpClient = Net.client()
    private val root: HttpUrl = (config.address.trim().trimEnd('/') + "/").toHttpUrlOrNull() ?: throw RefusedException(t("地址要以 http:// 或 https:// 开头", "The address must start with http:// or https://"))
    private val rootParts = root.pathSegments.filter { it.isNotEmpty() }
    private val login = if (config.user.isEmpty()) null else Credentials.basic(config.user, password, Charsets.UTF_8)

    private fun request(path: String, folder: Boolean = false): Request.Builder {
        val url = root.newBuilder()
        path.split('/').filter { it.isNotEmpty() }.forEach { url.addPathSegment(it) }
        if (folder && path.isNotEmpty()) url.addPathSegment("")
        return Request.Builder().url(url.build()).apply { login?.let { header("Authorization", it) } }
    }

    override fun list(path: String): List<RemoteEntry> {
        val ask = "<?xml version=\"1.0\"?><propfind xmlns=\"DAV:\"><prop><resourcetype/><getcontentlength/><getlastmodified/></prop></propfind>"
        val doc = http.newCall(request(path, true).header("Depth", "1").method("PROPFIND", ask.toRequestBody("application/xml; charset=utf-8".toMediaType())).build()).execute().use { r ->
            Net.check(r)
            if (r.code != 207) throw RefusedException(t("这个地址不提供 WebDAV 服务", "This address does not offer WebDAV"))
            try { parser().parse(r.body.byteStream()) } catch (_: org.xml.sax.SAXException) { throw RefusedException(t("这个地址返回的不是 WebDAV 内容，请检查类型和地址", "What this address returns is not WebDAV. Check kind and address")) }
        }
        val items = doc.getElementsByTagNameNS("DAV:", "response")
        return (0 until items.length).mapNotNull { i ->
            val item = items.item(i) as org.w3c.dom.Element
            fun text(name: String) = item.getElementsByTagNameNS("DAV:", name).item(0)?.textContent?.trim()
            val parts = root.resolve(text("href") ?: return@mapNotNull null)?.pathSegments?.filter { it.isNotEmpty() } ?: return@mapNotNull null
            if (parts.size <= rootParts.size || parts.subList(0, rootParts.size) != rootParts) return@mapNotNull null
            val relative = parts.drop(rootParts.size).joinToString("/")
            if (relative == path.trim('/')) return@mapNotNull null // the folder itself
            RemoteEntry(relative, item.getElementsByTagNameNS("DAV:", "collection").length > 0, text("getcontentlength")?.toLongOrNull() ?: 0,
                text("getlastmodified")?.let { try { ZonedDateTime.parse(it, DateTimeFormatter.RFC_1123_DATE_TIME).toInstant().toEpochMilli() } catch (_: DateTimeParseException) { null } } ?: 0)
        }
    }

    private fun parser() = DocumentBuilderFactory.newInstance().apply {
        isNamespaceAware = true
        // The answer comes from a stranger; it must not make us open other files. Android's parser never does and does not know the switch.
        try { setFeature("http://apache.org/xml/features/disallow-doctype-decl", true) } catch (_: Exception) { }
    }.newDocumentBuilder()

    override fun peek(path: String, cancelled: AtomicBoolean): ByteSource = RangeStream(http, { request(path) }, "", null, 0, cancelled)
    override fun open(path: String, cancelled: AtomicBoolean): ByteSource = RangeStream(http, { request(path) }, "$root$path", cache, 4, cancelled)
    override fun fetch(path: String) = http.newCall(request(path).build()).execute().use { if (it.isSuccessful) it.body.bytes() else null }
    override fun close() { http.connectionPool.evictAll() }
}

/** Subsonic API, which Navidrome, Airsonic, Gonic and others also speak. */
class SubsonicSource(private val config: SourceConfig, private val password: String, private val cache: File?) : MediaSource {
    override val id get() = config.id
    private val http = Net.client()
    private val root = (config.address.trim().trimEnd('/') + "/rest/").toHttpUrlOrNull() ?: throw RefusedException(t("地址要以 http:// 或 https:// 开头", "The address must start with http:// or https://"))

    private fun hex(b: ByteArray) = b.joinToString("") { "%02x".format(it) }

    /** Token login: the password itself never goes over the wire. */
    private fun request(method: String, vararg args: Pair<String, String>): Request.Builder {
        val salt = hex(ByteArray(8).also { SecureRandom().nextBytes(it) })
        val url = root.newBuilder().addPathSegment("$method.view").addQueryParameter("u", config.user).addQueryParameter("t", hex(MessageDigest.getInstance("MD5").digest((password + salt).toByteArray())))
            .addQueryParameter("s", salt).addQueryParameter("v", "1.16.1").addQueryParameter("c", "player").addQueryParameter("f", "json")
        for ((k, v) in args) url.addQueryParameter(k, v)
        return Request.Builder().url(url.build())
    }

    private fun call(method: String, vararg args: Pair<String, String>): JSONObject = http.newCall(request(method, *args).build()).execute().use { r ->
        Net.check(r)
        val answer = try { JSONObject(r.body.string()).getJSONObject("subsonic-response") } catch (_: JSONException) { throw RefusedException(t("这个地址返回的不是音乐服务的内容，请检查类型和地址", "What this address returns is not from a music service. Check kind and address")) }
        if (answer.optString("status") != "ok") throw RefusedException(t("服务器返回错误：", "The server returned an error: ") + (answer.optJSONObject("error")?.optString("message") ?: t("未知", "unknown")))
        answer
    }

    override fun test() { call("ping") }

    override fun walk(known: Map<String, Pair<Long, Long>>, cancelled: AtomicBoolean, found: (String, Track?) -> Unit) {
        var offset = 0
        while (true) {
            val albums = call("getAlbumList2", "type" to "alphabeticalByName", "size" to "$PAGE", "offset" to "$offset").optJSONObject("albumList2")?.optJSONArray("album") ?: return
            for (i in 0 until albums.length()) {
                if (cancelled.get()) throw ReadCancelled()
                val album = call("getAlbum", "id" to albums.getJSONObject(i).getString("id")).getJSONObject("album")
                val songs = album.optJSONArray("song") ?: continue
                for (n in 0 until songs.length()) track(songs.getJSONObject(n), album.optString("artist")).let { found(it.uri, it) }
            }
            if (albums.length() < PAGE) return
            offset += PAGE
        }
    }

    private fun track(s: JSONObject, albumArtist: String) = Track(
        uri = SourceUri.make(id, "${s.getString("id")}.${s.optString("suffix")}"), // the suffix travels in the path so format detection keeps working
        title = s.optString("title"), artist = s.optString("artist"), album = s.optString("album"), albumArtist = albumArtist, genre = s.optString("genre"), year = s.optInt("year"),
        trackNo = s.optInt("track"), discNo = s.optInt("discNumber"), durationMs = s.optLong("duration") * 1000, codec = s.optString("suffix").uppercase(), bitRate = s.optInt("bitRate"),
        sampleRate = s.optInt("samplingRate"), bitDepth = s.optInt("bitDepth"), channels = s.optInt("channelCount"), size = s.optLong("size"))

    private fun song(path: String) = "id" to path.substringBeforeLast('.')

    /** "download" returns the original file; "stream" might transcode it. */
    override fun open(path: String, cancelled: AtomicBoolean): ByteSource = RangeStream(http, { request("download", song(path)) }, "$root$path", cache, 4, cancelled)

    override fun cover(path: String): ByteArray? = http.newCall(request("getCoverArt", song(path), "size" to "1000").build()).execute().use { r ->
        if (r.isSuccessful && r.header("Content-Type").orEmpty().startsWith("image/")) r.body.bytes() else null
    }

    /** OpenSubsonic servers return timed lines; older ones have no such call and give nothing. */
    override fun lyrics(path: String): String? = try {
        val all = call("getLyricsBySongId", song(path)).getJSONObject("lyricsList").getJSONArray("structuredLyrics")
        val best = (0 until all.length()).map { all.getJSONObject(it) }.sortedByDescending { it.optBoolean("synced") }.firstOrNull()
        val lines = best?.getJSONArray("line")
        if (lines == null) null else (0 until lines.length()).map { lines.getJSONObject(it) }.joinToString("\n") { l ->
            if (best.optBoolean("synced")) l.getLong("start").let { "[%02d:%02d.%03d]".format(it / 60000, it / 1000 % 60, it % 1000) } + l.optString("value") else l.optString("value")
        }
    } catch (_: RefusedException) { null } catch (_: JSONException) { null }

    override fun close() { http.connectionPool.evictAll() }
    private companion object { const val PAGE = 500 }
}
