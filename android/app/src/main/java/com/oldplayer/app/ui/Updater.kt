package com.oldplayer.app.ui

import android.app.PendingIntent
import android.content.*
import android.content.pm.PackageInstaller
import android.os.Build
import androidx.compose.runtime.*
import com.oldplayer.app.BuildConfig
import com.oldplayer.core.*
import kotlinx.coroutines.*
import java.io.File
import java.io.IOException

/** The "check for updates" row. The system itself makes sure that an update carries the same signature, and asks the user before it installs. */
class Updater(private val ui: Ui) {
    var status by mutableStateOf("")
    private var job: Job? = null

    fun tap() {
        if (job?.isActive == true) {
            ui.menu = Menu(t("更新", "Update"), listOf(Action(t("停止下载", "Stop the download"), Icons.Close, danger = true) { job?.cancel() }))
            return
        }
        work(t("正在检查…", "Checking…")) {
            val found = withContext(Dispatchers.IO) { Updates.find() }
            if (!Updates.isNewer(found.version, BuildConfig.VERSION_NAME)) { status = t("已经是最新版本", "Up to date"); return@work }
            status = t("有新版本 ${found.version}", "${found.version} is out")
            ui.menu = Menu(t("有新版本 ${found.version}", "Version ${found.version} is out"), listOf(
                Action(t("下载并安装（${found.size / 1_000_000} MB）", "Download and install (${found.size / 1_000_000} MB)")) { fetch(found) },
                Action(t("查看更新内容", "What is new")) { ui.music.openPage(found.page) }))
        }
    }

    fun checkAutomatically() {
        if (job?.isActive == true) return
        job = ui.forever.launch {
            delay(2500)
            val found = try {
                withContext(Dispatchers.IO) { Updates.find() }
            } catch (e: CancellationException) {
                throw e
            } catch (_: IOException) {
                return@launch
            }
            if (!Updates.isNewer(found.version, BuildConfig.VERSION_NAME) || found.version == ui.settings.ignoredUpdateVersion) return@launch
            status = t("有新版本 ${found.version}", "${found.version} is out")
            ui.menu = Menu(t("发现新版本 ${found.version}", "Version ${found.version} is available"), listOf(
                Action(t("下载并安装（${found.size / 1_000_000} MB）", "Download and install (${found.size / 1_000_000} MB)")) { fetch(found) },
                Action(t("查看更新内容", "What is new")) { ui.music.openPage(found.page) },
                Action(t("忽略此版本", "Ignore this version")) { ui.settings.ignoredUpdateVersion = found.version },
            ))
        }
    }

    private fun work(first: String, act: suspend CoroutineScope.() -> Unit) {
        status = first
        job = ui.forever.launch {
            try { act() }
            catch (e: CancellationException) { status = t("已停止", "Stopped"); throw e }
            catch (e: java.net.UnknownHostException) { fail(t("连不上 GitHub，请检查网络", "Cannot reach GitHub. Check the network")) }
            catch (e: java.net.SocketTimeoutException) { fail(t("连接超时", "The connection timed out")) }
            catch (e: IOException) { fail(e.message ?: e.toString()) }
        }
    }

    fun fail(text: String) { status = t("没有成功", "Failed"); ui.music.message(text) }

    private fun fetch(release: Release) = work(t("正在连接…", "Connecting…")) {
        val folder = File(ui.context.cacheDir, "update")
        val file = File(folder, "${release.sha256}.apk") // the name is the checksum, so a finished download can be used again
        withContext(Dispatchers.IO) {
            folder.listFiles()?.filter { it != file }?.forEach { it.delete() }
            var shown = -1
            if (!file.exists()) Updates.download(release, file) { p ->
                ensureActive()
                val percent = (p * 100).toInt()
                if (percent != shown) { shown = percent; status = t("正在下载 $percent%", "Downloading $percent%") }
            }
            install(file)
        }
        status = t("等待确认安装", "Waiting for your consent")
    }

    internal fun install(file: File) {
        val installer = ui.context.packageManager.packageInstaller
        installer.mySessions.forEach { try { installer.abandonSession(it.sessionId) } catch (_: SecurityException) { } }
        val id = installer.createSession(PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply { setAppPackageName(ui.context.packageName); setSize(file.length()) })
        installer.openSession(id).use { s ->
            s.openWrite("app", 0, file.length()).use { to -> file.inputStream().use { it.copyTo(to) }; s.fsync(to) }
            // The system writes its answer into this intent, so it has to be changeable; it can only reach our own receiver.
            val answer = PendingIntent.getBroadcast(ui.context, id, Intent(ui.context, InstallAnswer::class.java), PendingIntent.FLAG_UPDATE_CURRENT or if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0)
            s.commit(answer.intentSender)
        }
    }

    /** What the system says about the installation. After a success this process is gone. */
    class InstallAnswer : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            val updater = Ui.of(context).updater
            when (intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)) {
                PackageInstaller.STATUS_PENDING_USER_ACTION -> {
                    @Suppress("DEPRECATION") val ask = intent.getParcelableExtra<Intent>(Intent.EXTRA_INTENT) ?: return
                    context.startActivity(ask.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
                }
                PackageInstaller.STATUS_SUCCESS -> { }
                PackageInstaller.STATUS_FAILURE_ABORTED -> updater.status = t("没有安装", "Not installed")
                PackageInstaller.STATUS_FAILURE_CONFLICT, PackageInstaller.STATUS_FAILURE_INCOMPATIBLE ->
                    updater.fail(t("新版本与已安装的不兼容，需要先卸载旧版", "The new version does not fit the installed one, which has to be uninstalled first"))
                PackageInstaller.STATUS_FAILURE_STORAGE -> updater.fail(t("存储空间不够", "Not enough storage space"))
                else -> updater.fail(t("系统没有安装更新：", "The system did not install the update: ") + (intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE) ?: ""))
            }
        }
    }
}
