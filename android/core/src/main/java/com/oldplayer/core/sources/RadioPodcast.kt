package com.oldplayer.core.sources

import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.w3c.dom.Element
import java.io.ByteArrayInputStream
import java.time.ZonedDateTime
import java.time.format.DateTimeFormatter
import java.util.UUID
import javax.xml.parsers.DocumentBuilderFactory

data class RadioStation(val id: String, val name: String, val url: String, val group: String = "", val logoUrl: String = "")
data class IcyMeta(val artist: String, val title: String)
data class PodcastEpisode(val id: String, val title: String, val audioUrl: String, val publishedAtMs: Long, val durationSeconds: Int, val sizeBytes: Long = 0, val description: String = "")
data class PodcastFeed(val id: String, val title: String, val feedUrl: String, val description: String = "", val imageUrl: String = "", val updatedAtMs: Long = 0, val episodes: List<PodcastEpisode> = emptyList())

object RadioPlaylistParser {
    private val icyRegex = Regex("StreamTitle='([^']*)'")

    fun parsePls(text: String): List<RadioStation> {
        val files = LinkedHashMap<Int, String>()
        val titles = HashMap<Int, String>()
        for (raw in text.lines()) {
            val line = raw.trim()
            val eq = line.indexOf('=')
            if (eq <= 0) continue
            when {
                line.startsWith("File", true) -> line.substring(4, eq).toIntOrNull()?.let { files[it] = line.substring(eq + 1).trim() }
                line.startsWith("Title", true) -> line.substring(5, eq).toIntOrNull()?.let { titles[it] = line.substring(eq + 1).trim() }
            }
        }
        return files.entries.sortedBy { it.key }.filter { isStreamUrl(it.value) }.map { (k, url) ->
            val name = titles[k]?.takeIf { it.isNotEmpty() } ?: nameFromUrl(url)
            RadioStation("pls-$k", name, url)
        }
    }

    fun parseM3u(text: String): List<RadioStation> {
        val out = mutableListOf<RadioStation>()
        var pending: String? = null
        var idx = 1
        for (raw in text.lines()) {
            val line = raw.trim()
            if (line.isEmpty()) continue
            if (line.startsWith("#EXTINF:", true)) {
                val c = line.indexOf(',')
                if (c >= 0) pending = line.substring(c + 1).trim()
                continue
            }
            if (line.startsWith('#')) continue
            if (!isStreamUrl(line)) { pending = null; continue }
            out.add(RadioStation("m3u-${idx++}", pending?.takeIf { it.isNotEmpty() } ?: nameFromUrl(line), line))
            pending = null
        }
        return out
    }

    fun parseIcy(raw: String?): IcyMeta? {
        val full = icyRegex.find(raw ?: "")?.groupValues?.getOrNull(1)?.trim() ?: return null
        if (full.isEmpty()) return null
        val sep = full.indexOf(" - ")
        return if (sep > 0) IcyMeta(full.substring(0, sep).trim(), full.substring(sep + 3).trim()) else IcyMeta("", full)
    }

    fun isStreamUrl(url: String): Boolean = url.startsWith("http://", true) || url.startsWith("https://", true)
    private fun nameFromUrl(url: String): String = url.substringBefore('?').substringAfterLast('/').ifEmpty { url }
}

object PodcastParser {
    fun parse(xml: String, feedUrl: String, id: String? = null): PodcastFeed {
        val factory = DocumentBuilderFactory.newInstance().apply { isNamespaceAware = true }
        val doc = factory.newDocumentBuilder().parse(ByteArrayInputStream(xml.toByteArray(Charsets.UTF_8)))
        val root = doc.documentElement
        if (root.localName.equals("feed", true)) return parseAtom(root, feedUrl, id)
        val ch = childElement(root, "channel") ?: root
        val title = childText(ch, "title") ?: feedUrl
        val desc = childText(ch, "description") ?: ""
        val img = childElement(ch, "image")?.let { el -> el.getAttribute("href").takeIf { it.isNotEmpty() } ?: childText(el, "url") } ?: ""
        val episodes = mutableListOf<PodcastEpisode>()
        val items = ch.getElementsByTagName("item")
        for (i in 0 until items.length) {
            val it = items.item(i) as? Element ?: continue
            val enc = childElement(it, "enclosure") ?: continue
            val url = enc.getAttribute("url").trim()
            if (url.isEmpty()) continue
            val epTitle = childText(it, "title") ?: url
            val pub = try { childText(it, "pubDate")?.let { s -> ZonedDateTime.parse(s, DateTimeFormatter.RFC_1123_DATE_TIME).toInstant().toEpochMilli() } ?: 0L } catch (_: Exception) { 0L }
            val dur = parseDurationSeconds(childText(it, "duration"))
            val size = enc.getAttribute("length").toLongOrNull() ?: 0L
            val epId = childText(it, "guid") ?: "$feedUrl#$i"
            episodes.add(PodcastEpisode(epId, epTitle, url, pub, dur, size, childText(it, "description") ?: ""))
        }
        return PodcastFeed(id ?: UUID.randomUUID().toString(), title, feedUrl, desc, img, System.currentTimeMillis(), episodes)
    }

    private fun parseAtom(root: Element, feedUrl: String, id: String?): PodcastFeed {
        val title = childText(root, "title") ?: feedUrl
        val desc = childText(root, "subtitle") ?: ""
        val img = childText(root, "logo") ?: ""
        val episodes = mutableListOf<PodcastEpisode>()
        val entries = root.getElementsByTagName("entry")
        for (i in 0 until entries.length) {
            val e = entries.item(i) as? Element ?: continue
            val links = e.getElementsByTagName("link")
            var url = ""
            var size = 0L
            for (k in 0 until links.length) {
                val l = links.item(k) as? Element ?: continue
                if (l.getAttribute("rel").equals("enclosure", true)) {
                    url = l.getAttribute("href").trim()
                    size = l.getAttribute("length").toLongOrNull() ?: 0L
                    break
                }
            }
            if (url.isEmpty()) continue
            episodes.add(PodcastEpisode(childText(e, "id") ?: "$feedUrl#$i", childText(e, "title") ?: url, url, 0L, 0, size, childText(e, "summary") ?: ""))
        }
        return PodcastFeed(id ?: UUID.randomUUID().toString(), title, feedUrl, desc, img, System.currentTimeMillis(), episodes)
    }

    fun parseDurationSeconds(text: String?): Int {
        if (text.isNullOrBlank()) return 0
        val parts = text.trim().split(':')
        return when (parts.size) {
            1 -> parts[0].toIntOrNull()?.coerceAtLeast(0) ?: 0
            2 -> {
                val m = parts[0].toIntOrNull() ?: return 0
                val s = parts[1].toIntOrNull() ?: return 0
                (m * 60 + s).coerceAtLeast(0)
            }
            3 -> {
                val h = parts[0].toIntOrNull() ?: return 0
                val m = parts[1].toIntOrNull() ?: return 0
                val s = parts[2].toIntOrNull() ?: return 0
                (h * 3600 + m * 60 + s).coerceAtLeast(0)
            }
            else -> 0
        }
    }

    private fun childElement(parent: Element, localName: String): Element? {
        val list = parent.childNodes
        for (i in 0 until list.length) {
            val n = list.item(i) as? Element ?: continue
            if (n.localName == localName || n.tagName.endsWith(":$localName")) return n
        }
        return null
    }

    private fun childText(parent: Element, localName: String): String? = childElement(parent, localName)?.textContent?.trim()
}

object RadioPodcastStore {
    fun readStations(json: String?): List<RadioStation> = if (json.isNullOrBlank()) emptyList() else try {
        val a = JSONArray(json)
        (0 until a.length()).map { i ->
            val o = a.getJSONObject(i)
            RadioStation(o.optString("id"), o.optString("name"), o.optString("url"), o.optString("group"), o.optString("logoUrl"))
        }
    } catch (_: JSONException) { emptyList() }

    fun writeStations(list: List<RadioStation>): String = JSONArray().apply {
        for (s in list) put(JSONObject().apply {
            put("id", s.id); put("name", s.name); put("url", s.url); put("group", s.group); put("logoUrl", s.logoUrl)
        })
    }.toString()

    fun readFeeds(json: String?): List<PodcastFeed> = if (json.isNullOrBlank()) emptyList() else try {
        val a = JSONArray(json)
        (0 until a.length()).map { i ->
            val o = a.getJSONObject(i)
            val eps = o.optJSONArray("episodes")?.let { ea ->
                (0 until ea.length()).map { k ->
                    val eo = ea.getJSONObject(k)
                    PodcastEpisode(eo.optString("id"), eo.optString("title"), eo.optString("audioUrl"), eo.optLong("publishedAtMs"), eo.optInt("durationSeconds"), eo.optLong("sizeBytes"), eo.optString("description"))
                }
            }.orEmpty()
            PodcastFeed(o.optString("id"), o.optString("title"), o.optString("feedUrl"), o.optString("description"), o.optString("imageUrl"), o.optLong("updatedAtMs"), eps)
        }
    } catch (_: JSONException) { emptyList() }

    fun writeFeeds(list: List<PodcastFeed>): String = JSONArray().apply {
        for (f in list) put(JSONObject().apply {
            put("id", f.id); put("title", f.title); put("feedUrl", f.feedUrl); put("description", f.description)
            put("imageUrl", f.imageUrl); put("updatedAtMs", f.updatedAtMs)
            put("episodes", JSONArray().apply {
                for (e in f.episodes) put(JSONObject().apply {
                    put("id", e.id); put("title", e.title); put("audioUrl", e.audioUrl); put("publishedAtMs", e.publishedAtMs)
                    put("durationSeconds", e.durationSeconds); put("sizeBytes", e.sizeBytes); put("description", e.description)
                })
            })
        })
    }.toString()
}
