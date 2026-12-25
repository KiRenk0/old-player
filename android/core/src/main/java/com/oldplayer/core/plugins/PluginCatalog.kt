package com.oldplayer.core.plugins

import com.oldplayer.core.plugins.PluginManifest.Companion.upTo
import com.oldplayer.core.t
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONException
import org.json.JSONObject
import java.io.IOException
import java.util.concurrent.TimeUnit

enum class CatalogStatus { NotInstalled, Installed, UpdateAvailable }

data class PluginCatalogEntry(
    val id: String, val name: String, val nameEn: String, val version: String, val author: String,
    val about: String, val aboutEn: String, val hosts: List<String>, val permissions: List<String>, val downloadUrl: String,
) {
    val displayName get() = t(name, nameEn.ifEmpty { name })
    val displayAbout get() = t(about, aboutEn.ifEmpty { about })
}

/** On-demand browser for the repository's plugins/catalog.json. Never runs automatically. */
object PluginCatalog {
    const val DEFAULT_URL = "https://raw.githubusercontent.com/KiRenk0/old-player/main/plugins/catalog.json"
    private const val MAX_ZIP_BYTES = 20_000_000
    private val http by lazy { OkHttpClient.Builder().callTimeout(20, TimeUnit.SECONDS).build() }

    fun fetch(fetchJson: (() -> String)? = null): List<PluginCatalogEntry> {
        val json = if (fetchJson != null) fetchJson() else http.newCall(Request.Builder().url(DEFAULT_URL).build()).execute().use { r ->
            if (!r.isSuccessful) throw PluginException(t("无法获取插件列表 (${r.code})", "Could not fetch plugin catalog (${r.code})"))
            r.body.string()
        }
        return parse(json)
    }

    fun parse(json: String): List<PluginCatalogEntry> {
        val root = try { JSONObject(json) } catch (e: JSONException) { throw PluginException(t("插件列表格式无效", "Invalid plugin catalog format")) }
        val arr = root.optJSONArray("plugins") ?: throw PluginException(t("插件列表格式无效", "Invalid plugin catalog format"))
        val out = ArrayList<PluginCatalogEntry>()
        for (i in 0 until arr.length()) {
            val o = arr.optJSONObject(i) ?: continue
            val id = o.optString("id")
            val url = o.optString("downloadUrl")
            if (id.isEmpty() || !url.startsWith("https://", ignoreCase = true)) continue
            val name = o.optString("name", id)
            val about = o.optString("about", "")
            val hosts = o.optJSONArray("hosts")?.let { a -> (0 until a.length()).mapNotNull { a.optString(it).takeIf { s -> s.isNotEmpty() } } } ?: emptyList()
            val perms = o.optJSONArray("permissions")?.let { a -> (0 until a.length()).mapNotNull { a.optString(it).takeIf { s -> s.isNotEmpty() } } } ?: emptyList()
            out.add(PluginCatalogEntry(id, name, o.optString("nameEn", name), o.optString("version", "1.0"),
                o.optString("author", ""), about, o.optString("aboutEn", about), hosts, perms, url))
        }
        return out
    }

    fun statusOf(entry: PluginCatalogEntry, installed: List<Plugin>): CatalogStatus {
        val hit = installed.firstOrNull { it.manifest.id == entry.id } ?: return CatalogStatus.NotInstalled
        return if (compareVersions(entry.version, hit.manifest.version) > 0) CatalogStatus.UpdateAvailable else CatalogStatus.Installed
    }

    fun compareVersions(a: String, b: String): Int {
        val pa = a.split('.').map { it.toIntOrNull() ?: 0 }
        val pb = b.split('.').map { it.toIntOrNull() ?: 0 }
        val len = maxOf(pa.size, pb.size)
        for (i in 0 until len) {
            val va = pa.getOrElse(i) { 0 }
            val vb = pb.getOrElse(i) { 0 }
            if (va != vb) return va.compareTo(vb)
        }
        return 0
    }

    fun downloadZip(url: String): ByteArray {
        if (!url.startsWith("https://", ignoreCase = true)) throw PluginException(t("插件下载链接必须使用 https://", "Plugin download URL must use https://"))
        try {
            return http.newCall(Request.Builder().url(url).build()).execute().use { r ->
                if (!r.isSuccessful) throw PluginException(t("下载插件失败 (${r.code})", "Plugin download failed (${r.code})"))
                r.body.byteStream().upTo(MAX_ZIP_BYTES) ?: throw PluginException(t("插件文件太大", "Plugin file is too large"))
            }
        } catch (e: IOException) {
            throw PluginException(t("下载插件失败：${e.message}", "Plugin download failed: ${e.message}"))
        }
    }
}
