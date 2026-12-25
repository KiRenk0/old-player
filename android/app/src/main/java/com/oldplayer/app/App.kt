package com.oldplayer.app

import android.Manifest
import android.app.Application
import android.content.ComponentName
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.MediaStore
import android.provider.OpenableColumns
import androidx.activity.*
import androidx.activity.compose.setContent
import androidx.activity.result.IntentSenderRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.navigationBarsPadding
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
import com.oldplayer.core.ErrorLog
import com.oldplayer.core.Music
import com.oldplayer.core.PlaybackService
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.merge
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

class App : Application() {
    override fun onCreate() {
        super.onCreate()
        val prev = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { thread, error ->
            ErrorLog.write("crash", "${thread.name}: ${error.message}", error)
            prev?.uncaughtException(thread, error)
        }
        val music = Music.of(this)
        music.scope.launch {
            merge(music.player.current, music.player.state).collectLatest {
                delay(150)
                Widget.updateAll(this@App)
            }
        }
    }
}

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

    private val image = registerForActivityResult(ActivityResultContracts.GetContent()) { uri ->
        if (uri != null) lifecycleScope.launch { ui.picked = withContext(Dispatchers.IO) { try { contentResolver.openInputStream(uri)?.use { it.readBytes() } } catch (_: java.io.IOException) { null } } }
    }

    private val plugin = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri -> if (uri != null) ui.offerPlugin { contentResolver.openInputStream(uri) } }

    private val importM3u = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) lifecycleScope.launch(Dispatchers.IO) {
            val name = queryName(uri)?.substringBeforeLast('.') ?: "playlist"
            val bytes = try { contentResolver.openInputStream(uri)?.use { it.readBytes() } } catch (_: java.io.IOException) { null }
            if (bytes != null) ui.importM3u(name, bytes)
        }
    }
    private val exportM3u = registerForActivityResult(ActivityResultContracts.CreateDocument("audio/x-mpegurl")) { uri ->
        if (uri != null) ui.finishExportM3u { contentResolver.openOutputStream(uri) }
    }
    private val exportBackup = registerForActivityResult(ActivityResultContracts.CreateDocument("application/json")) { uri ->
        if (uri != null) ui.exportBackup { contentResolver.openOutputStream(uri) }
    }
    private val importBackup = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) ui.importBackup { contentResolver.openInputStream(uri) }
    }

    private var asking: WriteAsk? = null
    private val change = registerForActivityResult(ActivityResultContracts.StartIntentSenderForResult()) { asking?.answer?.complete(it.resultCode == RESULT_OK) }
    private val changeOld = registerForActivityResult(ActivityResultContracts.RequestPermission()) { asking?.answer?.complete(it) }
    private fun askToWrite(ask: WriteAsk) {
        asking = ask
        if (Build.VERSION.SDK_INT < 30) { changeOld.launch(Manifest.permission.WRITE_EXTERNAL_STORAGE); return }
        val closed = ask.uris.filter { checkUriPermission(it, android.os.Process.myPid(), android.os.Process.myUid(), Intent.FLAG_GRANT_WRITE_URI_PERMISSION) != android.content.pm.PackageManager.PERMISSION_GRANTED }
        if (closed.isEmpty()) ask.answer.complete(true)
        else change.launch(IntentSenderRequest.Builder(MediaStore.createWriteRequest(contentResolver, closed).intentSender).build())
    }
    override fun onDestroy() { asking?.answer?.complete(false); super.onDestroy() }
    override fun onResume() { super.onResume(); ui.floating.update() } // the user may come back from allowing it

    override fun onCreate(saved: Bundle?) {
        super.onCreate(saved)
        ui = Ui.of(this)
        lifecycleScope.launch {
            ui.wishes.collect {
                when (it) {
                    Wish.PickFolder -> pick.launch(null)
                    Wish.PickImage -> image.launch("image/*")
                    Wish.PickPlugin -> plugin.launch(arrayOf("*/*")) // file managers disagree about the type of a zip
                    Wish.ImportM3u -> importM3u.launch(arrayOf("*/*"))
                    Wish.ExportM3u -> exportM3u.launch(ui.pendingExportName.ifEmpty { "playlist.m3u8" })
                    Wish.ExportBackup -> exportBackup.launch("oldplayer-backup.json")
                    Wish.ImportBackup -> importBackup.launch(arrayOf("application/json", "*/*"))
                    Wish.AllowOverlay -> startActivity(Intent(android.provider.Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:$packageName")))
                    Wish.ReadMusic -> askToRead()
                }
            }
        }
        lifecycleScope.launch { ui.writeAsks.collect(::askToWrite) }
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
            if (intent?.action == Intent.ACTION_VIEW) openFrom(intent)
            if (ui.mayRead) ui.music.rescan(false)
            askToRead()
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        openFrom(intent)
    }

    private fun queryName(uri: Uri): String? = if (uri.scheme == "content") {
        try {
            contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c ->
                if (c.moveToFirst()) c.getString(0) else null
            }
        } catch (_: SecurityException) { null } catch (_: IllegalArgumentException) { null }
    } else uri.lastPathSegment

    private fun openFrom(intent: Intent?) {
        if (intent?.action != Intent.ACTION_VIEW) return
        val uri = intent.data ?: return
        ui.openExternal(uri, queryName(uri) ?: uri.lastPathSegment)
    }

    private fun askToRead() = ask.launch(listOfNotNull(permission, if (Build.VERSION.SDK_INT >= 33) Manifest.permission.POST_NOTIFICATIONS else null).toTypedArray())

    // Being connected keeps the playback service alive and known to the system.
    override fun onStart() { super.onStart(); controller = MediaController.Builder(this, SessionToken(this, ComponentName(this, PlaybackService::class.java))).buildAsync() }
    override fun onStop() { controller?.let { MediaController.releaseFuture(it) }; super.onStop() }
}

@Composable
fun Skins() {
    val ui = LocalUi.current
    key(ui.english) {
        Box(Modifier.fillMaxSize()) {
            when (ui.skin) { Skin.Iphone -> IphoneSkin(); Skin.Ipod -> IpodSkin(); else -> WmpSkin(ui.skin) }
            Windows()
            if (ui.windows.isNotEmpty()) Toast(Modifier.align(androidx.compose.ui.Alignment.BottomCenter).navigationBarsPadding()) // the skin's own is covered
            MenuSheet()
        }
    }
}
