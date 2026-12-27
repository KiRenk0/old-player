import AVKit
import OldPlayerCore
import SwiftUI

// MARK: - Color & Gradient Helpers

extension Color {
    init(hex: UInt32, alpha: Double = 1.0) {
        self.init(
            .sRGB,
            red: Double((hex >> 16) & 0xFF) / 255.0,
            green: Double((hex >> 8) & 0xFF) / 255.0,
            blue: Double(hex & 0xFF) / 255.0,
            opacity: alpha
        )
    }
}

func vGrad(_ stops: (CGFloat, UInt32)...) -> LinearGradient {
    LinearGradient(
        stops: stops.map { .init(color: Color(hex: $0.1), location: $0.0) },
        startPoint: .top,
        endPoint: .bottom
    )
}

func vGrad(_ top: UInt32, _ bottom: UInt32) -> LinearGradient {
    LinearGradient(colors: [Color(hex: top), Color(hex: bottom)], startPoint: .top, endPoint: .bottom)
}

// MARK: - Artwork Views

struct TrackArtworkView: View {
    @EnvironmentObject private var store: PlayerStore
    let track: Track?
    var cornerRadius: CGFloat = 0
    @State private var image: UIImage?

    private var resolvedImage: UIImage? {
        image ?? track.flatMap { ArtworkCache.shared.cached(for: $0.uri) }
    }

    var body: some View {
        ZStack {
            if let resolved = resolvedImage {
                Image(uiImage: resolved)
                    .resizable()
                    .scaledToFill()
            } else {
                ZStack {
                    vGrad(0x2E3440, 0x161A22)
                    Image(systemName: "music.note")
                        .font(.system(size: 32, weight: .light))
                        .foregroundColor(.white.opacity(0.42))
                }
            }
        }
        .clipped()
        .clipShape(RoundedRectangle(cornerRadius: cornerRadius))
        .task(id: track?.uri) {
            guard let track else {
                image = nil
                return
            }
            if let cached = ArtworkCache.shared.cached(for: track.uri) {
                image = cached
                return
            }
            image = nil
            image = await store.loadArtwork(for: track)
        }
    }
}

/// Square artwork with a soft mirror floor reflection, used by iPhone, iPod, and Cover Flow.
struct ReflectedArtworkView: View {
    let track: Track?
    var reflectionFraction: CGFloat = 0.24

    var body: some View {
        GeometryReader { geo in
            let side = min(geo.size.width, geo.size.height / (1 + reflectionFraction))
            VStack(spacing: 1) {
                TrackArtworkView(track: track)
                    .frame(width: side, height: side)
                    .shadow(color: .black.opacity(0.55), radius: 10, y: 4)
                TrackArtworkView(track: track)
                    .frame(width: side, height: side)
                    .scaleEffect(y: -1)
                    .frame(width: side, height: side * reflectionFraction, alignment: .top)
                    .clipped()
                    .mask(
                        LinearGradient(
                            colors: [.white.opacity(0.36), .clear],
                            startPoint: .top,
                            endPoint: .bottom
                        )
                    )
            }
            .frame(width: geo.size.width, height: geo.size.height, alignment: .center)
        }
    }
}

// MARK: - Star Rating

struct StarRatingView: View {
    let rating: Int
    var activeColor: Color = Color(hex: 0xFFD24A)
    var inactiveColor: Color = .white.opacity(0.32)
    var size: CGFloat = 15
    var onRate: ((Int) -> Void)?

    var body: some View {
        HStack(spacing: 4) {
            ForEach(1...5, id: \.self) { star in
                Image(systemName: star <= rating ? "star.fill" : "star")
                    .font(.system(size: size))
                    .foregroundColor(star <= rating ? activeColor : inactiveColor)
                    .onTapGesture {
                        onRate?(star == rating ? 0 : star)
                    }
            }
        }
    }
}

// MARK: - Synced Karaoke Lyrics View (Apple Music / Retro KTV / Standard + Sing Controls)

struct LyricsScrollView: View {
    @EnvironmentObject private var store: PlayerStore
    var primaryColor: Color = .white
    var secondaryColor: Color = .white.opacity(0.45)
    var fontSize: CGFloat = 18
    var showControlsBar: Bool = true
    var styleOverride: LyricStyle? = nil

    var body: some View {
        let doc = store.lyrics
        let style = styleOverride ?? store.settings.lyricStyle
        let offsetMs = store.currentTrack?.lyricOffsetMs ?? 0

        TimelineView(.animation(minimumInterval: 1.0 / 60.0, paused: store.playbackState != .playing)) { context in
            let adjustedMs = Int(store.interpolatedPositionMs(at: context.date)) + offsetMs
            let activeIdx = doc.synced ? doc.indexAt(ms: adjustedMs) : -1
            let countdown = doc.synced ? doc.countdownState(ms: adjustedMs) : CountdownState(active: false, nextLineIndex: -1, remainingMs: 0, progress: 0)

            VStack(spacing: 0) {
                if doc.lines.isEmpty {
                    VStack(spacing: 10) {
                        Spacer()
                        Image(systemName: "text.quote")
                            .font(.system(size: 36))
                            .foregroundColor(secondaryColor)
                        Text(Tr("暂无歌词", "No lyrics"))
                            .font(.system(size: 16, weight: .semibold))
                            .foregroundColor(primaryColor.opacity(0.8))
                        if !store.settings.onlineLyricsEnabled {
                            Text(Tr("可在设置中启用在线歌词查找（LRCLIB）", "Online lyrics lookup (LRCLIB) can be enabled in Settings"))
                                .font(.system(size: 12))
                                .foregroundColor(secondaryColor)
                                .multilineTextAlignment(.center)
                                .padding(.horizontal, 28)
                        }
                        Spacer()
                    }
                } else {
                    ScrollViewReader { proxy in
                        ScrollView {
                            LazyVStack(spacing: style == .appleMusic ? 18 : 14) {
                                Spacer().frame(height: 36)
                                ForEach(Array(doc.lines.enumerated()), id: \.offset) { idx, line in
                                    let isActive = idx == activeIdx
                                    let dist = activeIdx >= 0 ? abs(idx - activeIdx) : 0
                                    let rowOpacity = (style == .appleMusic && doc.synced)
                                        ? max(0.28, 1.0 - Double(dist) * 0.14)
                                        : 1.0

                                    VStack(spacing: 6) {
                                        if countdown.active && countdown.nextLineIndex == idx && style != .standard {
                                            karaokeCountdownView(style: style, cd: countdown)
                                                .padding(.bottom, 2)
                                        }

                                        if isActive {
                                            activeLineView(line: line, style: style, adjustedMs: adjustedMs)
                                                .scaleEffect(style == .appleMusic ? 1.05 : 1.03)
                                        } else {
                                            Text(line.text)
                                                .font(.system(size: fontSize, weight: style == .retroKaraoke ? .bold : .semibold))
                                                .foregroundColor(secondaryColor)
                                                .multilineTextAlignment(.center)
                                                .scaleEffect(style == .appleMusic ? max(0.90, 0.96 - Double(max(0, dist - 1)) * 0.015) : 1.0)
                                        }

                                        if let trans = line.translation, !trans.isEmpty {
                                            Text(trans)
                                                .font(.system(size: max(12, fontSize - 4)))
                                                .foregroundColor(isActive ? primaryColor.opacity(0.82) : secondaryColor.opacity(0.75))
                                                .multilineTextAlignment(.center)
                                        }
                                    }
                                    .opacity(rowOpacity)
                                    .padding(.horizontal, 20)
                                    .id(idx)
                                    .contentShape(Rectangle())
                                    .onTapGesture {
                                        if doc.synced {
                                            store.seek(toMs: Int64(max(0, line.startMs - offsetMs)))
                                        }
                                    }
                                }
                                Spacer().frame(height: 60)
                            }
                        }
                        .onChange(of: activeIdx) { _, newIdx in
                            if newIdx >= 0 {
                                withAnimation(.easeInOut(duration: 0.30)) {
                                    proxy.scrollTo(newIdx, anchor: .center)
                                }
                            }
                        }
                    }
                }

                if showControlsBar && store.currentTrack != nil {
                    karaokeBottomBar(doc: doc, offsetMs: offsetMs)
                }
            }
        }
    }

    @ViewBuilder
    private func activeLineView(line: LyricLine, style: LyricStyle, adjustedMs: Int) -> some View {
        switch style {
        case .appleMusic:
            let tokens = line.karaokeWords()
            let active = line.activeWordState(ms: adjustedMs)
            let p = line.karaokeProgress(ms: adjustedMs)
            let activeSize = fontSize + 3
            ZStack {
                Text(line.text)
                    .font(.system(size: activeSize, weight: .bold))
                    .foregroundColor(secondaryColor)
                    .multilineTextAlignment(.center)

                Text(line.text)
                    .font(.system(size: activeSize, weight: .bold))
                    .foregroundStyle(
                        LinearGradient(
                            colors: [.white, Color(hex: 0xFFF4CC)],
                            startPoint: .leading,
                            endPoint: .trailing
                        )
                    )
                    .shadow(color: Color(hex: 0xFFF2C6).opacity(0.55), radius: active != nil ? 8 : 3)
                    .multilineTextAlignment(.center)
                    .mask(alignment: .leading) {
                        GeometryReader { geo in
                            let sweep = min(1.0, max(0.0, p))
                            LinearGradient(
                                stops: [
                                    .init(color: .white, location: max(0, sweep - 0.08)),
                                    .init(color: .white.opacity(0.85), location: sweep),
                                    .init(color: .clear, location: min(1.0, sweep + 0.08))
                                ],
                                startPoint: .leading,
                                endPoint: .trailing
                            )
                            .frame(width: geo.size.width)
                        }
                    }
                    .offset(y: active.map { -2.5 * sin($0.progress * .pi) } ?? 0)
            }
            .animation(.linear(duration: 0.04), value: tokens.count)

        case .retroKaraoke:
            let p = line.karaokeProgress(ms: adjustedMs)
            let activeSize = fontSize + 2
            ZStack {
                // Dark KTV outline + crisp white base
                Text(line.text)
                    .font(.system(size: activeSize, weight: .heavy))
                    .foregroundColor(Color(hex: 0xF4FAFF))
                    .shadow(color: Color(hex: 0x0A1424), radius: 0, x: -1.5, y: -1.5)
                    .shadow(color: Color(hex: 0x0A1424), radius: 0, x: 1.5, y: -1.5)
                    .shadow(color: Color(hex: 0x0A1424), radius: 0, x: -1.5, y: 1.5)
                    .shadow(color: Color(hex: 0x0A1424), radius: 0, x: 1.5, y: 1.5)
                    .multilineTextAlignment(.center)

                // Classic cyan-to-gold KTV wipe
                Text(line.text)
                    .font(.system(size: activeSize, weight: .heavy))
                    .foregroundStyle(
                        LinearGradient(
                            colors: [Color(hex: 0x00E5FF), Color(hex: 0x7FF5C8), Color(hex: 0xFFE066)],
                            startPoint: .leading,
                            endPoint: .trailing
                        )
                    )
                    .multilineTextAlignment(.center)
                    .mask(alignment: .leading) {
                        GeometryReader { geo in
                            Rectangle()
                                .frame(width: max(0, geo.size.width * p))
                        }
                    }
            }

        case .standard:
            let p = line.hasWords ? line.progress(ms: adjustedMs) : 1.0
            ZStack {
                Text(line.text)
                    .font(.system(size: fontSize + 2, weight: .bold))
                    .foregroundColor(line.hasWords ? secondaryColor : primaryColor)
                    .multilineTextAlignment(.center)
                if line.hasWords {
                    Text(line.text)
                        .font(.system(size: fontSize + 2, weight: .bold))
                        .foregroundColor(primaryColor)
                        .multilineTextAlignment(.center)
                        .mask(alignment: .leading) {
                            GeometryReader { geo in
                                Rectangle().frame(width: max(0, geo.size.width * p))
                            }
                        }
                }
            }
        }
    }

    @ViewBuilder
    private func karaokeCountdownView(style: LyricStyle, cd: CountdownState) -> some View {
        if style == .appleMusic {
            HStack(spacing: 10) {
                ForEach(0..<3, id: \.self) { i in
                    let segStart = Double(i) / 3.0
                    let segFill = min(1.0, max(0.0, (cd.progress - segStart) * 3.0))
                    Circle()
                        .fill(Color.white.opacity(0.28 + 0.72 * segFill))
                        .frame(width: 9, height: 9)
                        .scaleEffect(0.85 + 0.30 * sin(segFill * .pi * 0.5))
                }
            }
        } else {
            let secs = max(1, min(3, Int(ceil(Double(cd.remainingMs) / 1000.0))))
            let filled = 4 - secs
            HStack(spacing: 8) {
                Text("\(secs)")
                    .font(.system(size: 16, weight: .heavy))
                    .foregroundColor(Color(hex: 0xFFE066))
                    .shadow(color: Color(hex: 0x0A1424), radius: 1)
                ForEach(0..<3, id: \.self) { i in
                    Circle()
                        .fill(i < filled ? Color(hex: 0xFFE066) : Color.white.opacity(0.32))
                        .frame(width: 8, height: 8)
                }
            }
        }
    }

    private func karaokeBottomBar(doc: LyricDocument, offsetMs: Int) -> some View {
        VStack(spacing: 6) {
            HStack(spacing: 8) {
                // Lyric Style toggle chip
                Button {
                    store.settings.lyricStyle = store.settings.lyricStyle.next
                } label: {
                    Text(store.settings.lyricStyle.title)
                        .font(.system(size: 11, weight: .semibold))
                        .padding(.horizontal, 9)
                        .padding(.vertical, 5)
                        .background(Color.white.opacity(0.16), in: Capsule())
                }

                // Sing vocal attenuation toggle
                Button {
                    store.setSing(enabled: !store.singEnabled)
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "music.mic")
                            .font(.system(size: 11, weight: .semibold))
                        Text(Tr("唱歌", "Sing"))
                            .font(.system(size: 11, weight: .semibold))
                    }
                    .padding(.horizontal, 9)
                    .padding(.vertical, 5)
                    .background(store.singEnabled ? Color(hex: 0xFF3B6B).opacity(0.88) : Color.white.opacity(0.16), in: Capsule())
                }

                // Selfie Sing camera stage
                Button {
                    store.showSelfieSing = true
                } label: {
                    Image(systemName: "camera.fill")
                        .font(.system(size: 11, weight: .semibold))
                        .padding(.horizontal, 9)
                        .padding(.vertical, 5)
                        .background(Color.white.opacity(0.16), in: Capsule())
                }

                if !doc.lines.isEmpty && doc.synced {
                    Spacer(minLength: 4)
                    HStack(spacing: 4) {
                        Button {
                            store.adjustLyricOffset(by: -500)
                        } label: {
                            Text("-0.5s")
                                .font(.system(size: 10.5, weight: .semibold))
                                .padding(.horizontal, 6)
                                .padding(.vertical, 4)
                                .background(Color.white.opacity(0.14), in: Capsule())
                        }
                        Text(String(format: "%+d", offsetMs))
                            .font(.system(size: 10))
                            .foregroundColor(secondaryColor)
                            .monospacedDigit()
                        Button {
                            store.adjustLyricOffset(by: 500)
                        } label: {
                            Text("+0.5s")
                                .font(.system(size: 10.5, weight: .semibold))
                                .padding(.horizontal, 6)
                                .padding(.vertical, 4)
                                .background(Color.white.opacity(0.14), in: Capsule())
                        }
                    }
                }
            }
            .foregroundColor(primaryColor)

            if store.singEnabled {
                HStack(spacing: 8) {
                    Text(Tr("人声", "Vocal"))
                        .font(.system(size: 11))
                        .foregroundColor(secondaryColor)
                    Slider(
                        value: Binding(
                            get: { Double(store.settings.singVocalLevel) },
                            set: { store.setSing(enabled: true, vocalLevel: Float($0)) }
                        ),
                        in: 0...1
                    )
                    .tint(Color(hex: 0xFF3B6B))
                    Text("\(Int((store.settings.singVocalLevel * 100).rounded()))%")
                        .font(.system(size: 11))
                        .foregroundColor(primaryColor)
                        .monospacedDigit()
                        .frame(width: 36, alignment: .trailing)
                }
                .padding(.horizontal, 4)
            }
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 6)
    }
}

// MARK: - Queue List View (reorder, remove, clear, save as playlist)

struct QueueListView: View {
    @EnvironmentObject private var store: PlayerStore
    var textColor: Color = .white
    var dimColor: Color = .white.opacity(0.6)
    var accentColor: Color = Color(hex: 0x4FA2FF)
    var rowBgEven: Color = .white.opacity(0.06)
    var rowBgOdd: Color = .white.opacity(0.02)
    @State private var showSavePrompt = false
    @State private var playlistName = ""

    var body: some View {
        VStack(spacing: 0) {
            if store.queueItems.isEmpty {
                VStack(spacing: 8) {
                    Spacer()
                    Text(Tr("播放队列为空", "Queue is empty"))
                        .font(.system(size: 14, weight: .medium))
                        .foregroundColor(dimColor)
                    Menu { QueuesMenu() } label: {
                        Text(Tr("队列 ▾", "Queues ▾")).font(.system(size: 12, weight: .semibold)).foregroundColor(accentColor)
                    }
                    Spacer()
                }
            } else {
                List {
                    ForEach(Array(store.queueItems.enumerated()), id: \.element.key) { idx, entry in
                        let isCurrent = entry.key == store.currentKey
                        HStack(spacing: 8) {
                            if isCurrent {
                                Image(systemName: "play.fill")
                                    .font(.system(size: 10))
                                    .foregroundColor(accentColor)
                                    .frame(width: 14)
                            } else {
                                Text("\(idx + 1)")
                                    .font(.system(size: 11))
                                    .foregroundColor(dimColor)
                                    .frame(width: 18)
                            }
                            VStack(alignment: .leading, spacing: 2) {
                                Text(entry.track.displayTitle)
                                    .font(.system(size: 14, weight: isCurrent ? .bold : .medium))
                                    .foregroundColor(isCurrent ? accentColor : textColor)
                                    .lineLimit(1)
                                Text(entry.track.displayArtist)
                                    .font(.system(size: 11))
                                    .foregroundColor(dimColor)
                                    .lineLimit(1)
                            }
                            Spacer()
                            Text(entry.track.durationText)
                                .font(.system(size: 12))
                                .foregroundColor(dimColor)
                        }
                        .padding(.vertical, 2)
                        .listRowBackground(idx % 2 == 0 ? rowBgEven : rowBgOdd)
                        .contentShape(Rectangle())
                        .onTapGesture {
                            store.playEntry(entry)
                        }
                    }
                    .onMove { source, dest in
                        store.moveInQueue(from: source, to: dest)
                    }
                    .onDelete { offsets in
                        for i in offsets.sorted(by: >) {
                            store.removeFromQueue(at: i)
                        }
                    }
                }
                .listStyle(.plain)
                .scrollContentBackground(.hidden)

                HStack {
                    Text(store.songCount(store.queueItems.count))
                        .font(.system(size: 12))
                        .foregroundColor(dimColor)
                    Spacer()
                    Menu { QueuesMenu() } label: {
                        Text(Tr("队列 ▾", "Queues ▾")).font(.system(size: 12, weight: .semibold)).foregroundColor(textColor.opacity(0.85))
                    }
                    .padding(.trailing, 12)
                    Button(Tr("清空", "Clear")) {
                        store.clearQueue()
                    }
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundColor(textColor.opacity(0.85))
                    .padding(.trailing, 12)
                    Button(Tr("存为列表", "Save")) {
                        playlistName = Tr("播放队列", "Queue")
                        showSavePrompt = true
                    }
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundColor(accentColor)
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 8)
                .background(Color.black.opacity(0.35))
            }
        }
        .alert(Tr("存为播放列表", "Save as Playlist"), isPresented: $showSavePrompt) {
            TextField(Tr("列表名称", "Playlist name"), text: $playlistName)
            Button(Tr("取消", "Cancel"), role: .cancel) {}
            Button(Tr("保存", "Save")) {
                store.createPlaylist(name: playlistName, tracks: store.queueItems.map(\.track))
            }
        }
    }
}

// MARK: - Empty Library View

struct EmptyLibraryView: View {
    @EnvironmentObject private var store: PlayerStore
    var textColor: Color = Color(hex: 0x3A4350)

    var body: some View {
        VStack(spacing: 14) {
            Spacer()
            Image(systemName: "music.note.list")
                .font(.system(size: 48, weight: .light))
                .foregroundColor(textColor.opacity(0.45))
            Text(store.scanningText ?? Tr("没有找到音乐", "No music found"))
                .font(.system(size: 17, weight: .bold))
                .foregroundColor(textColor)
            Text(Tr("可将音乐放入「文件 → 我的 iPhone → Old Player」，或在下方导入文件夹/音频文件。", "Copy music to Files → On My iPhone → Old Player, or import a folder/files below."))
                .font(.system(size: 13))
                .foregroundColor(textColor.opacity(0.72))
                .multilineTextAlignment(.center)
                .padding(.horizontal, 28)

            if store.scanningText == nil {
                VStack(spacing: 10) {
                    Button {
                        Task { await store.syncMediaLibrary(enableIfNeeded: true) }
                    } label: {
                        Text(Tr("同步系统媒体库（iPhone 音乐）", "Sync System Media Library"))
                            .font(.system(size: 14, weight: .semibold))
                            .foregroundColor(.white)
                            .frame(minWidth: 210)
                            .padding(.vertical, 10)
                            .background(vGrad(0xD85C7A, 0x9E2A4B), in: RoundedRectangle(cornerRadius: 7))
                    }
                    Button {
                        store.showFolderImporter = true
                    } label: {
                        Text(Tr("导入音乐文件夹", "Import Music Folder"))
                            .font(.system(size: 14, weight: .semibold))
                            .foregroundColor(.white)
                            .frame(minWidth: 190)
                            .padding(.vertical, 10)
                            .background(vGrad(0x6D8FBF, 0x36598E), in: RoundedRectangle(cornerRadius: 7))
                    }
                    Button {
                        store.showFileImporter = true
                    } label: {
                        Text(Tr("导入音频文件", "Import Audio Files"))
                            .font(.system(size: 14, weight: .semibold))
                            .foregroundColor(.white)
                            .frame(minWidth: 190)
                            .padding(.vertical, 10)
                            .background(vGrad(0x52647D, 0x2F3B4D), in: RoundedRectangle(cornerRadius: 7))
                    }
                    Button {
                        Task { await store.rescan(force: true) }
                    } label: {
                        Text(Tr("重新扫描", "Scan Again"))
                            .font(.system(size: 13, weight: .medium))
                            .foregroundColor(textColor)
                    }
                    .padding(.top, 2)
                }
            }
            Spacer()
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

// MARK: - Track Context Menu Items

struct TrackContextMenuContent: View {
    @EnvironmentObject private var store: PlayerStore
    let track: Track

    var body: some View {
        Button {
            store.addNext(track)
        } label: {
            Label(Tr("下一首播放", "Play Next"), systemImage: "text.line.first.and.arrowtriangle.forward")
        }
        Button {
            store.appendToQueue([track])
        } label: {
            Label(Tr("加入队列", "Add to Queue"), systemImage: "text.append")
        }
        Menu(Tr("评分", "Rate")) {
            ForEach(0...5, id: \.self) { r in
                Button {
                    store.setRating(track: track, rating: r)
                } label: {
                    Text(r == 0 ? Tr("清除评分", "Clear rating") : String(repeating: "★", count: r))
                }
            }
        }
        Button {
            store.infoTrack = track
        } label: {
            Label(Tr("歌曲信息", "Track Info"), systemImage: "info.circle")
        }
        if !store.playlists.isEmpty {
            Menu(Tr("添加到播放列表", "Add to Playlist")) {
                ForEach(store.playlists) { pl in
                    Button(pl.name) {
                        store.addTrack(track, to: pl)
                    }
                }
            }
        }
        let pluginCmds = store.pluginManager.allCommands
        if !pluginCmds.isEmpty {
            Divider()
            ForEach(Array(pluginCmds.enumerated()), id: \.offset) { _, entry in
                Button {
                    store.pluginManager.runCommand(pluginId: entry.pluginId, index: entry.command.index, tracks: [track])
                } label: {
                    Label(entry.command.displayName, systemImage: "puzzlepiece")
                }
            }
        }
    }
}

// MARK: - AirPlay Route Picker

struct AirPlayRoutePicker: UIViewRepresentable {
    var tintColor: UIColor = .white
    var activeTintColor: UIColor = .systemBlue

    func makeUIView(context: Context) -> AVRoutePickerView {
        let view = AVRoutePickerView()
        view.tintColor = tintColor
        view.activeTintColor = activeTintColor
        view.prioritizesVideoDevices = false
        return view
    }

    func updateUIView(_ uiView: AVRoutePickerView, context: Context) {
        uiView.tintColor = tintColor
        uiView.activeTintColor = activeTintColor
    }
}

// MARK: - Track Technical Info Sheet

struct TrackInfoSheet: View {
    @Environment(\.dismiss) private var dismiss
    let track: Track

    private func formatBytes(_ bytes: Int64) -> String {
        guard bytes > 0 else { return "—" }
        let mb = Double(bytes) / (1024.0 * 1024.0)
        if mb >= 1.0 { return String(format: "%.2f MB", mb) }
        return String(format: "%.0f KB", Double(bytes) / 1024.0)
    }

    private func formatDb(_ val: Double?) -> String {
        guard let val else { return "—" }
        return String(format: "%+.2f dB", val)
    }

    private func formatDay(_ ms: Int64?) -> String {
        guard let ms, ms > 0 else { return "—" }
        return Date(timeIntervalSince1970: Double(ms) / 1000).formatted(date: .numeric, time: .shortened)
    }

    private func formatPeak(_ val: Double?) -> String {
        guard let val else { return "—" }
        return String(format: "%.4f", val)
    }

    var body: some View {
        NavigationStack {
            List {
                Section(Tr("基本信息", "Metadata")) {
                    infoRow(Tr("标题", "Title"), track.displayTitle)
                    infoRow(Tr("艺术家", "Artist"), track.displayArtist)
                    infoRow(Tr("专辑", "Album"), track.displayAlbum)
                    if !track.albumArtist.isEmpty {
                        infoRow(Tr("专辑艺术家", "Album Artist"), track.albumArtist)
                    }
                    if !track.genre.isEmpty {
                        infoRow(Tr("流派", "Genre"), track.genre)
                    }
                    if !track.composer.isEmpty {
                        infoRow(Tr("作曲", "Composer"), track.composer)
                    }
                    if track.year > 0 {
                        infoRow(Tr("年份", "Year"), "\(track.year)")
                    }
                    if track.trackNo > 0 {
                        infoRow(Tr("音轨 / 碟号", "Track / Disc"), "\(track.trackNo) / \(max(1, track.discNo))")
                    }
                }

                Section(Tr("音频参数", "Audio Details")) {
                    infoRow(Tr("编码格式", "Codec"), track.codec.isEmpty ? "—" : track.codec.uppercased())
                    infoRow(Tr("采样率", "Sample Rate"), track.sampleRate > 0 ? "\(track.sampleRate) Hz" : "—")
                    infoRow(Tr("位深", "Bit Depth"), track.bitDepth > 0 ? "\(track.bitDepth)-bit" : "—")
                    infoRow(Tr("声道", "Channels"), track.channels > 0 ? "\(track.channels)" : "—")
                    infoRow(Tr("码率", "Bit Rate"), track.bitRate > 0 ? "\(track.bitRate) kbps" : "—")
                    infoRow(Tr("时长", "Duration"), track.durationText)
                    infoRow(Tr("文件大小", "File Size"), formatBytes(track.size))
                }

                Section(Tr("响度均衡 (ReplayGain)", "ReplayGain")) {
                    infoRow(Tr("单曲增益 / 峰值", "Track Gain / Peak"), "\(formatDb(track.trackGain)) / \(formatPeak(track.trackPeak))")
                    infoRow(Tr("专辑增益 / 峰值", "Album Gain / Peak"), "\(formatDb(track.albumGain)) / \(formatPeak(track.albumPeak))")
                }

                Section(Tr("播放与文件", "Playback & Source")) {
                    infoRow(Tr("播放次数", "Play Count"), "\(track.playCount)")
                    infoRow(Tr("跳过次数", "Skips"), "\(track.skipCount)")
                    infoRow(Tr("首次播放", "First Played"), formatDay(track.firstPlayedAt))
                    infoRow(Tr("上次播放", "Last Played"), formatDay(track.lastPlayedAt))
                    infoRow(Tr("添加时间", "Date Added"), formatDay(track.addedAt))
                    infoRow(Tr("修改时间", "Date Modified"), formatDay(track.modifiedAt))
                    infoRow(Tr("星级评分", "Rating"), track.rating > 0 ? String(repeating: "★", count: track.rating) : "—")
                    infoRow(Tr("歌词偏移", "Lyric Offset"), "\(track.lyricOffsetMs) ms")
                    if track.isCue {
                        let endText = track.cueEndMs.map { Track.formatTime(ms: $0) } ?? Tr("文件结尾", "EOF")
                        infoRow(Tr("CUE 分轨区间", "CUE Range"), "\(Track.formatTime(ms: track.cueStartMs)) → \(endText)")
                    }
                    VStack(alignment: .leading, spacing: 3) {
                        Text(Tr("路径 / URI", "URI"))
                            .font(.caption)
                            .foregroundColor(.secondary)
                        Text(track.uri)
                            .font(.system(size: 11, design: .monospaced))
                            .textSelection(.enabled)
                    }
                    .padding(.vertical, 2)
                }

                if track.tags.count > 0 {
                    Section(Tr("其他标签", "Other Tags")) {
                        ForEach(track.tags.asDictionary.keys.sorted(), id: \.self) { name in infoRow(name, track.tags[name] ?? "") }
                    }
                }
            }
            .navigationTitle(Tr("歌曲信息", "Track Info"))
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button(Tr("完成", "Done")) { dismiss() }
                }
            }
        }
    }

    private func infoRow(_ label: String, _ value: String) -> some View {
        HStack {
            Text(label)
                .foregroundColor(.secondary)
            Spacer()
            Text(value)
                .multilineTextAlignment(.trailing)
        }
        .font(.subheadline)
    }
}

// MARK: - A-Z Index Strip

struct IndexStrip: View {
    static let letters: [String] = Array("ABCDEFGHIJKLMNOPQRSTUVWXYZ").map(String.init) + ["#"]
    var available: Set<String> = Set(letters)
    var color: Color = Color(hex: 0x5A6B82)
    var onSelect: (String) -> Void

    @State private var lastLetter: String?

    var body: some View {
        GeometryReader { geo in
            let count = Self.letters.count
            let step = max(1, geo.size.height / CGFloat(count))
            VStack(spacing: 0) {
                ForEach(Self.letters, id: \.self) { ch in
                    Text(ch)
                        .font(.system(size: 9.5, weight: .bold))
                        .foregroundColor(available.contains(ch) ? color : color.opacity(0.32))
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                }
            }
            .contentShape(Rectangle())
            .gesture(
                DragGesture(minimumDistance: 0)
                    .onChanged { value in
                        let idx = min(count - 1, max(0, Int(value.location.y / step)))
                        let letter = Self.letters[idx]
                        if letter != lastLetter {
                            lastLetter = letter
                            if available.contains(letter) {
                                UISelectionFeedbackGenerator().selectionChanged()
                                onSelect(letter)
                            }
                        }
                    }
                    .onEnded { _ in
                        lastLetter = nil
                    }
            )
        }
        .frame(width: 18)
        .padding(.vertical, 4)
    }
}

func indexBucket(for text: String) -> String {
    let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
    guard let first = trimmed.first else { return "#" }
    let upper = String(first).uppercased()
    if upper.count == 1, let ascii = upper.unicodeScalars.first, ascii.value >= 65 && ascii.value <= 90 {
        return upper
    }
    return "#"
}

// MARK: - Batch Selection Action Bar

struct BatchSelectionBar: View {
    @EnvironmentObject private var store: PlayerStore
    let selectedTracks: [Track]
    let allTracks: [Track]
    var onSelectAll: () -> Void
    var onCancel: () -> Void
    var accentColor: Color = Color(hex: 0x058CF5)
    var backgroundColor: Color = Color(hex: 0x1A222E).opacity(0.96)
    var textColor: Color = .white

    var body: some View {
        HStack(spacing: 10) {
            Text(Tr("已选 \(selectedTracks.count)", "\(selectedTracks.count) selected"))
                .font(.system(size: 12, weight: .bold))
                .foregroundColor(textColor)
                .lineLimit(1)

            Button(Tr("全选", "All")) { onSelectAll() }
                .font(.system(size: 11.5, weight: .semibold))
                .foregroundColor(accentColor)

            Spacer(minLength: 4)

            Button {
                guard !selectedTracks.isEmpty else { return }
                store.appendToQueue(selectedTracks)
                store.toast(Tr("已加入队列 \(selectedTracks.count) 首", "Queued \(selectedTracks.count) track(s)"))
                onCancel()
            } label: {
                Image(systemName: "text.append")
                    .font(.system(size: 14, weight: .semibold))
            }
            .foregroundColor(selectedTracks.isEmpty ? textColor.opacity(0.35) : accentColor)
            .disabled(selectedTracks.isEmpty)

            if !store.playlists.isEmpty {
                Menu {
                    ForEach(store.playlists) { pl in
                        Button(pl.name) {
                            for t in selectedTracks {
                                store.addTrack(t, to: pl)
                            }
                            onCancel()
                        }
                    }
                } label: {
                    Image(systemName: "music.note.list")
                        .font(.system(size: 14, weight: .semibold))
                }
                .foregroundColor(selectedTracks.isEmpty ? textColor.opacity(0.35) : accentColor)
                .disabled(selectedTracks.isEmpty)
            }

            Menu {
                ForEach(0...5, id: \.self) { r in
                    Button(r == 0 ? Tr("清除评分", "Clear rating") : String(repeating: "★", count: r)) {
                        for t in selectedTracks {
                            store.setRating(track: t, rating: r)
                        }
                        onCancel()
                    }
                }
            } label: {
                Image(systemName: "star")
                    .font(.system(size: 14, weight: .semibold))
            }
            .foregroundColor(selectedTracks.isEmpty ? textColor.opacity(0.35) : accentColor)
            .disabled(selectedTracks.isEmpty)

            Button(Tr("取消", "Done")) { onCancel() }
                .font(.system(size: 11.5, weight: .semibold))
                .foregroundColor(textColor.opacity(0.85))
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 7)
        .background(backgroundColor)
        .overlay(Rectangle().frame(height: 1).foregroundColor(textColor.opacity(0.14)), alignment: .bottom)
    }
}
