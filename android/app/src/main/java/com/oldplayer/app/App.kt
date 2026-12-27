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
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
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
    private val askCamera = registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        ui.cameraGranted = granted
    }
    private val askMicrophone = registerForActivityResult(ActivityResultContracts.RequestPermission()) { ui.afterMicrophone?.invoke(); ui.afterMicrophone = null }
    private val pick = registerForActivityResult(ActivityResultContracts.OpenDocumentTree()) { folder ->
        if (folder == null) return@registerForActivityResult
        contentResolver.takePersistableUriPermission(folder, Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION)
        ui.settings.folders = (ui.settings.folders + folder.toString()).distinct()
        ui.music.rescan(true)
    }

    private val pickShelf = registerForActivityResult(ActivityResultContracts.OpenDocumentTree()) { folder ->
        val then = ui.onShelf.also { ui.onShelf = null }
        if (folder == null) return@registerForActivityResult
        try {
            contentResolver.takePersistableUriPermission(folder, Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION)
            then?.invoke(folder.toString())
        } catch (_: SecurityException) { ui.music.message(com.oldplayer.core.t("无法写入这个文件夹", "Cannot write to this folder")) }
    }

    private val image = registerForActivityResult(ActivityResultContracts.GetContent()) { uri ->
        if (uri != null) lifecycleScope.launch { ui.picked = withContext(Dispatchers.IO) { try { contentResolver.openInputStream(uri)?.use { it.readBytes() } } catch (_: java.io.IOException) { null } } }
    }
    private val bgImage = registerForActivityResult(ActivityResultContracts.GetContent()) { uri ->
        if (uri != null) ui.stage5.setBackgroundFromStream { contentResolver.openInputStream(uri) }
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
    private val importAutoEq = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) lifecycleScope.launch(Dispatchers.IO) {
            val name = queryName(uri)?.substringBeforeLast('.') ?: "AutoEq"
            val text = try { contentResolver.openInputStream(uri)?.use { it.readBytes().decodeToString() } } catch (_: java.io.IOException) { null }
            if (text != null) ui.importAutoEq(name, text)
        }
    }
    private val pickImpulse = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) lifecycleScope.launch(Dispatchers.IO) { ui.importImpulse(queryName(uri) ?: "impulse.wav") { contentResolver.openInputStream(uri) } }
    }
    private val exportLyrics = registerForActivityResult(ActivityResultContracts.CreateDocument("application/octet-stream")) { uri ->
        if (uri != null) ui.finishExportLyrics { contentResolver.openOutputStream(uri, "wt") }
    }
    private val exportYearReport = registerForActivityResult(ActivityResultContracts.CreateDocument("image/png")) { uri ->
        if (uri != null) ui.finishExportYearReport { contentResolver.openOutputStream(uri) }
    }

    private val pipReceiver = object : android.content.BroadcastReceiver() {
        override fun onReceive(context: android.content.Context?, intent: Intent?) {
            when (intent?.action) {
                ACTION_PIP_PREV -> ui.player.previous()
                ACTION_PIP_TOGGLE -> ui.player.toggle()
                ACTION_PIP_NEXT -> ui.player.next()
            }
        }
    }

    private fun buildPipParams(): android.app.PictureInPictureParams {
        fun action(act: String, iconRes: Int, label: String, code: Int) = android.app.RemoteAction(
            android.graphics.drawable.Icon.createWithResource(this, iconRes), label, label,
            android.app.PendingIntent.getBroadcast(this, code, Intent(act).setPackage(packageName),
                android.app.PendingIntent.FLAG_IMMUTABLE or android.app.PendingIntent.FLAG_UPDATE_CURRENT))
        val toggleIcon = if (ui.playing) R.drawable.ic_widget_pause else R.drawable.ic_widget_play
        return android.app.PictureInPictureParams.Builder()
            .setAspectRatio(android.util.Rational(16, 10))
            .setActions(listOf(
                action(ACTION_PIP_PREV, R.drawable.ic_widget_prev, "Prev", 11),
                action(ACTION_PIP_TOGGLE, toggleIcon, "Play/Pause", 12),
                action(ACTION_PIP_NEXT, R.drawable.ic_widget_next, "Next", 13),
            )).build()
    }

    private fun enterPip() {
        if (Build.VERSION.SDK_INT >= 26 && packageManager.hasSystemFeature(android.content.pm.PackageManager.FEATURE_PICTURE_IN_PICTURE)) {
            enterPictureInPictureMode(buildPipParams())
        }
    }

    override fun onPictureInPictureModeChanged(isInPictureInPictureMode: Boolean, newConfig: android.content.res.Configuration) {
        super.onPictureInPictureModeChanged(isInPictureInPictureMode, newConfig)
        ui.inPip = isInPictureInPictureMode
    }

    private fun isSystemCarMode(config: android.content.res.Configuration): Boolean =
        (config.uiMode and android.content.res.Configuration.UI_MODE_TYPE_MASK) == android.content.res.Configuration.UI_MODE_TYPE_CAR

    override fun onConfigurationChanged(newConfig: android.content.res.Configuration) {
        super.onConfigurationChanged(newConfig)
        ui.updateSystemCarMode(isSystemCarMode(newConfig))
    }

    private var asking: WriteAsk? = null
    private val change = registerForActivityResult(ActivityResultContracts.StartIntentSenderForResult()) { asking?.answer?.complete(it.resultCode == RESULT_OK) }
    private val changeOld = registerForActivityResult(ActivityResultContracts.RequestPermission()) { asking?.answer?.complete(it) }
    private val carModeReceiver = object : android.content.BroadcastReceiver() {
        override fun onReceive(context: android.content.Context?, intent: Intent?) {
            when (intent?.action) {
                android.app.UiModeManager.ACTION_ENTER_CAR_MODE -> ui.updateSystemCarMode(true)
                android.app.UiModeManager.ACTION_EXIT_CAR_MODE -> ui.updateSystemCarMode(isSystemCarMode(resources.configuration))
            }
        }
    }
    private val displayListener = object : android.hardware.display.DisplayManager.DisplayListener {
        override fun onDisplayAdded(displayId: Int) = refreshCarDisplay()
        override fun onDisplayRemoved(displayId: Int) = refreshCarDisplay()
        override fun onDisplayChanged(displayId: Int) = refreshCarDisplay()
    }
    private fun refreshCarDisplay() {
        val dm = getSystemService(android.hardware.display.DisplayManager::class.java) ?: return
        val label = dm.displays.firstNotNullOfOrNull { d ->
            com.oldplayer.core.CarDetection.carDisplayLabel(d.displayId, d.name)
        }
        ui.updateCarDisplay(label)
    }
    private fun askToWrite(ask: WriteAsk) {
        asking = ask
        if (ask.trash && Build.VERSION.SDK_INT >= 30) { change.launch(IntentSenderRequest.Builder(MediaStore.createTrashRequest(contentResolver, ask.uris, true).intentSender).build()); return }
        if (Build.VERSION.SDK_INT < 30) { changeOld.launch(Manifest.permission.WRITE_EXTERNAL_STORAGE); return }
        val closed = ask.uris.filter { checkUriPermission(it, android.os.Process.myPid(), android.os.Process.myUid(), Intent.FLAG_GRANT_WRITE_URI_PERMISSION) != android.content.pm.PackageManager.PERMISSION_GRANTED }
        if (closed.isEmpty()) ask.answer.complete(true)
        else change.launch(IntentSenderRequest.Builder(MediaStore.createWriteRequest(contentResolver, closed).intentSender).build())
    }
    override fun onDestroy() {
        try { unregisterReceiver(pipReceiver) } catch (_: IllegalArgumentException) { }
        try { unregisterReceiver(carModeReceiver) } catch (_: IllegalArgumentException) { }
        try { getSystemService(android.hardware.display.DisplayManager::class.java)?.unregisterDisplayListener(displayListener) } catch (_: Throwable) { }
        asking?.answer?.complete(false)
        super.onDestroy()
    }
    override fun onResume() { super.onResume(); ui.floating.update(); ui.status.update(); refreshCarDisplay() } // the user may come back from allowing it

    override fun onCreate(saved: Bundle?) {
        super.onCreate(saved)
        ui = Ui.of(this)
        ui.updateSystemCarMode(isSystemCarMode(resources.configuration))
        refreshCarDisplay()
        androidx.core.content.ContextCompat.registerReceiver(
            this, pipReceiver,
            android.content.IntentFilter().apply { addAction(ACTION_PIP_PREV); addAction(ACTION_PIP_TOGGLE); addAction(ACTION_PIP_NEXT) },
            androidx.core.content.ContextCompat.RECEIVER_NOT_EXPORTED,
        )
        androidx.core.content.ContextCompat.registerReceiver(
            this, carModeReceiver,
            android.content.IntentFilter().apply {
                addAction(android.app.UiModeManager.ACTION_ENTER_CAR_MODE)
                addAction(android.app.UiModeManager.ACTION_EXIT_CAR_MODE)
            },
            androidx.core.content.ContextCompat.RECEIVER_EXPORTED,
        )
        getSystemService(android.hardware.display.DisplayManager::class.java)?.registerDisplayListener(displayListener, null)
        lifecycleScope.launch {
            ui.wishes.collect {
                when (it) {
                    Wish.PickFolder -> pick.launch(ui.folderHint.also { ui.folderHint = null })
                    Wish.PickShelf -> pickShelf.launch(null)
                    Wish.PickImage -> image.launch("image/*")
                    Wish.PickBackground -> bgImage.launch("image/*")
                    Wish.PickPlugin -> plugin.launch(arrayOf("*/*")) // file managers disagree about the type of a zip
                    Wish.ImportM3u -> importM3u.launch(arrayOf("*/*"))
                    Wish.ExportM3u -> exportM3u.launch(ui.pendingExportName.ifEmpty { "playlist.m3u8" })
                    Wish.ExportBackup -> exportBackup.launch("oldplayer-backup.json")
                    Wish.ImportBackup -> importBackup.launch(arrayOf("application/json", "*/*"))
                    Wish.ImportAutoEq -> importAutoEq.launch(arrayOf("text/plain", "*/*"))
                    Wish.ExportLyrics -> exportLyrics.launch(ui.pendingExportName)
                    Wish.PickImpulse -> pickImpulse.launch(arrayOf("audio/*", "*/*"))
                    Wish.ExportYearReport -> exportYearReport.launch(ui.pendingExportName.ifEmpty { "oldplayer-year.png" })
                    Wish.EnterPip -> enterPip()
                    Wish.AllowOverlay -> startActivity(Intent(android.provider.Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:$packageName")))
                    Wish.ReadMusic -> askToRead()
                    Wish.AskCamera -> askCamera.launch(Manifest.permission.CAMERA)
                    Wish.AskMicrophone -> askMicrophone.launch(Manifest.permission.RECORD_AUDIO)
                }
            }
        }
        lifecycleScope.launch { ui.writeAsks.collect(::askToWrite) }
        lifecycleScope.launch { repeatOnLifecycle(Lifecycle.State.STARTED) { while (true) { if (ui.playing) ui.refreshPosition(); delay(200) } } }
        setContent {
            CompositionLocalProvider(LocalUi provides ui) {
                // Pale skins need a dark clock and battery. Theme plugins get a dark car screen, whatever they are based on.
                val pale = (ui.skin == Skin.Wmp9 || ui.skin == Skin.Wmp12 || ui.skin == Skin.Ipod) && !(ui.inCarMode && ui.customTheme != null)
                val dark = !pale || ui.windows.lastOrNull() is com.oldplayer.app.ui.Window.SelfieSing
                LaunchedEffect(dark, ui.inCarMode) {
                    val clear = androidx.compose.ui.graphics.Color.Transparent.toArgb()
                    val style = if (dark) SystemBarStyle.dark(clear) else SystemBarStyle.light(clear, clear)
                    val navDark = if (ui.inCarMode) dark else (dark || ui.skin == Skin.Iphone)
                    enableEdgeToEdge(style, if (navDark) SystemBarStyle.dark(clear) else SystemBarStyle.light(clear, clear))
                }
                // The car screen has a clock of its own. A swipe from the edge brings the bars back for a moment.
                val wide = androidx.compose.ui.platform.LocalConfiguration.current.let { it.screenWidthDp > it.screenHeightDp }
                LaunchedEffect(ui.inCarMode && wide) {
                    val bars = androidx.core.view.WindowCompat.getInsetsController(window, window.decorView)
                    bars.systemBarsBehavior = androidx.core.view.WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
                    if (ui.inCarMode && wide) bars.hide(androidx.core.view.WindowInsetsCompat.Type.statusBars()) else bars.show(androidx.core.view.WindowInsetsCompat.Type.statusBars())
                }
                val keepAwake = ui.inCarMode || ui.windows.lastOrNull() is com.oldplayer.app.ui.Window.SelfieSing
                DisposableEffect(keepAwake) {
                    val flag = android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON
                    if (keepAwake) window.addFlags(flag) else window.clearFlags(flag)
                    onDispose { if (keepAwake) window.clearFlags(flag) }
                }
                Skins()
            }
        }
        if (saved == null) {
            if (intent?.action == Intent.ACTION_VIEW) openFrom(intent)
            if (ui.mayRead) ui.music.rescan(false)
            askToRead()
            if (ui.settings.autoCheckUpdates) ui.updater.checkAutomatically()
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

    private companion object {
        const val ACTION_PIP_PREV = "com.oldplayer.app.PIP_PREV"
        const val ACTION_PIP_TOGGLE = "com.oldplayer.app.PIP_TOGGLE"
        const val ACTION_PIP_NEXT = "com.oldplayer.app.PIP_NEXT"
    }
}

@Composable
fun PipView() {
    val ui = LocalUi.current
    val track = ui.track
    Box(Modifier.fillMaxSize().background(androidx.compose.ui.graphics.Color(0xFF101318))) {
        if (track != null) Cover(track, Covers.MIDDLE, Modifier.fillMaxSize())
        androidx.compose.foundation.layout.Column(
            Modifier.align(androidx.compose.ui.Alignment.BottomStart).fillMaxWidth()
                .background(androidx.compose.ui.graphics.Brush.verticalGradient(listOf(androidx.compose.ui.graphics.Color.Transparent, androidx.compose.ui.graphics.Color(0xCC000000))))
                .padding(8.dp),
        ) {
            Words(track?.displayTitle ?: "Old Player", androidx.compose.ui.graphics.Color.White, 13.sp, bold = true)
            Words(track?.displayArtist ?: "", androidx.compose.ui.graphics.Color(0xCCD0DCE8), 11.sp)
        }
    }
}

@Composable
fun Skins() {
    val ui = LocalUi.current
    key(ui.english) {
        if (ui.inPip) {
            PipView()
        } else if (ui.stage5.look.immersiveMode && ui.windows.isEmpty()) {
            ImmersiveOverlay()
        } else if (ui.inCarMode) {
            Box(Modifier.fillMaxSize()) {
                CarModeScreen()
                Windows()
                if (ui.windows.isNotEmpty()) Toast(Modifier.align(androidx.compose.ui.Alignment.BottomCenter).navigationBarsPadding())
                // Menus are pressed at arm's length here.
                val d = androidx.compose.ui.platform.LocalDensity.current
                CompositionLocalProvider(androidx.compose.ui.platform.LocalDensity provides androidx.compose.ui.unit.Density(d.density * 1.25f, d.fontScale)) { MenuSheet() }
            }
        } else {
            Box(Modifier.fillMaxSize()) {
                when (ui.skin) { Skin.Iphone -> IphoneSkin(); Skin.Ipod -> IpodSkin(); else -> WmpSkin(ui.skin) }
                Windows()
                if (ui.windows.isNotEmpty()) {
                    val toastPad = if (ui.windows.lastOrNull() is com.oldplayer.app.ui.Window.SelfieSing) 110.dp else 0.dp
                    Toast(Modifier.align(androidx.compose.ui.Alignment.BottomCenter).navigationBarsPadding().padding(bottom = toastPad))
                }
                MenuSheet()
            }
        }
    }
}
