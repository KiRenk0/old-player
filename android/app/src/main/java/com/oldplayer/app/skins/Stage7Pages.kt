package com.oldplayer.app.skins

import android.app.PendingIntent
import android.content.Intent
import android.hardware.usb.UsbManager
import android.os.Build
import androidx.compose.foundation.layout.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.oldplayer.app.ui.*
import com.oldplayer.core.audio.OutputMode
import com.oldplayer.core.audio.UsbDacInfo
import com.oldplayer.core.audio.UsbDeviceScanner
import com.oldplayer.core.t

/** Direct USB Audio Class (UAC1/UAC2) DAC driver status and permission request page. */
@Composable
fun UsbDacPage() {
    val ui = LocalUi.current
    val d = LocalDress.current
    var dacs by remember { mutableStateOf<List<UsbDacInfo>>(emptyList()) }
    var status by remember { mutableStateOf("") }

    fun scan() {
        dacs = try { UsbDeviceScanner.listDacs(ui.context) } catch (_: Exception) { emptyList() }
        status = if (dacs.isEmpty()) t("未检测到已连接的 USB 音频设备 (DAC)。", "No USB audio DAC detected.")
        else t("检测到 ${dacs.size} 台 USB 音频设备。", "Found ${dacs.size} USB audio device(s).")
    }

    LaunchedEffect(Unit) { scan() }

    PageFrame(t("USB 音频直通驱动 (UAC1/UAC2)", "Direct USB Audio Driver")) {
        Block(note = t(
            "自有 USB 音频驱动通过 Linux usbdevice_fs 等时传输绕过系统混音器，支持 UAC1/UAC2 采样率协商与 16/24/32-bit 精确打包。未连接 DAC 或未授权时会自动回退到系统输出。尚未在真实 USB DAC 硬件上实测。",
            "Direct USB driver bypasses Android's mixer via Linux usbdevice_fs isochronous URBs (UAC1/UAC2 rate negotiation and bit-exact 16/24/32-bit PCM packing). Falls back safely to system output when no DAC is connected or permission is missing. Real USB DAC hardware testing is still pending.",
        )) {
            SwitchRow(t("启用自有 USB 音频直通模式", "Use direct USB audio mode"), ui.settings.engine.output == OutputMode.UsbDirect) { on ->
                val next = ui.settings.engine.copy(output = if (on) OutputMode.UsbDirect else OutputMode.Standard)
                ui.settings.engine = next
                ui.player.apply(next)
            }
            GoRow(t("重新扫描 USB DAC", "Rescan USB DACs")) { scan() }
        }
        if (dacs.isNotEmpty()) Block(t("已连接设备", "Connected devices")) {
            for (dac in dacs) {
                val idText = "VID:%04X PID:%04X".format(dac.vendorId, dac.productId)
                val permText = if (dac.hasPermission) t("已授权", "Authorized") else t("未授权（点按请求）", "No permission (tap to request)")
                GoRow(dac.productName, "$idText · $permText") {
                    if (!dac.hasPermission) {
                        val mgr = ui.context.getSystemService(UsbManager::class.java)
                        val dev = mgr?.deviceList?.get(dac.deviceName)
                        if (mgr != null && dev != null) {
                            val flags = if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0
                            val pi = PendingIntent.getBroadcast(ui.context, 0, Intent("com.oldplayer.app.USB_PERMISSION"), flags)
                            mgr.requestPermission(dev, pi)
                            status = t("已弹出 USB 授权请求。", "USB permission prompt requested.")
                        }
                    } else {
                        val alt = dac.capabilities.settings.firstOrNull()
                        status = if (alt == null) t("已授权，但未解析到 AudioStreaming 接口。", "Authorized, but no AudioStreaming alt setting found.")
                        else t("UAC${alt.uacVersion} · ${alt.channels}ch / ${alt.bitDepth}bit · ${alt.sampleRates.joinToString("/")} Hz",
                            "UAC${alt.uacVersion} · ${alt.channels}ch / ${alt.bitDepth}bit · ${alt.sampleRates.joinToString("/")} Hz")
                    }
                }
            }
        }
        if (status.isNotEmpty()) Words(status, d.note, 12.5.sp, Modifier.padding(8.dp, 6.dp), lines = 4)
    }
}
