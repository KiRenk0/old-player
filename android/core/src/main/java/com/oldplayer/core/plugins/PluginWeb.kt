package com.oldplayer.core.plugins

import com.oldplayer.core.plugins.PluginManifest.Companion.upTo
import okhttp3.Call
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONObject
import java.io.IOException
import java.util.concurrent.TimeUnit

/** http.get and http.post of plugins: only to the hosts named in plugin.json, also after a redirect. A port of PluginWeb.cs. */
internal object PluginWeb {
    private const val LARGEST = 2_000_000
    // Redirects are followed by hand, because each new address has to be checked. No cookies, so plugins cannot see each other's.
    private val http by lazy { OkHttpClient.Builder().followRedirects(false).followSslRedirects(false).connectTimeout(10, TimeUnit.SECONDS).callTimeout(20, TimeUnit.SECONDS).build() }

    fun allowed(address: HttpUrl, hosts: List<String>) = PluginManifest.ANYWHERE in hosts || address.isHttps && address.host in hosts

    /** [watch] gets each request, so that it can be broken off. */
    fun send(request: JSONObject, hosts: List<String>, watch: (Call?) -> Unit): JSONObject {
        var address = request.getString("url").toHttpUrlOrNull() ?: throw PluginException("Not an address: ${request.getString("url")} is not allowed")
        var body = if (request.getString("method") == "POST") (if (request.isNull("body")) "" else request.getString("body")).toByteArray() else null
        var headers = request.getJSONObject("headers").let { h -> h.keys().asSequence().map { it to h.getString(it) }.toList() }
        try {
            for (hop in 0..5) {
                if (!allowed(address, hosts)) throw PluginException("${address.scheme}://${address.host} is not allowed: \"hosts\" in plugin.json must name the host, and the address must start with https://")
                val b = Request.Builder().url(address).header("User-Agent", "music-player/1.0")
                for ((name, value) in headers) {
                    if (name.equals("host", true)) throw PluginException("The Host header cannot be set")
                    b.header(name, value)
                }
                body?.let { b.post(it.toRequestBody()) }
                val call = http.newCall(b.build())
                watch(call)
                call.execute().use { r ->
                    val next = if (r.code in intArrayOf(301, 302, 303, 307, 308)) r.header("Location")?.let { address.resolve(it) ?: throw PluginException("Not an address: $it") } else null
                    if (next == null) {
                        val data = r.body.byteStream().upTo(LARGEST) ?: throw PluginException("The answer is larger than 2 MB")
                        return JSONObject().put("status", r.code).put("text", data.toString(r.body.contentType()?.charset() ?: Charsets.UTF_8).trimStart('\uFEFF'))
                    }
                    if (next.host != address.host || next.port != address.port || next.scheme != address.scheme) headers = emptyList() // they may hold a password for the first host
                    if (r.code <= 303) body = null
                    address = next
                }
            }
            throw PluginException("Too many redirects")
        } catch (e: PluginException) { throw e } catch (e: IOException) { throw PluginException("${address.host}: ${e.message}") }
        catch (e: IllegalArgumentException) { throw PluginException(e.message ?: "$e") } finally { watch(null) } // a header that may not be sent
    }

    fun fetchBytes(url: String, hosts: List<String>, watch: (Call?) -> Unit = {}): ByteArray {
        var address = url.toHttpUrlOrNull() ?: throw PluginException("Not an address: $url")
        try {
            for (hop in 0..5) {
                if (!allowed(address, hosts)) throw PluginException("${address.scheme}://${address.host} is not allowed: \"hosts\" in plugin.json must name the host, and the address must start with https://")
                val call = http.newCall(Request.Builder().url(address).header("User-Agent", "music-player/1.0").build())
                watch(call)
                call.execute().use { r ->
                    val next = if (r.code in intArrayOf(301, 302, 303, 307, 308)) r.header("Location")?.let { address.resolve(it) ?: throw PluginException("Not an address: $it") } else null
                    if (next == null) {
                        if (!r.isSuccessful) throw PluginException("${address.host}: HTTP ${r.code}")
                        return r.body.byteStream().upTo(LARGEST) ?: throw PluginException("The answer is larger than 2 MB")
                    }
                    address = next
                }
            }
            throw PluginException("Too many redirects")
        } catch (e: PluginException) { throw e } catch (e: IOException) { throw PluginException("${address.host}: ${e.message}") }
        finally { watch(null) }
    }
}
