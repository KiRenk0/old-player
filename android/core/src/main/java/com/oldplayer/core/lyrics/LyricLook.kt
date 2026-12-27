package com.oldplayer.core.lyrics

/** How lyrics are shown. As it stands here they look as they always did. */
data class LyricLook(
    /** Times the size a skin gives them. */
    val scale: Float = 1f,
    /** A family the system knows; empty for the usual one. */
    val font: String = "",
    val centered: Boolean = false,
    /** Times the usual distance between lines. */
    val spacing: Float = 1f,
    val blur: Boolean = true, val glow: Boolean = true,
    val translation: Boolean = true, val roman: Boolean = true,
)

/** What stands under a line where there is room for one more: its translation, how it is spoken, or nothing. */
fun LyricLook.under(line: LyricLine): String? = line.translation?.takeIf { translation && it.isNotEmpty() }?.lineSequence()?.first() ?: (line.reading?.text ?: line.roman)?.takeIf { roman }
