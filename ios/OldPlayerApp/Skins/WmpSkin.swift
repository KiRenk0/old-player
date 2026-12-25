import OldPlayerCore
import SwiftUI

enum WmpStyle {
    case eleven
    case nine
}

private enum WmpTab {
    case nowPlaying, library, lyrics, viz, queue
}

/// Pure-code Windows Media Player 11 (Vista Aero dark glass + cyan orb) and
/// Windows Media Player 9 Classic Silver (XP blue title bar + brushed silver shell + left task bar + emerald sliders).
struct WmpSkin: View {
    @EnvironmentObject private var store: PlayerStore
    let style: WmpStyle
    @State private var tab: WmpTab = .nowPlaying

    private var isNine: Bool { style == .nine }

    private var frameGrad: LinearGradient {
        isNine
            ? vGrad((0.0, 0xE6ECF5), (0.06, 0xC9D3E2), (0.5, 0xAEBACD), (1.0, 0x8C9AB1))
            : vGrad(0x0B0C0E, 0x16191D)
    }

    private var barGrad: LinearGradient {
        isNine
            ? vGrad((0.0, 0xEEF3FA), (0.07, 0xD2DBE9), (0.48, 0xB6C3D8), (0.52, 0x9EADC4), (1.0, 0x7D8FA9))
            : vGrad((0.0, 0x5A616A), (0.06, 0x2C3036), (0.48, 0x191B1F), (0.5, 0x060607), (1.0, 0x101215))
    }

    private var accent: Color { isNine ? Color(hex: 0x2A5EB8) : Color(hex: 0x1583A8) }
    private var barText: Color { isNine ? Color(hex: 0x1A2B48) : Color(hex: 0xE9EEF2) }
    private var barDim: Color { isNine ? Color(hex: 0x4D6080) : Color(hex: 0x98A2AB) }
    private var lcdHighlight: Color { isNine ? Color(hex: 0x9EFF7A) : Color(hex: 0x62E2FF) }

    var body: some View {
        VStack(spacing: 0) {
            if isNine {
                xpTitleBar
            } else {
                wmp11TabStrip
            }

            HStack(spacing: 0) {
                if isNine {
                    wmp9TaskBar
                }
                mainContent
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }

            transportBar
        }
        .background(frameGrad.ignoresSafeArea())
    }

    // MARK: - WMP 9 XP Title Bar & Left Vertical Metal Task Bar

    private var xpTitleBar: some View {
        HStack(spacing: 8) {
            Image(systemName: "play.circle.fill")
                .font(.system(size: 16))
                .foregroundColor(Color(hex: 0x8CE3FF))
            Text("Old Player — WMP 9")
                .font(.system(size: 14, weight: .bold))
                .foregroundColor(.white)
                .shadow(color: .black.opacity(0.6), radius: 1, y: 1)
            Spacer()
            Button { store.showSettingsSheet = true } label: {
                Image(systemName: "gearshape.fill")
                    .font(.system(size: 15))
                    .foregroundColor(.white)
                    .padding(6)
            }
        }
        .padding(.horizontal, 10)
        .frame(height: 36)
        .background(vGrad((0.0, 0x3D8BF5), (0.12, 0x0B5BE5), (0.85, 0x0444B8), (1.0, 0x0A348E)))
    }

    private var wmp9TaskBar: some View {
        VStack(spacing: 6) {
            taskBtn(.nowPlaying, icon: "play.rectangle.fill", label: Tr("播放", "Play"))
            taskBtn(.library, icon: "music.note.list", label: Tr("曲库", "Lib"))
            taskBtn(.lyrics, icon: "text.quote", label: Tr("歌词", "Lyric"))
            taskBtn(.viz, icon: "waveform.path.ecg", label: Tr("效果", "Viz"))
            taskBtn(.queue, icon: "list.number", label: Tr("队列", "Queue"))
            Spacer()
            Button { store.showFolderImporter = true } label: {
                Image(systemName: "folder.badge.plus")
                    .font(.system(size: 16))
                    .foregroundColor(Color(hex: 0x1A2B48))
                    .frame(width: 48, height: 34)
            }
        }
        .padding(.vertical, 8)
        .frame(width: 58)
        .background(vGrad((0.0, 0xE8EEF6), (0.5, 0xC2CEDE), (1.0, 0x99A9C0)))
        .overlay(Rectangle().frame(width: 1).foregroundColor(Color(hex: 0x5D6F8A)), alignment: .trailing)
    }

    private func taskBtn(_ target: WmpTab, icon: String, label: String) -> some View {
        let on = tab == target
        return Button { tab = target } label: {
            VStack(spacing: 2) {
                Image(systemName: icon)
                    .font(.system(size: 15))
                Text(label)
                    .font(.system(size: 9.5, weight: .bold))
            }
            .foregroundColor(on ? Color(hex: 0x13264A) : Color(hex: 0x3D4E69))
            .frame(width: 48, height: 44)
            .background(on ? vGrad(0xFFFFFF, 0xA9CCF4) : vGrad(0xE6EDF6, 0xC7D3E3), in: RoundedRectangle(cornerRadius: 5))
            .overlay(RoundedRectangle(cornerRadius: 5).stroke(on ? Color(hex: 0x3E70B8) : Color(hex: 0x7A8BA3), lineWidth: 1))
        }
        .buttonStyle(.plain)
    }

    // MARK: - WMP 11 Dark Glass Tab Strip

    private var wmp11TabStrip: some View {
        HStack(spacing: 6) {
            tabPill(.nowPlaying, title: Tr("正在播放", "Now Playing"))
            tabPill(.library, title: Tr("媒体库", "Library"))
            tabPill(.lyrics, title: Tr("歌词", "Lyrics"))
            tabPill(.viz, title: Tr("效果", "Viz"))
            tabPill(.queue, title: Tr("队列", "Queue"))
            Spacer()
            Button { store.showSettingsSheet = true } label: {
                Image(systemName: "gearshape.fill")
                    .font(.system(size: 15))
                    .foregroundColor(Color(hex: 0xC5D2DD))
                    .padding(6)
            }
        }
        .padding(.horizontal, 8)
        .frame(height: 40)
        .background(vGrad((0.0, 0x2E3238), (0.5, 0x15171A), (0.51, 0x08090A), (1.0, 0x121417)))
    }

    private func tabPill(_ target: WmpTab, title: String) -> some View {
        let on = tab == target
        return Button { tab = target } label: {
            Text(title)
                .font(.system(size: 11.5, weight: .semibold))
                .foregroundColor(.white)
                .lineLimit(1)
                .padding(.horizontal, 9)
                .padding(.vertical, 6)
                .background(
                    on ? vGrad((0.0, 0x5E9FB8), (0.5, 0x1C6078), (0.51, 0x083A4C), (1.0, 0x1F8AA6))
                       : vGrad(0x23272C, 0x121417),
                    in: RoundedRectangle(cornerRadius: 4)
                )
                .overlay(RoundedRectangle(cornerRadius: 4).stroke(on ? Color(hex: 0x2E9DBE) : Color.black.opacity(0.6), lineWidth: 1))
        }
        .buttonStyle(.plain)
    }

    // MARK: - Main Content

    @ViewBuilder
    private var mainContent: some View {
        switch tab {
        case .nowPlaying:
            VStack(spacing: 12) {
                if store.tracks.isEmpty {
                    EmptyLibraryView(textColor: isNine ? Color(hex: 0x1A2B48) : .white)
                } else {
                    ReflectedArtworkView(track: store.currentTrack, reflectionFraction: 0.2)
                        .padding(.horizontal, 36)
                        .padding(.top, 16)
                    VStack(spacing: 3) {
                        Text(store.currentTrack?.displayTitle ?? Tr("准备就绪", "Ready"))
                            .font(.system(size: 17, weight: .bold))
                            .foregroundColor(isNine ? lcdHighlight : .white)
                            .lineLimit(1)
                        Text(store.currentTrack?.displayArtist ?? "")
                            .font(.system(size: 13))
                            .foregroundColor(.white.opacity(0.75))
                            .lineLimit(1)
                        if let t = store.currentTrack {
                            StarRatingView(rating: t.rating, activeColor: isNine ? Color(hex: 0x9EFF7A) : Color(hex: 0x62E2FF)) { r in
                                store.setRating(track: t, rating: r)
                            }
                            .padding(.top, 4)
                        }
                    }
                    .padding(.horizontal, 16)
                    .padding(.bottom, 12)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(isNine ? vGrad(0x162642, 0x0E192D) : vGrad(0x0B0F17, 0x020305))

        case .library:
            VStack(spacing: 0) {
                HStack {
                    Image(systemName: "magnifyingglass")
                        .foregroundColor(.gray)
                    TextField(Tr("搜索", "Search"), text: $store.searchQuery)
                        .font(.system(size: 13))
                    Spacer()
                    Menu {
                        ForEach(OldPlayerCore.SortOrder.allCases) { order in
                            Button(order.title) { store.settings.sortOrder = order }
                        }
                    } label: {
                        Image(systemName: "arrow.up.arrow.down")
                            .foregroundColor(accent)
                    }
                }
                .padding(8)
                .background(Color.white)
                .overlay(Rectangle().frame(height: 1).foregroundColor(Color(hex: 0xC3CFE0)), alignment: .bottom)

                if store.tracks.isEmpty {
                    EmptyLibraryView()
                } else {
                    List(Array(store.filteredTracks.enumerated()), id: \.element.id) { idx, t in
                        let isCur = t.id == store.currentTrack?.id
                        Button {
                            store.play(tracks: store.filteredTracks, startIndex: idx)
                            tab = .nowPlaying
                        } label: {
                            HStack {
                                VStack(alignment: .leading, spacing: 2) {
                                    Text(t.displayTitle)
                                        .font(.system(size: 14, weight: isCur ? .bold : .medium))
                                        .foregroundColor(isCur ? accent : Color(hex: 0x1A2230))
                                        .lineLimit(1)
                                    Text("\(t.displayArtist) · \(t.displayAlbum)")
                                        .font(.system(size: 11.5))
                                        .foregroundColor(Color(hex: 0x627084))
                                        .lineLimit(1)
                                }
                                Spacer()
                                Text(t.durationText)
                                    .font(.system(size: 12))
                                    .foregroundColor(Color(hex: 0x627084))
                            }
                        }
                        .contextMenu { TrackContextMenuContent(track: t) }
                    }
                    .listStyle(.plain)
                }
            }
            .background(Color.white)

        case .lyrics:
            LyricsScrollView(primaryColor: isNine ? lcdHighlight : .white, secondaryColor: .white.opacity(0.45), fontSize: 18)
                .background(isNine ? Color(hex: 0x121F36) : Color.black)

        case .viz:
            VizStageView()

        case .queue:
            QueueListView(
                textColor: isNine ? Color(hex: 0xE6EEFC) : .white,
                dimColor: .white.opacity(0.62),
                accentColor: lcdHighlight,
                rowBgEven: Color.white.opacity(0.06),
                rowBgOdd: Color.white.opacity(0.02)
            )
            .background(isNine ? Color(hex: 0x1B2B4A) : Color(hex: 0x0E1218))
        }
    }

    // MARK: - Transport Bar & Recessed LCD

    private var transportBar: some View {
        VStack(spacing: 6) {
            // WMP seek bar (emerald green for WMP 9, cyan for WMP 11)
            GeometryReader { geo in
                let w = geo.size.width
                let r: CGFloat = 8
                let usable = max(1, w - 2 * r)
                let x = r + usable * store.progress
                ZStack(alignment: .leading) {
                    Capsule()
                        .fill(Color(hex: isNine ? 0x1B263B : 0x1A1D21))
                        .frame(height: 8)
                    Capsule()
                        .fill(
                            isNine
                                ? vGrad((0.0, 0xD8FF9E), (0.48, 0x6AD942), (1.0, 0x2E9622))
                                : vGrad((0.0, 0xA5F0FF), (0.5, 0x35B7DB), (1.0, 0x1580A8))
                        )
                        .frame(width: max(8, x), height: 8)
                    Circle()
                        .fill(vGrad(0xFFFFFF, 0xA5B7D1))
                        .frame(width: r * 2, height: r * 2)
                        .overlay(Circle().stroke(Color.black.opacity(0.5), lineWidth: 1))
                        .position(x: x, y: geo.size.height / 2)
                }
                .contentShape(Rectangle())
                .gesture(
                    DragGesture(minimumDistance: 0)
                        .onChanged { g in
                            store.seek(progress: Double((g.location.x - r) / usable))
                        }
                )
            }
            .frame(height: 20)
            .padding(.horizontal, 12)

            // Recessed LCD readout
            HStack {
                Text(store.currentTrack?.displayTitle ?? "Old Player")
                    .font(.system(size: 11.5, weight: .bold))
                    .foregroundColor(lcdHighlight)
                    .lineLimit(1)
                Spacer()
                Text("\(Track.formatTime(ms: store.positionMs)) / \(Track.formatTime(ms: store.durationMs))")
                    .font(.system(size: 11, weight: .bold).monospacedDigit())
                    .foregroundColor(lcdHighlight)
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 4)
            .background(Color(hex: 0x0B131E), in: RoundedRectangle(cornerRadius: 4))
            .overlay(RoundedRectangle(cornerRadius: 4).stroke(Color(hex: 0x485975), lineWidth: 1))
            .padding(.horizontal, 12)

            // Controls with glowing round Play orb
            HStack(spacing: 16) {
                Button { store.toggleShuffle() } label: {
                    Image(systemName: "shuffle")
                        .font(.system(size: 15))
                        .foregroundColor(store.shuffle ? accent : barDim)
                }
                Button { store.cycleRepeat() } label: {
                    Image(systemName: store.repeatMode == .one ? "repeat.1" : "repeat")
                        .font(.system(size: 15))
                        .foregroundColor(store.repeatMode == .off ? barDim : accent)
                }
                Spacer()
                Button { store.previousTrack() } label: {
                    Image(systemName: "backward.fill")
                        .font(.system(size: 18))
                        .foregroundColor(barText)
                        .frame(width: 38, height: 34)
                        .background(barGrad, in: Capsule())
                        .overlay(Capsule().stroke(Color.black.opacity(0.35), lineWidth: 1))
                }
                // Iconic glowing orb Play/Pause button
                Button { store.togglePlayPause() } label: {
                    ZStack {
                        Circle()
                            .fill(
                                isNine
                                    ? vGrad((0.0, 0x98C0FA), (0.45, 0x3C76DB), (0.5, 0x1C4EB0), (1.0, 0x2C68CF))
                                    : vGrad((0.0, 0x5B93D0), (0.45, 0x1C4E96), (0.5, 0x0A2C66), (1.0, 0x0C3C82))
                            )
                            .frame(width: 52, height: 52)
                            .overlay(Circle().stroke(Color.white.opacity(0.65), lineWidth: 1.5))
                            .shadow(color: accent.opacity(0.75), radius: 8)
                        Image(systemName: store.playbackState == .playing ? "pause.fill" : "play.fill")
                            .font(.system(size: 22, weight: .bold))
                            .foregroundColor(.white)
                    }
                }
                Button { store.nextTrack() } label: {
                    Image(systemName: "forward.fill")
                        .font(.system(size: 18))
                        .foregroundColor(barText)
                        .frame(width: 38, height: 34)
                        .background(barGrad, in: Capsule())
                        .overlay(Capsule().stroke(Color.black.opacity(0.35), lineWidth: 1))
                }
                Spacer()
                Button {
                    store.settings.vizLowRes.toggle()
                } label: {
                    Text(store.settings.vizLowRes ? "LO" : "HD")
                        .font(.system(size: 10, weight: .bold))
                        .foregroundColor(barText)
                        .padding(.horizontal, 7)
                        .padding(.vertical, 4)
                        .overlay(RoundedRectangle(cornerRadius: 4).stroke(barDim, lineWidth: 1))
                }
            }
            .padding(.horizontal, 14)
        }
        .padding(.vertical, 9)
        .background(barGrad)
    }
}
