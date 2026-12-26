package com.oldplayer.app

import android.graphics.Bitmap
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asAndroidBitmap
import androidx.compose.ui.test.captureToImage
import androidx.compose.ui.test.onRoot
import androidx.compose.ui.unit.sp
import com.oldplayer.app.ui.LyricsView
import com.oldplayer.app.ui.Skin
import com.oldplayer.core.lyrics.LyricParser
import com.oldplayer.core.lyrics.LyricStyle
import org.junit.Test
import org.robolectric.annotation.Config
import java.io.File

@Config(qualifiers = "zh-rCN-w411dp-h891dp-xhdpi")
class SingAndKaraokeShots : SkinShots() {
    @Test
    fun karaokeAndSelfieSing() {
        val lrc = LyricParser.parse(
            "[00:00.00]晴天里的风轻轻吹过\n[00:04.00]我们跟着旋律大声唱歌\n[00:08.00]Hello karaoke world tonight\n[00:13.00]每一刻都在闪闪发光",
        )
        // 1. Apple Music Sing style lyrics screenshot
        rule.runOnUiThread {
            ui.setLyricStyle(LyricStyle.AppleMusic.id)
            ui.setSing(true, 0.15f)
            runCatching {
                val m = ui.javaClass.getDeclaredMethod("setLyrics", com.oldplayer.core.lyrics.LyricDocument::class.java)
                m.isAccessible = true
                m.invoke(ui, lrc)
            }
            ui.openSelfieSing()
        }
        settle()
        val folder = File(System.getProperty("shots")!!).apply { mkdirs() }
        val img1 = rule.onRoot().captureToImage().asAndroidBitmap()
        File(folder, "selfie-sing-apple-zh.png").outputStream().use { img1.compress(Bitmap.CompressFormat.PNG, 100, it) }

        // 2. Retro KTV style screenshot
        rule.runOnUiThread {
            ui.setLyricStyle(LyricStyle.RetroKaraoke.id)
            ui.setSelfieFilter("retro")
        }
        settle()
        val img2 = rule.onRoot().captureToImage().asAndroidBitmap()
        File(folder, "selfie-sing-retro-zh.png").outputStream().use { img2.compress(Bitmap.CompressFormat.PNG, 100, it) }

        // 3. English UI Neon stage screenshot
        rule.runOnUiThread {
            ui.speak("en")
            ui.setLyricStyle(LyricStyle.AppleMusic.id)
            ui.setSelfieFilter("stage")
        }
        settle()
        val img3 = rule.onRoot().captureToImage().asAndroidBitmap()
        File(folder, "selfie-sing-neon-en.png").outputStream().use { img3.compress(Bitmap.CompressFormat.PNG, 100, it) }
    }
}
