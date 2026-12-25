package com.oldplayer.core.cast

import com.oldplayer.core.library.Track
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.URI
import java.util.concurrent.TimeUnit

enum class CastKind { Dlna, Chromecast }
data class CastDevice(val id: String, val name: String, val kind: CastKind, val address: String, val controlUrl: String = "")

object DlnaCaster {
    private const val AV_TRANSPORT = "urn:schemas-upnp-org:service:AVTransport:1"
    private val http by lazy { OkHttpClient.Builder().callTimeout(8, TimeUnit.SECONDS).build() }

    fun discover(timeoutMs: Int = 2500): List<CastDevice> {
        val locations = LinkedHashSet<String>()
        DatagramSocket().use { sock ->
            sock.soTimeout = 400
            val msg = ("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\n" +
                "MX: 2\r\nST: urn:schemas-upnp-org:device:MediaRenderer:1\r\n\r\n").toByteArray(Charsets.US_ASCII)
            sock.send(DatagramPacket(msg, msg.size, InetAddress.getByName("239.255.255.250"), 1900))
            val deadline = System.currentTimeMillis() + timeoutMs
            val buf = ByteArray(2048)
            while (System.currentTimeMillis() < deadline) {
                try {
                    val pkt = DatagramPacket(buf, buf.size)
                    sock.receive(pkt)
                    val text = String(pkt.data, 0, pkt.length, Charsets.US_ASCII)
                    text.lines().firstOrNull { it.trimStart().startsWith("LOCATION:", true) }
                        ?.substringAfter(':')?.trim()?.let(locations::add)
                } catch (_: IOException) { }
            }
        }
        return locations.mapNotNull { loc ->
            try {
                http.newCall(Request.Builder().url(loc).build()).execute().use { r ->
                    if (r.isSuccessful) parseDeviceXml(loc, r.body.string()) else null
                }
            } catch (_: Exception) { null }
        }
    }

    fun parseDeviceXml(locationUrl: String, xml: String): CastDevice? {
        val name = Regex("""<friendlyName[^>]*>([^<]+)</friendlyName>""", RegexOption.IGNORE_CASE).find(xml)?.groupValues?.get(1)?.trim() ?: return null
        val udn = Regex("""<UDN[^>]*>([^<]+)</UDN>""", RegexOption.IGNORE_CASE).find(xml)?.groupValues?.get(1)?.trim() ?: locationUrl
        val serviceBlock = Regex("""<service[^>]*>(.*?)</service>""", setOf(RegexOption.DOT_MATCHES_ALL, RegexOption.IGNORE_CASE))
            .findAll(xml).firstOrNull { it.groupValues[1].contains("AVTransport", ignoreCase = true) }?.groupValues?.get(1) ?: return null
        val ctrl = Regex("""<controlURL[^>]*>([^<]+)</controlURL>""", RegexOption.IGNORE_CASE).find(serviceBlock)?.groupValues?.get(1)?.trim() ?: return null
        val base = URI(locationUrl)
        return CastDevice(udn, name, CastKind.Dlna, base.host, base.resolve(ctrl).toString())
    }

    private fun esc(s: String) = s.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;").replace("\"", "&quot;")

    fun buildSetUriSoap(mediaUrl: String, track: Track, mimeType: String): String {
        val didl = """<DIDL-Lite xmlns="urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:upnp="urn:schemas-upnp-org:metadata-1-0/upnp/"><item id="1" parentID="0" restricted="1"><dc:title>${esc(track.displayTitle)}</dc:title><dc:creator>${esc(track.displayArtist)}</dc:creator><upnp:album>${esc(track.displayAlbum)}</upnp:album><upnp:class>object.item.audioItem.musicTrack</upnp:class><res protocolInfo="http-get:*:$mimeType:*">${esc(mediaUrl)}</res></item></DIDL-Lite>"""
        return buildSoap("SetAVTransportURI", "<InstanceID>0</InstanceID><CurrentURI>${esc(mediaUrl)}</CurrentURI><CurrentURIMetaData>${esc(didl)}</CurrentURIMetaData>")
    }

    fun buildSoap(action: String, body: String) =
        """<?xml version="1.0" encoding="utf-8"?><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/" s:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/"><s:Body><u:$action xmlns:u="$AV_TRANSPORT">$body</u:$action></s:Body></s:Envelope>"""

    fun castTrack(device: CastDevice, mediaUrl: String, track: Track) {
        val mime = CastMediaServer.mimeTypeFor(Track.nameOf(track.uri))
        sendSoap(device.controlUrl, "SetAVTransportURI", buildSetUriSoap(mediaUrl, track, mime))
        sendSoap(device.controlUrl, "Play", buildSoap("Play", "<InstanceID>0</InstanceID><Speed>1</Speed>"))
    }

    fun pause(device: CastDevice) = sendSoap(device.controlUrl, "Pause", buildSoap("Pause", "<InstanceID>0</InstanceID>"))
    fun resume(device: CastDevice) = sendSoap(device.controlUrl, "Play", buildSoap("Play", "<InstanceID>0</InstanceID><Speed>1</Speed>"))
    fun stop(device: CastDevice) = sendSoap(device.controlUrl, "Stop", buildSoap("Stop", "<InstanceID>0</InstanceID>"))

    private fun sendSoap(controlUrl: String, action: String, xml: String) {
        val req = Request.Builder().url(controlUrl)
            .header("SOAPACTION", "\"$AV_TRANSPORT#$action\"")
            .post(xml.toRequestBody("text/xml; charset=utf-8".toMediaType()))
            .build()
        http.newCall(req).execute().use { r ->
            if (!r.isSuccessful) throw IOException("DLNA $action failed (${r.code})")
        }
    }
}
