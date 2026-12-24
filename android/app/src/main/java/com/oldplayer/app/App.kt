package com.oldplayer.app

import android.Manifest
import android.app.Application
import android.content.ComponentName
import android.content.Intent
import android.os.Build
import android.os.Bundle
import androidx.activity.*
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.toArgb
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import androidx.media3.session.MediaController
import androidx.media3.session.SessionToken
import com.google.common.util.concurrent.ListenableFuture
import com.oldplayer.app.skins.*
import com.oldplayer.app.ui.*
import com.oldplayer.core.Music
import com.oldplayer.core.PlaybackService
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

class App : Application() { override fun onCreate() { super.onCreate(); Music.of(this) } }

class MainActivity : ComponentActivity() {
    private lateinit var ui: Ui
    private var controller: ListenableFuture<MediaController>? = null
    private val permission = if (Build.VERSION.SDK_INT >= 33) Manifest.permission.READ_MEDIA_AUDIO else Manifest.permission.READ_EXTERNAL_STORAGE

    private val ask = registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        val before = ui.mayRead
        ui.mayRead = ui.music.mayReadIndex
        if (ui.mayRead && !before) ui.music.rescan(true)
    }
    private val pick = registerForActivityResult(ActivityResultContracts.OpenDocumentTree()) { folder ->
        if (folder == null) return@registerForActivityResult
        contentResolver.takePersistableUriPermission(folder, Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION)
        ui.settings.folders = (ui.settings.folders + folder.toString()).distinct()
        ui.music.rescan(true)
    }

    override fun onCreate(saved: Bundle?) {
        super.onCreate(saved)
        ui = Ui.of(this)
        lifecycleScope.launch { ui.wishes.collect { if (it == Wish.PickFolder) pick.launch(null) else askToRead() } }
        lifecycleScope.launch { repeatOnLifecycle(Lifecycle.State.STARTED) { while (true) { if (ui.playing) ui.refreshPosition(); delay(200) } } }
        setContent {
            CompositionLocalProvider(LocalUi provides ui) {
                val dark = ui.skin != Skin.Wmp12 && ui.skin != Skin.Ipod // pale skins need dark clock and battery
                LaunchedEffect(dark) {
                    val clear = androidx.compose.ui.graphics.Color.Transparent.toArgb()
                    val style = if (dark) SystemBarStyle.dark(clear) else SystemBarStyle.light(clear, clear)
                    enableEdgeToEdge(style, if (ui.skin == Skin.Iphone) SystemBarStyle.dark(clear) else style)
                }
                Skins()
            }
        }
        if (saved == null) {
            if (ui.mayRead) ui.music.rescan(false)
            askToRead()
        }
    }

    private fun askToRead() = ask.launch(listOfNotNull(permission, if (Build.VERSION.SDK_INT >= 33) Manifest.permission.POST_NOTIFICATIONS else null).toTypedArray())

    // Being connected keeps the playback service alive and known to the system.
    override fun onStart() { super.onStart(); controller = MediaController.Builder(this, SessionToken(this, ComponentName(this, PlaybackService::class.java))).buildAsync() }
    override fun onStop() { controller?.let { MediaController.releaseFuture(it) }; super.onStop() }
}

@Composable
fun Skins() {
    val ui = LocalUi.current
    Box(Modifier.fillMaxSize()) {
        when (ui.skin) { Skin.Iphone -> IphoneSkin(); Skin.Ipod -> IpodSkin(); else -> WmpSkin(ui.skin) }
        MenuSheet()
    }
}
