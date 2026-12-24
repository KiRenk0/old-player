package com.oldplayer.core

/** Every text the user sees is written as t("中文", "English") at the place where it is used. */
object Lang { @Volatile var english = false }
fun t(zh: String, en: String) = if (Lang.english) en else zh
