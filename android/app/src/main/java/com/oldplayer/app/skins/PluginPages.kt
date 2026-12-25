package com.oldplayer.app.skins

import androidx.compose.foundation.layout.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.*
import com.oldplayer.app.ui.*
import com.oldplayer.app.ui.Window
import com.oldplayer.core.plugins.*
import com.oldplayer.core.t
import kotlinx.coroutines.delay

private fun hosts(m: PluginManifest) = when {
    m.hosts.isEmpty() -> t("不访问网络。", "It does not use the network.")
    PluginManifest.ANYWHERE in m.hosts -> t("可以访问任何网络地址，包括局域网。", "It may reach any network address, your local network included.")
    else -> t("可以访问：", "It may reach: ") + m.hosts.joinToString(t("、", ", "))
}

@Composable
private fun About(m: PluginManifest) {
    val d = LocalDress.current
    if (m.about.toString().isNotEmpty()) Words(m.about.toString(), d.text, 14.5.sp, Modifier.padding(12.dp, 10.dp), lines = 20)
    GoRow(t("版本", "Version"), m.version, onClick = null)
    if (m.author.isNotEmpty()) GoRow(t("作者", "Author"), m.author, onClick = null)
}

@Composable
fun PluginPage(id: String) {
    val ui = LocalUi.current
    val d = LocalDress.current
    val plugin = ui.plugins.all.firstOrNull { it.manifest.id == id }
    if (plugin == null) { PageFrame("") {}; return } // just removed, the page is sliding away
    val m = plugin.manifest
    var log by remember { mutableStateOf<String?>(null) }
    PageFrame(m.name.toString()) {
        Block(note = hosts(m)) {
            SwitchRow(t("启用", "On"), plugin.enabled) { ui.change { enable(plugin, it) } }
            if (plugin.trouble.isNotEmpty()) Words(t("脚本已停止：", "The script has ended: ") + plugin.trouble.substringBefore('\n'), d.text, 13.sp, Modifier.padding(12.dp, 8.dp), lines = 8)
            About(m)
        }
        if (m.settings.isNotEmpty()) Block(t("设置", "Settings")) { for (s in m.settings) key(plugin, s.id) { Setting(plugin, s) } }
        Block {
            if (plugin.hasScript) GoRow(t("日志", "Log")) { log = if (log == null) plugin.log else null }
            log?.let { Words(it.ifEmpty { t("（空）", "(empty)") }, d.text, 12.sp, Modifier.padding(12.dp, 8.dp), lines = 400) }
            GoRow(t("移除", "Remove"), danger = true) {
                ui.menu = Menu(t("它的设置和保存的数据也会删除", "Its settings and stored data go too"), listOf(Action(t("移除“${m.name}”", "Remove “${m.name}”"), Icons.Close, danger = true) { ui.back(); ui.change { remove(plugin) } }))
            }
        }
    }
}

@Composable
private fun Setting(plugin: Plugin, s: PluginSetting) {
    val ui = LocalUi.current
    val book = ui.music.plugins
    if (s.kind == "switch") {
        var on by remember { mutableStateOf(book.setting(plugin, s) as Boolean) }
        SwitchRow(s.name.toString(), on) { on = it; ui.change { setSetting(plugin, s, it) } }
        return
    }
    var text by remember { mutableStateOf(book.setting(plugin, s) as String) }
    val kept = remember { arrayOf(text) }
    fun keep() { val now = text; if (now != kept[0]) { kept[0] = now; ui.change { setSetting(plugin, s, now.trim()) } } }
    LaunchedEffect(text) { delay(600); keep() } // not at every letter
    DisposableEffect(Unit) { onDispose { keep() } }
    FieldRow(s.name.toString(), text, t("点这里填写", "tap to fill in"), secret = s.kind == "secret") { text = it }
}

@Composable
fun InstallPluginPage(w: Window.InstallPlugin) {
    val ui = LocalUi.current
    val m = w.manifest
    val before = remember { ui.plugins.all.firstOrNull { it.manifest.id == m.id }?.manifest?.version }
    var busy by remember { mutableStateOf(false) }
    PageFrame(t("安装插件", "Install a plugin")) {
        Block(m.name.toString(), (if (w.hasScript) t("它含有脚本，能看到你播放的歌曲信息，但读不到你的文件。", "It contains a script, which learns what you play but cannot read your files.") else t("它不含脚本。", "It contains no script.")) + "\n" + hosts(m) +
            if (before == null) "" else t("\n会替换现有的 $before，设置保留。", "\nIt replaces version $before; its settings stay.")) { About(m) }
        BigButton(if (before == null) t("安装", "Install") else t("更新", "Update"), !busy) { busy = true; ui.install(w).invokeOnCompletion { busy = false } }
        BigButton(t("取消", "Cancel"), onClick = ui::back)
    }
}
