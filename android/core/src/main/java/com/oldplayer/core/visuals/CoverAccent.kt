package com.oldplayer.core.visuals

import kotlin.math.*

data class RgbColor(val r: Int, val g: Int, val b: Int) {
    fun toHex(): String = "#%02X%02X%02X".format(r, g, b)
    fun toArgb(): Int = (0xFF shl 24) or ((r and 0xFF) shl 16) or ((g and 0xFF) shl 8) or (b and 0xFF)
}

data class AccentPalette(
    val accent: RgbColor, val onDark: RgbColor, val onLight: RgbColor,
    val surfaceDark: RgbColor, val surfaceLight: RgbColor, val isDark: Boolean,
) {
    val accentHex get() = accent.toHex()
    val onDarkHex get() = onDark.toHex()
    val onLightHex get() = onLight.toHex()
}

/** Extracts a high-contrast accent palette from cover art RGBA bytes. */
object CoverAccent {
    private val fallback = RgbColor(0x4A, 0x80, 0xB8)
    private val darkBg = RgbColor(0x18, 0x1B, 0x20)
    private val lightBg = RgbColor(0xF4, 0xF7, 0xFA)

    fun extract(rgba: ByteArray, width: Int, height: Int): AccentPalette {
        val pixels = max(0, min(width * height, rgba.size / 4))
        val stride = if (pixels <= 4096) 1 else max(1, pixels / 4096)
        val buckets = HashMap<Int, DoubleArray>()
        var lumSum = 0.0
        var visible = 0
        var i = 0
        while (i < pixels) {
            val o = i * 4
            val r = rgba[o].toInt() and 0xFF
            val g = rgba[o + 1].toInt() and 0xFF
            val b = rgba[o + 2].toInt() and 0xFF
            val a = rgba[o + 3].toInt() and 0xFF
            if (a >= 128) {
                visible++
                lumSum += relLum(r, g, b)
                val mx = max(r, max(g, b))
                val mn = min(r, min(g, b))
                val sat = if (mx == 0) 0.0 else (mx - mn).toDouble() / mx
                val v = mx / 255.0
                if (sat >= 0.12 && v in 0.12..0.98) {
                    val w = 0.5 + sat * sat * 2.5 + (1.0 - abs(v - 0.55)) * 0.5
                    val key = ((r ushr 4) shl 8) or ((g ushr 4) shl 4) or (b ushr 4)
                    val acc = buckets.getOrPut(key) { DoubleArray(4) }
                    acc[0] += w; acc[1] += r * w; acc[2] += g * w; acc[3] += b * w
                }
            }
            i += stride
        }
        val isDark = visible == 0 || lumSum / visible < 0.35
        val accent = if (buckets.isNotEmpty()) {
            val best = buckets.entries.sortedWith(compareByDescending<Map.Entry<Int, DoubleArray>> { it.value[0] }.thenBy { it.key }).first().value
            RgbColor(clampByte(best[1] / best[0]), clampByte(best[2] / best[0]), clampByte(best[3] / best[0]))
        } else fallback
        val onDark = ensureContrast(accent, darkBg, RgbColor(255, 255, 255), 4.5)
        val onLight = ensureContrast(accent, lightBg, RgbColor(0x10, 0x14, 0x18), 4.5)
        return AccentPalette(accent, onDark, onLight, blend(darkBg, accent, 0.16), blend(lightBg, accent, 0.10), isDark)
    }

    private fun ensureContrast(fg: RgbColor, bg: RgbColor, toward: RgbColor, target: Double): RgbColor {
        var c = fg
        for (step in 1..10) {
            if (contrast(c, bg) >= target) break
            c = blend(fg, toward, step / 10.0)
        }
        return c
    }

    private fun blend(a: RgbColor, b: RgbColor, t: Double) = RgbColor(
        clampByte(a.r + (b.r - a.r) * t),
        clampByte(a.g + (b.g - a.g) * t),
        clampByte(a.b + (b.b - a.b) * t),
    )

    private fun clampByte(v: Double): Int = roundToEven(v).coerceIn(0, 255)
    private fun roundToEven(v: Double): Int = Math.rint(v).toInt()
    private fun lin(v: Int): Double {
        val s = v / 255.0
        return if (s <= 0.04045) s / 12.92 else ((s + 0.055) / 1.055).pow(2.4)
    }
    private fun relLum(r: Int, g: Int, b: Int) = 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b)
    private fun contrast(a: RgbColor, b: RgbColor): Double {
        val la = relLum(a.r, a.g, a.b); val lb = relLum(b.r, b.g, b.b)
        return (max(la, lb) + 0.05) / (min(la, lb) + 0.05)
    }
}
