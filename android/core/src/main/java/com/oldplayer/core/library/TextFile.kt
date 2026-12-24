package com.oldplayer.core.library

import java.nio.ByteBuffer
import java.nio.charset.CharacterCodingException
import java.nio.charset.Charset
import java.nio.charset.CodingErrorAction

/** Reads lyric and CUE files, which are often GBK or Shift-JIS with no marker saying so. */
object TextFile {
    fun decode(b: ByteArray): String {
        fun at(i: Int) = if (i < b.size) b[i].toInt() and 0xFF else -1
        if (at(0) == 0xEF && at(1) == 0xBB && at(2) == 0xBF) return String(b, 3, b.size - 3, Charsets.UTF_8)
        if (at(0) == 0xFF && at(1) == 0xFE) return String(b, 2, b.size - 2, Charsets.UTF_16LE)
        if (at(0) == 0xFE && at(1) == 0xFF) return String(b, 2, b.size - 2, Charsets.UTF_16BE)
        attempt(b, "UTF-8")?.let { return it }
        // Kana almost never shows up when GBK text is misread as Shift-JIS without errors also appearing, so accept
        // Shift-JIS only when it decodes cleanly and actually contains kana.
        val jis = attempt(b, "windows-31j") ?: attempt(b, "Shift_JIS")
        if (jis != null && jis.count { it in '\u3041'..'\u30FE' } * 10 > jis.count { it.code > 0x7F }) return jis
        return attempt(b, "GB18030") ?: jis ?: attempt(b, "Big5") ?: String(b, Charsets.ISO_8859_1)
    }

    private fun attempt(b: ByteArray, name: String): String? = try {
        Charset.forName(name).newDecoder().onMalformedInput(CodingErrorAction.REPORT).onUnmappableCharacter(CodingErrorAction.REPORT)
            .decode(ByteBuffer.wrap(b)).toString()
    } catch (_: CharacterCodingException) { null } catch (_: IllegalArgumentException) { null }
}
