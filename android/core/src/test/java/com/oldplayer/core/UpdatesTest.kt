package com.oldplayer.core

import mockwebserver3.MockResponse
import mockwebserver3.MockWebServer
import okio.Buffer
import org.junit.Assert.*
import org.junit.Test
import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.security.MessageDigest
import kotlin.random.Random

/** The same promises as UpdateTests.cs. */
class UpdatesTest {
    private val base = "https://github.com/KiRenk0/old-player/releases/download/v1.10/"
    private fun json(url: String = base + "OldPlayer-1.10.apk", digest: String = "sha256:" + "a".repeat(64)) = """{"tag_name":"v1.10","html_url":"https://github.com/x","assets":[
        {"name":"OldPlayer-1.10-win-x64.zip","size":5,"digest":null,"browser_download_url":"${base}OldPlayer-1.10-win-x64.zip"},
        {"name":"OldPlayer-1.10.apk","size":1234,"digest":"$digest","browser_download_url":"$url"}]}"""

    @Test fun readsTheReleaseAndComparesVersions() {
        val r = Updates.read(json(), ".apk")
        assertEquals("1.10" to 1234L, r.version to r.size)
        assertTrue(Updates.isNewer("v1.10", "1.9.3"))
        assertFalse(Updates.isNewer("1.10.0", "1.10"))
        assertFalse(Updates.isNewer("1.1", "1.10"))
        assertFalse(Updates.isNewer("nightly", "1.0"))
        for (bad in listOf(json(url = "https://example.com/OldPlayer-1.10.apk"), json(digest = ""), "<html>", "{}")) assertThrows(IOException::class.java) { Updates.read(bad, ".apk") }
    }

    @Test fun keepsOnlyADownloadWithTheRightSum() {
        val folder = Files.createTempDirectory("op-update").toFile()
        val body = Random(1).nextBytes(300_000)
        MockWebServer().use { server ->
            server.start()
            fun answer() = server.enqueue(MockResponse.Builder().code(200).body(Buffer().write(body)).build())
            val good = Release("2.0", "", server.url("/x.apk").toString(), body.size.toLong(), MessageDigest.getInstance("SHA-256").digest(body).joinToString("") { "%02x".format(it) })
            val file = File(folder, "x.apk")
            answer()
            Updates.download(good, file) { }
            assertArrayEquals(body, file.readBytes())
            file.delete()
            for (bad in listOf(good.copy(sha256 = "0".repeat(64)), good.copy(size = good.size + 1), good.copy(size = 1000))) { answer(); assertThrows(IOException::class.java) { Updates.download(bad, file) { } } }
            assertEquals(0, folder.list()!!.size)
            server.enqueue(MockResponse.Builder().code(404).build())
            assertThrows(IOException::class.java) { Updates.find(address = server.url("/latest").toString()) }
        }
        folder.deleteRecursively()
    }
}
