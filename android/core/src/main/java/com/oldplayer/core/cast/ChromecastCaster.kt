package com.oldplayer.core.cast

import com.oldplayer.core.library.Track
import com.oldplayer.core.t
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.Closeable
import java.io.DataInputStream
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.security.SecureRandom
import java.security.cert.X509Certificate
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import javax.net.ssl.X509TrustManager

/** Minimal CastV2 protocol client (TLS port 8009, Default Media Receiver CC1AD845) + mDNS discovery. */
class ChromecastCaster : Closeable {
    private var socket: SSLSocket? = null
    private var transportId = ""
    private var reqId = 1

    fun castTrack(device: CastDevice, mediaUrl: String, track: Track) {
        close()
        val trustAll = arrayOf(object : X509TrustManager {
            override fun checkClientTrusted(c: Array<X509Certificate>, auth: String) {}
            override fun checkServerTrusted(c: Array<X509Certificate>, auth: String) {}
            override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
        })
        val ctx = SSLContext.getInstance("TLS").apply { init(null, trustAll, SecureRandom()) }
        val ssl = ctx.socketFactory.createSocket(device.address, 8009) as SSLSocket
        ssl.soTimeout = 10_000
        ssl.startHandshake()
        socket = ssl

        send("receiver-0", NS_CONN, """{"type":"CONNECT"}""")
        send("receiver-0", NS_RECV, """{"type":"LAUNCH","appId":"$RECEIVER_APP_ID","requestId":${reqId++}}""")

        val deadline = System.currentTimeMillis() + 10_000
        transportId = ""
        while (transportId.isEmpty() && System.currentTimeMillis() < deadline) {
            val (ns, payload) = receive()
            if (ns == NS_RECV && payload.contains("RECEIVER_STATUS")) {
                val apps = JSONObject(payload).optJSONObject("status")?.optJSONArray("applications")
                if (apps != null && apps.length() > 0) transportId = apps.getJSONObject(0).optString("transportId")
            }
        }
        if (transportId.isEmpty()) throw IOException(t("无法在 Chromecast 上启动播放应用", "Could not launch the receiver app on Chromecast"))

        send(transportId, NS_CONN, """{"type":"CONNECT"}""")
        val load = JSONObject().apply {
            put("type", "LOAD")
            put("requestId", reqId++)
            put("autoplay", true)
            put("media", JSONObject().apply {
                put("contentId", mediaUrl)
                put("contentType", CastMediaServer.mimeTypeFor(Track.nameOf(track.uri)))
                put("streamType", "BUFFERED")
                put("metadata", JSONObject().apply {
                    put("metadataType", 3)
                    put("title", track.displayTitle)
                    put("artist", track.displayArtist)
                    put("albumName", track.displayAlbum)
                })
            })
        }.toString()
        send(transportId, NS_MEDIA, load)
    }

    fun pause() { if (transportId.isNotEmpty() && socket != null) send(transportId, NS_MEDIA, """{"type":"PAUSE","requestId":${reqId++}}""") }
    fun resume() { if (transportId.isNotEmpty() && socket != null) send(transportId, NS_MEDIA, """{"type":"PLAY","requestId":${reqId++}}""") }
    fun stop() { if (transportId.isNotEmpty() && socket != null) send(transportId, NS_MEDIA, """{"type":"STOP","requestId":${reqId++}}""") }

    private fun send(dest: String, ns: String, json: String) {
        val body = encodeMessage("sender-0", dest, ns, json)
        val out = socket!!.outputStream
        val len = body.size
        out.write(byteArrayOf((len shr 24).toByte(), (len shr 16).toByte(), (len shr 8).toByte(), len.toByte()))
        out.write(body)
        out.flush()
    }

    private fun receive(): Pair<String, String> {
        val inp = DataInputStream(socket!!.inputStream)
        val len = inp.readInt()
        val body = ByteArray(len)
        inp.readFully(body)
        return decodeMessage(body)
    }

    override fun close() {
        try { socket?.close() } catch (_: IOException) { }
        socket = null
        transportId = ""
    }

    companion object {
        private const val RECEIVER_APP_ID = "CC1AD845"
        private const val NS_CONN = "urn:x-cast:com.google.cast.tp.connection"
        private const val NS_RECV = "urn:x-cast:com.google.cast.receiver"
        private const val NS_MEDIA = "urn:x-cast:com.google.cast.media"

        fun discover(timeoutMs: Int = 2500): List<CastDevice> {
            val found = LinkedHashMap<String, CastDevice>()
            DatagramSocket().use { sock ->
                sock.soTimeout = 400
                val q = buildMdnsQuery("_googlecast._tcp.local")
                sock.send(DatagramPacket(q, q.size, InetAddress.getByName("224.0.0.251"), 5353))
                val deadline = System.currentTimeMillis() + timeoutMs
                val buf = ByteArray(2048)
                while (System.currentTimeMillis() < deadline) {
                    try {
                        val pkt = DatagramPacket(buf, buf.size)
                        sock.receive(pkt)
                        val ip = pkt.address.hostAddress ?: continue
                        val text = String(pkt.data, 0, pkt.length, Charsets.UTF_8)
                        if (text.contains("googlecast", ignoreCase = true) && ip !in found) {
                            val fn = extractTxt(text, "fn=") ?: "Chromecast ($ip)"
                            found[ip] = CastDevice("cast:$ip", fn, CastKind.Chromecast, ip)
                        }
                    } catch (_: IOException) { }
                }
            }
            return found.values.toList()
        }

        fun buildMdnsQuery(serviceName: String): ByteArray {
            val out = ByteArrayOutputStream()
            out.write(byteArrayOf(0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0))
            for (label in serviceName.split('.')) {
                val b = label.toByteArray(Charsets.UTF_8)
                out.write(b.size)
                out.write(b)
            }
            out.write(byteArrayOf(0, 0, 12, 0, 1))
            return out.toByteArray()
        }

        private fun extractTxt(raw: String, key: String): String? {
            val i = raw.indexOf(key)
            if (i < 0) return null
            var end = i + key.length
            while (end < raw.length && raw[end].code >= 0x20 && raw[end].code != 0x7F && raw[end] != ';') end++
            return raw.substring(i + key.length, end).trim().takeIf { it.isNotEmpty() }
        }

        fun encodeMessage(src: String, dst: String, ns: String, payload: String): ByteArray {
            val out = ByteArrayOutputStream()
            writeVarintField(out, 1, 0)
            writeStringField(out, 2, src)
            writeStringField(out, 3, dst)
            writeStringField(out, 4, ns)
            writeVarintField(out, 5, 0)
            writeStringField(out, 6, payload)
            return out.toByteArray()
        }

        fun decodeMessage(data: ByteArray): Pair<String, String> {
            var ns = ""
            var payload = ""
            val idx = intArrayOf(0)
            while (idx[0] < data.size) {
                val tag = readVarint(data, idx)
                val field = (tag shr 3).toInt()
                val wire = (tag and 7).toInt()
                if (wire == 0) readVarint(data, idx)
                else if (wire == 2) {
                    val len = readVarint(data, idx).toInt()
                    val str = String(data, idx[0], len, Charsets.UTF_8)
                    idx[0] += len
                    if (field == 4) ns = str else if (field == 6) payload = str
                } else break
            }
            return ns to payload
        }

        private fun writeVarintField(out: ByteArrayOutputStream, field: Int, value: Long) {
            writeVarint(out, (field shl 3).toLong())
            writeVarint(out, value)
        }

        private fun writeStringField(out: ByteArrayOutputStream, field: Int, value: String) {
            val b = value.toByteArray(Charsets.UTF_8)
            writeVarint(out, ((field shl 3) or 2).toLong())
            writeVarint(out, b.size.toLong())
            out.write(b)
        }

        private fun writeVarint(out: ByteArrayOutputStream, v0: Long) {
            var v = v0
            while (v >= 0x80) { out.write(((v and 0x7F) or 0x80).toInt()); v = v ushr 7 }
            out.write(v.toInt())
        }

        private fun readVarint(buf: ByteArray, idx: IntArray): Long {
            var res = 0L
            var shift = 0
            while (idx[0] < buf.size) {
                val b = buf[idx[0]++].toInt() and 0xFF
                res = res or ((b and 0x7F).toLong() shl shift)
                if ((b and 0x80) == 0) break
                shift += 7
            }
            return res
        }
    }
}
