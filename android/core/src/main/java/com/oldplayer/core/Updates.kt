package com.oldplayer.core

import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.security.MessageDigest
import java.util.concurrent.TimeUnit

/** A published version and the file in it that fits this system. */
data class Release(val version: String, val page: String, val url: String, val size: Long, val sha256: String)

/** Looks for a newer version among the releases on GitHub. Nothing is sent before the user asks for it. A port of Updates.cs. */
object Updates {
    private const val REPOSITORY = "KiRenk0/old-player"
    const val PLUGIN_GUIDE = "https://github.com/$REPOSITORY/blob/main/docs/plugins.md"
    private const val LATEST = "https://api.github.com/repos/$REPOSITORY/releases/latest"
    private const val FILES = "https://github.com/$REPOSITORY/releases/download/"
    private val http by lazy { OkHttpClient.Builder().connectTimeout(15, TimeUnit.SECONDS).readTimeout(30, TimeUnit.SECONDS).build() }

    /** "v1.2" and "1.2.3" as three numbers, or null. */
    fun parse(tag: String): List<Int>? = tag.trimStart('v', 'V').split('.').map { it.toIntOrNull() ?: return null }.takeIf { it.size in 2..3 }?.let { it + List(3 - it.size) { 0 } }

    fun isNewer(tag: String, than: String): Boolean {
        val a = parse(tag) ?: return false
        val b = parse(than) ?: return false
        return (0..2).firstOrNull { a[it] != b[it] }?.let { a[it] > b[it] } ?: false
    }

    /** The newest release; its version may well be the one that is running. Blocks. */
    fun find(ending: String = ".apk", address: String = LATEST): Release = ask(address).use { r ->
        when (r.code) {
            404 -> throw IOException(t("还没有发布过版本", "No version has been published yet"))
            403, 429 -> throw IOException(t("GitHub 暂时限制了查询次数，请过一小时再试", "GitHub limits how often one may ask. Try again in an hour"))
        }
        if (!r.isSuccessful) throw IOException(t("GitHub 返回错误 ${r.code}", "GitHub returned error ${r.code}"))
        read(r.body.string(), ending)
    }

    private fun ask(address: String) = http.newCall(Request.Builder().url(address).header("User-Agent", "OldPlayer").build()).execute()

    internal fun read(json: String, ending: String): Release {
        try {
            val root = JSONObject(json)
            val tag = root.getString("tag_name")
            if (parse(tag) == null) throw JSONException(tag)
            val assets = root.getJSONArray("assets")
            for (i in 0 until assets.length()) {
                val a = assets.getJSONObject(i)
                val url = a.getString("browser_download_url")
                if (!a.getString("name").endsWith(ending, true) || !url.startsWith(FILES, true)) continue
                val digest = a.getString("digest")
                if (!digest.startsWith("sha256:") || digest.length != 71) throw JSONException(digest)
                return Release(tag.trimStart('v', 'V'), root.getString("html_url"), url, a.getLong("size"), digest.substring(7))
            }
        } catch (e: JSONException) { throw IOException(t("看不懂 GitHub 返回的内容", "Cannot make sense of GitHub's answer"), e) }
        throw IOException(t("新版本里没有适合这个系统的文件", "The new version has no file for this system"))
    }

    /** Fetches the file to [target], which only exists afterwards if it is complete and has the published checksum. Blocks; [progress] may throw to stop it. */
    fun download(release: Release, target: File, progress: (Float) -> Unit) {
        val sha = MessageDigest.getInstance("SHA-256")
        val part = File(target.path + ".part")
        target.parentFile!!.mkdirs()
        try {
            ask(release.url).use { r ->
                if (!r.isSuccessful) throw IOException(t("GitHub 返回错误 ${r.code}", "GitHub returned error ${r.code}"))
                val from = r.body.byteStream()
                val buffer = ByteArray(128 * 1024)
                var done = 0L
                part.outputStream().use { to ->
                    while (true) {
                        val n = from.read(buffer)
                        if (n < 0) break
                        done += n
                        if (done > release.size) break
                        sha.update(buffer, 0, n)
                        to.write(buffer, 0, n)
                        progress(done.toFloat() / release.size)
                    }
                }
                if (done != release.size) throw IOException(t("下载不完整，请重试", "The download is incomplete. Please try again"))
            }
            if (!sha.digest().joinToString("") { "%02x".format(it) }.equals(release.sha256, true)) throw IOException(t("下载的文件校验不符，没有使用", "The downloaded file has the wrong checksum and was not used"))
            if (!part.renameTo(target)) throw IOException(t("无法保存下载的文件", "Cannot save the downloaded file"))
        } finally { part.delete() }
    }
}
