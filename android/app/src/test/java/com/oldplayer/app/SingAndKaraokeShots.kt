package com.oldplayer.app

import android.graphics.Bitmap
import androidx.compose.ui.graphics.asAndroidBitmap
import androidx.compose.ui.test.captureToImage
import androidx.compose.ui.test.onRoot
import com.oldplayer.app.ui.Skin
import com.oldplayer.core.lyrics.LyricParser
import org.junit.Test
import org.robolectric.annotation.Config
import java.io.File

abstract class SingShots : SkinShots() {
    protected val lrc = LyricParser.parse(
        "[00:05.00]<00:05.00>夜<00:05.26>色<00:05.52>慢<00:05.78>慢<00:06.04>落<00:06.30>在<00:06.56>窗<00:06.82>台<00:07.72>\nNight comes slowly to the window\n" +
            "[00:08.20]<00:08.20>We <00:08.48>keep <00:08.76>a <00:09.04>little <00:09.32>light <00:09.60>inside<00:11.40>\n我们心里留着一点光\n" +
            "[00:12.60]v2:<00:12.60>你<00:12.83>的<00:13.06>声<00:13.29>音<00:13.52>像<00:13.75>远<00:13.98>处<00:14.21>的<00:14.44>海<00:15.84>\nYour voice is like the distant sea\n" +
            "[00:16.30]<00:16.30>And <00:16.60>every <00:16.90>wave <00:17.20>is <00:17.50>calling <00:17.80>me <00:18.10>home<00:20.10>\n[bg:<00:18.10>(calling <00:18.70>home)<00:19.90>]\n每一道浪都在唤我回家\n" +
            "[00:26.00]<00:26.00>风<00:26.30>停<00:26.60>了 <00:26.90>歌<00:27.20>还<00:27.50>在<00:27.80>唱<00:29.30>\n[00:30.20]a line without word times",
    )

    /** The song stands still at [ms], which the lyric offset can bring about. */
    protected fun at(ms: Int, song: com.oldplayer.core.lyrics.LyricDocument = lrc) = rule.runOnUiThread {
        fun put(name: String, type: Class<*>, value: Any) = ui.javaClass.getDeclaredMethod(name, type).apply { isAccessible = true }.invoke(ui, value)
        put("setLyrics", com.oldplayer.core.lyrics.LyricDocument::class.java, song)
        put("setLyricOffsetMs", Int::class.java, ms - (ui.exactPosition() * 1000).toInt())
    }

    protected fun shoot(name: String) {
        settle()
        val folder = File(System.getProperty("shots")!!).apply { mkdirs() }
        File(folder, "$name.png").outputStream().use { rule.onRoot().captureToImage().asAndroidBitmap().compress(Bitmap.CompressFormat.PNG, 100, it) }
    }
}

@Config(qualifiers = "zh-rCN-w411dp-h891dp-xhdpi")
class SingAndKaraokeShots : SingShots() {
    @Test
    fun readings() {
        val song = com.oldplayer.core.lyrics.Readings.add(LyricParser.parse(
            "[00:05.00]<00:05.00>夜空<00:05.60>に<00:05.80>浮かぶ<00:06.40>星<00:06.80>を<00:07.00>数えて<00:07.72>\n数着夜空里的星星\n[00:08.20]We keep a little light inside\n我们心里留着一点光\n" +
                "[00:12.60]v2:<00:12.60>君<00:12.90>の<00:13.10>声<00:13.50>が<00:13.70>聞こえる<00:15.84>\n听见你的声音\n[00:16.30]<00:16.30>사랑해요 <00:17.30>너를 <00:18.10>좋아해<00:20.10>\n我爱你 喜欢你\n[00:26.00]风停了 歌还在唱"), true)
        shot("lyrics-readings", Skin.Iphone) { press("正在播放"); settle(); tap("歌词"); at(7300, song) }
        rule.runOnUiThread { ui.setLines(reading = true, translation = false) }
        shot("lyrics-readings-only", Skin.Wmp11) { tap("歌词"); at(14200, song) }
        rule.runOnUiThread { ui.setLines(reading = false, translation = true) }
        shot("lyrics-translation-only", Skin.Wmp12) { tap("歌词"); at(14200, song) }
        rule.runOnUiThread { ui.setLines(reading = true, translation = true) }
        shot("lyrics-lines-menu", Skin.Iphone) { press("正在播放"); settle(); tap("歌词"); at(7300, song); rule.runOnUiThread { ui.linesMenu() } }
    }

    @Test
    fun lyrics() {
        at(9900)
        shot("lyrics-iphone", Skin.Iphone) { press("正在播放"); settle(); tap("歌词"); at(9900) }
        rule.runOnUiThread { ui.setSing(true, 0.4f) }
        shot("lyrics-iphone-sing", Skin.Iphone) { press("正在播放"); settle(); tap("歌词"); at(13500) }
        shot("lyrics-w12", Skin.Wmp12) { tap("歌词"); at(18900) }
        shot("lyrics-w10", Skin.Wmp10) { tap("歌词"); at(23000) }
        rule.runOnUiThread { ui.setSing(false) }
    }

    @Test
    fun selfieSing() {
        at(9900)
        rule.runOnUiThread { ui.setSing(true, 0.3f); ui.openSelfieSing() }
        shoot("selfie-sing-zh")
        rule.runOnUiThread { ui.speak("en"); ui.setSing(false) }
        at(18900)
        shoot("selfie-sing-en")
        rule.runOnUiThread { ui.speak("zh"); ui.windows.clear() }
    }
}

@Config(qualifiers = "zh-w1280dp-h800dp-land-xhdpi")
class SingAndKaraokeTabletShots : SingShots() {
    @Test
    fun all() {
        shot("lyrics-tablet", Skin.Wmp11) { tap("歌词"); at(9900) }
        rule.runOnUiThread { ui.setSing(true, 0.4f); ui.speak("en") }
        shot("lyrics-tablet-en", Skin.Wmp9) { tap("Lyrics"); at(18900) }
        at(13500)
        rule.runOnUiThread { ui.openSelfieSing() }
        shoot("selfie-sing-tablet")
        rule.runOnUiThread { ui.windows.clear(); ui.enterCarMode() }
        at(9900)
        shoot("lyrics-car")
        rule.runOnUiThread { ui.exitCarMode(); ui.speak("zh"); ui.setSing(false) }
    }
}
