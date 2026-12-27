import OldPlayerCore
import SwiftUI

struct AppearanceSettingsView: View {
    @EnvironmentObject private var store: PlayerStore

    var body: some View {
        let st = store.stage5
        Form {
            Section(Tr("仪表与进度条", "Meters & Seek Bar")) {
                Picker(Tr("音频仪表", "Audio Meters"), selection: Binding(
                    get: { st.meterMode },
                    set: { st.setMeterMode($0) }
                )) {
                    Text(Tr("关闭", "Off")).tag(MeterMode.off)
                    Text(Tr("VU 与峰值表", "VU & Peak")).tag(MeterMode.vuPeak)
                    Text(Tr("频谱", "Spectrum")).tag(MeterMode.spectrum)
                    Text(Tr("声谱图", "Spectrogram")).tag(MeterMode.spectrogram)
                    Text(Tr("全部显示", "All Meters")).tag(MeterMode.all)
                }
                Toggle(Tr("波形进度条", "Waveform Seek Bar"), isOn: Binding(
                    get: { st.waveformSeek },
                    set: { st.setWaveformSeek($0, currentTrack: store.currentTrack) }
                ))
                NavigationLink {
                    WmpLayoutEditorView()
                } label: {
                    Text(Tr("编辑 WMP 布局…", "Edit WMP Layout…"))
                }
                NavigationLink {
                    CommandPaletteView()
                } label: {
                    Text(Tr("命令面板…", "Command Palette…"))
                }
            }

            Section(Tr("可选外观", "Optional Appearance")) {
                let currentCover = store.currentTrack.flatMap { ArtworkCache.shared.cached(for: $0.uri) }
                Toggle(Tr("从专辑封面提取强调色", "Accent Colour from Cover"), isOn: Binding(
                    get: { st.look.coverColor },
                    set: { var n = st.look; n.coverColor = $0; st.updateLook(n, coverImage: currentCover) }
                ))
                Toggle(Tr("深色模式（覆盖浅色皮肤）", "Dark Mode (overrides light skins)"), isOn: Binding(
                    get: { st.look.darkMode },
                    set: { var n = st.look; n.darkMode = $0; st.updateLook(n, coverImage: currentCover) }
                ))
                Toggle(Tr("沉浸播放", "Immersive Playback"), isOn: Binding(
                    get: { st.look.immersiveMode },
                    set: { var n = st.look; n.immersiveMode = $0; st.updateLook(n, coverImage: currentCover) }
                ))
                Toggle(Tr("低配置模式（省电 / 关模糊）", "Low-Spec Mode (light / no blur)"), isOn: Binding(
                    get: { st.look.lowSpecMode },
                    set: { var n = st.look; n.lowSpecMode = $0; st.updateLook(n, coverImage: currentCover) }
                ))
                Picker(Tr("字体", "Font"), selection: Binding(
                    get: { st.look.customFont },
                    set: { var n = st.look; n.customFont = $0; st.updateLook(n, coverImage: currentCover) }
                )) {
                    Text(Tr("默认", "Default")).tag("")
                    Text(Tr("无衬线", "Sans-serif")).tag("sans")
                    Text(Tr("衬线", "Serif")).tag("serif")
                    Text(Tr("等宽", "Monospace")).tag("mono")
                }
            }

            Section(footer: Text(Tr("所有选项默认关闭，保持 8 套经典皮肤原貌不变。", "All options are off by default so all 8 classic skins stay untouched."))) {
                EmptyView()
            }
        }
        .navigationTitle(Tr("外观与界面", "Appearance"))
    }
}

struct WmpLayoutEditorView: View {
    @EnvironmentObject private var store: PlayerStore

    var body: some View {
        let st = store.stage5
        let layout = st.wmpLayout
        List {
            ForEach(Array(layout.panels.enumerated()), id: \.element.id) { idx, p in
                VStack(alignment: .leading, spacing: 6) {
                    if p.id == WmpPanelId.main {
                        HStack {
                            Text(Tr("主内容区", "Main Area"))
                            Spacer()
                            Text(Tr("始终显示", "Always On")).foregroundColor(.secondary)
                        }
                    } else {
                        Toggle(panelTitle(p.id), isOn: Binding(
                            get: { p.visible },
                            set: { st.updateWmpLayout(layout.toggle(p.id, visible: $0)) }
                        ))
                        Picker(Tr("停靠位置", "Dock"), selection: Binding(
                            get: { p.dock },
                            set: { st.updateWmpLayout(layout.setDock(p.id, dock: $0)) }
                        )) {
                            if p.id == WmpPanelId.meters {
                                Text(Tr("底部", "Bottom")).tag("bottom")
                                Text(Tr("顶部", "Top")).tag("top")
                            } else {
                                Text(Tr("左侧", "Left")).tag("left")
                                Text(Tr("右侧", "Right")).tag("right")
                            }
                        }
                        .pickerStyle(.segmented)
                    }
                    HStack {
                        if idx > 0 {
                            Button(Tr("上移", "Move Up")) { st.updateWmpLayout(layout.move(p.id, delta: -1)) }
                        }
                        if idx < layout.panels.count - 1 {
                            Button(Tr("下移", "Move Down")) { st.updateWmpLayout(layout.move(p.id, delta: 1)) }
                        }
                    }
                    .font(.caption)
                }
            }
        }
        .navigationTitle(Tr("WMP 布局", "WMP Layout"))
        .toolbar {
            ToolbarItem(placement: .primaryAction) {
                Button(Tr("恢复默认", "Reset")) { st.updateWmpLayout(.default) }
            }
        }
    }

    private func panelTitle(_ id: String) -> String {
        switch id {
        case WmpPanelId.nav: return Tr("导航栏 / 侧栏（WMP 9）", "Navigation Rail (WMP 9)")
        case WmpPanelId.queue: return Tr("播放队列侧栏", "Queue Sidebar")
        case WmpPanelId.meters: return Tr("音频仪表栏", "Audio Meters Bar")
        default: return id
        }
    }
}

struct ImmersivePlayerView: View {
    @EnvironmentObject private var store: PlayerStore
    @State private var showControls = true

    var body: some View {
        ZStack {
            LinearGradient(colors: [Color(hex: 0x101318), Color(hex: 0x060709)], startPoint: .top, endPoint: .bottom)
                .ignoresSafeArea()
            VStack(spacing: 18) {
                if let cover = store.currentTrack.flatMap({ ArtworkCache.shared.cached(for: $0.uri) }) {
                    Image(uiImage: cover)
                        .resizable()
                        .aspectRatio(contentMode: .fit)
                        .frame(maxWidth: 280, maxHeight: 280)
                        .cornerRadius(8)
                        .shadow(radius: 20)
                }
                Text(store.currentTrack?.displayTitle ?? "Old Player")
                    .font(.title2.bold())
                    .foregroundColor(.white)
                Text(store.currentTrack?.displayArtist ?? "")
                    .font(.subheadline)
                    .foregroundColor(Color(hex: 0xB0B8C4))
            }
            .padding(28)

            if showControls {
                VStack {
                    HStack {
                        Spacer()
                        Button(Tr("退出沉浸", "Exit Immersive")) {
                            var n = store.stage5.look
                            n.immersiveMode = false
                            store.stage5.updateLook(n, coverImage: store.currentTrack.flatMap { ArtworkCache.shared.cached(for: $0.uri) })
                        }
                        .font(.footnote.weight(.medium))
                        .foregroundColor(.white)
                        .padding(.horizontal, 12)
                        .padding(.vertical, 6)
                        .background(Color.black.opacity(0.55))
                        .cornerRadius(14)
                    }
                    .padding()
                    Spacer()
                    HStack(spacing: 36) {
                        Button { store.previousTrack() } label: { Image(systemName: "backward.fill").font(.title2).foregroundColor(.white) }
                        Button { store.togglePlayPause() } label: { Image(systemName: store.playbackState == .playing ? "pause.fill" : "play.fill").font(.largeTitle).foregroundColor(.white) }
                        Button { store.nextTrack() } label: { Image(systemName: "forward.fill").font(.title2).foregroundColor(.white) }
                    }
                    .padding(.bottom, 36)
                }
            }
        }
        .contentShape(Rectangle())
        .onTapGesture { showControls.toggle() }
    }
}

struct CommandPaletteView: View {
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.dismiss) private var dismiss
    @State private var query = ""

    private var commands: [(CommandEntry, () -> Void)] {
        var list: [(CommandEntry, () -> Void)] = []
        func add(_ id: String, _ zh: String, _ en: String, _ cz: String, _ ce: String, _ kw: String = "", _ run: @escaping () -> Void) {
            list.append((CommandEntry(id: id, titleZh: zh, titleEn: en, categoryZh: cz, categoryEn: ce, keywords: kw), run))
        }
        add("play", "播放 / 暂停", "Play / Pause", "播放", "Playback", "toggle") { store.togglePlayPause() }
        add("next", "下一首", "Next Song", "播放", "Playback", "skip") { store.nextTrack() }
        add("prev", "上一首", "Previous Song", "播放", "Playback", "back") { store.previousTrack() }
        add("wf", "切换波形进度条", "Toggle Waveform Seek Bar", "外观", "Appearance", "waveform progress") {
            store.stage5.setWaveformSeek(!store.stage5.waveformSeek, currentTrack: store.currentTrack)
        }
        add("meter-off", "关闭仪表", "Hide Meters", "仪表", "Meters", "meter") { store.stage5.setMeterMode(.off) }
        add("meter-vu", "VU 与峰值表", "VU & Peak Meters", "仪表", "Meters", "vu peak db") { store.stage5.setMeterMode(.vuPeak) }
        add("meter-spec", "频谱仪表", "Spectrum Meter", "仪表", "Meters", "spectrum fft") { store.stage5.setMeterMode(.spectrum) }
        add("meter-gram", "声谱图", "Spectrogram", "仪表", "Meters", "spectrogram") { store.stage5.setMeterMode(.spectrogram) }
        add("meter-all", "全部仪表", "All Meters", "仪表", "Meters", "meter dashboard") { store.stage5.setMeterMode(.all) }
        add("dark", "切换深色模式", "Toggle Dark Mode", "外观", "Appearance", "night theme") {
            var n = store.stage5.look; n.darkMode.toggle()
            store.stage5.updateLook(n, coverImage: store.currentTrack.flatMap { ArtworkCache.shared.cached(for: $0.uri) })
        }
        add("immersive", "切换沉浸播放", "Toggle Immersive Mode", "外观", "Appearance", "zen focus") {
            var n = store.stage5.look; n.immersiveMode.toggle()
            store.stage5.updateLook(n, coverImage: store.currentTrack.flatMap { ArtworkCache.shared.cached(for: $0.uri) })
        }
        add("lowspec", "切换低配置模式", "Toggle Low-Spec Mode", "外观", "Appearance", "performance light") {
            var n = store.stage5.look; n.lowSpecMode.toggle()
            store.stage5.updateLook(n, coverImage: store.currentTrack.flatMap { ArtworkCache.shared.cached(for: $0.uri) })
        }
        for s in SkinId.allCases {
            add("skin-\(s.rawValue)", "切换皮肤：\(s.title)", "Switch Skin: \(s.title)", "皮肤", "Skins", "skin theme") {
                store.settings.skin = s
            }
        }
        return list
    }

    var body: some View {
        let all = commands
        let ranked = CommandSearch.rank(all.map(\.0), query: query)
        let map = Dictionary(uniqueKeysWithValues: all.map { ($0.0.id, $0.1) })
        List(ranked) { entry in
            Button {
                map[entry.id]?()
                dismiss()
            } label: {
                HStack {
                    Text(Tr(entry.titleZh, entry.titleEn))
                    Spacer()
                    Text(Tr(entry.categoryZh, entry.categoryEn))
                        .font(.caption)
                        .foregroundColor(.secondary)
                }
            }
        }
        .searchable(text: $query, prompt: Tr("搜索命令…", "Search commands…"))
        .navigationTitle(Tr("命令面板", "Command Palette"))
    }
}
