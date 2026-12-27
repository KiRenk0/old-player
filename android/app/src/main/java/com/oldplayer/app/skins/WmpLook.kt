package com.oldplayer.app.skins

import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import com.oldplayer.app.ui.*

private fun flat(v: Long): Brush = SolidColor(color(v))

/** Colours of the three desktop generations; the same values as windows/OldPlayer.App/Themes/Wmp1x.xaml. */
class WmpLook(
    val frame: Brush, val tabs: Brush, val tabOn: Brush, val tabOnText: Color, val tabLine: Color, val bar: Brush, val pill: Brush, val pillEdge: Color, val pillShine: Color,
    val text: Color, val dim: Color, val back: Color, val alt: Color, val paneText: Color, val paneDim: Color, val line: Color, val header: Brush, val nav: Brush,
    val rowOn: Brush, val rowEdge: Color, val accent: Color, val track: Brush, val trackEdge: Color, val fill: Brush, val thumb: Brush,
    val field: Color, val fieldText: Color, val fieldEdge: Color, val rim: Brush, val bezel: Brush, val body: Brush, val glow: List<Color>, val now: Color, val darkBars: Boolean,
) {
    fun withTheme(t: com.oldplayer.core.plugins.SkinTheme): WmpLook {
        fun hex(s: String) = Color(android.graphics.Color.parseColor(s))
        val acc = hex(t.accent)
        return WmpLook(
            frame = SolidColor(hex(t.frame)), tabs = tabs, tabOn = SolidColor(acc.copy(alpha = 0.25f)), tabOnText = acc, tabLine = acc,
            bar = SolidColor(hex(t.barBack)), pill = pill, pillEdge = pillEdge, pillShine = pillShine,
            text = hex(t.paneText), dim = hex(t.paneDim), back = hex(t.paneBack), alt = alt, paneText = hex(t.paneText), paneDim = hex(t.paneDim), line = line,
            header = header, nav = nav, rowOn = SolidColor(acc.copy(alpha = 0.22f)), rowEdge = acc, accent = acc,
            track = track, trackEdge = trackEdge, fill = SolidColor(acc), thumb = thumb,
            field = field, fieldText = fieldText, fieldEdge = acc, rim = rim, bezel = bezel, body = SolidColor(acc), glow = glow, now = acc, darkBars = darkBars,
        )
    }

    fun withAppearance(look: com.oldplayer.core.LookPrefs, pal: com.oldplayer.core.visuals.AccentPalette?): WmpLook {
        if (!look.darkMode && !(look.coverColor && pal != null)) return this
        val acc = if (look.coverColor && pal != null) Color(pal.accent.toArgb()) else accent
        val dark = look.darkMode
        return WmpLook(
            frame = if (dark) SolidColor(color(0x14171C)) else frame,
            tabs = if (dark) SolidColor(color(0x1B1F26)) else tabs,
            tabOn = if (look.coverColor && pal != null) SolidColor(acc.copy(alpha = 0.28f)) else tabOn,
            tabOnText = if (dark) Color.White else tabOnText,
            tabLine = if (look.coverColor && pal != null) acc else tabLine,
            bar = if (dark) SolidColor(color(0x12151A)) else bar,
            pill = pill, pillEdge = pillEdge, pillShine = pillShine,
            text = if (dark) color(0xECF1F7) else text,
            dim = if (dark) color(0x98A4B3) else dim,
            back = if (dark) color(0x1A1E25) else back,
            alt = if (dark) color(0x20252E) else alt,
            paneText = if (dark) color(0xECF1F7) else paneText,
            paneDim = if (dark) color(0x98A4B3) else paneDim,
            line = if (dark) color(0x303845) else line,
            header = if (dark) SolidColor(color(0x1E232B)) else header,
            nav = if (dark) SolidColor(color(0x171B22)) else nav,
            rowOn = if (look.coverColor && pal != null) SolidColor(acc.copy(alpha = 0.22f)) else rowOn,
            rowEdge = if (look.coverColor && pal != null) acc else rowEdge,
            accent = acc,
            track = track, trackEdge = trackEdge,
            fill = if (look.coverColor && pal != null) SolidColor(acc) else fill,
            thumb = thumb,
            field = if (dark) color(0x14171C) else field,
            fieldText = if (dark) Color.White else fieldText,
            fieldEdge = if (look.coverColor && pal != null) acc else fieldEdge,
            rim = rim, bezel = bezel, body = if (look.coverColor && pal != null) SolidColor(acc) else body,
            glow = glow, now = acc, darkBars = dark || darkBars,
        )
    }

    companion object {
        val Nine = WmpLook(
            frame = glass(0.0 to 0xE6ECF5, 0.06 to 0xC9D3E2, 0.5 to 0xAEBACD, 1.0 to 0x8C9AB1),
            tabs = glass(0.0 to 0xF2F6FC, 0.48 to 0xD4DCE9, 0.52 to 0xC2CCE0, 1.0 to 0xADB9CD),
            tabOn = glass(0.0 to 0xFFFFFF, 0.48 to 0xD2E2F8, 1.0 to 0xA7C2E8), tabOnText = color(0x13264A), tabLine = color(0x465877),
            bar = glass(0.0 to 0xEEF3FA, 0.07 to 0xD2DBE9, 0.48 to 0xB6C3D8, 0.52 to 0x9EADC4, 1.0 to 0x7D8FA9),
            pill = glass(0.0 to 0xF7FAFE, 0.46 to 0xD5DFEE, 0.52 to 0xBECBE0, 1.0 to 0xDAE4F2), pillEdge = color(0x4D5F7D), pillShine = 69.light,
            text = color(0x1A2B48), dim = color(0x4D6080), back = Color.White, alt = color(0xF3F6FB), paneText = color(0x162238), paneDim = color(0x5B6D88), line = color(0xC3CFE0),
            header = glass(0.0 to 0xF9FBFD, 0.5 to 0xE2E9F3, 1.0 to 0xCBD5E4), nav = glass(0xECF1F8, 0xCFD9E8),
            rowOn = glass(0xCFE3FA, 0xA9CCF4), rowEdge = color(0x5E92D6), accent = color(0x2A5EB8),
            track = flat(0x1B263B), trackEdge = color(0x485975), fill = glass(0.0 to 0xD8FF9E, 0.48 to 0x6AD942, 1.0 to 0x2E9622), thumb = glass(0xFFFFFF, 0xA5B7D1),
            field = Color.White, fieldText = color(0x162238), fieldEdge = color(0x6B7E9D), rim = glass(0xFFFFFF, 0x475978), bezel = glass(0x405170, 0xDCE6F4),
            body = glass(0.0 to 0x98C0FA, 0.45 to 0x3C76DB, 0.5 to 0x1C4EB0, 1.0 to 0x2C68CF), glow = listOf(color(0xC8F6FF), color(0xB058B8FF), Color(0x002860C0)), now = color(0x9EFF7A), darkBars = false)
        val Ten = WmpLook(
            frame = glass(0.0 to 0x8FAEDC, 0.04 to 0x5C83C4, 0.5 to 0x3E64AC, 1.0 to 0x2C4C8E), tabs = glass(0x6E94D4, 0x33569C),
            tabOn = glass(0.0 to 0xF9FBFF, 0.5 to 0xC9DAF5, 1.0 to 0xA9C3EC), tabOnText = color(0x14305F), tabLine = color(0x1B3266),
            bar = glass(0.0 to 0xC6D8F4, 0.08 to 0x88A9DD, 0.5 to 0x5B82C6, 0.52 to 0x4A70B8, 1.0 to 0x2F5198),
            pill = glass(0.0 to 0xEDF3FD, 0.5 to 0xAFC6EA, 0.52 to 0x8FADDD, 1.0 to 0xC4D6F2), pillEdge = color(0x28467F), pillShine = 56.light,
            text = Color.White, dim = color(0xCFDDF5), back = color(0x1E2F55), alt = color(0x22355F), paneText = color(0xE6EEFC), paneDim = color(0x93AAD6), line = color(0x3A5389),
            header = glass(0x4A6AA8, 0x304D85), nav = glass(0x2B4273, 0x1A2A4D), rowOn = glass(0x6C95DB, 0x3F69B6), rowEdge = color(0x94B5EC), accent = color(0xA9CBFF),
            track = flat(0x1C3263), trackEdge = color(0x16284F), fill = glass(0.0 to 0xE2FFB0, 0.5 to 0x8FDB2F, 1.0 to 0x4C9A12), thumb = glass(0xFFFFFF, 0x9DB8E4),
            field = color(0x16264A), fieldText = color(0xEAF1FD), fieldEdge = color(0x7D9CD2), rim = glass(0xF2F7FF, 0x1E3A74), bezel = glass(0x27457F, 0xC9DAF6),
            body = glass(0.0 to 0x8DB7F5, 0.45 to 0x3A74D8, 0.5 to 0x1C4FB4, 1.0 to 0x2A66CC), glow = listOf(color(0xC8F0FF), color(0xB05AB4FF), Color(0x00306ACC)), now = color(0xFFE08A), darkBars = true)
        val Eleven = WmpLook(
            frame = flat(0x0B0C0E), tabs = glass(0.0 to 0x2E3238, 0.5 to 0x15171A, 0.51 to 0x08090A, 1.0 to 0x121417),
            tabOn = glass(0.0 to 0x5E9FB8, 0.5 to 0x1C6078, 0.51 to 0x083A4C, 1.0 to 0x1F8AA6), tabOnText = Color.White, tabLine = color(0x2E9DBE),
            bar = glass(0.0 to 0x5A616A, 0.06 to 0x2C3036, 0.48 to 0x191B1F, 0.5 to 0x060607, 1.0 to 0x101215),
            pill = glass(0.0 to 0x6B727B, 0.5 to 0x30343A, 0.51 to 0x15171A, 1.0 to 0x2A2E34), pillEdge = Color.Black, pillShine = 25.light,
            text = color(0xE9EEF2), dim = color(0x98A2AB), back = Color.White, alt = color(0xF5F8FA), paneText = color(0x1C2126), paneDim = color(0x6C757D), line = color(0xD6DBE0),
            header = glass(0xFFFFFF, 0xEDF1F4), nav = glass(0xF3F6F8, 0xDDE4E9), rowOn = glass(0xD3EEF8, 0xA9DCEE), rowEdge = color(0x6FB9D3), accent = color(0x1583A8),
            track = flat(0x1A1D21), trackEdge = color(0x50585F), fill = glass(0.0 to 0xA5F0FF, 0.5 to 0x35B7DB, 1.0 to 0x1580A8), thumb = glass(0xFFFFFF, 0xA9BECA),
            field = color(0xF4F7F9), fieldText = color(0x1C2126), fieldEdge = color(0x5A636B), rim = glass(0x9AA3AC, 0x22262B), bezel = glass(0x0A0B0D, 0x5C6670),
            body = glass(0.0 to 0x5B93D0, 0.45 to 0x1C4E96, 0.5 to 0x0A2C66, 1.0 to 0x0C3C82), glow = listOf(color(0x9FF4FF), color(0xC038B4F0), Color(0x00204A90)), now = color(0x1583A8), darkBars = true)
        val Twelve = WmpLook(
            frame = flat(0xD9E8F6), tabs = glass(0.0 to 0xFBFDFF, 0.5 to 0xEAF2FA, 0.51 to 0xDDE9F5, 1.0 to 0xE6F0F9), tabOn = glass(0.0 to 0xFFFFFF, 0.5 to 0xDCEBFA, 1.0 to 0xC4DEF6),
            tabOnText = color(0x1E4E80), tabLine = color(0xA9C3DC), bar = glass(0.0 to 0xFFFFFF, 0.03 to 0xEAF3FB, 0.48 to 0xD4E4F4, 0.5 to 0xBDD5EC, 1.0 to 0xD2E4F4),
            pill = glass(0.0 to 0xFFFFFF, 0.5 to 0xE4EEF8, 0.51 to 0xCFE0F0, 1.0 to 0xE8F2FB), pillEdge = color(0x8EAAC6), pillShine = 75.light,
            text = color(0x26435F), dim = color(0x5F7C98), back = Color.White, alt = color(0xF8FBFE), paneText = color(0x1E2B38), paneDim = color(0x6D7F91), line = color(0xDBE5EF),
            header = glass(0xFFFFFF, 0xF1F6FB), nav = flat(0xF2F7FC), rowOn = glass(0xE3F0FD, 0xC7E0FA), rowEdge = color(0x8DBDEB), accent = color(0x2A6EBB),
            track = flat(0xF2F7FB), trackEdge = color(0x8FA9C2), fill = glass(0.0 to 0xBFE4FF, 0.5 to 0x4FA6EA, 1.0 to 0x2B7FCB), thumb = glass(0xFFFFFF, 0xC2D6E8),
            field = Color.White, fieldText = color(0x1E2B38), fieldEdge = color(0xA5BCD2), rim = glass(0xFFFFFF, 0x5F84A8), bezel = glass(0x7FA3C6, 0xF4FAFF),
            body = glass(0.0 to 0xA8D4F8, 0.45 to 0x4796DE, 0.5 to 0x1E6DBE, 1.0 to 0x2E86D8), glow = listOf(color(0xC4F6FF), color(0xB062C8FF), Color(0x003080D0)), now = color(0x1F62AE), darkBars = false)
        val Winamp = WmpLook(
            frame = flat(0x1F2227), tabs = glass(0x2B2F36, 0x191B20), tabOn = glass(0x1C3A26, 0x0F2216), tabOnText = color(0x39FF6A), tabLine = color(0x2E6B42),
            bar = glass(0.0 to 0x343840, 0.5 to 0x22252A, 1.0 to 0x14161A), pill = glass(0x3E434D, 0x1E2127), pillEdge = color(0x0D0E10), pillShine = 20.light,
            text = color(0xD6E6DA), dim = color(0x6FA67F), back = color(0x121417), alt = color(0x191C21), paneText = color(0xD5F2DA), paneDim = color(0x7BA085), line = color(0x2D333B),
            header = glass(0x1D2126, 0x14171B), nav = glass(0x181B20, 0x101215), rowOn = glass(0x21422C, 0x162E1F), rowEdge = color(0x39FF6A), accent = color(0x39FF6A),
            track = flat(0x090B0D), trackEdge = color(0x3F4752), fill = glass(0.0 to 0x88FFA6, 0.5 to 0x39D968, 1.0 to 0x1B8A3C), thumb = glass(0xD8DDE3, 0x7F8894),
            field = color(0x090C0A), fieldText = color(0x48FF78), fieldEdge = color(0x2E6B42), rim = glass(0x6F7782, 0x1D2024), bezel = glass(0x0F1114, 0x4A525D),
            body = glass(0.0 to 0x49D972, 0.5 to 0x1E8A3D, 1.0 to 0x0F4D21), glow = listOf(color(0x90FFB0), color(0xB039FF6A), Color(0x0010381C)), now = color(0x39FF6A), darkBars = true)
        val Zune = WmpLook(
            frame = flat(0x0E0E10), tabs = glass(0x141418, 0x0E0E10), tabOn = glass(0x3B1829, 0x220F18), tabOnText = Color.White, tabLine = color(0xE52E71),
            bar = glass(0x1A1A1F, 0x0D0D10), pill = glass(0x26262C, 0x141418), pillEdge = color(0x33333B), pillShine = 12.light,
            text = color(0xF4F4F6), dim = color(0x9A9AA6), back = color(0x111114), alt = color(0x18181C), paneText = color(0xF2F2F5), paneDim = color(0x8E8E9B), line = color(0x27272E),
            header = glass(0x17171B, 0x111114), nav = glass(0x131317, 0x0E0E11), rowOn = glass(0x3D1729, 0x2B111D), rowEdge = color(0xE52E71), accent = color(0xE52E71),
            track = flat(0x232329), trackEdge = color(0x3A3A44), fill = glass(0.0 to 0xFF6FA0, 0.5 to 0xE52E71, 1.0 to 0xA3194D), thumb = glass(0xFFFFFF, 0xD2C2C9),
            field = color(0x18181D), fieldText = color(0xF4F4F6), fieldEdge = color(0x3A3A44), rim = glass(0x5C5C68, 0x1B1B20), bezel = glass(0x0E0E10, 0x3C3C46),
            body = glass(0.0 to 0xFF5F96, 0.5 to 0xC92260, 1.0 to 0x7D113A), glow = listOf(color(0xFF9AC0), color(0xB0E52E71), Color(0x00380B1C)), now = color(0xFF5F96), darkBars = true)
    }
}
