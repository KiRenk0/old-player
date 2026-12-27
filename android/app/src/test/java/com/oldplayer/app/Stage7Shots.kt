package com.oldplayer.app

import android.graphics.Bitmap
import androidx.activity.ComponentActivity
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.graphics.asAndroidBitmap
import androidx.compose.ui.test.captureToImage
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onRoot
import com.oldplayer.app.ui.LocalUi
import com.oldplayer.app.ui.Skin
import com.oldplayer.app.ui.Ui
import com.oldplayer.app.ui.Window
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.File

/** Screenshots of Stage 7 Direct USB Audio Driver page. */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class Stage7Shots {
    @get:Rule val rule = createAndroidComposeRule<ComponentActivity>()

    private fun save(name: String) {
        val dir = File("F:/oldplayer-tools/shots/stage7/android").apply { mkdirs() }
        rule.waitForIdle()
        val bmp = rule.onRoot().captureToImage().asAndroidBitmap()
        File(dir, "$name.png").outputStream().use { bmp.compress(Bitmap.CompressFormat.PNG, 95, it) }
    }

    @Test
    @Config(sdk = [35], qualifiers = "w412dp-h915dp-xhdpi")
    fun phoneStage7UsbDac() {
        val ui = Ui.of(rule.activity)
        rule.setContent { CompositionLocalProvider(LocalUi provides ui) { Skins() } }
        rule.runOnUiThread {
            ui.speak("zh")
            ui.wear(Skin.Wmp11)
            ui.windows.clear()
            ui.windows.add(Window.UsbDac)
        }
        save("usb-dac-zh")

        rule.runOnUiThread { ui.speak("en") }
        save("usb-dac-en")
    }
}
