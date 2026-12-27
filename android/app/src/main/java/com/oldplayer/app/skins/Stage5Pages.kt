package com.oldplayer.app.skins

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.oldplayer.app.ui.*
import com.oldplayer.core.*

@Composable
fun AppearancePage() {
    val ui = LocalUi.current
    val st = ui.stage5
    val look = st.look
    PageFrame(t("外观与界面", "Appearance")) {
        Block(t("仪表与进度条", "Meters & seek bar"), t("所有选项默认关闭，保持 8 套皮肤原貌不变。", "All options are off by default so all 8 skins stay untouched.")) {
            PickRow(
                t("音频仪表", "Audio meters"), st.meterMode,
                listOf(
                    MeterMode.Off to t("关闭", "Off"),
                    MeterMode.VuPeak to t("VU 与峰值表", "VU & Peak"),
                    MeterMode.Spectrum to t("频谱", "Spectrum"),
                    MeterMode.Spectrogram to t("声谱图", "Spectrogram"),
                    MeterMode.All to t("全部显示", "All meters"),
                ),
            ) { st.chooseMeterMode(it) }
            SwitchRow(t("波形进度条", "Waveform seek bar"), st.waveformSeek) { st.chooseWaveformSeek(it) }
            GoRow(t("编辑 WMP 布局…", "Edit WMP layout…")) { ui.windows.add(Window.WmpLayoutEdit) }
        }
        Block(t("可选外观", "Optional look")) {
            SwitchRow(t("从专辑封面提取强调色", "Accent colour from cover"), look.coverColor) { st.updateLook(look.copy(coverColor = it)) }
            SwitchRow(t("深色模式（覆盖浅色皮肤）", "Dark mode (overrides light skins)"), look.darkMode) { st.updateLook(look.copy(darkMode = it)) }
            SwitchRow(t("沉浸播放", "Immersive playback"), look.immersiveMode) { st.updateLook(look.copy(immersiveMode = it)) }
            SwitchRow(t("低配置模式（省电 / 关模糊）", "Low-spec mode (light / no blur)"), look.lowSpecMode) { st.updateLook(look.copy(lowSpecMode = it)) }
            PickRow(
                t("字体", "Font"), look.customFont,
                listOf("" to t("默认", "Default"), "sans" to t("无衬线", "Sans-serif"), "serif" to t("衬线", "Serif"), "mono" to t("等宽", "Monospace")),
            ) { st.updateLook(look.copy(customFont = it)) }
            GoRow(t("自定义背景图片…", "Custom background image…"), if (look.backgroundPath.isEmpty()) t("未设置", "None") else t("已设置", "Set")) {
                ui.wish(Wish.PickBackground)
            }
            if (look.backgroundPath.isNotEmpty()) {
                GoRow(t("清除背景图片", "Clear background image")) { st.clearBackground() }
            }
        }
        Block(t("操作与菜单", "Controls & menus")) {
            GoRow(t("歌曲菜单管理…", "Song menu manager…")) { ui.windows.add(Window.SongMenuEdit) }
            GoRow(t("耳机按键设置…", "Headset button settings…")) { ui.windows.add(Window.HeadsetButtons) }
        }
    }
}

@Composable
fun WmpLayoutPage() {
    val ui = LocalUi.current
    val st = ui.stage5
    val layout = st.wmpLayout
    PageFrame(t("WMP 布局", "WMP layout"), t("恢复默认", "Reset") to { st.updateWmpLayout(WmpLayout.DEFAULT) }) {
        Block(t("面板显隐与位置", "Panels & docking"), t("默认布局与原版完全一致；主内容区不可隐藏。", "The default matches the classic layout; main area stays visible.")) {
            layout.panels.forEachIndexed { idx, p ->
                val title = when (p.id) {
                    WmpPanelId.NAV -> t("导航栏 / 侧栏（WMP 9）", "Navigation rail (WMP 9)")
                    WmpPanelId.MAIN -> t("主内容区", "Main area")
                    WmpPanelId.QUEUE -> t("播放队列侧栏", "Queue sidebar")
                    WmpPanelId.METERS -> t("音频仪表栏", "Audio meters bar")
                    else -> p.id
                }
                if (p.id != WmpPanelId.MAIN) {
                    SwitchRow(title, p.visible) { st.updateWmpLayout(layout.toggle(p.id, it)) }
                    val docks = if (p.id == WmpPanelId.METERS) listOf("bottom" to t("底部", "Bottom"), "top" to t("顶部", "Top"))
                    else listOf("left" to t("左侧", "Left"), "right" to t("右侧", "Right"))
                    PickRow(t("  停靠位置", "  Dock"), p.dock, docks) { st.updateWmpLayout(layout.setDock(p.id, it)) }
                } else {
                    GoRow(title, t("始终显示", "Always on"), onClick = null)
                }
                if (idx > 0) GoRow(t("  上移", "  Move up")) { st.updateWmpLayout(layout.move(p.id, -1)) }
                if (idx < layout.panels.lastIndex) GoRow(t("  下移", "  Move down")) { st.updateWmpLayout(layout.move(p.id, 1)) }
            }
        }
    }
}

@Composable
fun SongMenuPage() {
    val ui = LocalUi.current
    val st = ui.stage5
    val cfg = st.songMenuConfig
    val all = UiStage5.ALL_SONG_MENU_IDS
    val labels = remember(ui.english) { all.associate { (id, fn) -> id to fn() } }
    val orderedIds = remember(cfg) {
        val known = all.map { it.first }
        (cfg.order.filter { it in known } + known.filter { it !in cfg.order }).distinct()
    }
    PageFrame(t("歌曲菜单管理", "Song menu"), t("恢复默认", "Reset") to { st.updateSongMenu(SongMenuConfig.DEFAULT) }) {
        Block(t("显示与顺序", "Visibility & order"), t("关闭的项目不会出现在歌曲长按菜单中。", "Hidden items will not appear in the song menu.")) {
            orderedIds.forEachIndexed { idx, id ->
                val visible = id !in cfg.hidden
                SwitchRow(labels[id] ?: id, visible) { on ->
                    val nextHidden = if (on) cfg.hidden - id else (cfg.hidden + id).distinct()
                    st.updateSongMenu(cfg.copy(order = orderedIds, hidden = nextHidden))
                }
                if (idx > 0) {
                    GoRow(t("  上移「${labels[id] ?: id}」", "  Move up")) {
                        val m = orderedIds.toMutableList()
                        val item = m.removeAt(idx); m.add(idx - 1, item)
                        st.updateSongMenu(cfg.copy(order = m))
                    }
                }
            }
        }
    }
}

@Composable
fun HeadsetButtonsPage() {
    val ui = LocalUi.current
    val st = ui.stage5
    val hb = st.headsetButtons
    val choices = listOf(
        HeadsetAction.PlayPause to t("播放 / 暂停", "Play / Pause"),
        HeadsetAction.Next to t("下一首", "Next"),
        HeadsetAction.Previous to t("上一首", "Previous"),
        HeadsetAction.ToggleFavorite to t("喜欢 / 取消喜欢", "Favorite / Unfavorite"),
        HeadsetAction.SeekForward10 to t("快进 10 秒", "Seek +10s"),
        HeadsetAction.SeekBack10 to t("快退 10 秒", "Seek -10s"),
        HeadsetAction.VolumeUp to t("增大音量", "Volume up"),
        HeadsetAction.VolumeDown to t("减小音量", "Volume down"),
        HeadsetAction.AddBookmark to t("添加书签", "Add bookmark"),
        HeadsetAction.None to t("无操作", "Nothing"),
    )
    PageFrame(t("耳机按键", "Headset buttons"), t("恢复默认", "Reset") to { st.updateHeadsetButtons(HeadsetButtons.DEFAULT) }) {
        Block(t("按键动作", "Button actions"), t("适用于线控与蓝牙耳机的播放/通话键。均为默认时保持系统原生行为。", "Applies to wired and Bluetooth play/hook buttons. Keeps system default when unchanged.")) {
            PickRow(t("单击", "Single press"), hb.single, choices) { st.updateHeadsetButtons(hb.copy(single = it)) }
            PickRow(t("双击", "Double press"), hb.double, choices) { st.updateHeadsetButtons(hb.copy(double = it)) }
            PickRow(t("三击", "Triple press"), hb.triple, choices) { st.updateHeadsetButtons(hb.copy(triple = it)) }
            PickRow(t("长按", "Long press"), hb.longPress, choices) { st.updateHeadsetButtons(hb.copy(longPress = it)) }
        }
    }
}

@Composable
fun ImmersiveOverlay() {
    val ui = LocalUi.current
    var showControls by remember { mutableStateOf(true) }
    val tr = ui.track
    Box(
        Modifier
            .fillMaxSize()
            .background(Brush.verticalGradient(listOf(Color(0xFF101318), Color(0xFF060709))))
            .clickable { showControls = !showControls },
    ) {
        Column(Modifier.fillMaxSize().padding(28.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center) {
            tr?.let { Cover(it, Covers.LARGE, Modifier.size(260.dp)) }
            Spacer(Modifier.height(22.dp))
            Words(tr?.displayTitle ?: "Old Player", Color.White, 22.sp, bold = true)
            Words(tr?.displayArtist ?: "", Color(0xFFB0B8C4), 14.sp, Modifier.padding(top = 6.dp))
        }
        if (showControls) {
            Row(Modifier.align(Alignment.TopEnd).windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Top + WindowInsetsSides.Horizontal)).padding(14.dp)) {
                Press(t("退出沉浸", "Exit immersive"), { ui.stage5.updateLook(ui.stage5.look.copy(immersiveMode = false)) }) {
                    Words(t("退出沉浸", "Exit immersive"), Color.White, 13.sp, Modifier.background(Color(0x88000000)).padding(horizontal = 12.dp, vertical = 6.dp))
                }
            }
            Row(Modifier.align(Alignment.BottomCenter).windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Bottom)).padding(24.dp), horizontalArrangement = Arrangement.spacedBy(28.dp), verticalAlignment = Alignment.CenterVertically) {
                Press(t("上一首", "Previous"), { ui.player.previous() }) { Glyph(Icons.Previous, Color.White, 28.dp) }
                Press(t("播放", "Play"), { ui.player.toggle() }) { Glyph(if (ui.playing) Icons.Pause else Icons.Play, Color.White, 36.dp) }
                Press(t("下一首", "Next"), { ui.player.next() }) { Glyph(Icons.Next, Color.White, 28.dp) }
            }
        }
    }
}
