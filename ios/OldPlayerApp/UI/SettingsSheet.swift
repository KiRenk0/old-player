import OldPlayerCore
import SwiftUI

/// Bilingual Settings, 10-band Equalizer, Library Import, Visualizer options, and Local Stats sheet.
struct SettingsSheet: View {
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.dismiss) private var dismiss
    @State private var statsRange: LocalStatsRange = .days30

    var body: some View {
        NavigationStack {
            Form {
                // Appearance & Language
                Section(Tr("外观与语言", "Appearance & Language")) {
                    Picker(Tr("皮肤", "Skin"), selection: Binding(
                        get: { store.settings.skin },
                        set: { store.settings.skin = $0 }
                    )) {
                        ForEach(SkinId.allCases) { s in
                            Text(s.title).tag(s)
                        }
                    }

                    Toggle(Tr("使用英文界面 (English)", "English Interface"), isOn: Binding(
                        get: { store.settings.isEnglish },
                        set: { store.settings.isEnglish = $0 }
                    ))

                    NavigationLink {
                        AppearanceSettingsView()
                    } label: {
                        Label(Tr("仪表、布局与可选外观", "Meters, Layout & Appearance"), systemImage: "slider.horizontal.3")
                    }

                    if !store.pluginManager.allThemes.isEmpty {
                        Picker(Tr("插件皮肤主题", "Plugin Skin Theme"), selection: Binding(
                            get: { store.settings.activePluginThemeId },
                            set: { store.settings.activePluginThemeId = $0 }
                        )) {
                            Text(Tr("无（使用默认配色）", "None (Default)")).tag("")
                            ForEach(store.pluginManager.allThemes) { th in
                                Text(th.displayName).tag(th.id)
                            }
                        }
                    }
                }

                // CarPlay / CarLife
                Section(Tr("车载界面 (CarPlay / 车载音频)", "Car Interface (CarPlay / Car Audio)")) {
                    Toggle(Tr("连接 CarPlay / 车载音频时自动启用车载界面", "Auto-launch car UI on CarPlay / Car Audio"), isOn: Binding(
                        get: { store.settings.autoCarMode },
                        set: { store.settings.autoCarMode = $0 }
                    ))
                    Button {
                        if store.isCarModeActive {
                            store.exitCarMode()
                        } else {
                            store.enterCarMode()
                        }
                        dismiss()
                    } label: {
                        Label(
                            store.isCarModeActive
                                ? Tr("退出车载界面预览", "Exit Car UI Preview")
                                : Tr("预览「\(store.settings.skin.title)」车载界面", "Preview \"\(store.settings.skin.title)\" Car UI"),
                            systemImage: "car.fill"
                        )
                    }
                    Text(Tr("车机屏幕使用符合 Apple CarPlay 音频规范的系统原生模板（立即收听专辑封面架、资料库、播放列表、待播清单与倍速/收藏/随机/循环控制）；iPhone 端车载界面不是独立皮肤，连接后自动适配当前所选皮肤风格。真车 CarPlay 需使用获批 com.apple.developer.carplay-audio 权限的签名证书（见 ios/OldPlayerApp/OldPlayer.carplay.entitlements）。", "The vehicle screen uses Apple HIG-compliant CarPlay Audio templates (Listen Now album shelf, Library, Playlists, Up Next, plus Shuffle/Repeat/Favorite/Playback Rate controls). The companion iPhone Car UI is not a separate skin—it automatically matches your currently selected skin. Real-vehicle CarPlay requires signing with com.apple.developer.carplay-audio (see ios/OldPlayerApp/OldPlayer.carplay.entitlements)."))
                        .font(.caption)
                        .foregroundColor(.secondary)
                }

                // Music Library
                Section(Tr("音乐曲库", "Music Library")) {
                    HStack {
                        Text(Tr("歌曲总数", "Total tracks"))
                        Spacer()
                        Text("\(store.tracks.count)")
                            .foregroundColor(.secondary)
                    }
                    Button {
                        dismiss()
                        store.showFolderImporter = true
                    } label: {
                        Label(Tr("导入音乐文件夹", "Import Music Folder"), systemImage: "folder.badge.plus")
                    }
                    Button {
                        dismiss()
                        store.showFileImporter = true
                    } label: {
                        Label(Tr("导入音频文件", "Import Audio Files"), systemImage: "doc.badge.plus")
                    }
                    NavigationLink {
                        StreamingDownloadsView()
                    } label: {
                        Label(Tr("导入流媒体下载的歌曲", "Import Streaming Downloads"), systemImage: "square.and.arrow.down.on.square")
                    }
                    Button {
                        Task { await store.rescan(force: true) }
                    } label: {
                        Label(Tr("重新扫描曲库", "Rescan Library"), systemImage: "arrow.clockwise")
                    }
                    NavigationLink { LibraryRulesView() } label: {
                        Label(Tr("曲库显示", "Library Display"), systemImage: "line.3.horizontal.decrease.circle")
                    }

                    Toggle(Tr("同步系统媒体库（iPhone 音乐）", "Sync System Media Library"), isOn: Binding(
                        get: { store.settings.mediaLibrarySyncEnabled },
                        set: { enabled in
                            if enabled {
                                Task { await store.syncMediaLibrary(enableIfNeeded: true) }
                            } else {
                                store.disableMediaLibrarySync()
                            }
                        }
                    ))

                    if store.settings.mediaLibrarySyncEnabled {
                        Toggle(Tr("同步系统播放列表", "Sync System Playlists"), isOn: Binding(
                            get: { store.settings.syncMediaLibraryPlaylists },
                            set: { store.settings.syncMediaLibraryPlaylists = $0 }
                        ))
                        Toggle(Tr("包含 iCloud / Apple Music 云端曲目", "Include iCloud / Apple Music Cloud Items"), isOn: Binding(
                            get: { store.settings.includeCloudMediaItems },
                            set: { store.settings.includeCloudMediaItems = $0 }
                        ))
                        Button {
                            Task { await store.syncMediaLibrary() }
                        } label: {
                            HStack {
                                Label(Tr("立即同步系统媒体库", "Sync System Media Library Now"), systemImage: "music.quarternote.3")
                                Spacer()
                                if store.isSyncingMediaLibrary {
                                    ProgressView()
                                }
                            }
                        }
                        .disabled(store.isSyncingMediaLibrary)
                        Button(Tr("清空媒体库音频缓存", "Clear Media Library Audio Cache"), role: .destructive) {
                            Task {
                                await MediaLibraryAudioCache.shared.clearCache()
                                store.toast(Tr("已清空媒体库音频缓存", "Cleared Media Library audio cache"))
                            }
                        }
                    }

                    if let status = store.mediaLibraryStatusText {
                        Text(status)
                            .font(.caption)
                            .foregroundColor(.secondary)
                    }
                    Text(Tr("本地同步的非 DRM 音乐通过 AVAudioEngine 播放（支持 EQ、AutoEq、响度均衡、交叉淡入淡出与 Metal 可视化）；受版权保护的 Apple Music / iCloud 曲目自动回退至系统音乐引擎播放。", "Local non-DRM synced songs play through AVAudioEngine (full EQ, AutoEq, ReplayGain, crossfade, and Metal visuals); FairPlay DRM / Apple Music cloud tracks automatically fall back to Apple's system player."))
                        .font(.caption)
                        .foregroundColor(.secondary)
                    let folders = store.importedFolderNames()
                    if !folders.isEmpty {
                        ForEach(Array(folders.enumerated()), id: \.offset) { idx, name in
                            HStack {
                                Image(systemName: "folder")
                                    .foregroundColor(.secondary)
                                Text(name)
                                    .lineLimit(1)
                                Spacer()
                                Button(Tr("移除", "Remove"), role: .destructive) {
                                    store.removeImportedFolder(at: idx)
                                }
                                .font(.caption)
                            }
                        }
                    }
                }

                // Audio & Playback
                Section(Tr("播放与音效", "Audio & Playback")) {
                    HStack {
                        Text(Tr("播放速度", "Playback Speed"))
                        Spacer()
                        Text(String(format: "%.2fx", store.settings.playbackSpeed))
                            .foregroundColor(.secondary)
                    }
                    Slider(value: Binding(
                        get: { store.settings.playbackSpeed },
                        set: { store.setPlaybackSpeed($0) }
                    ), in: 0.5...2.0, step: 0.05)

                    NavigationLink { EffectsView(sound: store.sound) } label: {
                        Label(Tr("音效：效果链与预设", "Effects: Chain & Presets"), systemImage: "slider.horizontal.3")
                    }
                    NavigationLink { PlaybackView(sound: store.sound) } label: {
                        Label(Tr("播放：衔接、音高、续播、书签", "Playback: Joins, Pitch, Places, Bookmarks"), systemImage: "repeat")
                    }

                    Picker(Tr("响度均衡 (ReplayGain)", "ReplayGain"), selection: Binding(
                        get: { store.settings.replayGainMode },
                        set: { store.settings.replayGainMode = $0 }
                    )) {
                        ForEach(ReplayGainMode.allCases) { m in
                            Text(m.title).tag(m)
                        }
                    }

                    VStack(spacing: 4) {
                        HStack {
                            Text(Tr("响度前级增益", "ReplayGain Preamp"))
                            Spacer()
                            Text(String(format: "%+.1f dB", store.settings.replayGainPreampDb))
                                .foregroundColor(.secondary)
                                .monospacedDigit()
                        }
                        Slider(value: Binding(
                            get: { store.settings.replayGainPreampDb },
                            set: {
                                store.settings.replayGainPreampDb = $0
                                store.audio.applyReplayGainPreamp(db: $0)
                            }
                        ), in: -6...6, step: 0.5)
                    }

                    Toggle(isOn: Binding(get: { store.settings.smartMix }, set: {
                        store.settings.smartMix = $0
                        store.audio.applySmartMix($0)
                    })) {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(Tr("智能过渡", "Smart transitions"))
                            Text(Tr("按节拍、调性和人声把两首歌接在一起", "Songs are joined by beat, key and voice")).font(.caption).foregroundColor(.secondary)
                        }
                    }

                    if !store.settings.smartMix { VStack(spacing: 4) {
                        HStack {
                            Text(Tr("交叉淡入淡出 (Crossfade)", "Crossfade"))
                            Spacer()
                            Text(store.settings.crossfadeSeconds > 0.1
                                ? String(format: "%.1f s", store.settings.crossfadeSeconds)
                                : Tr("关闭（无缝播放）", "Off (Gapless)"))
                                .foregroundColor(.secondary)
                                .monospacedDigit()
                        }
                        Slider(value: Binding(
                            get: { store.settings.crossfadeSeconds },
                            set: {
                                store.settings.crossfadeSeconds = $0
                                store.audio.applyCrossfade(seconds: $0)
                            }
                        ), in: 0...8, step: 0.5)
                    } }

                    Button {
                        Task { await store.measureLibraryLoudness() }
                    } label: {
                        HStack {
                            Label(Tr("测量曲库响度 (EBU R128)", "Measure Library Loudness (EBU R128)"), systemImage: "waveform.path")
                            Spacer()
                            if store.isMeasuringLoudness {
                                ProgressView()
                            }
                        }
                    }
                    .disabled(store.isMeasuringLoudness)

                    HStack {
                        Text(Tr("睡眠定时", "Sleep Timer"))
                        Spacer()
                        Text(store.sleepText)
                            .foregroundColor(.secondary)
                    }
                    HStack(spacing: 8) {
                        Button(Tr("关闭", "Off")) { store.cancelSleepTimer() }
                        Button("15m") { store.setSleepMinutes(15) }
                        Button("30m") { store.setSleepMinutes(30) }
                        Button("60m") { store.setSleepMinutes(60) }
                        Button(Tr("播完这首", "End")) { store.setSleepAfterCurrentTrack() }
                    }
                    .buttonStyle(.bordered)
                    .font(.caption)

                    Toggle(Tr("iPod 转盘滴答振动", "iPod Clicker Haptics"), isOn: Binding(
                        get: { store.settings.wheelClicks },
                        set: { store.settings.wheelClicks = $0 }
                    ))
                    if store.settings.wheelClicks {
                        VStack(spacing: 4) {
                            HStack {
                                Text(Tr("转盘震动强度", "Click Wheel Haptic Intensity"))
                                Spacer()
                                Text("\(Int((store.settings.wheelHapticIntensity * 100).rounded()))%")
                                    .foregroundColor(.secondary)
                                    .monospacedDigit()
                            }
                            Slider(value: Binding(
                                get: { store.settings.wheelHapticIntensity },
                                set: { val in
                                    let snapped = (val * 20.0).rounded() / 20.0
                                    let changed = abs(snapped - store.settings.wheelHapticIntensity) >= 0.001
                                    store.settings.wheelHapticIntensity = snapped
                                    if changed {
                                        WheelHaptics.shared.fireTick(intensity: snapped)
                                    }
                                }
                            ), in: 0.05...1.0, step: 0.05)
                        }
                    }
                }

                // 10-band Equalizer
                Section(Tr("10 段均衡器", "10-Band Equalizer")) {
                    Toggle(Tr("启用均衡器", "Enable Equalizer"), isOn: Binding(
                        get: { store.settings.eqEnabled },
                        set: {
                            store.settings.eqEnabled = $0
                            store.updateEq()
                        }
                    ))

                    if !store.allEqPresets.isEmpty {
                        ScrollView(.horizontal, showsIndicators: false) {
                            HStack(spacing: 6) {
                                ForEach(store.allEqPresets) { p in
                                    Button(p.title) {
                                        store.applyEqPreset(p)
                                    }
                                    .buttonStyle(.bordered)
                                    .tint(store.settings.eqPresetId == p.id ? .accentColor : .secondary)
                                    .font(.caption)
                                }
                            }
                        }
                    }

                    VStack(spacing: 4) {
                        HStack {
                            Text(Tr("前级增益", "Preamp"))
                                .font(.caption)
                            Spacer()
                            Text(String(format: "%+.1f dB", store.settings.eqPreampDb))
                                .font(.caption.monospacedDigit())
                        }
                        Slider(value: Binding(
                            get: { store.settings.eqPreampDb },
                            set: {
                                store.settings.eqPreampDb = $0
                                store.updateEq()
                            }
                        ), in: -12...12, step: 0.5)
                    }

                    ForEach(0..<Equalizer.bands, id: \.self) { idx in
                        HStack(spacing: 8) {
                            Text(formatFreq(Equalizer.frequencies[idx]))
                                .font(.caption2.monospacedDigit())
                                .frame(width: 44, alignment: .leading)
                            Slider(value: Binding(
                                get: { idx < store.settings.eqGains.count ? store.settings.eqGains[idx] : 0 },
                                set: { val in
                                    var copy = store.settings.eqGains
                                    while copy.count < Equalizer.bands { copy.append(0) }
                                    copy[idx] = val
                                    store.settings.eqGains = copy
                                    store.settings.eqPresetId = "custom"
                                    store.updateEq()
                                }
                            ), in: -12...12, step: 0.5)
                            Text(String(format: "%+.1f", idx < store.settings.eqGains.count ? store.settings.eqGains[idx] : 0))
                                .font(.caption2.monospacedDigit())
                                .frame(width: 34, alignment: .trailing)
                        }
                    }
                }

                // Visualizer
                Section(Tr("可视化效果", "Visualizations")) {
                    Picker(Tr("预设", "Preset"), selection: Binding(
                        get: { store.settings.vizPresetId },
                        set: { store.settings.vizPresetId = $0 }
                    )) {
                        ForEach(store.allVizPresets) { p in
                            Text(p.fullName).tag(p.id)
                        }
                    }
                    Toggle(Tr("低清复古画质（省电）", "Low-res Retro Quality (Power Saving)"), isOn: Binding(
                        get: { store.settings.vizLowRes },
                        set: { store.settings.vizLowRes = $0 }
                    ))
                }

                // Lyrics (Opt-in Online)
                Section(Tr("歌词与唱歌", "Lyrics & Sing")) {
                    Toggle(Tr("歌词下显示读音（罗马音、拼音等，本机生成）", "Pronunciation under the lyrics, made on this device"), isOn: Binding(get: { store.settings.showReading }, set: { store.settings.showReading = $0 }))
                    Toggle(Tr("歌词下显示翻译", "Translation under the lyrics"), isOn: Binding(get: { store.settings.showTranslation }, set: { store.settings.showTranslation = $0 }))
                    Toggle(Tr("中文歌词也标拼音", "Pinyin for Chinese lyrics too"), isOn: Binding(get: { store.settings.chineseReading }, set: { store.setChineseReading($0) }))
                    Toggle(Tr("唱歌：实时分离人声", "Sing: separate the vocals while playing"), isOn: Binding(
                        get: { store.singEnabled },
                        set: { store.setSing(enabled: $0) }
                    ))
                    HStack {
                        Text(Tr("人声音量", "Volume of the vocals"))
                        Slider(value: Binding(
                            get: { Double(store.settings.singVocalLevel) },
                            set: { store.setSing(enabled: store.singEnabled, vocalLevel: Float($0)) }
                        ), in: 0...1)
                        Text("\(Int((store.settings.singVocalLevel * 100).rounded()))%").monospacedDigit().foregroundColor(.secondary)
                    }
                    Button {
                        dismiss()
                        store.showSelfieSing = true
                    } label: {
                        Label(Tr("Selfie Sing：对着镜头唱，录成短片", "Selfie Sing: sing to the camera and record a clip"), systemImage: "camera")
                    }
                    NavigationLink { LyricLookView(desk: store.desk) } label: {
                        Label(Tr("歌词外观、锁屏和蓝牙歌词", "Lyric Look, Lock Screen & Bluetooth"), systemImage: "textformat.size")
                    }
                    Toggle(Tr("启用在线歌词查找（LRCLIB）", "Online Lyrics Lookup (LRCLIB)"), isOn: Binding(
                        get: { store.settings.onlineLyricsEnabled },
                        set: { store.settings.onlineLyricsEnabled = $0 }
                    ))
                    Toggle(Tr("启用在线封面查找", "Online Cover Lookup"), isOn: Binding(
                        get: { store.settings.onlineCoversEnabled },
                        set: { store.settings.onlineCoversEnabled = $0 }
                    ))
                    Text(Tr("默认关闭。开启后，仅在本地无歌词时向 lrclib.net 发送当前歌曲的标题、艺术家、专辑与时长。", "Off by default. When enabled, sends the track title, artist, album, and duration to lrclib.net only when no local lyrics exist."))
                        .font(.caption)
                        .foregroundColor(.secondary)
                }

                // Phase 2 Tools & Cloud Services
                Section(Tr("高级功能与云服务", "Tools & Cloud Services")) {
                    NavigationLink { SmartPlaylistsView() } label: {
                        Label(Tr("智能播放列表", "Smart Playlists"), systemImage: "sparkles")
                    }
                    NavigationLink { YearReportView() } label: {
                        Label(Tr("听歌年报", "Year Report"), systemImage: "chart.bar.xaxis")
                    }
                    NavigationLink { NetworkSourcesView() } label: {
                        Label(Tr("网络曲库（WebDAV / Subsonic）", "Network Library (WebDAV / Subsonic)"), systemImage: "server.rack")
                    }
                    NavigationLink { WebDavSyncView() } label: {
                        Label(Tr("WebDAV 跨设备同步", "WebDAV Sync"), systemImage: "arrow.triangle.2.circlepath")
                    }
                    NavigationLink { LastFmView() } label: {
                        Label("Last.fm", systemImage: "waveform.badge.plus")
                    }
                    NavigationLink { PluginsView() } label: {
                        Label(Tr("插件（JavaScriptCore）", "Plugins (JavaScriptCore)"), systemImage: "puzzlepiece.extension")
                    }
                    NavigationLink { CastSheetView() } label: {
                        Label(Tr("投送 (AirPlay 2 / DLNA)", "Cast (AirPlay 2 / DLNA)"), systemImage: "airplayaudio")
                    }
                    NavigationLink { RadioPodcastView() } label: {
                        Label(Tr("网络电台与播客", "Radio & Podcasts"), systemImage: "dot.radiowaves.left.and.right")
                    }
                    NavigationLink { UpnpMediaView() } label: {
                        Label("UPnP / DLNA", systemImage: "externaldrive.connected.to.line.below")
                    }
                    NavigationLink { LanRemoteView() } label: {
                        Label(Tr("局域网遥控与共享", "LAN Remote & Share"), systemImage: "wifi")
                    }
                    NavigationLink { ListenBrainzView() } label: {
                        Label("ListenBrainz", systemImage: "ear.badge.waveform")
                    }
                    NavigationLink { AuV3PluginsView() } label: {
                        Label(Tr("AUv3 音效插件", "AUv3 Effect Plugins"), systemImage: "waveform.and.magnifyingglass")
                    }
                    NavigationLink { BackupAndToolsView() } label: {
                        Label(Tr("备份 / M3U / 查重 / AutoEq / 日志", "Backup / M3U / Duplicates / AutoEq / Logs"), systemImage: "wrench.and.screwdriver")
                    }
                }

                // Local Listening Stats
                Section(Tr("本地听歌统计", "Listening Statistics")) {
                    Picker(Tr("时间范围", "Range"), selection: $statsRange) {
                        ForEach(LocalStatsRange.allCases) { r in
                            Text(r.title).tag(r)
                        }
                    }
                    .pickerStyle(.segmented)

                    let st = store.localStats(for: statsRange)
                    HStack {
                        Text(Tr("本时段播放 / 总播放", "Period / All-Time Plays"))
                        Spacer()
                        Text("\(st.periodPlays) / \(st.allTimePlays)").fontWeight(.semibold)
                    }
                    HStack {
                        Text(Tr("累计时长", "Listening Time"))
                        Spacer()
                        Text(Track.formatTime(ms: st.periodMs)).fontWeight(.semibold)
                    }
                    HStack {
                        Text(Tr("活跃天数 / 曲目 / 艺术家", "Days / Tracks / Artists"))
                        Spacer()
                        Text("\(st.activeDays) / \(st.uniqueTracks) / \(st.uniqueArtists)")
                            .font(.subheadline.weight(.semibold))
                    }
                    if !st.topSongs.isEmpty {
                        Text(Tr("最常播放歌曲", "Top Songs"))
                            .font(.caption)
                            .foregroundColor(.secondary)
                        ForEach(st.topSongs.prefix(5)) { item in
                            HStack {
                                Text(item.name).lineLimit(1)
                                Spacer()
                                Text("\(item.plays)").foregroundColor(.secondary)
                            }
                            .font(.subheadline)
                        }
                    }
                    if !st.topArtists.isEmpty {
                        Text(Tr("最常播放艺术家", "Top Artists"))
                            .font(.caption)
                            .foregroundColor(.secondary)
                        ForEach(st.topArtists.prefix(5)) { item in
                            HStack {
                                Text(item.name).lineLimit(1)
                                Spacer()
                                Text("\(item.plays)").foregroundColor(.secondary)
                            }
                            .font(.subheadline)
                        }
                    }
                    if !st.topAlbums.isEmpty {
                        Text(Tr("最常播放专辑", "Top Albums"))
                            .font(.caption)
                            .foregroundColor(.secondary)
                        ForEach(st.topAlbums.prefix(5)) { item in
                            HStack {
                                Text(item.name).lineLimit(1)
                                Spacer()
                                Text("\(item.plays)").foregroundColor(.secondary)
                            }
                            .font(.subheadline)
                        }
                    }
                    if !st.topGenres.isEmpty {
                        Text(Tr("最常播放流派", "Top Genres"))
                            .font(.caption)
                            .foregroundColor(.secondary)
                        ForEach(st.topGenres.prefix(5)) { item in
                            HStack {
                                Text(item.name).lineLimit(1)
                                Spacer()
                                Text("\(item.plays)").foregroundColor(.secondary)
                            }
                            .font(.subheadline)
                        }
                    }
                }

                Section(Tr("文件工具", "File Tools")) {
                    NavigationLink(Tr("检查全部本地文件", "Check All Local Files")) {
                        AudioCheckView(songs: store.tracks.filter { $0.uri.hasPrefix("file://") }, desk: store.fileDesk)
                    }
                    NavigationLink(Tr("第三方许可", "Third-Party Licences")) {
                        ScrollView {
                            if let url = Bundle.main.url(forResource: "licences", withExtension: "txt"), let text = try? String(contentsOf: url, encoding: .utf8) {
                                Text(verbatim: text).font(.caption).padding().textSelection(.enabled)
                            }
                        }
                    }
                }
                // Updates & About
                Section(Tr("版本与更新", "Version & Updates")) {
                    let curVer = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "1.9.2"
                    HStack {
                        Text(Tr("当前版本", "Current Version"))
                        Spacer()
                        Text("v\(curVer)").foregroundColor(.secondary)
                    }
                    Toggle(Tr("启动时自动检查更新", "Auto-Check for Updates on Launch"), isOn: Binding(
                        get: { store.settings.autoCheckUpdates },
                        set: { store.settings.autoCheckUpdates = $0 }
                    ))
                    Text(Tr("默认关闭。开启后，每次启动时仅向 api.github.com 查询最新版本号，不发送个人或曲库信息。", "Off by default. When enabled, queries api.github.com on launch for the latest version number; no personal or library data is sent."))
                        .font(.caption)
                        .foregroundColor(.secondary)
                    Button {
                        Task { await store.checkForUpdates() }
                    } label: {
                        Label(Tr("检查更新", "Check for Updates"), systemImage: "arrow.down.circle")
                    }
                    if let msg = store.updateStatusMessage {
                        Text(msg)
                            .font(.caption)
                            .foregroundColor(.secondary)
                    }
                    if let rel = store.latestRelease, let url = URL(string: rel.page) {
                        Link(Tr("打开下载页面 (v\(rel.version))", "Open Release Page (v\(rel.version))"), destination: url)
                            .font(.caption)
                    }
                }
            }
            .navigationTitle(Tr("设置", "Settings"))
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button(Tr("完成", "Done")) { dismiss() }
                }
            }
        }
    }

    private func formatFreq(_ hz: Double) -> String {
        if hz >= 1000 {
            return "\(Int(hz / 1000))k"
        }
        return "\(Int(hz.rounded()))"
    }
}
