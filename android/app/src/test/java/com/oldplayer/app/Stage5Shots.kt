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
import com.oldplayer.core.LookPrefs
import com.oldplayer.core.MeterMode
import com.oldplayer.core.WmpLayout
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.File

/** Screenshots of Stage 5 UI features: appearance, meters, waveform seek bar, WMP layout, song menu, headset buttons, dark/immersive modes. */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class Stage5Shots {
    @get:Rule val rule = createAndroidComposeRule<ComponentActivity>()

    private fun save(name: String) {
        val dir = File("F:/oldplayer-tools/shots/stage5/android").apply { mkdirs() }
        rule.waitForIdle()
        val bmp = rule.onRoot().captureToImage().asAndroidBitmap()
        File(dir, "$name.png").outputStream().use { bmp.compress(Bitmap.CompressFormat.PNG, 95, it) }
    }

    @Test
    @Config(sdk = [35], qualifiers = "w412dp-h915dp-xhdpi")
    fun phoneStage5Pages() {
        val ui = Ui.of(rule.activity)
        rule.setContent { CompositionLocalProvider(LocalUi provides ui) { Skins() } }
        rule.runOnUiThread {
            ui.speak("zh")
            ui.wear(Skin.Wmp11)
            ui.windows.clear()
            ui.windows.add(Window.Appearance)
        }
        save("appearance-zh")

        rule.runOnUiThread { ui.speak("en") }
        save("appearance-en")

        rule.runOnUiThread {
            ui.speak("zh")
            ui.windows.clear()
            ui.windows.add(Window.WmpLayoutEdit)
        }
        save("wmp-layout-zh")

        rule.runOnUiThread {
            ui.windows.clear()
            ui.windows.add(Window.SongMenuEdit)
        }
        save("song-menu-zh")

        rule.runOnUiThread {
            ui.windows.clear()
            ui.windows.add(Window.HeadsetButtons)
        }
        save("headset-buttons-zh")

        rule.runOnUiThread {
            ui.windows.clear()
            ui.stage5.chooseMeterMode(MeterMode.All)
            ui.stage5.chooseWaveformSeek(true)
            ui.stage5.updateLook(ui.stage5.look.copy(darkMode = true))
        }
        save("wmp11-meters-waveform-dark")

        rule.runOnUiThread {
            ui.stage5.chooseMeterMode(MeterMode.Off)
            ui.stage5.chooseWaveformSeek(false)
            ui.stage5.updateLook(LookPrefs())
            ui.stage5.updateWmpLayout(WmpLayout.DEFAULT)
            ui.wear(Skin.Wmp11)
        }
        save("wmp11-default-regression")
    }

    @Test
    @Config(sdk = [35], qualifiers = "w1024dp-h700dp-mdpi")
    fun tabletStage5WmpMeters() {
        val ui = Ui.of(rule.activity)
        rule.setContent { CompositionLocalProvider(LocalUi provides ui) { Skins() } }
        rule.runOnUiThread {
            ui.speak("zh")
            ui.wear(Skin.Wmp9)
            ui.stage5.chooseMeterMode(MeterMode.All)
            ui.stage5.chooseWaveformSeek(true)
            ui.windows.clear()
        }
        save("tablet-wmp9-meters-waveform")

        rule.runOnUiThread {
            ui.stage5.chooseMeterMode(MeterMode.Off)
            ui.stage5.chooseWaveformSeek(false)
            ui.stage5.updateLook(LookPrefs())
            ui.stage5.updateWmpLayout(WmpLayout.DEFAULT)
        }
        save("tablet-wmp9-default-regression")
    }
}
