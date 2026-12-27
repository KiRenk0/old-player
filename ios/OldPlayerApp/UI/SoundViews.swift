import OldPlayerCore
import SwiftUI
import UniformTypeIdentifiers

/// The chain of effects from first to last, and what is kept of it.
struct EffectsView: View {
    @EnvironmentObject private var store: PlayerStore
    @ObservedObject var sound: SoundBook
    @State private var naming = false
    @State private var name = ""
    @State private var picking = false
    @State private var impulseFor = 0

    var body: some View {
        Form {
            Section {
                let used = sound.presetInUse?.name
                Menu {
                    ForEach(sound.presets) { p in
                        Button { sound.use(p) } label: { if p.name == used { Label(p.name, systemImage: "checkmark") } else { Text(p.name) } }
                    }
                } label: {
                    row(Tr("预设", "Preset"), used ?? Tr("自定义", "Custom"))
                }
                .disabled(sound.presets.isEmpty)
                Button(Tr("把现在的音效存为预设…", "Save the present sound…")) {
                    name = used ?? ""
                    naming = true
                }
                if let used { Button(Tr("删除“\(used)”", "Delete “\(used)”"), role: .destructive) { sound.delete(used) } }
                if !sound.device.id.isEmpty {
                    Picker(Tr("用“\(sound.device.name)”播放时换用", "When playing on “\(sound.device.name)”, use"), selection: Binding(
                        get: { store.settings.deviceSounds[sound.device.id] ?? "" },
                        set: { sound.usePreset($0.isEmpty ? nil : $0, for: sound.device) }
                    )) {
                        Text(Tr("不自动切换", "No change")).tag("")
                        ForEach(sound.presets) { Text($0.name).tag($0.name) }
                    }
                }
            } footer: {
                Text(Tr("预设包含下面整条链和两个均衡器。切换到指定了预设的设备时自动换用。", "A preset holds the chain below and both equalisers. It comes on by itself with the device it is chosen for."))
            }

            ForEach(Array(sound.effects.enumerated()), id: \.offset) { i, e in
                Section { effect(i, e) }
            }

            Section {
                Menu(Tr("添加效果…", "Add an effect…")) {
                    ForEach(EffectKind.allCases.filter { !$0.isFixed }, id: \.self) { k in
                        Button(k.title) { rearrange { $0.append(EffectSpec(k)) } }
                    }
                }
                .disabled(sound.effects.count >= EffectBook.most)
            } footer: {
                Text(Tr("声音从上到下依次经过这些效果。受保护的 Apple Music 歌曲由系统播放，不经过这里。", "The sound passes these from top to bottom. Protected Apple Music songs are played by the system and do not pass here."))
            }
        }
        .navigationTitle(Tr("音效", "Effects"))
        .navigationBarTitleDisplayMode(.inline)
        .alert(Tr("存为音效预设", "Save as Sound Preset"), isPresented: $naming) {
            TextField(Tr("名称", "Name"), text: $name)
            Button(Tr("取消", "Cancel"), role: .cancel) {}
            Button(Tr("完成", "Done")) {
                let answer = name.trimmingCharacters(in: .whitespacesAndNewlines)
                if !answer.isEmpty { sound.keep(answer) }
            }
        } message: {
            Text(Tr("同名的预设会被替换。", "A preset of the same name is replaced."))
        }
        .fileImporter(isPresented: $picking, allowedContentTypes: [.audio]) { result in
            if case .success(let url) = result { sound.importImpulse(from: url, at: impulseFor) }
        }
    }

    @ViewBuilder
    private func effect(_ i: Int, _ e: EffectSpec) -> some View {
        Toggle(e.kind.title, isOn: Binding(
            get: { e.kind == .equalizer ? store.settings.eqEnabled : e.kind == .parametric ? store.settings.parametricEqEnabled : e.on },
            set: { on in
                switch e.kind {
                case .equalizer:
                    store.settings.eqEnabled = on
                    store.updateEq()
                case .parametric:
                    store.applyAutoEq(text: store.settings.parametricEqText, enabled: on)
                default:
                    change(i) { $0.on = on }
                }
            }
        ))
        if e.on && !e.kind.isFixed {
            if e.kind == .convolution {
                Button {
                    impulseFor = i
                    picking = true
                } label: {
                    row(Tr("脉冲响应", "Impulse response"), e.file.isEmpty ? Tr("还没有选择，不起作用", "none chosen, does nothing") : SoundBook.hasImpulse(e.file) ? e.file : Tr("找不到 \(e.file)", "\(e.file) is missing"))
                }
            }
            ForEach(e.kind.values) { v in
                if v.isSwitch {
                    Toggle(v.label, isOn: Binding(get: { e[v.name] >= 0.5 }, set: { on in change(i) { $0 = $0.with(v.name, on ? 1 : 0) } }))
                } else {
                    VStack(spacing: 2) {
                        row(v.label, String(format: "%g", e[v.name]) + (v.unit == "%" || v.unit.hasPrefix(":") ? v.unit : " " + v.unit))
                            .accessibilityHidden(true)
                        Slider(value: Binding(
                            get: { e[v.name] },
                            set: { x in change(i, keep: false) { $0 = $0.with(v.name, (x / v.step).rounded() * v.step) } }
                        ), in: v.least...v.most) { moving in
                            if !moving { sound.setEffects(sound.effects) }
                        }
                        .accessibilityLabel(v.label)
                    }
                }
            }
            if e.kind == .channels { Button(Tr("合成单声道", "Make it mono")) { change(i) { $0 = $0.with("width", 0) } } }
        }
        HStack {
            Button(Tr("上移", "Up")) { rearrange { $0.swapAt(i, i - 1) } }.disabled(i == 0)
            Button(Tr("下移", "Down")) { rearrange { $0.swapAt(i, i + 1) } }.disabled(i >= sound.effects.count - 1)
            Spacer()
            if !e.kind.isFixed { Button(Tr("移除", "Remove"), role: .destructive) { rearrange { $0.remove(at: i) } } }
        }
        .buttonStyle(.borderless)
        .font(.subheadline)
    }

    private func row(_ label: String, _ value: String) -> some View {
        HStack {
            Text(label)
            Spacer()
            Text(value).foregroundColor(.secondary).monospacedDigit().multilineTextAlignment(.trailing)
        }
    }

    private func change(_ i: Int, keep: Bool = true, _ act: (inout EffectSpec) -> Void) {
        guard sound.effects.indices.contains(i) else { return }
        var chain = sound.effects
        act(&chain[i])
        sound.setEffects(chain, keep: keep)
    }

    private func rearrange(_ act: (inout [EffectSpec]) -> Void) {
        var chain = sound.effects
        act(&chain)
        sound.setEffects(chain)
    }
}

/// How songs follow each other, where they begin, and what happens to the sound on its way.
struct PlaybackView: View {
    @EnvironmentObject private var store: PlayerStore
    @ObservedObject var sound: SoundBook

    var body: some View {
        Form {
            Section {
                Toggle(Tr("专辑里前后相接的歌曲不淡化", "No crossfade between songs of an album that follow each other"), isOn: Binding(
                    get: { store.settings.smartCrossfade }, set: { store.settings.smartCrossfade = $0; sound.applyTransitions() }))
                Picker(Tr("暂停、停止和跳转时淡入淡出", "Fade when pausing, stopping and jumping"), selection: Binding(
                    get: { store.settings.fadeMs }, set: { store.settings.fadeMs = $0; sound.applyTransitions() })) {
                    Text(Tr("关闭", "Off")).tag(0)
                    ForEach([100, 200, 300, 500, 1000, 2000], id: \.self) { ms in Text(String(format: "%g ", Double(ms) / 1000) + Tr("秒", "s")).tag(ms) }
                }
                Toggle(Tr("跳过静音", "Skip silence"), isOn: Binding(
                    get: { store.settings.skipSilence }, set: { store.settings.skipSilence = $0; sound.applyTransitions() }))
            } footer: {
                Text(Tr("跳过静音会缩短歌曲开头、结尾和中间的长段静音。", "Skipping silence shortens long silence at the beginning, at the end and within songs."))
            }
            Section {
                Stepper(value: Binding(get: { store.settings.pitchSemitones }, set: { store.setPitch($0) }), in: -12...12, step: 1) {
                    Text(Tr("音高：", "Pitch: ") + (store.settings.pitchSemitones == 0 ? Tr("原来的音高", "original") : String(format: "%+g ", store.settings.pitchSemitones) + Tr("半音", "semitones")))
                }
                Picker(Tr("音量上限", "Volume limit"), selection: Binding(
                    get: { Int((store.settings.volumeLimit * 100).rounded()) }, set: { store.settings.volumeLimit = Double($0) / 100; store.setVolume(store.settings.volume) })) {
                    Text(Tr("不限制", "No limit")).tag(100)
                    ForEach([90, 80, 70, 60, 50, 40, 30], id: \.self) { Text("\($0)%").tag($0) }
                }
            }
            Section {
                Picker(Tr("从上次停下的地方接着播放", "Go on where a song was left"), selection: Binding(
                    get: { store.settings.rememberPlaces }, set: { store.settings.rememberPlaces = $0 })) {
                    ForEach(PlaceMemory.allCases) { Text($0.title).tag($0) }
                }
                Toggle(Tr("播放跟随光标", "Playback follows the cursor"), isOn: Binding(
                    get: { store.settings.followCursor }, set: { store.settings.followCursor = $0; sound.setCursor(nil) }))
                Menu { LoopMenu(sound: sound) } label: {
                    HStack {
                        Text(Tr("片段循环 (A-B)", "Repeat a passage (A-B)"))
                        Spacer()
                        Text(sound.loopText).foregroundColor(.secondary).monospacedDigit()
                    }
                }
                NavigationLink(Tr("书签", "Bookmarks")) { BookmarksView(sound: sound) }
            } footer: {
                Text(Tr("播放跟随光标用于转盘皮肤：转盘停在哪首歌上，下一首就放哪首。", "Playback follows the cursor in the click wheel skin: the song the wheel rests on is played next."))
            }
            Section(Tr("信号路径", "Signal Path")) {
                TimelineView(.periodic(from: .now, by: 1)) { _ in
                    Text(sound.path.joined(separator: "\n")).font(.footnote)
                }
            }
        }
        .navigationTitle(Tr("播放", "Playback"))
        .navigationBarTitleDisplayMode(.inline)
    }
}

/// The passage that is repeated, and the bookmarks of the song being played.
struct LoopMenu: View {
    @ObservedObject var sound: SoundBook

    var body: some View {
        Button { sound.markLoopStart() } label: { Label(Tr("从这里开始循环 (A)", "Repeat from Here (A)"), systemImage: "a.circle") }
        Button { sound.markLoopEnd() } label: { Label(Tr("循环到这里 (B)", "Repeat up to Here (B)"), systemImage: "b.circle") }
        if sound.loop != nil {
            Button { sound.clearLoop() } label: { Label(Tr("取消循环", "Stop Repeating"), systemImage: "xmark.circle") }
        }
    }
}

struct BookmarkMenu: View {
    @EnvironmentObject private var store: PlayerStore
    @ObservedObject var sound: SoundBook

    var body: some View {
        Button { sound.addBookmark() } label: { Label(Tr("在这里加书签", "Bookmark This Place"), systemImage: "bookmark") }
        ForEach(sound.bookmarks.filter { $0.trackId == store.currentTrack?.id }.prefix(12)) { b in
            Button("\(Track.formatTime(ms: b.positionMs))  \(b.name)") { sound.open(b) }
        }
    }
}

struct BookmarksView: View {
    @EnvironmentObject private var store: PlayerStore
    @ObservedObject var sound: SoundBook
    @State private var renaming: Bookmark?
    @State private var name = ""

    var body: some View {
        let songs = Dictionary(store.everyTrack.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
        let groups = Dictionary(grouping: sound.bookmarks.filter { songs[$0.trackId] != nil }, by: \.trackId)
            .sorted { (songs[$0.key]?.displayTitle ?? "").localizedStandardCompare(songs[$1.key]?.displayTitle ?? "") == .orderedAscending }
        List {
            if let t = store.currentTrack, t.id > 0 {
                Button(Tr("在“\(t.displayTitle)”现在的位置加书签", "Bookmark “\(t.displayTitle)” at this place")) { sound.addBookmark() }
            }
            if groups.isEmpty { Text(Tr("还没有书签。", "No bookmarks yet.")).foregroundColor(.secondary) }
            ForEach(groups, id: \.key) { id, marks in
                Section(songs[id].map { "\($0.displayTitle) · \($0.displayArtist)" } ?? "") {
                    ForEach(marks) { b in
                        Button { sound.open(b) } label: {
                            HStack {
                                Text(Track.formatTime(ms: b.positionMs)).monospacedDigit()
                                Text(b.name).foregroundColor(.secondary)
                            }
                        }
                        .swipeActions {
                            Button(Tr("删除", "Delete"), role: .destructive) { sound.delete(b) }
                            Button(Tr("改名", "Rename")) {
                                name = b.name
                                renaming = b
                            }
                        }
                    }
                }
            }
        }
        .navigationTitle(Tr("书签", "Bookmarks"))
        .navigationBarTitleDisplayMode(.inline)
        .alert(Tr("书签名称", "Name of the Bookmark"), isPresented: Binding(get: { renaming != nil }, set: { if !$0 { renaming = nil } }), presenting: renaming) { b in
            TextField(Tr("名称", "Name"), text: $name)
            Button(Tr("取消", "Cancel"), role: .cancel) {}
            Button(Tr("完成", "Done")) { sound.rename(b, to: name.trimmingCharacters(in: .whitespacesAndNewlines)) }
        }
    }
}
