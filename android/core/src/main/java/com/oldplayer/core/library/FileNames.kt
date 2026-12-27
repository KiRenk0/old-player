package com.oldplayer.core.library

/** Turns a pattern into a path that every system accepts. The same as FileNames.cs; shared/testdata/tools.json checks both. */
object FileNames {
    private const val LONGEST_NAME = 200 // bytes in UTF-8; file systems stop at 255
    private val reserved = setOf("CON", "PRN", "AUX", "NUL") + (1..9).flatMap { listOf("COM$it", "LPT$it") }

    /** Folders and name without an ending, separated by "/". Empty when nothing usable is left of the pattern. */
    fun build(t: Track, pattern: TitleFormat, extra: Map<String, String> = emptyMap()) =
        pattern.apply(t, FormatScene(extra = extra, names = true)).split('/', '\\').map(::clean).filter { it.isNotEmpty() }.joinToString("/")

    /** One name out of any text. "." and ".." come out empty, so a pattern cannot climb out of its folder. */
    fun clean(name: String): String {
        val text = StringBuilder()
        var bytes = 0
        for (c in name.trim(' ').codePoints().toArray()) {
            val use = if (c < 32 || c == 127 || c < 128 && c.toChar() in "<>:\"/\\|?*") '_'.code else c
            bytes += if (use < 0x80) 1 else if (use < 0x800) 2 else if (use < 0x10000) 3 else 4
            if (bytes > LONGEST_NAME) break
            text.appendCodePoint(use)
        }
        val clean = text.trimEnd(' ', '.').toString()
        return if (clean.substringBefore('.').uppercase() in reserved) "_$clean" else clean
    }

    /** Adds a number when the name is taken. */
    fun free(path: String, taken: (String) -> Boolean): String {
        if (!taken(path)) return path
        val dot = path.lastIndexOf('.').let { if (it > path.lastIndexOfAny(charArrayOf('/', '\\')) + 1) it else path.length }
        return generateSequence(2) { it + 1 }.map { "${path.substring(0, dot)} ($it)${path.substring(dot)}" }.first { !taken(it) }
    }
}
