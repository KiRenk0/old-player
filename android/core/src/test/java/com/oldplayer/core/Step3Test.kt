package com.oldplayer.core

import com.oldplayer.core.audio.*
import com.oldplayer.core.cast.*
import com.oldplayer.core.library.*
import com.oldplayer.core.sources.*
import org.junit.Assert.*
import org.junit.Test
import kotlin.math.PI
import kotlin.math.sin
import kotlin.math.sqrt

class Step3Test {
    @Test fun autoEqParserAndParametricEqWork() {
        val txt = """
            Preamp: -5.5 dB
            Filter 1: ON LSC Fc 105 Hz Gain 4.0 dB Q 0.70
            Filter 2: ON PK Fc 1000 Hz Gain -2.5 dB Q 1.41
            Filter 3: OFF HSC Fc 10000 Hz Gain 2.0 dB Q 0.70
        """.trimIndent()
        val profile = AutoEqParser.parse(txt, "Aria")
        assertEquals("Aria", profile.name)
        assertEquals(-5.5, profile.preampDb, 0.001)
        assertEquals(3, profile.bands.size)
        assertEquals(FilterKind.LowShelf, profile.bands[0].kind)
        assertFalse(profile.bands[2].enabled)

        val rate = 48000
        val eq = ParametricEqualizer(rate, 1)
        eq.set(true, 0.0, listOf(ParametricBand(FilterKind.Peaking, 1000.0, 12.0, 1.41)))
        val buf = FloatArray(rate / 10) { i -> 0.1f * sin(2.0 * PI * 1000.0 * i / rate).toFloat() }
        eq.process(buf, buf.size)
        val tail = buf.sliceArray(buf.size / 2 until buf.size)
        val rms = sqrt(tail.map { it.toDouble() * it }.average())
        assertTrue("Expected boosted RMS > 0.2, got $rms", rms > 0.2)
    }

    @Test fun castRangeDlnaXmlAndProtobufWork() {
        assertEquals(10L to 19L, CastMediaServer.parseRange("bytes=10-19", 100))
        assertEquals(90L to 99L, CastMediaServer.parseRange("bytes=-10", 100))
        assertNull(CastMediaServer.parseRange("bytes=200-300", 100))

        val xml = "<root><device><friendlyName>Speaker</friendlyName><UDN>uuid:9</UDN>" +
            "<serviceList><service><serviceType>urn:schemas-upnp-org:service:AVTransport:1</serviceType><controlURL>/av</controlURL></service></serviceList></device></root>"
        val d = DlnaCaster.parseDeviceXml("http://192.168.1.9:8080/d.xml", xml)
        assertNotNull(d)
        assertEquals("http://192.168.1.9:8080/av", d!!.controlUrl)

        val encoded = ChromecastCaster.encodeMessage("s", "r", "urn:x-cast:com.google.cast.receiver", """{"type":"PING"}""")
        val (ns, payload) = ChromecastCaster.decodeMessage(encoded)
        assertEquals("urn:x-cast:com.google.cast.receiver", ns)
        assertEquals("""{"type":"PING"}""", payload)
    }

    @Test fun webDavSyncMergeIsDeterministic() {
        val local = SyncSnapshot("oldplayer-sync", 1, 10,
            listOf(BackupTrackMeta(BackupTrackRef("a", 0, "a.flac", "Song", "Art", "Alb", 180_000), 4, 2, 100L, 0)),
            listOf(BackupPlaylist("Mix", 10, listOf(BackupTrackRef("a", 0, "a.flac", "Song", "Art", "Alb", 180_000)))),
            emptyList(),
            listOf(BackupHistory(BackupTrackRef("a", 0, "a.flac", "Song", "Art", "Alb", 180_000), 100L, 180_000)),
        )
        val remote = SyncSnapshot("oldplayer-sync", 1, 20,
            listOf(BackupTrackMeta(BackupTrackRef("b", 0, "b.flac", "Song", "Art", "Alb", 180_000), 0, 5, 200L, -300)),
            listOf(BackupPlaylist("Mix", 20, listOf(BackupTrackRef("c", 0, "c.flac", "Other", "Art", "Alb", 150_000)))),
            listOf(BackupSmartPlaylist("Top", "{}", 20)),
            listOf(BackupHistory(BackupTrackRef("b", 0, "b.flac", "Song", "Art", "Alb", 180_000), 200L, 180_000)),
        )
        val merged = WebDavSync.merge(local, remote)
        assertEquals(1, merged.tracks.size)
        assertEquals(4, merged.tracks[0].rating)
        assertEquals(5, merged.tracks[0].playCount)
        assertEquals(-300, merged.tracks[0].lyricOffsetMs)
        assertEquals(2, merged.playlists[0].items.size)
        assertEquals(1, merged.smartPlaylists.size)
        assertEquals(2, merged.history.size)
    }
}
