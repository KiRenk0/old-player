package com.oldplayer.core

import com.oldplayer.core.audio.EchoCanceller
import com.oldplayer.core.audio.UsbDescriptorParser
import com.oldplayer.core.audio.UsbPcmPacker
import com.oldplayer.core.library.ArchiveReader
import com.oldplayer.core.library.ArchiveUri
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.FileOutputStream
import java.util.Random
import java.util.zip.GZIPOutputStream
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream
import kotlin.math.log10

class Stage7Test {
    private fun loadData(): JSONObject {
        var dir = File(System.getProperty("user.dir") ?: ".").absoluteFile
        while (!File(dir, "shared/testdata/stage7.json").exists()) {
            dir = dir.parentFile ?: error("shared/testdata/stage7.json not found")
        }
        return JSONObject(File(dir, "shared/testdata/stage7.json").readText())
    }

    private fun makeTar(name: String, payload: ByteArray): ByteArray {
        val h = ByteArray(512)
        name.toByteArray(Charsets.UTF_8).copyInto(h, 0, 0, minOf(100, name.length))
        "0000644\u0000".toByteArray(Charsets.US_ASCII).copyInto(h, 100)
        (payload.size.toString(8).padStart(11, '0') + "\u0000").toByteArray(Charsets.US_ASCII).copyInto(h, 124)
        h[156] = '0'.code.toByte()
        "ustar\u0000".toByteArray(Charsets.US_ASCII).copyInto(h, 257)
        "        ".toByteArray(Charsets.US_ASCII).copyInto(h, 148)
        val sum = h.sumOf { it.toInt() and 0xFF }
        (sum.toString(8).padStart(6, '0') + "\u0000 ").toByteArray(Charsets.US_ASCII).copyInto(h, 148)
        val out = ByteArrayOutputStream()
        out.write(h)
        out.write(payload)
        val pad = (512 - payload.size % 512) % 512
        if (pad > 0) out.write(ByteArray(pad))
        out.write(ByteArray(1024))
        return out.toByteArray()
    }

    @Test
    fun echoCancellerAchievesTargetErle() {
        val cfg = loadData().getJSONObject("aec")
        val taps = cfg.getInt("taps")
        val delay = cfg.getInt("delaySamples")
        val echoGain = cfg.getDouble("echoGain").toFloat()
        val minErle = cfg.getDouble("minErleDb")

        val rng = Random(42)
        val frames = 16000
        val ref = FloatArray(frames * 2)
        val mic = FloatArray(frames * 2)
        for (i in 0 until frames) {
            val x = (rng.nextDouble() * 0.8 - 0.4).toFloat()
            ref[2 * i] = x; ref[2 * i + 1] = x
            val echo = if (i >= delay) ref[2 * (i - delay)] * echoGain else 0f
            mic[2 * i] = echo; mic[2 * i + 1] = echo
        }

        var before = 0.0
        for (i in frames / 2 until frames) before += mic[2 * i] * mic[2 * i]

        EchoCanceller(taps).process(mic, ref)

        var after = 0.0
        for (i in frames / 2 until frames) after += mic[2 * i] * mic[2 * i]
        val erleDb = 10.0 * log10((before + 1e-12) / (after + 1e-12))
        assertTrue("Expected ERLE >= $minErle dB, got $erleDb dB", erleDb >= minErle)
    }

    @Test
    fun archiveUriAndReadersWorkAndRejectTraversal() {
        val uris = loadData().getJSONObject("archiveUris")
        val valid = uris.getJSONArray("valid")
        for (i in 0 until valid.length()) {
            val o = valid.getJSONObject(i)
            val arc = o.getString("archivePath")
            val entry = o.getString("entryPath")
            val made = ArchiveUri.make(arc, entry)
            val (pa, pe) = ArchiveUri.parse(made)
            assertEquals(arc, pa)
            assertEquals(entry, pe)
        }
        val bad = uris.getJSONArray("invalidEntries")
        for (i in 0 until bad.length()) assertFalse(ArchiveUri.isSafeEntry(bad.getString(i)))

        val tmp = File(System.getProperty("java.io.tmpdir"), "op-stage7-${System.nanoTime()}").apply { mkdirs() }
        try {
            val payload = ByteArray(128) { it.toByte() }
            val zip = File(tmp, "album.zip")
            ZipOutputStream(FileOutputStream(zip)).use { zos ->
                zos.putNextEntry(ZipEntry("Disc 1/01 Track.flac"))
                zos.write(payload)
                zos.closeEntry()
            }
            assertEquals(1, ArchiveReader.listAudio(zip.path).size)
            assertArrayEquals(payload, ArchiveReader.readBytes(zip.path, "Disc 1/01 Track.flac"))

            val tgz = File(tmp, "set.tar.gz")
            GZIPOutputStream(FileOutputStream(tgz)).use { it.write(makeTar("live/02 Song.wav", payload)) }
            assertEquals(1, ArchiveReader.listAudio(tgz.path).size)
            assertArrayEquals(payload, ArchiveReader.readBytes(tgz.path, "live/02 Song.wav"))
        } finally {
            tmp.deleteRecursively()
        }
    }

    @Test
    fun usbDescriptorParserAndPcmPackerMatchSharedData() {
        val usb = loadData().getJSONObject("usbDescriptors")

        val uac1 = UsbDescriptorParser.parseHex(usb.getString("uac1Hex"))
        val e1 = usb.getJSONObject("expectedUac1")
        assertEquals(1, uac1.settings.size)
        val s1 = uac1.settings[0]
        assertEquals(e1.getInt("uacVersion"), s1.uacVersion)
        assertEquals(e1.getInt("interfaceNumber"), s1.interfaceNumber)
        assertEquals(e1.getInt("altSetting"), s1.altSetting)
        assertEquals(e1.getInt("endpointAddress"), s1.endpointAddress)
        assertEquals(e1.getInt("maxPacketSize"), s1.maxPacketSize)
        assertEquals(e1.getInt("channels"), s1.channels)
        assertEquals(e1.getInt("bitDepth"), s1.bitDepth)
        assertEquals(listOf(44100, 48000), s1.sampleRates)

        val uac2 = UsbDescriptorParser.parseHex(usb.getString("uac2Hex"))
        val e2 = usb.getJSONObject("expectedUac2")
        assertEquals(1, uac2.settings.size)
        val s2 = uac2.settings[0]
        assertEquals(e2.getInt("uacVersion"), s2.uacVersion)
        assertEquals(e2.getInt("channels"), s2.channels)
        assertEquals(e2.getInt("bitDepth"), s2.bitDepth)
        assertEquals(e2.getInt("maxPacketSize"), s2.maxPacketSize)
        assertTrue(96000 in s2.sampleRates)

        // Verify bit-exact 16/24/32-bit packing lengths and signs.
        val src = floatArrayOf(0.5f, -0.5f)
        val b16 = ByteArray(4)
        val b24 = ByteArray(6)
        val b32 = ByteArray(8)
        assertEquals(4, UsbPcmPacker.pack(src, 2, 16, b16))
        assertEquals(6, UsbPcmPacker.pack(src, 2, 24, b24))
        assertEquals(8, UsbPcmPacker.pack(src, 2, 32, b32))
        assertEquals(0x40, b16[1].toInt() and 0xFF) // +0.5 * 32768 = 0x4000
        assertEquals(0xC0, b16[3].toInt() and 0xFF) // -0.5 * 32768 = 0xC000
    }
}
