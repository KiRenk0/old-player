import OldPlayerCore
import SwiftUI

/// Bilingual Settings, 10-band Equalizer, Library Import, Visualizer options, and Local Stats sheet.
struct SettingsSheet: View {
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.dismiss) private var dismiss
    @State private var statsRange: StatsRange = .month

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
                    Button {
                        Task { await store.rescan(force: true) }
                    } label: {
                        Label(Tr("重新扫描曲库", "Rescan Library"), systemImage: "arrow.clockwise")
                    }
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

                    Picker(Tr("响度均衡 (ReplayGain)", "ReplayGain"), selection: Binding(
                        get: { store.settings.replayGainMode },
                        set: { store.settings.replayGainMode = $0 }
                    )) {
                        ForEach(ReplayGainMode.allCases) { m in
                            Text(m.title).tag(m)
                        }
                    }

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

                    if !store.eqPresets.isEmpty {
                        ScrollView(.horizontal, showsIndicators: false) {
                            HStack(spacing: 6) {
                                ForEach(store.eqPresets) { p in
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
                        ForEach(store.vizBook.presets) { p in
                            Text(p.fullName).tag(p.id)
                        }
                    }
                    Toggle(Tr("低清复古画质（省电）", "Low-res Retro Quality (Power Saving)"), isOn: Binding(
                        get: { store.settings.vizLowRes },
                        set: { store.settings.vizLowRes = $0 }
                    ))
                }

                // Lyrics (Opt-in Online)
                Section(Tr("歌词", "Lyrics")) {
                    Toggle(Tr("启用在线歌词查找（LRCLIB）", "Online Lyrics Lookup (LRCLIB)"), isOn: Binding(
                        get: { store.settings.onlineLyricsEnabled },
                        set: { store.settings.onlineLyricsEnabled = $0 }
                    ))
                    Text(Tr("默认关闭。开启后，仅在本地无歌词时向 lrclib.net 发送当前歌曲的标题、艺术家、专辑与时长。", "Off by default. When enabled, sends the track title, artist, album, and duration to lrclib.net only when no local lyrics exist."))
                        .font(.caption)
                        .foregroundColor(.secondary)
                }

                // Local Listening Stats
                Section(Tr("本地听歌统计", "Listening Statistics")) {
                    Picker(Tr("时间范围", "Range"), selection: $statsRange) {
                        ForEach(StatsRange.allCases) { r in
                            Text(r.title).tag(r)
                        }
                    }
                    .pickerStyle(.segmented)

                    let st = store.stats(for: statsRange)
                    HStack {
                        Text(Tr("播放次数", "Plays"))
                        Spacer()
                        Text("\(st.plays)").fontWeight(.semibold)
                    }
                    HStack {
                        Text(Tr("累计时长", "Listening Time"))
                        Spacer()
                        Text(Track.formatTime(ms: st.listenedMs)).fontWeight(.semibold)
                    }
                    if !st.topTracks.isEmpty {
                        Text(Tr("最常播放歌曲", "Top Tracks"))
                            .font(.caption)
                            .foregroundColor(.secondary)
                        ForEach(st.topTracks.prefix(5)) { item in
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
