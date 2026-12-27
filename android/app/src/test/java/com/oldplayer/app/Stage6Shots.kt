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

/** Screenshots of Stage 6 Connect pages: Radio & Podcasts, UPnP, LAN Remote, ListenBrainz. */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class Stage6Shots {
    @get:Rule val rule = createAndroidComposeRule<ComponentActivity>()

    private fun save(name: String) {
        val dir = File("F:/oldplayer-tools/shots/stage6/android").apply { mkdirs() }
        rule.waitForIdle()
        val bmp = rule.onRoot().captureToImage().asAndroidBitmap()
        File(dir, "$name.png").outputStream().use { bmp.compress(Bitmap.CompressFormat.PNG, 95, it) }
    }

    @Test
    @Config(sdk = [35], qualifiers = "w412dp-h915dp-xhdpi")
    fun phoneStage6Pages() {
        val ui = Ui.of(rule.activity)
        rule.setContent { CompositionLocalProvider(LocalUi provides ui) { Skins() } }
        rule.runOnUiThread {
            ui.speak("zh")
            ui.wear(Skin.Wmp11)
            ui.windows.clear()
            ui.windows.add(Window.RadioPodcast)
        }
        save("radio-zh")

        rule.runOnUiThread {
            ui.windows.clear()
            ui.windows.add(Window.UpnpBrowse)
        }
        save("upnp-zh")

        rule.runOnUiThread {
            ui.windows.clear()
            ui.windows.add(Window.LanRemote)
        }
        save("lan-zh")

        rule.runOnUiThread {
            ui.windows.clear()
            ui.windows.add(Window.ListenBrainz)
        }
        save("listenbrainz-zh")

        rule.runOnUiThread { ui.speak("en") }
        save("listenbrainz-en")
    }
}
