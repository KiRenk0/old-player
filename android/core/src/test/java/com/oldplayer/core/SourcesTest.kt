package com.oldplayer.core

import com.oldplayer.core.audio.ByteSource
import com.oldplayer.core.library.TagWriter
import com.oldplayer.core.library.Track
import com.oldplayer.core.lyrics.LrcLib
import com.oldplayer.core.sources.*
import mockwebserver3.*
import okhttp3.Credentials
import okio.Buffer
import org.json.JSONArray
import org.junit.*
import org.junit.Assert.*
import java.io.File
import java.io.IOException
import java.net.URLDecoder
import java.net.URLEncoder
import java.nio.file.Files
import java.security.MessageDigest
import java.time.Instant
import java.time.ZoneOffset
import java.time.format.DateTimeFormatter
import java.util.concurrent.ConcurrentLinkedQueue
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicLong
import kotlin.random.Random

/** The same promises as NetworkTests.cs. Reading tags needs the phone's native code, so a stand-in does it here. */
class SourcesTest {
    private val folder: File = Files.createTempDirectory("op-net").toFile()
    private val music = File(folder, "music")
    private val cache = File(folder, "cache")
    private val song = File(music, "合辑 #1 & 100%/碟一/第一首 [50%] + ？.flac")
    private val server = MockWebServer()
    private val requests = ConcurrentLinkedQueue<String>()
    private val sent = AtomicLong()
    private var noRanges = false
    private var stall = false
    private val breaks = AtomicInteger()
    private val path = song.relativeTo(music).invariantSeparatorsPath

    private fun enc(s: String) = URLEncoder.encode(s, "UTF-8").replace("+", "%20")

    @Before fun begin() {
        song.parentFile!!.mkdirs()
        song.writeBytes(Random(1).nextBytes(900_000))
        File(song.parentFile, "二.wav").writeBytes(Random(2).nextBytes(70_000))
        File(song.parentFile, "第一首 [50%] + ？.lrc").writeText("[00:01.00]你好")
        File(song.parentFile, "说明.txt").writeText("不是歌")
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val target = request.url.encodedPath
                val path = URLDecoder.decode(target.replace("+", "%2B"), "UTF-8")
                requests.add("${request.method} $path")
                return if (path.startsWith("/dav/")) dav(request, path.removePrefix("/dav/").trimEnd('/')) else rest(request, path.removePrefix("/rest/").removeSuffix(".view"))
            }
        }
        server.start()
    }
    @After fun end() { server.close(); folder.deleteRecursively() }

    private fun dav(r: RecordedRequest, relative: String): MockResponse {
        if (r.headers["Authorization"] != Credentials.basic(USER, PASSWORD, Charsets.UTF_8)) return MockResponse(code = 401)
        val file = File(music, relative)
        if (!file.exists()) return MockResponse(code = 404)
        if (r.method == "GET") return send(r, file)
        val xml = StringBuilder("<?xml version=\"1.0\"?><D:multistatus xmlns:D=\"DAV:\">")
        for (f in listOf(file) + file.listFiles().orEmpty()) {
            val href = "/dav/" + f.relativeTo(music).invariantSeparatorsPath.split('/').filter { it.isNotEmpty() }.joinToString("") { enc(it) + "/" }.let { if (f.isDirectory) it else it.trimEnd('/') }
            xml.append("<D:response><D:href>$href</D:href><D:propstat><D:prop><D:resourcetype>${if (f.isDirectory) "<D:collection/>" else ""}</D:resourcetype><D:getcontentlength>${f.length()}</D:getcontentlength>")
            xml.append("<D:getlastmodified>${DateTimeFormatter.RFC_1123_DATE_TIME.format(Instant.ofEpochMilli(f.lastModified()).atZone(ZoneOffset.UTC))}</D:getlastmodified></D:prop></D:propstat></D:response>")
        }
        return MockResponse.Builder().code(207).body(xml.append("</D:multistatus>").toString()).build()
    }

    private fun rest(r: RecordedRequest, method: String): MockResponse {
        fun q(n: String) = r.url.queryParameter(n)!!
        fun answer(body: String) = MockResponse.Builder().addHeader("Content-Type", "application/json").body("{\"subsonic-response\":{$body}}").build()
        val token = MessageDigest.getInstance("MD5").digest((PASSWORD + q("s")).toByteArray()).joinToString("") { "%02x".format(it) }
        if (q("u") != USER || q("t") != token) return answer("\"status\":\"failed\",\"error\":{\"code\":40,\"message\":\"Wrong username or password\"}")
        val ok = "\"status\":\"ok\""
        return when (method) {
            "ping" -> answer(ok)
            "getAlbumList2" -> answer("$ok,\"albumList2\":{\"album\":[{\"id\":\"al-0\"}]}")
            "getAlbum" -> answer("$ok,\"album\":{\"artist\":\"群星\",\"song\":[{\"id\":\"so.0\",\"title\":\"远方\",\"artist\":\"歌手\",\"album\":\"云\",\"suffix\":\"flac\",\"duration\":5,\"size\":900000}]}")
            "download" -> send(r, song)
            "getLyricsBySongId" -> answer("$ok,\"lyricsList\":{\"structuredLyrics\":[{\"synced\":true,\"line\":[{\"start\":1500,\"value\":\"第一句\"},{\"start\":61020,\"value\":\"第二句\"}]}]}")
            else -> answer("\"status\":\"failed\"")
        }
    }

    private fun send(r: RecordedRequest, file: File): MockResponse {
        val audio = file.extension in setOf("flac", "wav")
        if (stall && audio) return MockResponse.Builder().onResponseStart(SocketEffect.Stall).build()
        val b = MockResponse.Builder().addHeader("ETag", "\"${file.lastModified()}\"").addHeader("Content-Type", "application/octet-stream")
        var data = file.readBytes()
        val range = r.headers["Range"]
        if (range != null && !noRanges) {
            val (from, to) = range.removePrefix("bytes=").split('-').map { it.toInt() }
            b.code(206).addHeader("Content-Range", "bytes $from-${minOf(to, data.size - 1)}/${data.size}")
            data = data.copyOfRange(from, minOf(to + 1, data.size))
        }
        if (audio && breaks.getAndDecrement() > 0) return b.body(Buffer().write(data)).onResponseBody(SocketEffect.CloseSocket()).build()
        sent.addAndGet(data.size.toLong())
        return b.body(Buffer().write(data)).build()
    }

    private fun config(kind: SourceKind) = SourceConfig("net", kind, "测试", server.url(if (kind == SourceKind.WebDav) "/dav" else "/").toString(), USER, "")
    private fun dav(password: String = PASSWORD) = WebDavSource(config(SourceKind.WebDav), password, cache) { s, t, _ -> s.use { it.read(ByteArray(100), 100) }; t }
    private fun sonic(password: String = PASSWORD) = SubsonicSource(config(SourceKind.Subsonic), password, cache)
    private fun all(s: MediaSource, known: Map<String, Pair<Long, Long>> = emptyMap()) = ArrayList<Pair<String, Track?>>().also { s.walk(known, AtomicBoolean()) { u, t -> it.add(u to t) } }
    private fun bytes(s: ByteSource) = s.use { val out = Buffer(); val b = ByteArray(40_000); while (true) { val n = it.read(b, b.size); if (n <= 0) break; out.write(b, 0, n) }; out.readByteArray() }

    @Test fun folders_are_listed_and_songs_read_like_local_files() = dav().use { s ->
        s.test()
        val songs = all(s)
        assertEquals(2, songs.size)
        val uri = songs.first { it.first.endsWith("flac") }.first
        assertEquals("net" to path, SourceUri.parse(uri))
        assertEquals("碟一", songs[0].second!!.album)
        assertFalse(cache.exists()) // scanning leaves nothing on disk
        assertArrayEquals(song.readBytes(), bytes(s.open(path)))
        s.open(path).use { o -> o.seek(-100, 2); val b = ByteArray(200); assertEquals(100, o.read(b, 200)); assertArrayEquals(song.readBytes().takeLast(100).toByteArray(), b.copyOf(100)) }
        assertEquals("[00:01.00]你好", s.lyrics(path))
    }

    @Test fun a_second_scan_reads_no_songs() = dav().use { s ->
        val known = all(s).associate { it.first to (it.second!!.size to it.second!!.modifiedAt) }
        requests.clear()
        assertTrue(all(s, known).all { it.second == null })
        assertTrue(requests.none { it.startsWith("GET") })
    }

    @Test fun subsonic_lists_and_plays() = sonic().use { s ->
        s.test()
        val t = all(s).single().second!!
        assertEquals(listOf("远方", "歌手", "云", "群星", 5000L), listOf(t.title, t.artist, t.album, t.albumArtist, t.durationMs))
        val path = SourceUri.parse(t.uri).second
        assertArrayEquals(song.readBytes(), bytes(s.open(path)))
        assertEquals("[00:01.500]第一句\n[01:01.020]第二句", s.lyrics(path))
    }

    @Test fun a_wrong_password_is_explained() {
        assertThrows(RefusedException::class.java) { dav("wrong").test() }
        assertThrows(RefusedException::class.java) { sonic("wrong").test() }
    }

    @Test fun a_server_without_ranges_still_allows_seeking() = dav().use { s ->
        noRanges = true
        assertArrayEquals(song.readBytes(), bytes(s.open(path)))
    }

    @Test fun broken_transfers_are_repeated_and_the_cache_follows_changes() = dav().use { s ->
        breaks.set(2)
        assertArrayEquals(song.readBytes(), bytes(s.open(path)))
        val before = sent.get()
        assertArrayEquals(song.readBytes(), bytes(s.open(path)))
        assertEquals(before + 1, sent.get()) // the check for a new version only
        song.writeBytes(Random(3).nextBytes(900_000)) // same length, other content
        song.setLastModified(System.currentTimeMillis() + 300_000)
        assertArrayEquals(song.readBytes(), bytes(s.open(path)))
    }

    @Test fun waiting_for_a_dead_connection_can_be_called_off() = dav().use { s ->
        stall = true
        val stop = AtomicBoolean()
        Thread { Thread.sleep(300); stop.set(true) }.start()
        val start = System.nanoTime()
        assertThrows(IOException::class.java) { s.open(path, stop) }
        assertTrue((System.nanoTime() - start) / 1_000_000 in 200..2000)
    }

    @Test fun the_cache_stays_below_its_limit() = dav().use { s ->
        s.open(path).close()
        s.open(path.replace("第一首 [50%] + ？.flac", "二.wav")).close()
        RangeStream.trim(cache, 1)
        assertEquals(0, cache.listFiles()!!.size)
    }

    @Test fun online_lyrics_must_fit_the_length() {
        val a = JSONArray("""[{"duration":100,"syncedLyrics":"[00:01.00]别的版本","plainLyrics":"x"},{"duration":201,"syncedLyrics":null,"plainLyrics":"纯文本"},{"duration":199.5,"syncedLyrics":"[00:01.00]对","plainLyrics":"对"}]""")
        assertEquals("[00:01.00]对", LrcLib.choose(a, 200_000))
        assertNull(LrcLib.choose(a, 300_000))
    }

    @Test fun new_names_are_planned_with_their_problems() {
        fun t(n: Int, title: String) = Track(uri = "/m/a/$n.mp3", title = title, trackNo = n)
        val steps = TagWriter.plan(listOf(t(1, "甲/乙"), t(2, "同"), t(2, "同").copy(uri = "/m/a/x.mp3"), t(4, "{title}")), "{track} {title}")
        assertEquals(listOf("01 甲_乙.mp3", "02 同.mp3", "02 同.mp3", "04 {title}.mp3"), steps.map { it.name })
        assertEquals(listOf(true, true, false, true), steps.map { it.problem == null })
    }

    private companion object { const val USER = "听众"; const val PASSWORD = "p@ss:词" }
}
