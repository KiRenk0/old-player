package com.oldplayer.core

import com.oldplayer.core.library.Track
import com.oldplayer.core.plugins.*
import kotlinx.coroutines.runBlocking
import mockwebserver3.MockResponse
import mockwebserver3.MockWebServer
import org.junit.*
import org.junit.Assert.*
import java.io.ByteArrayOutputStream
import java.io.File
import java.nio.file.Files
import java.util.Base64
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

/** The same promises as PluginTests.cs, with the same plugin, shared/testdata/plugin. */
class PluginTest : PluginHost {
    private val root = generateSequence(File("").absoluteFile) { it.parentFile }.first { File(it, "shared/plugin-api.js").exists() }
    private val prelude = File(root, "shared/plugin-api.js").readText()
    private val folder = Files.createTempDirectory("op-plugins").toFile()
    private val heard = LinkedBlockingQueue<String>()
    private lateinit var book: PluginBook
    private fun open() = PluginBook(File(folder, "plugins"), prelude, "9.9", this)

    @Before fun begin() { Lang.english = false; book = open() }
    @After fun end() { book.close(); folder.deleteRecursively() }

    override var current: Track? = null
    override val playing = true
    override val positionMs = 4321L
    override fun control(action: String, ms: Long) { heard.add("$action $ms") }
    override fun message(text: String) { heard.add(text) }
    override fun open(page: String) { heard.add("open $page") }
    override fun hide(secret: String) = "hidden:" + Base64.getEncoder().encodeToString(secret.toByteArray())
    override fun reveal(hidden: String) = String(Base64.getDecoder().decode(hidden.removePrefix("hidden:")))

    private fun heard() = heard.poll(10, TimeUnit.SECONDS) ?: "nothing heard"
    private fun until(seconds: Int = 15, done: () -> Boolean) { val end = System.nanoTime() + seconds * 1_000_000_000L; while (!done()) { assertTrue("too late", System.nanoTime() < end); Thread.sleep(10) } }

    private fun zip(json: String, script: String?, inside: String = "") = ByteArrayOutputStream().also { out ->
        ZipOutputStream(out).use { z ->
            fun add(name: String, text: String) { z.putNextEntry(ZipEntry(name)); z.write(text.toByteArray()); z.closeEntry() }
            add("../../evil.txt", "must never be written")
            script?.let { add(inside + "main.js", it) }
            add(inside + "plugin.json", json)
        }
    }.toByteArray()

    private fun testFile(name: String) = File(root, "shared/testdata/plugin/$name").readText()
    private fun simple(more: String = "") = """{ "api": 1, "id": "simple", "name": "Simple", "version": "1"$more }"""
    private fun installTest(): Plugin {
        val p = book.install(zip(testFile("plugin.json"), testFile("main.js"), "test-plugin/"))
        until { p.commands.size == 2 || p.trouble.isNotEmpty() }
        assertEquals("", p.trouble)
        return p
    }
    private fun Plugin.setting(id: String) = manifest.settings.single { it.id == id }
    private val song = Track(id = 5, uri = "/private/song.mp3", title = "Song", artist = "Singer", durationMs = 61000)

    @Test fun eventsReachTheScriptAndOneFailingHandlerDoesNotStopTheNext() {
        val p = installTest()
        assertTrue(p.log, "ready undefined undefined {\"api\":1}" in p.log)
        book.trackStarted(song)
        assertEquals("track 1: Song / Singer / 61000 / undefined", heard())
        book.stateChanged(true)
        book.stateChanged(true) // no change, no event
        assertEquals("state true", heard())
        assertTrue(p.log, "broken on purpose" in p.log)
        repeat(2) { book.played(song, 1700000000123, 40000) }
        assertEquals("played Song 1700000000123 40000 total 1", heard())
        assertEquals("played Song 1700000000123 40000 total 2", heard())
        assertEquals("", p.trouble)
    }

    @Test fun commandsSeeTheirSongsSettingsAndThePlayer() = runBlocking {
        val p = installTest()
        current = song
        book.setSetting(p, p.setting("server"), "here")
        book.setSetting(p, p.setting("loud"), false)
        book.run(p.commands[0], listOf(song, song.copy(title = "二")))
        assertEquals(listOf("command Song+二 here false", "now Song true 4321", "seek 1234", "next 0", "open https://example.org/?q=Song"), List(5) { heard() })
        book.run(p.commands[1], listOf(song))
        assertTrue(p.log, "missing" in p.log)
        assertEquals("", p.trouble)
    }

    @Test fun lyricsComeFromTheWebWithTheSecretSetting() = runBlocking {
        val p = installTest()
        MockWebServer().use { web ->
            web.start()
            web.enqueue(MockResponse.Builder().code(302).addHeader("Location", "/moved").build())
            web.enqueue(MockResponse.Builder().code(200).body("""{"lyrics": "[00:01.00]词"}""").build())
            book.setSetting(p, p.setting("server"), web.url("/").toString().trimEnd('/'))
            book.setSetting(p, p.setting("token"), "s3cret")
            assertEquals("[00:01.00]词", book.lyrics(song))
            val (first, second) = web.takeRequest() to web.takeRequest()
            assertEquals("POST /lyrics HTTP/1.1" to """{"title":"Song"}""", first.requestLine to first.body?.utf8())
            assertEquals("application/json" to "s3cret", first.headers["Content-Type"] to first.headers["X-Token"])
            assertEquals("GET /moved HTTP/1.1" to "s3cret", second.requestLine to second.headers["X-Token"])
        }
        assertFalse("s3cret" in File(folder, "plugins/test-plugin.json").readText())
        assertNull(book.lyrics(song.copy(title = "file")))
        assertTrue(p.log, "is not allowed" in p.log)
        assertNull(book.lyrics(song.copy(title = "never")))
        assertEquals("", p.trouble)
    }

    @Test fun anEndlessLoopEndsTheScriptButNotThePlayer() = runBlocking {
        val p = installTest()
        assertNull(book.lyrics(song.copy(title = "loop")))
        until { p.trouble.isNotEmpty() }
        assertTrue(p.trouble, "太长" in p.trouble)
        assertTrue(p.commands.isEmpty())
        assertNull(book.lyrics(song))
        book.enable(p, true) // starts it again
        until { p.commands.size == 2 }
    }

    @Test fun badScriptsEndWithAReason() {
        for (code in listOf("function f() { return f(); } f();", "const all = []; for (;;) all.push('x'.repeat(1000000) + all.length);", "syntax error here", "player.on('nonsense', () => {});",
            "player.open('https://example.org');", "http.get('https://example.org');", "/(a+)+$/.test('a'.repeat(40) + 'b'); for (;;);")) {
            val p = book.install(zip(simple(), code))
            until(40) { p.trouble.isNotEmpty() }
            assertTrue(heard.isEmpty())
        }
    }

    @Test fun onlyNamedHostsAndOnlyEncrypted() {
        val p = book.install(zip(simple(""", "hosts": ["api.example.org"]"""), """
            for (const url of ["http://api.example.org/", "https://example.org/", "https://api.example.org.evil.test/", "https://api.example.org@evil.test/", "ftp://api.example.org/", "nonsense"])
              try { http.get(url); player.message("reached " + url); } catch (e) { player.message(e.message.includes("not allowed") || e.message.includes("Not an address") ? "refused" : e.message); }
        """))
        repeat(6) { assertEquals("refused", heard()) }
        assertEquals("", p.trouble)
    }

    @Test fun stateSurvivesARestartAndAnUpdateButNotRemoval() {
        val code = "storage.set('n', storage.get('n', 0) + 1); player.message('n=' + storage.get('n'));"
        book.install(zip(simple(), code))
        assertEquals("n=1", heard())
        book.close(); book = open()
        assertEquals("n=2", heard())
        book.enable(book.all[0], false)
        book.close(); book = open()
        assertFalse(book.all[0].enabled)
        val p = book.install(zip(simple(), code)) // an update switches it on
        assertEquals("n=3", heard())
        book.remove(p)
        assertTrue(book.all.isEmpty())
        assertEquals(emptyList<String>(), File(folder, "plugins").list()!!.toList())
        assertTrue(folder.walk().none { it.name == "evil.txt" })
        book.install(zip(simple(), code))
        assertEquals("n=1", heard())
    }

    @Test fun effectsAndEqualiserPresetsComeAndGoWithTheSwitch() {
        val p = installTest()
        val effect = book.effects.single()
        assertEquals("test-plugin/bars" to 16, effect.id to effect.barCount)
        assertEquals("测试插件：测试条形", effect.fullName)
        assertEquals(-12.0, book.eqPresets.single().gains[9], 0.0)
        book.enable(p, false)
        assertTrue(book.effects.isEmpty() && book.eqPresets.isEmpty() && book.commands.isEmpty())
    }

    @Test fun wrongManifestsAreRefused() {
        val start = """"api": 1, "id": "simple", "name": "x", "version": "1", """
        val wrong = listOf("[]", "{ broken", """{ "id": "simple", "name": "x", "version": "1" }""", """{ "api": 2, "id": "simple", "name": "x", "version": "1" }""", """{ "api": 1, "id": "../up", "name": "x", "version": "1" }""",
            """{ "api": 1, "id": "simple", "name": "", "version": "1" }""", """{ "api": 1, "id": "simple", "name": 5, "version": "1" }""") + listOf(
            """"hosts": ["https://a.b/"]""", """"hosts": "a.b"""", """"settings": [{ "id": "aa", "name": "x", "kind": "colour" }]""", """"settings": [{ "id": "aa", "name": "x" }, { "id": "aa", "name": "y" }]""",
            """"eqPresets": [{ "id": "aa", "name": "x", "gains": [1, 2] }]""", """"eqPresets": [{ "id": "aa", "name": "x", "gains": [1, 2, 3, 4, 5, 6, 7, 8, 9, 99] }]""", """"effects": [{ "id": "aa", "name": "x", "kind": "alchemy" }]""",
            """"effects": [{ "id": "aa", "name": "x", "kind": "feedback" }]""", """"effects": [{ "id": "aa", "name": "x", "kind": "bars", "bars": [100000, 0, 0, 0] }]""",
            """"effects": [{ "id": "aa", "name": "x", "kind": "bars", "palette": ["red", "#ffffff", "#ffffff", "#ffffff"] }]""",
            """"effects": [{ "id": "aa", "name": "x", "kind": "feedback", "lines": [{ "a": [1, 9999, 0, 0], "b": [0, 0, 0, 0], "ink": [0, 0, 0, 0] }] }]""").map { "{ $start$it }" }
        for (json in wrong) assertThrows(json, PluginException::class.java) { PluginManifest.parse(json) }
    }

    @Test fun theExamplesAreValidAndStart() {
        for (f in File(root, "plugins").listFiles()!!.filter { it.isDirectory }) {
            val p = book.install(zip(File(f, "plugin.json").readText(), File(f, "main.js").takeIf { it.exists() }?.readText()))
            assertEquals(f.name, p.manifest.id)
            if (p.hasScript) until { p.trouble.isNotEmpty() || p.script!!.ready }
            assertEquals("", p.trouble)
        }
    }
}
