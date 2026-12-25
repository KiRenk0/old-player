package com.oldplayer.core

import com.oldplayer.core.library.Track
import com.oldplayer.core.plugins.*
import com.oldplayer.core.visuals.CustomShader
import kotlinx.coroutines.runBlocking
import org.junit.Assert.*
import org.junit.Test
import java.io.ByteArrayOutputStream
import java.io.File
import java.util.Base64
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

class Step4Test {
    private fun zip(json: String, js: String? = null): ByteArray {
        val out = ByteArrayOutputStream()
        ZipOutputStream(out).use { z ->
            z.putNextEntry(ZipEntry("plugin.json")); z.write(json.toByteArray()); z.closeEntry()
            if (js != null) { z.putNextEntry(ZipEntry("main.js")); z.write(js.toByteArray()); z.closeEntry() }
        }
        return out.toByteArray()
    }

    private fun rootDir(): File {
        var d = File("").absoluteFile
        repeat(5) {
            if (File(d, "shared/plugin-api.js").exists()) return d
            d = d.parentFile ?: return d
        }
        return File("").absoluteFile
    }

    @Test fun manifestValidatesThemesShadersAndLibraryPermission() {
        val m = PluginManifest.parse("""
            {
              "api": 1, "id": "ext-test", "name": "Ext", "version": "1.0",
              "permissions": ["library"],
              "themes": [{"id": "amber", "name": "Amber", "base": "wmp11", "accent": "#ffaa00"}],
              "effects": [{"id": "glow", "name": "Glow", "kind": "shader", "shader": "void mainImage(out vec4 c, in vec2 u) { c = vec4(u, 0.5, 1.0); }"}]
            }
        """.trimIndent())
        assertEquals(listOf("library"), m.permissions)
        assertEquals("ext-test/amber", m.themes.single().id)
        assertEquals("shader", m.effects.single().kind)
        assertTrue(CustomShader.wrapEs(m.effects.single().shader!!).contains("300 es"))
        assertTrue(CustomShader.wrapDesktop(m.effects.single().shader!!).contains("330 core"))
    }

    @Test fun coverLibraryPermissionAndTimersWork() = runBlocking {
        val root = rootDir()
        val prelude = File(root, "shared/plugin-api.js").readText()
        val dir = File.createTempFile("op-s4-", "").apply { delete(); mkdirs() }
        val lib = listOf(Track(id = 1, uri = "/secret/a.flac", title = "Alpha", artist = "Band", rating = 5, year = 2005))
        val created = ArrayList<Pair<String, List<Long>>>()
        val host = object : PluginHost {
            override val current = lib[0]
            override val playing = false
            override val positionMs = 0L
            override fun control(action: String, ms: Long) {}
            override fun message(text: String) {}
            override fun open(page: String) {}
            override fun hide(secret: String) = secret
            override fun reveal(hidden: String) = hidden
            override fun findTracks(query: PluginLibraryQuery) = lib.filter { it.rating >= query.minRating }
            override fun createPlaylist(name: String, trackIds: List<Long>): Long {
                created.add(name to trackIds)
                return created.size.toLong()
            }
        }
        try {
            PluginBook(dir, prelude, "1.5", host).use { book ->
                val raw = "PNGDATA".toByteArray()
                val url = "data:image/png;base64," + Base64.getEncoder().encodeToString(raw)
                val p = book.install(zip(
                    """{"api":1,"id":"full-ext","name":"Full","version":"1.0","permissions":["library"]}""",
                    """
                        player.cover(() => "$url");
                        player.every(1, () => {
                          const found = player.library.find({ minRating: 4 });
                          if (found.length > 0 && found[0].uri === undefined) {
                            player.library.createPlaylist("AutoFav", found.map(t => t.id));
                          }
                        });
                    """.trimIndent(),
                ))
                assertArrayEquals(raw, book.cover(lib[0]))
                book.triggerTimer(p, 0)
                assertEquals(1, created.size)
                assertEquals("AutoFav", created[0].first)
                assertEquals(listOf(1L), created[0].second)
            }
        } finally {
            dir.deleteRecursively()
        }
    }

    @Test fun pluginCatalogParsesRepoCatalog() {
        val json = File(rootDir(), "plugins/catalog.json").readText()
        val entries = PluginCatalog.parse(json)
        assertTrue(entries.any { it.id == "aurora" })
        assertTrue(entries.any { it.id == "listenbrainz" })
        assertTrue(PluginCatalog.compareVersions("1.10", "1.2") > 0)
        assertEquals(CatalogStatus.NotInstalled, PluginCatalog.statusOf(entries[0], emptyList()))
    }
}
