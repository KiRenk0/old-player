import OldPlayerCore
import SwiftUI

/// Driving-safe, high-contrast in-app Car Mode UI for dashboard mounts, CarLife screen mirroring,
/// or sideloaded installs without Apple's paid CarPlay Audio entitlement.
struct CarModeView: View {
    @EnvironmentObject private var store: PlayerStore

    private enum CarTab: String, CaseIterable, Identifiable {
        case now, queue, recent, favorites, library

        var id: String { rawValue }

        var icon: String {
            switch self {
            case .now: return "play.circle.fill"
            case .queue: return "list.bullet"
            case .recent: return "clock.fill"
            case .favorites: return "star.fill"
            case .library: return "music.note.list"
            }
        }

        var title: String {
            switch self {
            case .now: return Tr("播放", "Now")
            case .queue: return Tr("队列", "Queue")
            case .recent: return Tr("最近", "Recent")
            case .favorites: return Tr("喜欢", "Favs")
            case .library: return Tr("曲库", "Library")
            }
        }
    }

    private enum LibraryTab: String, CaseIterable, Identifiable {
        case albums, artists, playlists

        var id: String { rawValue }

        var title: String {
            switch self {
            case .albums: return Tr("专辑", "Albums")
            case .artists: return Tr("艺术家", "Artists")
            case .playlists: return Tr("播放列表", "Playlists")
            }
        }
    }

    @State private var activeTab: CarTab = .now
    @State private var libraryTab: LibraryTab = .albums
    @State private var openedNode: CarPlayNode? = nil
    @State private var scrubbingProgress: Double? = nil

    private let bgGradient = LinearGradient(
        colors: [Color(hex: 0x0A0D12), Color(hex: 0x121822)],
        startPoint: .topLeading,
        endPoint: .bottomTrailing
    )
    private let cardBg = Color(hex: 0x161D29).opacity(0.92)
    private let cardStroke = Color.white.opacity(0.08)
    private let accent = Color(hex: 0x45A6FF)
    private let favGold = Color(hex: 0xFFBE3B)
    private let textPrimary = Color(hex: 0xF5F8FC)
    private let textDim = Color(hex: 0x9FB0C7)

    var body: some View {
        GeometryReader { geo in
            let isLandscape = geo.size.width >= 600
            ZStack {
                bgGradient.ignoresSafeArea()
                if isLandscape {
                    landscapeLayout
                } else {
                    portraitLayout
                }
            }
        }
        .preferredColorScheme(.dark)
        .onAppear {
            UIApplication.shared.isIdleTimerDisabled = true
        }
        .onDisappear {
            UIApplication.shared.isIdleTimerDisabled = false
        }
    }

    // MARK: - Layouts

    private var landscapeLayout: some View {
        HStack(spacing: 14) {
            leftDock
                .frame(width: 84)

            nowPlayingCard
                .frame(maxWidth: .infinity)

            rightPane
                .frame(maxWidth: .infinity)
        }
        .padding(14)
    }

    private var portraitLayout: some View {
        VStack(spacing: 12) {
            HStack(spacing: 8) {
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 8) {
                        ForEach(CarTab.allCases) { tab in
                            let selected = activeTab == tab
                            Button {
                                activeTab = tab
                                if tab != .library { openedNode = nil }
                            } label: {
                                HStack(spacing: 6) {
                                    Image(systemName: tab.icon)
                                        .font(.system(size: 16, weight: .semibold))
                                    Text(tab.title)
                                        .font(.system(size: 15, weight: .bold))
                                }
                                .foregroundColor(selected ? Color(hex: 0x08101A) : textPrimary)
                                .padding(.horizontal, 14)
                                .frame(height: 44)
                                .background(selected ? accent : cardBg, in: RoundedRectangle(cornerRadius: 12))
                            }
                        }
                    }
                }
                Button {
                    store.isCarModeActive = false
                } label: {
                    Image(systemName: "xmark")
                        .font(.system(size: 18, weight: .bold))
                        .foregroundColor(textPrimary)
                        .frame(width: 44, height: 44)
                        .background(cardBg, in: RoundedRectangle(cornerRadius: 12))
                }
                .accessibilityLabel(Tr("退出车载模式", "Exit Car Mode"))
            }

            if activeTab == .now {
                nowPlayingCard
            } else {
                rightPane
                compactMiniControls
            }
        }
        .padding(12)
    }

    private var leftDock: some View {
        VStack(spacing: 10) {
            ForEach(CarTab.allCases) { tab in
                let selected = activeTab == tab
                Button {
                    activeTab = tab
                    if tab != .library { openedNode = nil }
                } label: {
                    VStack(spacing: 5) {
                        Image(systemName: tab.icon)
                            .font(.system(size: 20, weight: .semibold))
                        Text(tab.title)
                            .font(.system(size: 12, weight: .bold))
                            .lineLimit(1)
                    }
                    .foregroundColor(selected ? Color(hex: 0x08101A) : textDim)
                    .frame(maxWidth: .infinity)
                    .frame(height: 58)
                    .background(selected ? accent : Color.white.opacity(0.05), in: RoundedRectangle(cornerRadius: 14))
                }
            }

            Spacer(minLength: 4)

            Button {
                store.showSettingsSheet = true
            } label: {
                Image(systemName: "gearshape.fill")
                    .font(.system(size: 20))
                    .foregroundColor(textDim)
                    .frame(maxWidth: .infinity)
                    .frame(height: 52)
                    .background(Color.white.opacity(0.05), in: RoundedRectangle(cornerRadius: 14))
            }
            .accessibilityLabel(Tr("设置", "Settings"))

            Button {
                store.isCarModeActive = false
            } label: {
                VStack(spacing: 3) {
                    Image(systemName: "arrow.down.right.and.arrow.up.left")
                        .font(.system(size: 17, weight: .semibold))
                    Text(Tr("退出", "Exit"))
                        .font(.system(size: 11, weight: .bold))
                }
                .foregroundColor(textPrimary)
                .frame(maxWidth: .infinity)
                .frame(height: 52)
                .background(Color.white.opacity(0.1), in: RoundedRectangle(cornerRadius: 14))
            }
        }
        .padding(8)
        .background(cardBg, in: RoundedRectangle(cornerRadius: 18))
        .overlay(RoundedRectangle(cornerRadius: 18).stroke(cardStroke, lineWidth: 1))
    }

    // MARK: - Now Playing Card

    private var nowPlayingCard: some View {
        let track = store.currentTrack
        let isFav = (track?.rating ?? 0) >= 4
        let shownProgress = scrubbingProgress ?? store.progress
        let shownMs = Int64(Double(store.durationMs) * shownProgress)

        return VStack(spacing: 14) {
            Spacer(minLength: 0)

            HStack(spacing: 16) {
                TrackArtworkView(track: track, cornerRadius: 16)
                    .frame(width: 118, height: 118)
                    .overlay(RoundedRectangle(cornerRadius: 16).stroke(Color.white.opacity(0.12), lineWidth: 1))

                VStack(alignment: .leading, spacing: 6) {
                    Text(track?.displayTitle ?? "Old Player")
                        .font(.system(size: 24, weight: .bold))
                        .foregroundColor(textPrimary)
                        .lineLimit(2)
                    Text(track.map { "\($0.displayArtist) · \($0.displayAlbum)" } ?? Tr("请从右侧曲库选择歌曲", "Select a song from the library"))
                        .font(.system(size: 16, weight: .medium))
                        .foregroundColor(textDim)
                        .lineLimit(2)
                    if let codec = track?.codec, !codec.isEmpty {
                        Text(codec.uppercased())
                            .font(.system(size: 12, weight: .bold))
                            .foregroundColor(accent)
                            .padding(.horizontal, 10)
                            .padding(.vertical, 3)
                            .background(accent.opacity(0.16), in: Capsule())
                    }
                }
                Spacer(minLength: 0)
            }

            if let lyric = currentLyricLine {
                Text(lyric)
                    .font(.system(size: 17, weight: .semibold))
                    .foregroundColor(accent.opacity(0.95))
                    .lineLimit(1)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }

            VStack(spacing: 6) {
                Slider(
                    value: Binding(
                        get: { shownProgress },
                        set: { scrubbingProgress = $0 }
                    ),
                    in: 0...1,
                    onEditingChanged: { editing in
                        if !editing, let val = scrubbingProgress {
                            store.seek(progress: val)
                            scrubbingProgress = nil
                        }
                    }
                )
                .tint(accent)

                HStack {
                    Text(Track.formatTime(ms: shownMs))
                    Spacer()
                    Text(Track.formatTime(ms: store.durationMs))
                }
                .font(.system(size: 13, weight: .semibold).monospacedDigit())
                .foregroundColor(textDim)
            }

            HStack(spacing: 12) {
                Button {
                    store.toggleFavoriteCurrentTrack()
                } label: {
                    Image(systemName: isFav ? "star.fill" : "star")
                        .font(.system(size: 22, weight: .semibold))
                        .foregroundColor(isFav ? favGold : textDim)
                        .frame(width: 56, height: 56)
                        .background(Color.white.opacity(0.06), in: Circle())
                }
                .accessibilityLabel(Tr("收藏", "Favorite"))

                Spacer(minLength: 0)

                Button {
                    store.previousTrack()
                } label: {
                    Image(systemName: "backward.fill")
                        .font(.system(size: 24, weight: .bold))
                        .foregroundColor(textPrimary)
                        .frame(width: 58, height: 58)
                        .background(Color.white.opacity(0.08), in: Circle())
                }
                .accessibilityLabel(Tr("上一首", "Previous"))

                Button {
                    store.togglePlayPause()
                } label: {
                    Image(systemName: store.playbackState == .playing ? "pause.fill" : "play.fill")
                        .font(.system(size: 28, weight: .bold))
                        .foregroundColor(Color(hex: 0x08101A))
                        .offset(x: store.playbackState == .playing ? 0 : 2.5)
                        .frame(width: 72, height: 72)
                        .background(accent, in: Circle())
                }
                .accessibilityLabel(Tr("播放或暂停", "Play or Pause"))

                Button {
                    store.nextTrack()
                } label: {
                    Image(systemName: "forward.fill")
                        .font(.system(size: 24, weight: .bold))
                        .foregroundColor(textPrimary)
                        .frame(width: 58, height: 58)
                        .background(Color.white.opacity(0.08), in: Circle())
                }
                .accessibilityLabel(Tr("下一首", "Next"))

                Spacer(minLength: 0)

                VStack(spacing: 6) {
                    Button {
                        store.toggleShuffle()
                    } label: {
                        Image(systemName: "shuffle")
                            .font(.system(size: 16, weight: .bold))
                            .foregroundColor(store.shuffle ? accent : textDim)
                            .frame(width: 46, height: 34)
                            .background(Color.white.opacity(store.shuffle ? 0.16 : 0.06), in: RoundedRectangle(cornerRadius: 10))
                    }
                    .accessibilityLabel(Tr("随机播放", "Shuffle"))

                    Button {
                        store.cycleRepeat()
                    } label: {
                        Image(systemName: store.repeatMode == .one ? "repeat.1" : "repeat")
                            .font(.system(size: 16, weight: .bold))
                            .foregroundColor(store.repeatMode == .off ? textDim : accent)
                            .frame(width: 46, height: 34)
                            .background(Color.white.opacity(store.repeatMode == .off ? 0.06 : 0.16), in: RoundedRectangle(cornerRadius: 10))
                    }
                    .accessibilityLabel(Tr("循环模式", "Repeat"))
                }
            }

            Spacer(minLength: 0)
        }
        .padding(20)
        .background(cardBg, in: RoundedRectangle(cornerRadius: 18))
        .overlay(RoundedRectangle(cornerRadius: 18).stroke(cardStroke, lineWidth: 1))
    }

    private var currentLyricLine: String? {
        let doc = store.lyrics
        guard doc.synced, !doc.lines.isEmpty else { return nil }
        let idx = doc.indexAt(ms: Int(store.positionMs) + (store.currentTrack?.lyricOffsetMs ?? 0))
        guard idx >= 0 && idx < doc.lines.count else { return nil }
        return doc.lines[idx].text
    }

    // MARK: - Right Pane

    private var rightPane: some View {
        VStack(spacing: 0) {
            switch activeTab {
            case .now:
                HStack {
                    Text(Tr("歌词", "Lyrics"))
                        .font(.system(size: 18, weight: .bold))
                        .foregroundColor(textPrimary)
                    Spacer()
                    Button {
                        store.shuffleAll()
                    } label: {
                        HStack(spacing: 6) {
                            Image(systemName: "shuffle")
                            Text(Tr("随机播放全部", "Shuffle All"))
                        }
                        .font(.system(size: 14, weight: .bold))
                        .foregroundColor(accent)
                        .padding(.horizontal, 14)
                        .frame(height: 40)
                        .background(accent.opacity(0.14), in: RoundedRectangle(cornerRadius: 12))
                    }
                }
                .padding(16)
                Divider().background(Color.white.opacity(0.08))
                LyricsScrollView(primaryColor: textPrimary, secondaryColor: textDim.opacity(0.6), fontSize: 21)

            case .queue:
                paneHeader(title: Tr("播放队列 (\(store.queueItems.count))", "Queue (\(store.queueItems.count))"))
                ScrollView {
                    LazyVStack(spacing: 8) {
                        ForEach(store.queueItems, id: \.key) { entry in
                            let isCurrent = entry.key == store.currentKey
                            carTrackRow(track: entry.track, isCurrent: isCurrent) {
                                store.playEntry(entry)
                            }
                        }
                    }
                    .padding(12)
                }

            case .recent:
                paneHeader(title: Tr("最近播放", "Recently Played"))
                trackListView(tracks: store.recentTracks)

            case .favorites:
                let favs = store.tracks.filter { $0.rating >= 4 }.sorted { $0.rating > $1.rating }
                paneHeader(title: Tr("我喜欢的 (\(favs.count))", "Favorites (\(favs.count))"))
                trackListView(tracks: favs)

            case .library:
                libraryPane
            }
        }
        .background(cardBg, in: RoundedRectangle(cornerRadius: 18))
        .overlay(RoundedRectangle(cornerRadius: 18).stroke(cardStroke, lineWidth: 1))
    }

    private func paneHeader(title: String) -> some View {
        HStack {
            Text(title)
                .font(.system(size: 18, weight: .bold))
                .foregroundColor(textPrimary)
            Spacer()
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 14)
        .overlay(alignment: .bottom) {
            Divider().background(Color.white.opacity(0.08))
        }
    }

    private func trackListView(tracks: [Track]) -> some View {
        Group {
            if tracks.isEmpty {
                VStack {
                    Spacer()
                    Text(Tr("暂无歌曲", "No songs"))
                        .font(.system(size: 17, weight: .semibold))
                        .foregroundColor(textDim)
                    Spacer()
                }
            } else {
                ScrollView {
                    LazyVStack(spacing: 8) {
                        ForEach(Array(tracks.enumerated()), id: \.offset) { idx, track in
                            carTrackRow(track: track, isCurrent: track.id == store.currentTrack?.id) {
                                store.play(tracks: tracks, startIndex: idx)
                            }
                        }
                    }
                    .padding(12)
                }
            }
        }
    }

    private var libraryPane: some View {
        VStack(spacing: 0) {
            if let node = openedNode {
                let childTracks = store.carPlayChildren(parentId: node.id, limit: 200).compactMap(\.track)
                HStack(spacing: 10) {
                    Button {
                        openedNode = nil
                    } label: {
                        HStack(spacing: 4) {
                            Image(systemName: "chevron.left")
                            Text(Tr("返回", "Back"))
                        }
                        .font(.system(size: 15, weight: .bold))
                        .foregroundColor(textPrimary)
                        .padding(.horizontal, 14)
                        .frame(height: 44)
                        .background(Color.white.opacity(0.08), in: RoundedRectangle(cornerRadius: 12))
                    }
                    Text(node.title)
                        .font(.system(size: 18, weight: .bold))
                        .foregroundColor(textPrimary)
                        .lineLimit(1)
                    Spacer()
                    if !childTracks.isEmpty {
                        Button {
                            store.play(tracks: childTracks, startIndex: 0)
                        } label: {
                            HStack(spacing: 4) {
                                Image(systemName: "play.fill")
                                Text(Tr("播放全部", "Play All"))
                            }
                            .font(.system(size: 14, weight: .bold))
                            .foregroundColor(Color(hex: 0x08101A))
                            .padding(.horizontal, 14)
                            .frame(height: 44)
                            .background(accent, in: RoundedRectangle(cornerRadius: 12))
                        }
                    }
                }
                .padding(12)
                Divider().background(Color.white.opacity(0.08))
                trackListView(tracks: childTracks)
            } else {
                HStack(spacing: 8) {
                    ForEach(LibraryTab.allCases) { tab in
                        let selected = libraryTab == tab
                        Button {
                            libraryTab = tab
                        } label: {
                            Text(tab.title)
                                .font(.system(size: 15, weight: .bold))
                                .foregroundColor(selected ? Color(hex: 0x08101A) : textPrimary)
                                .frame(maxWidth: .infinity)
                                .frame(height: 44)
                                .background(selected ? accent : Color.white.opacity(0.06), in: RoundedRectangle(cornerRadius: 12))
                        }
                    }
                }
                .padding(12)
                Divider().background(Color.white.opacity(0.08))

                let parentId: String = {
                    switch libraryTab {
                    case .albums: return CarPlayBrowser.albumsId
                    case .artists: return CarPlayBrowser.artistsId
                    case .playlists: return CarPlayBrowser.playlistsId
                    }
                }()
                let nodes = store.carPlayChildren(parentId: parentId, limit: 200)
                if nodes.isEmpty {
                    VStack {
                        Spacer()
                        Text(Tr("暂无内容", "Empty"))
                            .font(.system(size: 17, weight: .semibold))
                            .foregroundColor(textDim)
                        Spacer()
                    }
                } else {
                    ScrollView {
                        LazyVStack(spacing: 8) {
                            ForEach(nodes) { node in
                                Button {
                                    openedNode = node
                                } label: {
                                    HStack(spacing: 12) {
                                        TrackArtworkView(track: node.coverTrack, cornerRadius: 10)
                                            .frame(width: 52, height: 52)
                                        VStack(alignment: .leading, spacing: 3) {
                                            Text(node.title)
                                                .font(.system(size: 17, weight: .bold))
                                                .foregroundColor(textPrimary)
                                                .lineLimit(1)
                                            if !node.subtitle.isEmpty {
                                                Text(node.subtitle)
                                                    .font(.system(size: 14))
                                                    .foregroundColor(textDim)
                                                    .lineLimit(1)
                                            }
                                        }
                                        Spacer()
                                        Image(systemName: "chevron.right")
                                            .font(.system(size: 16, weight: .semibold))
                                            .foregroundColor(textDim)
                                    }
                                    .padding(.horizontal, 12)
                                    .frame(minHeight: 68)
                                    .background(Color.white.opacity(0.04), in: RoundedRectangle(cornerRadius: 14))
                                }
                            }
                        }
                        .padding(12)
                    }
                }
            }
        }
    }

    private func carTrackRow(track: Track, isCurrent: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 12) {
                TrackArtworkView(track: track, cornerRadius: 10)
                    .frame(width: 48, height: 48)
                VStack(alignment: .leading, spacing: 3) {
                    Text(track.displayTitle)
                        .font(.system(size: 17, weight: isCurrent ? .bold : .semibold))
                        .foregroundColor(isCurrent ? accent : textPrimary)
                        .lineLimit(1)
                    Text(track.displayArtist)
                        .font(.system(size: 14))
                        .foregroundColor(textDim)
                        .lineLimit(1)
                }
                Spacer()
                if isCurrent {
                    Image(systemName: store.playbackState == .playing ? "speaker.wave.2.fill" : "pause.fill")
                        .font(.system(size: 16))
                        .foregroundColor(accent)
                }
                Text(track.durationText)
                    .font(.system(size: 13).monospacedDigit())
                    .foregroundColor(textDim)
            }
            .padding(.horizontal, 12)
            .frame(minHeight: 62)
            .background(isCurrent ? accent.opacity(0.14) : Color.white.opacity(0.04), in: RoundedRectangle(cornerRadius: 14))
        }
    }

    private var compactMiniControls: some View {
        HStack(spacing: 12) {
            TrackArtworkView(track: store.currentTrack, cornerRadius: 8)
                .frame(width: 46, height: 46)
            VStack(alignment: .leading, spacing: 2) {
                Text(store.currentTrack?.displayTitle ?? "Old Player")
                    .font(.system(size: 15, weight: .bold))
                    .foregroundColor(textPrimary)
                    .lineLimit(1)
                Text(store.currentTrack?.displayArtist ?? "")
                    .font(.system(size: 13))
                    .foregroundColor(textDim)
                    .lineLimit(1)
            }
            Spacer()
            Button { store.previousTrack() } label: {
                Image(systemName: "backward.fill")
                    .font(.system(size: 20))
                    .foregroundColor(textPrimary)
                    .frame(width: 44, height: 44)
            }
            Button { store.togglePlayPause() } label: {
                Image(systemName: store.playbackState == .playing ? "pause.fill" : "play.fill")
                    .font(.system(size: 22))
                    .foregroundColor(Color(hex: 0x08101A))
                    .offset(x: store.playbackState == .playing ? 0 : 2)
                    .frame(width: 48, height: 48)
                    .background(accent, in: Circle())
            }
            Button { store.nextTrack() } label: {
                Image(systemName: "forward.fill")
                    .font(.system(size: 20))
                    .foregroundColor(textPrimary)
                    .frame(width: 44, height: 44)
            }
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 10)
        .background(cardBg, in: RoundedRectangle(cornerRadius: 16))
        .overlay(RoundedRectangle(cornerRadius: 16).stroke(cardStroke, lineWidth: 1))
    }
}
