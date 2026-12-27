package com.oldplayer.core.audio

import android.content.Context
import android.hardware.usb.UsbConstants
import android.hardware.usb.UsbDevice
import android.hardware.usb.UsbDeviceConnection
import android.hardware.usb.UsbInterface
import android.hardware.usb.UsbManager
import android.os.Process
import com.oldplayer.core.t
import java.io.IOException
import kotlin.concurrent.thread
import kotlin.math.max
import kotlin.math.roundToInt

/** JNI bridge to `usb_audio.cpp` (`USBDEVFS_SUBMITURB` isochronous transfers). */
internal object UsbNative {
    private val loaded: Boolean = try {
        System.loadLibrary("oldplayer")
        true
    } catch (_: UnsatisfiedLinkError) {
        false
    }

    fun openIso(fd: Int, endpoint: Int, maxPacketSize: Int, frameBytes: Int, sampleRate: Int): Long =
        if (loaded) nativeOpenIso(fd, endpoint, maxPacketSize, frameBytes, sampleRate) else 0L

    fun writeIso(handle: Long, data: ByteArray, offset: Int, length: Int): Int =
        if (loaded && handle != 0L) nativeWriteIso(handle, data, offset, length) else -1

    fun closeIso(handle: Long) {
        if (loaded && handle != 0L) nativeCloseIso(handle)
    }

    private external fun nativeOpenIso(fd: Int, endpoint: Int, maxPacketSize: Int, frameBytes: Int, sampleRate: Int): Long
    private external fun nativeWriteIso(handle: Long, data: ByteArray, offset: Int, length: Int): Int
    private external fun nativeCloseIso(handle: Long)
}

data class UsbAudioAltSetting(
    val uacVersion: Int,
    val interfaceNumber: Int,
    val altSetting: Int,
    val endpointAddress: Int,
    val maxPacketSize: Int,
    val channels: Int,
    val bitDepth: Int,
    val sampleRates: List<Int>,
)

data class UsbAudioCapabilities(val settings: List<UsbAudioAltSetting>) {
    fun selectBest(rate: Int, channels: Int, bits: Int): UsbAudioAltSetting? {
        if (settings.isEmpty()) return null
        val exactRate = settings.filter { rate in it.sampleRates }
        val pool = exactRate.ifEmpty { settings }
        return pool.sortedWith(
            compareByDescending<UsbAudioAltSetting> { it.channels == channels }
                .thenByDescending { it.bitDepth >= bits }
                .thenBy { kotlin.math.abs(it.bitDepth - bits) }
                .thenByDescending { it.maxPacketSize },
        ).firstOrNull()
    }
}

/** Pure-Kotlin parser for UAC1 and UAC2 AudioStreaming raw USB configuration descriptors. */
object UsbDescriptorParser {
    private const val DESC_INTERFACE = 0x04
    private const val DESC_ENDPOINT = 0x05
    private const val DESC_CS_INTERFACE = 0x24
    private const val SUBCLASS_AUDIO_STREAMING = 0x02

    fun parseHex(hex: String): UsbAudioCapabilities {
        val clean = hex.replace(" ", "").replace("\n", "").replace("\r", "")
        val bytes = ByteArray(clean.length / 2) { i -> clean.substring(i * 2, i * 2 + 2).toInt(16).toByte() }
        return parse(bytes)
    }

    fun parse(raw: ByteArray): UsbAudioCapabilities {
        val results = mutableListOf<UsbAudioAltSetting>()
        var off = 0
        var inStreaming = false
        var uacVer = 1
        var curIface = -1
        var curAlt = 0
        var curChannels = 0
        var curBits = 0
        var curRates = mutableListOf<Int>()

        while (off + 2 <= raw.size) {
            val len = raw[off].toInt() and 0xFF
            if (len < 2 || off + len > raw.size) break
            val type = raw[off + 1].toInt() and 0xFF
            when (type) {
                DESC_INTERFACE -> if (len >= 9) {
                    val ifaceClass = raw[off + 5].toInt() and 0xFF
                    val subClass = raw[off + 6].toInt() and 0xFF
                    val protocol = raw[off + 7].toInt() and 0xFF
                    inStreaming = ifaceClass == 0x01 && subClass == SUBCLASS_AUDIO_STREAMING
                    if (inStreaming) {
                        uacVer = if (protocol == 0x20) 2 else 1
                        curIface = raw[off + 2].toInt() and 0xFF
                        curAlt = raw[off + 3].toInt() and 0xFF
                        curChannels = 0
                        curBits = 0
                        curRates = mutableListOf()
                    }
                }
                DESC_CS_INTERFACE -> if (inStreaming && len >= 4) {
                    val subType = raw[off + 2].toInt() and 0xFF
                    if (uacVer == 1 && subType == 0x02 && len >= 8) {
                        // UAC1 FORMAT_TYPE_I
                        curChannels = raw[off + 4].toInt() and 0xFF
                        curBits = raw[off + 6].toInt() and 0xFF
                        val samFreqType = raw[off + 7].toInt() and 0xFF
                        if (samFreqType == 0 && len >= 14) {
                            val minR = u24(raw, off + 8)
                            val maxR = u24(raw, off + 11)
                            curRates = commonRatesIn(minR, maxR).toMutableList()
                        } else {
                            var rOff = off + 8
                            repeat(samFreqType) {
                                if (rOff + 3 <= off + len) curRates.add(u24(raw, rOff))
                                rOff += 3
                            }
                        }
                    } else if (uacVer == 2 && subType == 0x01 && len >= 16) {
                        // UAC2 AS_GENERAL
                        curChannels = raw[off + 10].toInt() and 0xFF
                    } else if (uacVer == 2 && subType == 0x02 && len >= 6) {
                        // UAC2 FORMAT_TYPE_I
                        curBits = raw[off + 5].toInt() and 0xFF
                        if (curChannels == 0) curChannels = 2
                        if (curRates.isEmpty()) curRates = listOf(44100, 48000, 88200, 96000, 176400, 192000).toMutableList()
                    }
                }
                DESC_ENDPOINT -> if (inStreaming && len >= 7) {
                    val epAddr = raw[off + 2].toInt() and 0xFF
                    val attrs = raw[off + 3].toInt() and 0xFF
                    val isOut = (epAddr and 0x80) == 0
                    val isIso = (attrs and 0x03) == 0x01
                    val mps = (raw[off + 4].toInt() and 0xFF) or ((raw[off + 5].toInt() and 0xFF) shl 8)
                    if (isOut && isIso && curChannels > 0 && curBits > 0) {
                        results.add(
                            UsbAudioAltSetting(
                                uacVersion = uacVer,
                                interfaceNumber = curIface,
                                altSetting = curAlt,
                                endpointAddress = epAddr,
                                maxPacketSize = mps,
                                channels = curChannels,
                                bitDepth = curBits,
                                sampleRates = curRates.ifEmpty { listOf(48000) },
                            ),
                        )
                    }
                }
            }
            off += len
        }
        return UsbAudioCapabilities(results)
    }

    private fun u24(b: ByteArray, off: Int): Int =
        (b[off].toInt() and 0xFF) or ((b[off + 1].toInt() and 0xFF) shl 8) or ((b[off + 2].toInt() and 0xFF) shl 16)

    private fun commonRatesIn(min: Int, max: Int): List<Int> =
        listOf(44100, 48000, 88200, 96000, 176400, 192000, 352800, 384000).filter { it in min..max }
}

/** Bit-exact little-endian PCM packer for 16, 24, and 32-bit USB Audio Class streams. */
object UsbPcmPacker {
    fun pack(src: FloatArray, sampleCount: Int, bits: Int, out: ByteArray): Int {
        val bytesPerSample = when (bits) {
            16 -> 2
            24 -> 3
            else -> 4
        }
        val scale = (1L shl (bytesPerSample * 8 - 1)).toDouble()
        val maxVal = (1L shl (bytesPerSample * 8 - 1)) - 1
        val minVal = -(1L shl (bytesPerSample * 8 - 1))
        var pos = 0
        for (i in 0 until sampleCount) {
            val v = Math.round(src[i].coerceIn(-1f, 1f) * scale).coerceIn(minVal, maxVal)
            for (b in 0 until bytesPerSample) {
                out[pos++] = ((v shr (8 * b)) and 0xFF).toByte()
            }
        }
        return pos
    }
}

data class UsbDacInfo(
    val deviceName: String,
    val productName: String,
    val vendorId: Int,
    val productId: Int,
    val hasPermission: Boolean,
    val capabilities: UsbAudioCapabilities,
)

/** Lists connected USB Audio Class devices and checks permission via [UsbManager]. */
object UsbDeviceScanner {
    fun listDacs(context: Context): List<UsbDacInfo> {
        val mgr = context.getSystemService(UsbManager::class.java) ?: return emptyList()
        return mgr.deviceList.values.mapNotNull { dev ->
            val hasAudio = (0 until dev.interfaceCount).any { dev.getInterface(it).interfaceClass == UsbConstants.USB_CLASS_AUDIO }
            if (!hasAudio) return@mapNotNull null
            val hasPerm = mgr.hasPermission(dev)
            val caps = if (hasPerm) {
                val conn = mgr.openDevice(dev)
                if (conn != null) {
                    try { UsbDescriptorParser.parse(conn.rawDescriptors ?: ByteArray(0)) }
                    finally { conn.close() }
                } else UsbAudioCapabilities(emptyList())
            } else {
                UsbAudioCapabilities(emptyList())
            }
            UsbDacInfo(
                deviceName = dev.deviceName,
                productName = dev.productName ?: dev.deviceName,
                vendorId = dev.vendorId,
                productId = dev.productId,
                hasPermission = hasPerm,
                capabilities = caps,
            )
        }
    }

    fun findAudioDevice(context: Context): Pair<UsbManager, UsbDevice>? {
        val mgr = context.getSystemService(UsbManager::class.java) ?: return null
        val dev = mgr.deviceList.values.firstOrNull { d ->
            (0 until d.interfaceCount).any { d.getInterface(it).interfaceClass == UsbConstants.USB_CLASS_AUDIO }
        } ?: return null
        return mgr to dev
    }
}

/** Direct USB Audio Class output bypassing Android's AudioFlinger mixer via isochronous URBs. */
class UsbDirectOutput(
    private val context: Context,
    private val request: OutputRequest,
    private val fill: (FloatArray, Int) -> Unit,
    private val broken: (Exception) -> Unit,
) : Output {
    override val sampleRate: Int
    override val channels: Int
    override val description: String
    override val exact = true
    override val followsSource = true

    private val conn: UsbDeviceConnection
    private val iface: UsbInterface
    private val chosen: UsbAudioAltSetting
    private var isoHandle = 0L
    private val lock = Object()
    @Volatile private var closed = false
    private var playing = false
    private val feeder: Thread
    @Volatile private var filled = 0L

    init {
        val (mgr, dev) = UsbDeviceScanner.findAudioDevice(context)
            ?: throw IOException(t("未检测到 USB 音频设备", "No USB audio DAC connected"))
        if (!mgr.hasPermission(dev))
            throw IOException(t("尚未授予 USB DAC 访问权限", "USB DAC permission has not been granted"))
        val c = mgr.openDevice(dev)
            ?: throw IOException(t("无法打开 USB DAC", "Could not open USB DAC"))
        val caps = UsbDescriptorParser.parse(c.rawDescriptors ?: ByteArray(0))
        val alt = caps.selectBest(request.sampleRate, request.channels, if (request.bits > 0) request.bits else 24)
            ?: run { c.close(); throw IOException(t("未找到匹配的 USB 音频流接口", "No matching USB AudioStreaming alt setting found")) }
        val usbIface = (0 until dev.interfaceCount).map { dev.getInterface(it) }
            .firstOrNull { it.id == alt.interfaceNumber && it.alternateSetting == alt.altSetting }
            ?: run { c.close(); throw IOException(t("无法定位 USB 音频接口", "Could not locate USB audio interface")) }
        if (!c.claimInterface(usbIface, true)) {
            c.close()
            throw IOException(t("无法独占 USB 音频接口", "Could not claim USB audio interface"))
        }
        c.setInterface(usbIface)
        val rate = if (request.sampleRate in alt.sampleRates) request.sampleRate else alt.sampleRates.first()
        val rateBytes = byteArrayOf(
            (rate and 0xFF).toByte(),
            ((rate shr 8) and 0xFF).toByte(),
            ((rate shr 16) and 0xFF).toByte(),
        )
        // UAC1 SET_CUR sampling frequency on endpoint (0x22 -> 0x0100).
        if (alt.uacVersion == 1) {
            c.controlTransfer(0x22, 0x01, 0x0100, alt.endpointAddress, rateBytes, rateBytes.size, 500)
        }
        conn = c
        iface = usbIface
        chosen = alt
        sampleRate = rate
        channels = alt.channels
        val frameBytes = channels * (when (alt.bitDepth) { 16 -> 2; 24 -> 3; else -> 4 })
        isoHandle = UsbNative.openIso(c.fileDescriptor, alt.endpointAddress, alt.maxPacketSize, frameBytes, rate)
        if (isoHandle == 0L) {
            c.releaseInterface(usbIface)
            c.close()
            throw IOException(t("无法启动原生 USB 等时传输", "Could not open native USB isochronous stream"))
        }
        val khz = "${(rate / 100.0).roundToInt() / 10.0} kHz".replace(".0 ", " ")
        description = t("USB 直通 UAC${alt.uacVersion}", "USB Direct UAC${alt.uacVersion}") + " · $khz / ${alt.bitDepth} bit"
        feeder = thread(name = "usb-dac", isDaemon = true) { feed() }
    }

    private fun feed() {
        Process.setThreadPriority(Process.THREAD_PRIORITY_AUDIO)
        val frames = max(128, sampleRate / 100) // 10 ms blocks
        val fbuf = FloatArray(frames * channels)
        val bytesPerSample = when (chosen.bitDepth) { 16 -> 2; 24 -> 3; else -> 4 }
        val raw = ByteArray(fbuf.size * bytesPerSample)
        while (true) {
            synchronized(lock) {
                while (!playing && !closed) lock.wait()
                if (closed) return
            }
            fill(fbuf, fbuf.size)
            val packed = UsbPcmPacker.pack(fbuf, fbuf.size, chosen.bitDepth, raw)
            filled += frames
            val rc = UsbNative.writeIso(isoHandle, raw, 0, packed)
            if (rc < 0 && !closed) {
                broken(IOException(t("USB DAC 传输中断 ($rc)", "USB DAC transfer interrupted ($rc)")))
                return
            }
        }
    }

    override fun satisfies(r: OutputRequest) = r == request && !closed
    override val latencyFrames: Long get() = (sampleRate / 50).toLong()
    override fun play() { synchronized(lock) { playing = true; lock.notifyAll() } }
    override fun pause() { synchronized(lock) { playing = false } }

    override fun close() {
        synchronized(lock) { closed = true; playing = false; lock.notifyAll() }
        try { feeder.join(500) } catch (_: InterruptedException) {}
        UsbNative.closeIso(isoHandle)
        isoHandle = 0L
        try { conn.releaseInterface(iface) } catch (_: Exception) {}
        try { conn.close() } catch (_: Exception) {}
    }
}
