package com.oldplayer.core

/** Every text the user sees is written as t("中文", "English") at the place where it is used. */
object Lang {
    @Volatile var english = false
    /** "zh", "en", or empty for the phone's own language. */
    fun choose(code: String) { english = if (code.isEmpty()) java.util.Locale.getDefault().language != "zh" else code == "en" }
}
fun t(zh: String, en: String) = if (Lang.english) en else zh
