import OldPlayerCore
import SwiftUI
import UIKit

private enum PodLayer {
    case menu, now, flow, lyrics, viz
}

private struct PodItem: Identifiable {
    let id = UUID()
    let title: String
    let leads: Bool
    let value: String?
    let action: () -> Void
}

private struct PodMenuScreen {
    let title: String
    let items: [PodItem]
    var selectedIndex: Int = 0
}

/// Classic iPod Classic skin drawn 100% in code with brushed silver chassis, recessed LCD screen,
/// split-screen menu, interactive Click Wheel with haptic ticks, and 3D Cover Flow album flip.
struct IpodSkin: View {
    @EnvironmentObject private var store: PlayerStore
    @State private var layer: PodLayer = .menu
    @State private var stack: [PodMenuScreen] = []
    @State private var flowIndex = 0
    @State private var flowFlipped = false
    @State private var lastAngle: Double? = nil
    @State private var angleAccumulator: Double = 0
    private let haptics = UISelectionFeedbackGenerator()

    var body: some View {
        ZStack {
            // Brushed metallic silver faceplate
            LinearGradient(
                stops: [
                    .init(color: Color(hex: 0xECEEF1), location: 0.0),
                    .init(color: Color(hex: 0xCFD3D9), location: 0.45),
                    .init(color: Color(hex: 0xB8BDC5), location: 1.0)
                ],
                startPoint: .topLeading,
                endPoint: .bottomTrailing
            )
            .ignoresSafeArea()

            VStack(spacing: 22) {
                // Recessed LCD screen
                lcdScreen
                    .padding(.horizontal, 16)
                    .padding(.top, 10)
                    .frame(maxHeight: 360)

                // Interactive Click Wheel
                clickWheel
                    .padding(.bottom, 18)
            }
        }
        .onAppear {
            if stack.isEmpty {
                stack = [mainMenu()]
            }
        }
    }

    // MARK: - LCD Screen

    private var lcdScreen: some View {
        VStack(spacing: 0) {
            // Status bar
            HStack(spacing: 6) {
                Text(statusTitle)
                    .font(.system(size: 12, weight: .bold))
                    .foregroundColor(Color(hex: 0x1A1F26))
                    .lineLimit(1)
                Spacer()
                if store.playbackState == .playing {
                    Image(systemName: "play.fill")
                        .font(.system(size: 10))
                        .foregroundColor(Color(hex: 0x2068D6))
                } else if store.playbackState == .paused {
                    Image(systemName: "pause.fill")
                        .font(.system(size: 10))
                        .foregroundColor(Color(hex: 0x555E6B))
                }
                Image(systemName: "battery.75")
                    .font(.system(size: 13))
                    .foregroundColor(Color(hex: 0x2C7D32))
            }
            .padding(.horizontal, 10)
            .frame(height: 24)
            .background(vGrad(0xF8FAFC, 0xC6CFD9))
            .overlay(Rectangle().frame(height: 1).foregroundColor(Color(hex: 0x8E98A6)), alignment: .bottom)

            // Body
            ZStack {
                switch layer {
                case .menu:
                    menuBody
                case .now:
                    nowPlayingBody
                case .flow:
                    CoverFlowView(
                        albums: store.albums,
                        selectedIndex: $flowIndex,
                        isFlipped: $flowFlipped,
                        showBottomLabel: true,
                        backCardCompact: true
                    )
                case .lyrics:
                    LyricsScrollView(primaryColor: .white, secondaryColor: .white.opacity(0.5), fontSize: 15)
                        .background(Color(hex: 0x101318))
                case .viz:
                    VizStageView()
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .background(Color.white)
        .clipShape(RoundedRectangle(cornerRadius: 8))
        .overlay(RoundedRectangle(cornerRadius: 8).stroke(Color(hex: 0x3C4148), lineWidth: 3))
        .shadow(color: .white.opacity(0.65), radius: 0, y: 1)
    }

    private var statusTitle: String {
        switch layer {
        case .menu: return stack.last?.title ?? "Old Player"
        case .now: return Tr("正在播放", "Now Playing")
        case .flow: return "Cover Flow"
        case .lyrics: return Tr("歌词", "Lyrics")
        case .viz: return Tr("效果", "Effects")
        }
    }

    private var menuBody: some View {
        let cur = stack.last ?? mainMenu()
        return HStack(spacing: 0) {
            ScrollViewReader { proxy in
                ScrollView {
                    VStack(spacing: 0) {
                        ForEach(Array(cur.items.enumerated()), id: \.element.id) { idx, item in
                            let selected = idx == cur.selectedIndex
                            Button {
                                if !stack.isEmpty { stack[stack.count - 1].selectedIndex = idx }
                                item.action()
                            } label: {
                                HStack {
                                    Text(item.title)
                                        .font(.system(size: 13.5, weight: .bold))
                                        .foregroundColor(selected ? .white : Color(hex: 0x1C2026))
                                        .lineLimit(1)
                                    Spacer()
                                    if let val = item.value {
                                        Text(val)
                                            .font(.system(size: 12))
                                            .foregroundColor(selected ? .white.opacity(0.9) : Color(hex: 0x69727D))
                                    } else if item.leads {
                                        Image(systemName: "chevron.right")
                                            .font(.system(size: 11, weight: .bold))
                                            .foregroundColor(selected ? .white : Color(hex: 0x555E6B))
                                    }
                                }
                                .padding(.horizontal, 9)
                                .frame(height: 28)
                                .background(selected ? vGrad(0x5DA4F7, 0x1D65DC) : vGrad(0xFFFFFF, 0xFFFFFF))
                            }
                            .buttonStyle(.plain)
                            .id(idx)
                        }
                    }
                }
                .onChange(of: cur.selectedIndex) { _, idx in
                    proxy.scrollTo(idx, anchor: .center)
                }
            }
            .frame(maxWidth: .infinity)
            .background(Color.white)

            Rectangle()
                .fill(Color(hex: 0xC6CCD4))
                .frame(width: 1)

            // Right split-screen artwork preview
            ZStack {
                vGrad(0x2D333C, 0x101318)
                ReflectedArtworkView(track: store.currentTrack ?? store.tracks.first, reflectionFraction: 0.22)
                    .padding(14)
            }
            .frame(width: 138)
        }
    }

    private var nowPlayingBody: some View {
        VStack(spacing: 8) {
            HStack(spacing: 12) {
                ReflectedArtworkView(track: store.currentTrack, reflectionFraction: 0.2)
                    .frame(width: 126, height: 146)
                VStack(alignment: .leading, spacing: 4) {
                    Text(store.currentTrack?.displayTitle ?? Tr("未在播放", "Nothing Playing"))
                        .font(.system(size: 15, weight: .bold))
                        .foregroundColor(Color(hex: 0x14181E))
                        .lineLimit(2)
                    Text(store.currentTrack?.displayArtist ?? "")
                        .font(.system(size: 12.5, weight: .semibold))
                        .foregroundColor(Color(hex: 0x4A525D))
                        .lineLimit(1)
                    Text(store.currentTrack?.displayAlbum ?? "")
                        .font(.system(size: 12))
                        .foregroundColor(Color(hex: 0x6C7580))
                        .lineLimit(1)
                    if let t = store.currentTrack {
                        StarRatingView(rating: t.rating, activeColor: Color(hex: 0x2068D6), inactiveColor: Color(hex: 0xCBD1D9), size: 12) { r in
                            store.setRating(track: t, rating: r)
                        }
                        .padding(.top, 4)
                    }
                    Spacer()
                }
                .padding(.top, 12)
                Spacer()
            }
            .padding(.horizontal, 12)

            // Glossy blue LCD progress bar
            VStack(spacing: 3) {
                GeometryReader { geo in
                    ZStack(alignment: .leading) {
                        RoundedRectangle(cornerRadius: 4)
                            .fill(vGrad(0xD3D9E0, 0xEFF2F5))
                            .overlay(RoundedRectangle(cornerRadius: 4).stroke(Color(hex: 0x9FA7B2), lineWidth: 1))
                        RoundedRectangle(cornerRadius: 4)
                            .fill(vGrad((0.0, 0x77B9FF), (0.5, 0x2F7BEA), (1.0, 0x1855B8)))
                            .frame(width: max(0, geo.size.width * store.progress))
                    }
                }
                .frame(height: 11)
                HStack {
                    Text(Track.formatTime(ms: store.positionMs))
                    Spacer()
                    Text("-\(Track.formatTime(ms: max(0, store.durationMs - store.positionMs)))")
                }
                .font(.system(size: 11, weight: .semibold).monospacedDigit())
                .foregroundColor(Color(hex: 0x353D47))
            }
            .padding(.horizontal, 14)
            .padding(.bottom, 10)
        }
        .background(vGrad(0xFFFFFF, 0xE7ECF2))
    }

    // MARK: - Click Wheel

    private var clickWheel: some View {
        let outer: CGFloat = 248
        let inner: CGFloat = 86

        return ZStack {
            // Outer white ring
            Circle()
                .fill(vGrad(0xFFFFFF, 0xE4E7EC))
                .frame(width: outer, height: outer)
                .overlay(Circle().stroke(Color(hex: 0xA8AEB8), lineWidth: 1.5))
                .shadow(color: .black.opacity(0.18), radius: 8, y: 4)

            // Labels
            VStack {
                Button { onMenuPressed() } label: {
                    Text("MENU")
                        .font(.system(size: 14, weight: .bold))
                        .foregroundColor(Color(hex: 0x7C838D))
                        .padding(12)
                }
                Spacer()
                Button { store.togglePlayPause() } label: {
                    Image(systemName: "playpause.fill")
                        .font(.system(size: 15))
                        .foregroundColor(Color(hex: 0x7C838D))
                        .padding(12)
                }
            }
            .frame(height: outer - 8)

            HStack {
                Button { store.previousTrack() } label: {
                    Image(systemName: "backward.end.alt.fill")
                        .font(.system(size: 15))
                        .foregroundColor(Color(hex: 0x7C838D))
                        .padding(12)
                }
                Spacer()
                Button { store.nextTrack() } label: {
                    Image(systemName: "forward.end.alt.fill")
                        .font(.system(size: 15))
                        .foregroundColor(Color(hex: 0x7C838D))
                        .padding(12)
                }
            }
            .frame(width: outer - 8)

            // Center select button
            Button { onCenterPressed() } label: {
                Circle()
                    .fill(vGrad(0xD3D7DD, 0xF0F2F5))
                    .frame(width: inner, height: inner)
                    .overlay(Circle().stroke(Color(hex: 0xA6ACB6), lineWidth: 1.2))
            }
            .buttonStyle(.plain)
        }
        .frame(width: outer, height: outer)
        .gesture(
            DragGesture(minimumDistance: 8)
                .onChanged { value in
                    let center = CGPoint(x: outer / 2, y: outer / 2)
                    let dx = value.location.x - center.x
                    let dy = value.location.y - center.y
                    let dist = sqrt(dx * dx + dy * dy)
                    guard dist > inner * 0.45 else { return }

                    let angle = atan2(dy, dx)
                    if let last = lastAngle {
                        var delta = angle - last
                        if delta > .pi { delta -= 2 * .pi }
                        if delta < -.pi { delta += 2 * .pi }
                        angleAccumulator += delta
                        let threshold = 0.42
                        while abs(angleAccumulator) >= threshold {
                            let step = angleAccumulator > 0 ? 1 : -1
                            angleAccumulator -= Double(step) * threshold
                            handleWheelStep(step)
                        }
                    }
                    lastAngle = angle
                }
                .onEnded { _ in
                    lastAngle = nil
                    angleAccumulator = 0
                }
        )
    }

    private func handleWheelStep(_ step: Int) {
        if store.settings.wheelClicks {
            haptics.selectionChanged()
        }
        switch layer {
        case .menu:
            guard !stack.isEmpty else { return }
            let last = stack.count - 1
            let maxIdx = max(0, stack[last].items.count - 1)
            stack[last].selectedIndex = min(maxIdx, max(0, stack[last].selectedIndex + step))
        case .flow:
            if !store.albums.isEmpty && !flowFlipped {
                withAnimation(.spring(response: 0.28, dampingFraction: 0.85)) {
                    flowIndex = min(store.albums.count - 1, max(0, flowIndex + step))
                }
            }
        case .now, .lyrics, .viz:
            store.setVolume(store.settings.volume + Float(step) * 0.04)
        }
    }

    private func onMenuPressed() {
        switch layer {
        case .flow:
            if flowFlipped {
                flowFlipped = false
            } else {
                layer = .menu
            }
        case .now, .lyrics, .viz:
            layer = .menu
        case .menu:
            if stack.count > 1 { stack.removeLast() }
        }
    }

    private func onCenterPressed() {
        switch layer {
        case .menu:
            guard let cur = stack.last, cur.items.indices.contains(cur.selectedIndex) else { return }
            cur.items[cur.selectedIndex].action()
        case .flow:
            flowFlipped.toggle()
        case .now:
            layer = .lyrics
        case .lyrics:
            layer = .viz
        case .viz:
            layer = .now
        }
    }

    // MARK: - Menu Builders

    private func push(_ screen: PodMenuScreen) {
        stack.append(screen)
        layer = .menu
    }

    private func mainMenu() -> PodMenuScreen {
        PodMenuScreen(title: "Old Player", items: [
            PodItem(title: "Cover Flow", leads: true, value: nil) {
                flowFlipped = false
                if let cur = store.currentTrack,
                   let idx = store.albums.firstIndex(where: { $0.tracks.contains(where: { $0.id == cur.id }) }) {
                    flowIndex = idx
                }
                layer = .flow
            },
            PodItem(title: Tr("音乐", "Music"), leads: true, value: nil) { push(musicMenu()) },
            PodItem(title: Tr("随机播放歌曲", "Shuffle Songs"), leads: false, value: nil) {
                store.shuffleAll()
                layer = .now
            },
            PodItem(title: Tr("效果", "Effects"), leads: true, value: nil) { push(effectsMenu()) },
            PodItem(title: Tr("歌词", "Lyrics"), leads: true, value: nil) { layer = .lyrics },
            PodItem(title: Tr("设置", "Settings"), leads: true, value: nil) { push(settingsMenu()) },
            PodItem(title: Tr("正在播放", "Now Playing"), leads: true, value: nil) { layer = .now }
        ])
    }

    private func musicMenu() -> PodMenuScreen {
        PodMenuScreen(title: Tr("音乐", "Music"), items: [
            PodItem(title: Tr("播放列表", "Playlists"), leads: true, value: nil) {
                let normal = store.playlists.map { pl in
                    PodItem(title: pl.name, leads: true, value: nil) {
                        push(trackScreen(title: pl.name, list: store.playlistTracks(pl)))
                    }
                }
                let smart = store.smartPlaylists.map { sp in
                    PodItem(title: "✦ \(sp.name)", leads: true, value: nil) {
                        push(trackScreen(title: sp.name, list: store.evaluateSmartPlaylist(sp)))
                    }
                }
                push(PodMenuScreen(title: Tr("播放列表", "Playlists"), items: smart + normal))
            },
            PodItem(title: Tr("艺术家", "Artists"), leads: true, value: nil) {
                push(groupScreen(title: Tr("艺术家", "Artists"), groups: store.artists))
            },
            PodItem(title: Tr("专辑", "Albums"), leads: true, value: nil) {
                push(groupScreen(title: Tr("专辑", "Albums"), groups: store.albums))
            },
            PodItem(title: Tr("歌曲", "Songs"), leads: true, value: nil) {
                push(trackScreen(title: Tr("歌曲", "Songs"), list: store.tracksForSection(.songs)))
            },
            PodItem(title: Tr("最近播放", "Recently Played"), leads: true, value: nil) {
                push(trackScreen(title: Tr("最近播放", "Recently Played"), list: store.recentTracks))
            },
            PodItem(title: Tr("我喜欢的", "Favorites"), leads: true, value: nil) {
                push(trackScreen(title: Tr("我喜欢的", "Favorites"), list: store.tracksForSection(.favorites)))
            }
        ])
    }

    private func groupScreen(title: String, groups: [AlbumGroup]) -> PodMenuScreen {
        PodMenuScreen(title: title, items: groups.map { g in
            PodItem(title: g.title, leads: true, value: nil) {
                push(trackScreen(title: g.title, list: g.tracks))
            }
        })
    }

    private func trackScreen(title: String, list: [Track]) -> PodMenuScreen {
        PodMenuScreen(title: title, items: list.enumerated().map { idx, t in
            PodItem(title: t.displayTitle, leads: false, value: nil) {
                store.play(tracks: list, startIndex: idx)
                layer = .now
            }
        })
    }

    private func effectsMenu() -> PodMenuScreen {
        var items: [PodItem] = [
            PodItem(
                title: store.settings.vizLowRes ? Tr("画质：低清", "Quality: Low-res") : Tr("画质：高清", "Quality: HD"),
                leads: false,
                value: Tr("切换", "Toggle")
            ) {
                store.settings.vizLowRes.toggle()
                layer = .viz
            }
        ]
        items.append(contentsOf: store.allVizPresets.map { p in
            PodItem(title: p.fullName, leads: false, value: nil) {
                store.settings.vizPresetId = p.id
                layer = .viz
            }
        })
        return PodMenuScreen(title: Tr("效果", "Effects"), items: items)
    }

    private func settingsMenu() -> PodMenuScreen {
        PodMenuScreen(title: Tr("设置", "Settings"), items: [
            PodItem(title: Tr("皮肤", "Skin"), leads: true, value: nil) {
                push(PodMenuScreen(title: Tr("皮肤", "Skin"), items: SkinId.allCases.map { s in
                    PodItem(title: s.title, leads: false, value: store.settings.skin == s ? "✓" : nil) {
                        store.settings.skin = s
                    }
                }))
            },
            PodItem(title: Tr("导入音乐文件夹", "Import Music Folder"), leads: false, value: nil) {
                store.showFolderImporter = true
            },
            PodItem(title: Tr("重新扫描音乐", "Scan for Music"), leads: false, value: nil) {
                Task { await store.rescan(force: true) }
            },
            PodItem(title: Tr("声音与更多…", "Sound and More…"), leads: false, value: nil) {
                store.showSettingsSheet = true
            }
        ])
    }
}
