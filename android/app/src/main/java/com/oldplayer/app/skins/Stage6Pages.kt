package com.oldplayer.app.skins

import androidx.compose.foundation.layout.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.oldplayer.app.ui.*
import com.oldplayer.core.sources.RadioPlaylistParser
import com.oldplayer.core.t
import kotlinx.coroutines.launch

@Composable
fun RadioPodcastPage() {
    val ui = LocalUi.current
    val d = LocalDress.current
    val st = ui.stage6
    val scope = rememberCoroutineScope()
    var name by remember { mutableStateOf("") }
    var url by remember { mutableStateOf("") }
    var feedUrl by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    var status by remember { mutableStateOf("") }

    PageFrame(t("网络电台与播客", "Radio & Podcasts")) {
        Block(t("添加网络电台", "Add internet radio"), t("仅保存在本机，点击播放后才连接对应流地址。", "Stored locally; connects only when you tap Play.")) {
            FieldRow(t("名称", "Name"), name, t("可选", "optional")) { name = it }
            FieldRow(t("流地址", "Stream URL"), url, "https://...", keys = KeyboardType.Uri) { url = it }
            GoRow(t("添加电台", "Add station")) {
                val err = st.addStation(name, url)
                if (err != null) status = err
                else { name = ""; url = ""; status = t("已添加电台。", "Station added.") }
            }
        }
        if (st.stations.isNotEmpty()) Block(t("已保存电台", "Saved stations")) {
            for (s in st.stations) GoRow(s.name, s.url) {
                ui.menu = Menu(s.name, listOf(
                    Action(t("播放", "Play"), Icons.Play) { st.playStream(s.url, s.name, t("网络电台", "Internet Radio")) },
                    Action(t("移除", "Remove"), Icons.Close, danger = true) { st.removeStation(s.id) },
                ))
            }
        }
        Block(t("播客订阅 (RSS / Atom)", "Podcasts (RSS / Atom)")) {
            FieldRow(t("订阅地址", "Feed URL"), feedUrl, "https://example.com/feed.xml", keys = KeyboardType.Uri) { feedUrl = it }
            GoRow(if (busy) t("正在读取…", "Loading…") else t("订阅并刷新", "Subscribe & refresh")) {
                if (busy) return@GoRow
                busy = true
                scope.launch {
                    val res = st.subscribeFeed(feedUrl)
                    busy = false
                    res.onSuccess {
                        feedUrl = ""
                        status = t("已订阅：${it.title}（${it.episodes.size} 集）", "Subscribed: ${it.title} (${it.episodes.size} episodes)")
                    }.onFailure {
                        status = t("订阅失败：${it.message}", "Subscribe failed: ${it.message}")
                    }
                }
            }
        }
        for (feed in st.feeds) Block(feed.title, t("${feed.episodes.size} 集", "${feed.episodes.size} episodes")) {
            for (ep in feed.episodes.take(15)) {
                val dur = if (ep.durationSeconds > 0) "${ep.durationSeconds / 60}:${"%02d".format(ep.durationSeconds % 60)}" else ""
                GoRow(ep.title, dur) { st.playStream(ep.audioUrl, ep.title, feed.title, t("播客", "Podcast")) }
            }
            GoRow(t("取消订阅", "Unsubscribe"), danger = true) { st.removeFeed(feed.id) }
        }
        if (status.isNotEmpty()) Words(status, d.note, 12.5.sp, Modifier.padding(8.dp, 6.dp), lines = 3)
    }
}

@Composable
fun UpnpPage() {
    val ui = LocalUi.current
    val d = LocalDress.current
    val st = ui.stage6
    PageFrame(t("UPnP / DLNA 媒体库与接收端", "UPnP / DLNA Media & Renderer")) {
        Block(note = t("仅在局域网内工作，不连接任何外网服务器。", "Works on your local network only; nothing is sent over the internet.")) {
            SwitchRow(t("作为 UPnP / DLNA 投送接收端", "Host UPnP / DLNA MediaRenderer"), st.upnpRendererEnabled) {
                st.toggleUpnpRenderer(it)
            }
            GoRow(t("打开投送到设备…", "Open Cast to device…")) { ui.windows.add(Window.Cast) }
        }
        Block(t("局域网媒体服务器浏览", "Browse LAN MediaServers"), t("支持解析 DIDL-Lite 目录与曲目，并可通过投送页发现局域网 DLNA 设备。", "Supports DIDL-Lite folder/item parsing alongside LAN DLNA discovery in Cast.")) {
            Words(t("提示：也可在“网络曲库”里添加 WebDAV / Jellyfin / Emby / Subsonic 服务器直接同步曲库。", "Tip: You can also add WebDAV / Jellyfin / Emby / Subsonic under Network libraries for full library sync."), d.note, 12.sp, Modifier.padding(12.dp), lines = 4)
        }
    }
}

@Composable
fun LanRemotePage() {
    val ui = LocalUi.current
    val st = ui.stage6
    var pairCode by remember { mutableStateOf(st.lanAuth.pairCode) }
    PageFrame(t("局域网遥控与曲库共享", "LAN Remote & Library Share")) {
        Block(note = t(
            "默认关闭。开启后仅接受局域网内经 6 位配对码验证的控制请求；未开启“共享曲库”时不会暴露歌曲列表或音频文件。",
            "Off by default. Accepts pairing-code protected controls on your local network only. Track lists and files stay hidden unless Share library is enabled.",
        )) {
            SwitchRow(t("允许局域网遥控", "Enable LAN remote"), st.lanEnabled) { st.setLanOptions(it, st.lanShareLibrary) }
            SwitchRow(t("向已配对设备共享曲库", "Share library with paired devices"), st.lanShareLibrary) { st.setLanOptions(st.lanEnabled, it) }
            GoRow(t("当前 6 位配对码", "6-digit pairing code"), pairCode, onClick = null)
            GoRow(t("更换配对码", "Rotate pairing code")) { pairCode = st.rotateLanCode() }
            GoRow(t("断开所有已配对设备", "Revoke all paired devices"), danger = true) { st.lanAuth.revokeAll() }
        }
    }
}

@Composable
fun ListenBrainzPage() {
    val ui = LocalUi.current
    val d = LocalDress.current
    val st = ui.stage6
    val scope = rememberCoroutineScope()
    var enabled by remember { mutableStateOf(st.lbEnabled) }
    var user by remember { mutableStateOf(st.lbUser) }
    var token by remember { mutableStateOf("") }
    var status by remember { mutableStateOf("") }

    PageFrame("ListenBrainz") {
        Block(note = t(
            "默认关闭。开启后，歌曲标题、艺术家、专辑与时长会发送到 api.listenbrainz.org。User Token 使用手机密钥库 (AndroidKeyStore) 加密保存。",
            "Off by default. When enabled, song title, artist, album and duration are sent to api.listenbrainz.org. Your user token is encrypted with AndroidKeyStore on this device.",
        )) {
            SwitchRow(t("启用 ListenBrainz 听歌记录", "Enable ListenBrainz scrobbling"), enabled) { enabled = it }
            FieldRow(t("用户名", "Username"), user) { user = it }
            FieldRow("User Token", token, if (st.lbHasToken) t("已保存（留空保留）", "Saved (blank keeps)") else "", secret = true) { token = it }
        }
        BigButton(t("保存设置", "Save settings")) {
            st.saveListenBrainz(enabled, user, token)
            token = ""
            status = t("ListenBrainz 设置已保存。", "ListenBrainz settings saved.")
        }
        Block(t("队列与凭据", "Queue & credentials")) {
            GoRow(t("待补发记录", "Queued listens"), "${st.lbPendingCount}") {
                scope.launch {
                    val (sent, rem) = st.flushListenBrainz()
                    status = t("已补发 $sent 条，待发 $rem 条。", "Submitted $sent, $rem pending.")
                }
            }
            GoRow(t("清除凭据", "Clear credentials"), danger = true) {
                st.clearListenBrainz()
                enabled = false; user = ""; token = ""
                status = t("已清除 ListenBrainz 凭据。", "Cleared ListenBrainz credentials.")
            }
        }
        if (status.isNotEmpty()) Words(status, d.note, 12.5.sp, Modifier.padding(8.dp, 6.dp), lines = 3)
    }
}
