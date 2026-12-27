package com.oldplayer.core.cast

import org.w3c.dom.Element
import java.io.ByteArrayInputStream
import javax.xml.parsers.DocumentBuilderFactory

data class UpnpServer(val id: String, val name: String, val locationUrl: String, val contentDirectoryUrl: String)
data class UpnpContainer(val id: String, val title: String)
data class UpnpItem(val id: String, val title: String, val artist: String, val album: String, val mediaUrl: String, val durationMs: Long)
data class UpnpBrowseResult(val containers: List<UpnpContainer>, val items: List<UpnpItem>)

object UpnpMediaServerBrowser {
    fun parseDidl(didlXml: String): UpnpBrowseResult {
        if (didlXml.isBlank()) return UpnpBrowseResult(emptyList(), emptyList())
        val factory = DocumentBuilderFactory.newInstance().apply { isNamespaceAware = true }
        val doc = factory.newDocumentBuilder().parse(ByteArrayInputStream(didlXml.toByteArray(Charsets.UTF_8)))
        val containers = mutableListOf<UpnpContainer>()
        val items = mutableListOf<UpnpItem>()
        val cNodes = doc.getElementsByTagNameNS("*", "container")
        for (i in 0 until cNodes.length) {
            val e = cNodes.item(i) as? Element ?: continue
            val id = e.getAttribute("id")
            containers.add(UpnpContainer(id, childText(e, "title") ?: id))
        }
        val iNodes = doc.getElementsByTagNameNS("*", "item")
        for (i in 0 until iNodes.length) {
            val e = iNodes.item(i) as? Element ?: continue
            val res = e.getElementsByTagNameNS("*", "res").item(0) as? Element ?: continue
            val url = res.textContent.trim()
            if (url.isEmpty()) continue
            items.add(UpnpItem(e.getAttribute("id"), childText(e, "title") ?: url, childText(e, "creator") ?: "", childText(e, "album") ?: "", url, parseDurationMs(res.getAttribute("duration"))))
        }
        return UpnpBrowseResult(containers, items)
    }

    fun parseDurationMs(text: String?): Long {
        if (text.isNullOrBlank()) return 0L
        val clean = text.trim().substringBefore('.')
        val parts = clean.split(':')
        if (parts.size != 3) return 0L
        val h = parts[0].toLongOrNull() ?: return 0L
        val m = parts[1].toLongOrNull() ?: return 0L
        val s = parts[2].toLongOrNull() ?: return 0L
        return (h * 3600L + m * 60L + s) * 1000L
    }

    private fun childText(parent: Element, local: String): String? {
        val list = parent.childNodes
        for (i in 0 until list.length) {
            val n = list.item(i) as? Element ?: continue
            if (n.localName == local || n.tagName.endsWith(":$local")) return n.textContent.trim()
        }
        return null
    }
}
