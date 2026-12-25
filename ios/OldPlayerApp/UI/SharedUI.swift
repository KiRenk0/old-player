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
    let track: Track?
    var cornerRadius: CGFloat = 0
    @State private var image: UIImage?

    var body: some View {
        ZStack {
            if let image {
                Image(uiImage: image)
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
            image = nil
            guard let track else { return }
            if let cached = ArtworkCache.shared.cached(for: track.uri) {
                image = cached
                return
            }
            image = await ArtworkCache.shared.load(for: track)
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

// MARK: - Synced Lyrics View (with word-level highlight & per-track offset)

struct LyricsScrollView: View {
    @EnvironmentObject private var store: PlayerStore
    var primaryColor: Color = .white
    var secondaryColor: Color = .white.opacity(0.45)
    var fontSize: CGFloat = 18

    var body: some View {
        let doc = store.lyrics
        let offsetMs = store.currentTrack?.lyricOffsetMs ?? 0
        let adjustedMs = Int(store.positionMs) + offsetMs
        let activeIdx = doc.synced ? doc.indexAt(ms: adjustedMs) : -1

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
                        LazyVStack(spacing: 14) {
                            Spacer().frame(height: 36)
                            ForEach(Array(doc.lines.enumerated()), id: \.offset) { idx, line in
                                let isActive = idx == activeIdx
                                VStack(spacing: 4) {
                                    Text(line.text)
                                        .font(.system(size: isActive ? fontSize + 2 : fontSize, weight: isActive ? .bold : .regular))
                                        .foregroundColor(isActive ? primaryColor : secondaryColor)
                                        .multilineTextAlignment(.center)
                                        .scaleEffect(isActive ? 1.03 : 1.0)
                                    if let trans = line.translation, !trans.isEmpty {
                                        Text(trans)
                                            .font(.system(size: max(12, fontSize - 4)))
                                            .foregroundColor(isActive ? primaryColor.opacity(0.8) : secondaryColor.opacity(0.75))
                                            .multilineTextAlignment(.center)
                                    }
                                    if isActive && line.hasWords {
                                        GeometryReader { barGeo in
                                            let p = line.progress(ms: adjustedMs)
                                            RoundedRectangle(cornerRadius: 1.5)
                                                .fill(primaryColor.opacity(0.55))
                                                .frame(width: barGeo.size.width * p, height: 2)
                                                .frame(maxWidth: .infinity, alignment: .center)
                                        }
                                        .frame(width: 90, height: 2)
                                    }
                                }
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
                            withAnimation(.easeInOut(duration: 0.28)) {
                                proxy.scrollTo(newIdx, anchor: .center)
                            }
                        }
                    }
                }
            }

            if !doc.lines.isEmpty && doc.synced && store.currentTrack != nil {
                HStack(spacing: 12) {
                    Button {
                        store.adjustLyricOffset(by: -500)
                    } label: {
                        Text("-0.5s")
                            .font(.system(size: 11, weight: .semibold))
                            .padding(.horizontal, 8)
                            .padding(.vertical, 4)
                            .background(Color.white.opacity(0.14), in: Capsule())
                    }
                    Text(String(format: "%@ %+d ms", Tr("歌词时间", "Offset"), offsetMs))
                        .font(.system(size: 11))
                        .foregroundColor(secondaryColor)
                    Button {
                        store.adjustLyricOffset(by: 500)
                    } label: {
                        Text("+0.5s")
                            .font(.system(size: 11, weight: .semibold))
                            .padding(.horizontal, 8)
                            .padding(.vertical, 4)
                            .background(Color.white.opacity(0.14), in: Capsule())
                    }
                }
                .foregroundColor(primaryColor)
                .padding(.vertical, 6)
            }
        }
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
        if !store.playlists.isEmpty {
            Menu(Tr("添加到播放列表", "Add to Playlist")) {
                ForEach(store.playlists) { pl in
                    Button(pl.name) {
                        store.addTrack(track, to: pl)
                    }
                }
            }
        }
    }
}
