import OldPlayerCore
import SwiftUI
import UIKit

private enum PodLayer: Equatable {
    case menu, now, flow, lyrics, viz
}

private enum PodWheelKey: Equatable {
    case menu, previous, next, playPause, centre
}

private struct PodItem: Identifiable {
    let id = UUID()
    let title: String
    let leads: Bool
    let coverTrack: Track?
    let value: (() -> String)?
    let action: () -> Void

    init(
        title: String,
        leads: Bool = false,
        coverTrack: Track? = nil,
        value: (() -> String)? = nil,
        action: @escaping () -> Void
    ) {
        self.title = title
        self.leads = leads
        self.coverTrack = coverTrack
        self.value = value
        self.action = action
    }
}

private struct PodMenuScreen: Identifiable {
    let id = UUID()
    let title: String
    let wide: Bool
    let items: [PodItem]
    var selectedIndex: Int = 0
}

/// Authentic 6th/7th-gen brushed-aluminum iPod Classic skin drawn 100% in code:
/// anodized silver chassis with subtle horizontal micro-grain, recessed black glass bezel
/// with diagonal reflection, 4-stop chrome status strip with real battery gauge,
/// split-screen menu with drifting artwork and classic scrollbar, 3D tilted Now Playing cover
/// with scrub diamond & volume overlay, 3D Cover Flow flip, and sculpted matte-white Click Wheel
/// with velocity acceleration, momentum glide, 600 ms holds, and haptic ticks.
struct IpodSkin: View {
    @EnvironmentObject private var store: PlayerStore

    @State private var layer: PodLayer = .menu
    @State private var stack: [PodMenuScreen] = []
    @State private var slideForward: Bool = true
    @State private var flowIndex: Int = 0
    @State private var flowFlipped: Bool = false
    @State private var flowSongIndex: Int = 0
    @State private var scrubbing: Bool = false
    @State private var scrubPreview: Double? = nil
    @State private var volumeShown: Bool = false
    @State private var batteryLevel: Float = 1.0
    @State private var driftPhase: Bool = false

    @State private var volumeHideTask: Task<Void, Never>? = nil
    @State private var seekDebounceTask: Task<Void, Never>? = nil
    @State private var batteryTask: Task<Void, Never>? = nil

    private var activeScreenKey: String {
        "\(layer)-\(stack.last?.id.uuidString ?? "none")"
    }

    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width
            let h = geo.size.height
            let portrait = h >= w

            ZStack {
                brushedAluminumFaceplate
                    .ignoresSafeArea()

                if portrait {
                    let screenW = min(w - 28, 520)
                    let screenH = min(screenW * 0.78, h * 0.45)
                    let remainingH = max(220, h - screenH - 56)
                    let wheelSize = max(220, min(w * 0.78, remainingH * 0.84, 340))

                    VStack(spacing: 0) {
                        lcdBezel
                            .frame(width: screenW, height: screenH)
                            .padding(.top, 14)

                        Spacer(minLength: 14)

                        IpodClickWheel(
                            diameter: wheelSize,
                            clicks: store.settings.wheelClicks,
                            hapticIntensity: store.settings.wheelHapticIntensity,
                            onTurn: handleWheelTurn,
                            onHold: handleWheelHold,
                            onPress: handleWheelPress
                        )

                        Spacer(minLength: 18)
                    }
                    .frame(width: w, height: h)
                } else {
                    let screenH = max(180, h - 28)
                    let screenW = min(w * 0.50, screenH * 1.32)
                    let wheelSize = max(190, min(h * 0.82, w * 0.38, 320))

                    HStack(spacing: 18) {
                        Spacer(minLength: 6)
                        lcdBezel
                            .frame(width: screenW, height: screenH)
                        Spacer(minLength: 6)
                        IpodClickWheel(
                            diameter: wheelSize,
                            clicks: store.settings.wheelClicks,
                            hapticIntensity: store.settings.wheelHapticIntensity,
                            onTurn: handleWheelTurn,
                            onHold: handleWheelHold,
                            onPress: handleWheelPress
                        )
                        Spacer(minLength: 6)
                    }
                    .frame(width: w, height: h)
                }
            }
        }
        .onAppear {
            if stack.isEmpty {
                stack = [mainMenu()]
            }
            if store.playbackState == .playing && layer == .menu && stack.count == 1 {
                layer = .now
            }
            startBatteryMonitor()
            withAnimation(.easeInOut(duration: 14).repeatForever(autoreverses: true)) {
                driftPhase = true
            }
        }
        .onDisappear {
            volumeHideTask?.cancel()
            seekDebounceTask?.cancel()
            batteryTask?.cancel()
        }
        .onChange(of: store.currentTrack?.id) { _, _ in
            scrubPreview = nil
            scrubbing = false
            syncFlowIndexToCurrent()
        }
    }

    // MARK: - Anodized Aluminum Faceplate

    private var brushedAluminumFaceplate: some View {
        ZStack {
            LinearGradient(
                stops: [
                    .init(color: Color(hex: 0xE9ECEF), location: 0.0),
                    .init(color: Color(hex: 0xC9CED4), location: 0.30),
                    .init(color: Color(hex: 0xD8DCE1), location: 0.55),
                    .init(color: Color(hex: 0xA9B0B8), location: 1.0)
                ],
                startPoint: .topLeading,
                endPoint: .bottomTrailing
            )

            Canvas { ctx, size in
                let step: CGFloat = 3.0
                var y: CGFloat = 0
                var row = 0
                while y < size.height {
                    let isLight = (row % 3 == 0)
                    let alpha: Double = isLight ? 0.045 : 0.025
                    let tint = isLight ? Color.white.opacity(alpha) : Color.black.opacity(alpha)
                    ctx.fill(Path(CGRect(x: 0, y: y, width: size.width, height: 1.0)), with: .color(tint))
                    y += step
                    row += 1
                }
            }
            .allowsHitTesting(false)
        }
    }

    // MARK: - Recessed Black Glass Bezel & LCD

    private var lcdBezel: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 11)
                .fill(Color(hex: 0x0B0C0E))
                .overlay(
                    RoundedRectangle(cornerRadius: 11)
                        .stroke(Color.black.opacity(0.45), lineWidth: 1.2)
                )
                .shadow(color: .white.opacity(0.55), radius: 0, y: 1)

            ZStack {
                Color.white

                VStack(spacing: 0) {
                    if layer != .flow && layer != .viz {
                        statusStrip
                    }
                    ZStack {
                        layerView
                            .id(activeScreenKey)
                            .transition(
                                .asymmetric(
                                    insertion: .move(edge: slideForward ? .trailing : .leading),
                                    removal: .move(edge: slideForward ? .leading : .trailing)
                                )
                            )
                    }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .clipped()
                }
                .animation(.easeInOut(duration: 0.22), value: activeScreenKey)

                // Diagonal reflection across the glass
                Canvas { ctx, size in
                    var shine = Path()
                    shine.move(to: .zero)
                    shine.addLine(to: CGPoint(x: size.width, y: 0))
                    shine.addLine(to: CGPoint(x: size.width * 0.53, y: size.height))
                    shine.addLine(to: CGPoint(x: 0, y: size.height))
                    shine.closeSubpath()
                    let grad = Gradient(colors: [
                        Color.white.opacity(0.11),
                        Color.white.opacity(0.015)
                    ])
                    ctx.fill(
                        shine,
                        with: .linearGradient(
                            grad,
                            startPoint: .zero,
                            endPoint: CGPoint(x: size.width * 0.6, y: size.height * 0.6)
                        )
                    )
                }
                .allowsHitTesting(false)
            }
            .clipShape(RoundedRectangle(cornerRadius: 3))
            .padding(7)
        }
    }

    // MARK: - 4-Stop Chrome Status Bar

    private var statusStrip: some View {
        ZStack {
            LinearGradient(
                stops: [
                    .init(color: Color(hex: 0xFBFCFD), location: 0.0),
                    .init(color: Color(hex: 0xDDE1E6), location: 0.50),
                    .init(color: Color(hex: 0xC9CFD6), location: 0.51),
                    .init(color: Color(hex: 0xD6DBE1), location: 1.0)
                ],
                startPoint: .top,
                endPoint: .bottom
            )

            Text(statusTitle)
                .font(.system(size: 12.5, weight: .bold))
                .foregroundColor(Color(hex: 0x1C1F24))
                .lineLimit(1)
                .padding(.horizontal, 34)

            HStack {
                if store.currentTrack != nil {
                    Canvas { ctx, size in
                        let blue = Color(hex: 0x2B78D2)
                        if store.playbackState == .playing {
                            var tri = Path()
                            tri.move(to: CGPoint(x: 1, y: 1))
                            tri.addLine(to: CGPoint(x: size.width - 1, y: size.height / 2))
                            tri.addLine(to: CGPoint(x: 1, y: size.height - 1))
                            tri.closeSubpath()
                            ctx.fill(tri, with: .color(blue))
                        } else {
                            ctx.fill(Path(CGRect(x: 1.5, y: 1.5, width: 3.0, height: size.height - 3.0)), with: .color(blue))
                            ctx.fill(Path(CGRect(x: 6.5, y: 1.5, width: 3.0, height: size.height - 3.0)), with: .color(blue))
                        }
                    }
                    .frame(width: 11, height: 11)
                }
                Spacer()
                batteryGlyph
            }
            .padding(.horizontal, 7)
        }
        .frame(height: 22)
        .overlay(Rectangle().frame(height: 1).foregroundColor(Color(hex: 0x7E8791)), alignment: .bottom)
    }

    private var batteryGlyph: some View {
        let clamped = max(0.08, min(1.0, Double(batteryLevel)))
        let low = batteryLevel < 0.15
        return Canvas { ctx, size in
            let ink = Color(hex: 0x4A5058)
            let bodyW = size.width - 3.0
            let bodyRect = CGRect(x: 0.5, y: 0.5, width: bodyW, height: size.height - 1.0)
            ctx.stroke(Path(roundedRect: bodyRect, cornerRadius: 1.5), with: .color(ink), lineWidth: 1.0)

            let nubRect = CGRect(x: bodyW + 0.5, y: size.height * 0.28, width: 2.0, height: size.height * 0.44)
            ctx.fill(Path(nubRect), with: .color(ink))

            let fillW = max(1.0, (bodyW - 3.0) * clamped)
            let fillRect = CGRect(x: 2.0, y: 2.0, width: fillW, height: size.height - 4.0)
            let topC = low ? Color(hex: 0xF08A7A) : Color(hex: 0xB6EE8A)
            let botC = low ? Color(hex: 0xC8321E) : Color(hex: 0x4FB51E)
            ctx.fill(
                Path(fillRect),
                with: .linearGradient(
                    Gradient(colors: [topC, botC]),
                    startPoint: CGPoint(x: 0, y: 2.0),
                    endPoint: CGPoint(x: 0, y: size.height - 2.0)
                )
            )
        }
        .frame(width: 23, height: 10.5)
    }

    private var statusTitle: String {
        switch layer {
        case .menu: return stack.last?.title ?? "Old Player"
        case .now: return Tr("正在播放", "Now Playing")
        case .flow: return "Cover Flow"
        case .lyrics: return store.currentTrack?.displayTitle ?? Tr("歌词", "Lyrics")
        case .viz: return Tr("效果", "Effects")
        }
    }

    // MARK: - Screen Layers

    @ViewBuilder
    private var layerView: some View {
        switch layer {
        case .menu:
            menuBody(stack.last ?? mainMenu())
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
            LyricsView(fontSize: 18, tools: false)
                .background(Color.black)
        case .viz:
            VizStageView()
        }
    }

    private func menuBody(_ screen: PodMenuScreen) -> some View {
        HStack(spacing: 0) {
            menuList(screen)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .overlay(alignment: .trailing) {
                    if !screen.wide {
                        LinearGradient(
                            colors: [.clear, Color.black.opacity(0.22)],
                            startPoint: .leading,
                            endPoint: .trailing
                        )
                        .frame(width: 5)
                        .allowsHitTesting(false)
                    }
                }

            if !screen.wide {
                let previewTrack = screen.items.indices.contains(screen.selectedIndex)
                    ? (screen.items[screen.selectedIndex].coverTrack ?? store.currentTrack ?? store.tracks.first)
                    : (store.currentTrack ?? store.tracks.first)
                GeometryReader { geo in
                    let side = max(geo.size.width, geo.size.height)
                    ZStack {
                        Color(hex: 0x101216)
                        TrackArtworkView(track: previewTrack)
                            .frame(width: side, height: side)
                            .scaleEffect(driftPhase ? 1.26 : 1.06)
                            .offset(x: driftPhase ? 14 : -14)
                    }
                    .frame(width: geo.size.width, height: geo.size.height)
                    .clipped()
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        .background(Color.white)
    }

    private func menuList(_ screen: PodMenuScreen) -> some View {
        GeometryReader { geo in
            let rowH: CGFloat = 27
            let count = screen.items.count
            let visibleRows = max(1, Int(geo.size.height / rowH))
            let needsScroll = count > visibleRows
            let scrollTrackW: CGFloat = needsScroll ? 9 : 0

            if count == 0 {
                Text(Tr("没有内容", "Nothing here"))
                    .font(.system(size: 13))
                    .foregroundColor(Color(hex: 0x7E8791))
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .background(Color.white)
            } else {
                let topIndex = min(
                    max(0, count - visibleRows),
                    max(0, min(screen.selectedIndex, screen.selectedIndex - visibleRows + 1))
                )
                let clampedTop = max(0, min(topIndex, max(0, count - visibleRows)))

                ZStack(alignment: .trailing) {
                    ScrollViewReader { proxy in
                        ScrollView(.vertical, showsIndicators: false) {
                            LazyVStack(spacing: 0) {
                                ForEach(Array(screen.items.enumerated()), id: \.element.id) { idx, item in
                                    let on = idx == screen.selectedIndex
                                    Button {
                                        if let last = stack.indices.last, stack[last].id == screen.id {
                                            stack[last].selectedIndex = idx
                                        }
                                        item.action()
                                    } label: {
                                        HStack(spacing: 4) {
                                            Text(item.title)
                                                .font(.system(size: 13, weight: .semibold))
                                                .foregroundColor(on ? .white : Color(hex: 0x111418))
                                                .lineLimit(1)
                                            Spacer(minLength: 4)
                                            if let valFn = item.value {
                                                Text(valFn())
                                                    .font(.system(size: 12, weight: .medium))
                                                    .foregroundColor(on ? .white.opacity(0.92) : Color(hex: 0x6A727C))
                                                    .lineLimit(1)
                                            } else if item.leads {
                                                Image(systemName: "chevron.right")
                                                    .font(.system(size: 10.5, weight: .bold))
                                                    .foregroundColor(on ? .white : Color(hex: 0x7D8690))
                                            }
                                        }
                                        .padding(.leading, 8)
                                        .padding(.trailing, 7 + scrollTrackW)
                                        .frame(height: rowH)
                                        .background {
                                            if on {
                                                LinearGradient(
                                                    stops: [
                                                        .init(color: Color(hex: 0x74BEF6), location: 0.0),
                                                        .init(color: Color(hex: 0x2F86E0), location: 0.50),
                                                        .init(color: Color(hex: 0x1C6CCC), location: 0.51),
                                                        .init(color: Color(hex: 0x2E88E4), location: 1.0)
                                                    ],
                                                    startPoint: .top,
                                                    endPoint: .bottom
                                                )
                                            } else {
                                                Color.white
                                            }
                                        }
                                    }
                                    .buttonStyle(.plain)
                                    .id(idx)
                                }
                            }
                        }
                        .onChange(of: screen.selectedIndex) { _, newIdx in
                            proxy.scrollTo(newIdx, anchor: .center)
                        }
                    }

                    if needsScroll {
                        let trackH = geo.size.height
                        let thumbH = max(16, trackH * CGFloat(visibleRows) / CGFloat(count))
                        let maxOffset = max(0, trackH - thumbH)
                        let denom = max(1, count - visibleRows)
                        let thumbY = maxOffset * CGFloat(clampedTop) / CGFloat(denom)

                        ZStack(alignment: .top) {
                            Rectangle()
                                .fill(Color(hex: 0xE4E8EC))
                            RoundedRectangle(cornerRadius: 3)
                                .fill(
                                    LinearGradient(
                                        colors: [Color(hex: 0x8CC4F4), Color(hex: 0x2B7AD6)],
                                        startPoint: .leading,
                                        endPoint: .trailing
                                    )
                                )
                                .frame(width: 6, height: max(8, thumbH - 2))
                                .padding(.top, thumbY + 1)
                        }
                        .frame(width: 9, height: trackH)
                        .allowsHitTesting(false)
                    }
                }
            }
        }
        .background(Color.white)
    }

    // MARK: - Now Playing Screen

    private var nowPlayingBody: some View {
        let curIdx = store.queueItems.firstIndex { $0.key == store.currentKey }
        let displayProgress = volumeShown ? Double(store.settings.volume) : (scrubPreview ?? store.progress)
        let previewPosMs = Int64(Double(store.durationMs) * displayProgress)
        let leftLabel: String
        let rightLabel: String
        if volumeShown {
            leftLabel = Tr("音量", "Volume")
            rightLabel = "\(Int((Double(store.settings.volume) * 100.0).rounded()))%"
        } else if scrubbing && scrubPreview != nil {
            leftLabel = Track.formatTime(ms: previewPosMs)
            rightLabel = "-\(Track.formatTime(ms: max(0, store.durationMs - previewPosMs)))"
        } else {
            leftLabel = Track.formatTime(ms: store.positionMs)
            rightLabel = "-\(Track.formatTime(ms: max(0, store.durationMs - store.positionMs)))"
        }

        return VStack(spacing: 8) {
            HStack(alignment: .top, spacing: 12) {
                ReflectedArtworkView(track: store.currentTrack, reflectionFraction: 0.22)
                    .frame(width: 112, height: 136)
                    .rotation3DEffect(.degrees(9), axis: (x: 0, y: 1, z: 0), perspective: 0.45)

                VStack(alignment: .leading, spacing: 3) {
                    Text(store.currentTrack?.displayTitle ?? Tr("没有在播放", "Nothing playing"))
                        .font(.system(size: 13.5, weight: .bold))
                        .foregroundColor(.black)
                        .lineLimit(2)

                    Text(store.currentTrack?.displayArtist ?? "")
                        .font(.system(size: 12, weight: .medium))
                        .foregroundColor(Color(hex: 0x303338))
                        .lineLimit(1)

                    Text(store.currentTrack?.displayAlbum ?? "")
                        .font(.system(size: 12))
                        .foregroundColor(Color(hex: 0x5A6068))
                        .lineLimit(1)

                    if let idx = curIdx, !store.queueItems.isEmpty {
                        Text(Tr("第 \(idx + 1) 首，共 \(store.queueItems.count) 首", "\(idx + 1) of \(store.queueItems.count)"))
                            .font(.system(size: 11))
                            .foregroundColor(Color(hex: 0x8A9098))
                            .padding(.top, 5)
                    }

                    if let t = store.currentTrack {
                        StarRatingView(
                            rating: t.rating,
                            activeColor: Color(hex: 0x2068D6),
                            inactiveColor: Color(hex: 0xCBD1D9),
                            size: 11
                        ) { r in
                            store.setRating(track: t, rating: r)
                        }
                        .padding(.top, 4)
                    }

                    if store.shuffle || store.repeatMode != .off {
                        HStack(spacing: 8) {
                            if store.shuffle {
                                Image(systemName: "shuffle")
                                    .font(.system(size: 10, weight: .bold))
                                    .foregroundColor(Color(hex: 0x2B78D2))
                            }
                            if store.repeatMode != .off {
                                Image(systemName: store.repeatMode == .one ? "repeat.1" : "repeat")
                                    .font(.system(size: 10, weight: .bold))
                                    .foregroundColor(Color(hex: 0x2B78D2))
                            }
                        }
                        .padding(.top, 3)
                    }
                    Spacer(minLength: 0)
                }
                .padding(.top, 6)

                Spacer(minLength: 0)
            }
            .padding(.horizontal, 12)
            .padding(.top, 10)
            .frame(maxHeight: .infinity)

            VStack(spacing: 3) {
                GeometryReader { geo in
                    let barW = geo.size.width
                    let barH = geo.size.height
                    let share = max(0.0, min(1.0, displayProgress))

                    Canvas { ctx, size in
                        let rect = CGRect(origin: .zero, size: size)
                        let bg = Gradient(colors: [Color(hex: 0xC4CAD1), Color(hex: 0xF4F6F8)])
                        ctx.fill(
                            Path(roundedRect: rect, cornerRadius: 2),
                            with: .linearGradient(bg, startPoint: .zero, endPoint: CGPoint(x: 0, y: size.height))
                        )
                        ctx.stroke(Path(roundedRect: rect.insetBy(dx: 0.5, dy: 0.5), cornerRadius: 2), with: .color(Color(hex: 0x7E8791)), lineWidth: 1)

                        if scrubbing && !volumeShown {
                            let r = size.height / 2
                            let cx = r + (size.width - 2 * r) * share
                            var diamond = Path()
                            diamond.move(to: CGPoint(x: cx - r, y: r))
                            diamond.addLine(to: CGPoint(x: cx, y: 0))
                            diamond.addLine(to: CGPoint(x: cx + r, y: r))
                            diamond.addLine(to: CGPoint(x: cx, y: size.height))
                            diamond.closeSubpath()
                            ctx.fill(diamond, with: .color(Color(hex: 0x2B6FC0)))
                            ctx.stroke(diamond, with: .color(.white), lineWidth: 1)
                        } else {
                            let fillW = max(0, (size.width - 2) * share)
                            let fillRect = CGRect(x: 1, y: 1, width: fillW, height: max(0, size.height - 2))
                            let aqua = Gradient(stops: [
                                .init(color: Color(hex: 0x8FCBF8), location: 0.0),
                                .init(color: Color(hex: 0x3C92E6), location: 0.50),
                                .init(color: Color(hex: 0x2478D2), location: 0.51),
                                .init(color: Color(hex: 0x4FA6EE), location: 1.0)
                            ])
                            ctx.fill(
                                Path(fillRect),
                                with: .linearGradient(aqua, startPoint: CGPoint(x: 0, y: 1), endPoint: CGPoint(x: 0, y: size.height - 1))
                            )
                        }
                    }
                    .frame(width: barW, height: barH)
                    .contentShape(Rectangle())
                    .gesture(
                        DragGesture(minimumDistance: 0)
                            .onChanged { value in
                                guard !volumeShown else { return }
                                let frac = max(0.0, min(1.0, Double(value.location.x / max(1, barW))))
                                store.seek(progress: frac)
                            }
                    )
                }
                .frame(height: 14)

                HStack {
                    Text(leftLabel)
                    Spacer()
                    Text(rightLabel)
                }
                .font(.system(size: 11.5, weight: .semibold).monospacedDigit())
                .foregroundColor(Color(hex: 0x303338))
            }
            .padding(.horizontal, 12)
            .padding(.bottom, 9)
        }
        .background(Color.white)
    }

    // MARK: - Wheel Actions

    private func handleWheelTurn(_ steps: Int) {
        guard steps != 0 else { return }
        switch layer {
        case .menu:
            guard !stack.isEmpty else { return }
            let last = stack.count - 1
            let maxIdx = max(0, stack[last].items.count - 1)
            let next = min(maxIdx, max(0, stack[last].selectedIndex + steps))
            stack[last].selectedIndex = next
            if stack[last].items.indices.contains(next), !stack[last].items[next].leads, let song = stack[last].items[next].coverTrack { store.sound.setCursor(song) }
        case .flow:
            guard !store.albums.isEmpty else { return }
            if flowFlipped {
                let tracks = store.albums[min(flowIndex, store.albums.count - 1)].tracks
                if !tracks.isEmpty {
                    flowSongIndex = min(tracks.count - 1, max(0, flowSongIndex + steps))
                }
            } else {
                flowIndex = min(store.albums.count - 1, max(0, flowIndex + steps))
            }
        case .now:
            if scrubbing {
                let base = scrubPreview ?? store.progress
                let target = max(0.0, min(1.0, base + Double(steps) * 0.01))
                scrubPreview = target
                seekDebounceTask?.cancel()
                seekDebounceTask = Task {
                    try? await Task.sleep(nanoseconds: 180_000_000)
                    guard !Task.isCancelled else { return }
                    store.seek(progress: target)
                    scrubPreview = nil
                }
            } else {
                adjustVolumeWithOverlay(steps)
            }
        case .lyrics, .viz:
            adjustVolumeWithOverlay(steps)
        }
    }

    private func adjustVolumeWithOverlay(_ steps: Int) {
        store.setVolume(store.settings.volume + Float(steps) * 0.02)
        volumeShown = true
        volumeHideTask?.cancel()
        volumeHideTask = Task {
            try? await Task.sleep(nanoseconds: 1_600_000_000)
            guard !Task.isCancelled else { return }
            volumeShown = false
        }
    }

    private func handleWheelHold(_ key: PodWheelKey) {
        if key == .menu {
            scrubbing = false
            scrubPreview = nil
            slideForward = false
            if stack.count > 1 {
                stack = [stack[0]]
            }
            layer = .menu
        } else if key == .playPause {
            store.audio.stop()
        }
    }

    private func handleWheelPress(_ key: PodWheelKey) {
        switch key {
        case .playPause:
            store.togglePlayPause()
        case .next:
            if layer == .viz {
                store.stepVizPreset(by: 1)
            } else {
                store.nextTrack()
            }
        case .previous:
            if layer == .viz {
                store.stepVizPreset(by: -1)
            } else {
                store.previousTrack()
            }
        case .menu:
            if layer == .flow && flowFlipped {
                flowFlipped = false
                return
            }
            scrubbing = false
            scrubPreview = nil
            slideForward = false
            if layer == .menu {
                if stack.count > 1 { stack.removeLast() }
            } else {
                layer = .menu
            }
        case .centre:
            switch layer {
            case .menu:
                guard let cur = stack.last, cur.items.indices.contains(cur.selectedIndex) else { return }
                cur.items[cur.selectedIndex].action()
            case .flow:
                guard !store.albums.isEmpty else { return }
                if flowFlipped {
                    let album = store.albums[min(flowIndex, store.albums.count - 1)]
                    if !album.tracks.isEmpty {
                        let pick = min(max(0, flowSongIndex), album.tracks.count - 1)
                        store.play(tracks: album.tracks, startIndex: pick)
                        flowFlipped = false
                        slideForward = true
                        layer = .now
                    }
                } else {
                    flowSongIndex = 0
                    flowFlipped = true
                }
            case .now:
                if !scrubbing && store.currentTrack != nil {
                    scrubbing = true
                    scrubPreview = nil
                } else {
                    scrubbing = false
                    scrubPreview = nil
                    slideForward = true
                    layer = .lyrics
                }
            case .lyrics:
                slideForward = true
                layer = .viz
            case .viz:
                slideForward = true
                layer = .now
            }
        }
    }

    // MARK: - Helpers

    private func syncFlowIndexToCurrent() {
        guard let cur = store.currentTrack else { return }
        if let idx = store.albums.firstIndex(where: { $0.tracks.contains { $0.id == cur.id } }) {
            flowIndex = idx
        }
    }

    private func startBatteryMonitor() {
        UIDevice.current.isBatteryMonitoringEnabled = true
        let read: () -> Float = {
            let lvl = UIDevice.current.batteryLevel
            return lvl < 0 ? 1.0 : lvl
        }
        batteryLevel = read()
        batteryTask?.cancel()
        batteryTask = Task {
            while !Task.isCancelled {
                try? await Task.sleep(nanoseconds: 30_000_000_000)
                guard !Task.isCancelled else { break }
                batteryLevel = read()
            }
        }
    }

    private func push(_ screen: PodMenuScreen) {
        slideForward = true
        stack.append(screen)
        layer = .menu
    }

    // MARK: - Menu Builders

    private func mainMenu() -> PodMenuScreen {
        PodMenuScreen(title: "Old Player", wide: false, items: [
            PodItem(title: "Cover Flow", leads: true) {
                flowFlipped = false
                syncFlowIndexToCurrent()
                slideForward = true
                layer = .flow
            },
            PodItem(title: Tr("音乐", "Music"), leads: true) { push(musicMenu()) },
            PodItem(title: Tr("随机播放歌曲", "Shuffle Songs")) {
                store.shuffleAll()
                slideForward = true
                layer = .now
            },
            PodItem(title: Tr("效果", "Effects"), leads: true) { push(effectsMenu()) },
            PodItem(title: Tr("歌词", "Lyrics"), leads: true) {
                slideForward = true
                layer = .lyrics
            },
            PodItem(title: Tr("设置", "Settings"), leads: true) { push(settingsMenu()) },
            PodItem(title: Tr("正在播放", "Now Playing"), leads: true) {
                slideForward = true
                layer = .now
            }
        ])
    }

    private func musicMenu() -> PodMenuScreen {
        PodMenuScreen(title: Tr("音乐", "Music"), wide: false, items: [
            PodItem(title: Tr("播放列表", "Playlists"), leads: true) {
                push(listsMenu(title: Tr("播放列表", "Playlists"), folder: nil))
            },
            PodItem(title: Tr("艺术家", "Artists"), leads: true, coverTrack: store.artists.first?.coverTrack) {
                push(groupScreen(title: Tr("艺术家", "Artists"), groups: store.artists, wide: true, drillAlbums: true))
            },
            PodItem(title: Tr("专辑", "Albums"), leads: true, coverTrack: store.albums.first?.coverTrack) {
                push(groupScreen(title: Tr("专辑", "Albums"), groups: store.albums, wide: false, drillAlbums: false))
            },
            PodItem(title: Tr("流派", "Genres"), leads: true, coverTrack: store.genres.first?.coverTrack) {
                push(groupScreen(title: Tr("流派", "Genres"), groups: store.genres, wide: true, drillAlbums: true))
            },
            PodItem(title: Tr("歌曲", "Songs"), leads: true, coverTrack: store.tracks.first) {
                push(trackScreen(title: Tr("歌曲", "Songs"), list: store.tracksForSection(.songs)))
            },
            PodItem(title: Tr("最近播放", "Recently Played"), leads: true, coverTrack: store.recentTracks.first) {
                push(trackScreen(title: Tr("最近播放", "Recently Played"), list: store.recentTracks))
            },
            PodItem(title: Tr("最近添加", "Recently Added"), leads: true) {
                push(trackScreen(title: Tr("最近添加", "Recently Added"), list: store.tracksForSection(.recentAdded)))
            },
            PodItem(title: Tr("我喜欢的", "Favorites"), leads: true) {
                push(trackScreen(title: Tr("我喜欢的", "Favorites"), list: store.tracksForSection(.favorites)))
            },
            PodItem(title: Tr("更多视图", "More Views"), leads: true) { push(moreViewsMenu()) }
        ])
    }

    private func listsMenu(title: String, folder: PlaylistFolder?) -> PodMenuScreen {
        var items: [PodItem] = []
        if folder == nil {
            items += store.shelf.playlistFolders.map { f in
                PodItem(title: f.name, leads: true) { push(listsMenu(title: f.name, folder: f)) }
            }
        }
        items += store.smartPlaylists.filter { $0.folderId == folder?.id }.map { sp -> PodItem in
            let matched = store.evaluateSmartPlaylist(sp)
            return PodItem(title: "✦ \(sp.name)", leads: true, coverTrack: matched.first) {
                push(trackScreen(title: sp.name, list: matched))
            }
        }
        items += store.playlists.filter { $0.folderId == folder?.id }.map { pl -> PodItem in
            let list = store.playlistTracks(pl)
            return PodItem(title: pl.name, leads: true, coverTrack: list.first) {
                push(trackScreen(title: pl.name, list: list))
            }
        }
        return PodMenuScreen(title: title, wide: true, items: items)
    }

    private func moreViewsMenu() -> PodMenuScreen {
        PodMenuScreen(title: Tr("更多视图", "More Views"), wide: false, items: LibrarySection.further.map { s in
            PodItem(title: s.title, leads: true) {
                if s == .folders {
                    push(folderMenu(LibraryPlace(section: .folders)))
                } else {
                    push(groupScreen(title: s.title, groups: store.shelf.groups(s), wide: true, drillAlbums: true))
                }
            }
        })
    }

    private func folderMenu(_ place: LibraryPlace) -> PodMenuScreen {
        guard let rows = store.shelf.rows(at: place) else {
            return trackScreen(title: place.title, list: place.trail.last.map { store.shelf.tracks(of: $0) } ?? [])
        }
        return PodMenuScreen(title: place.title, wide: true, items: rows.map { r in
            PodItem(title: r.title, leads: true, coverTrack: r.cover) {
                var next = place
                next.open(r.stop)
                push(folderMenu(next))
            }
        })
    }

    private func queuesMenu() -> PodMenuScreen {
        var items = store.shelf.queues.map { q in
            PodItem(title: q.name, value: { store.settings.queueSlot == q.id ? "✓" : "\(q.trackIds.count)" }) { store.shelf.openQueue(q.id) }
        }
        items.append(PodItem(title: Tr("新建空队列…", "New Empty Queue…")) { store.shelf.newQueue() })
        items.append(PodItem(title: Tr("把当前队列另存为…", "Keep This Queue As…")) { store.shelf.keepQueueAs() })
        return PodMenuScreen(title: Tr("播放队列", "Queues"), wide: true, items: items)
    }

    private func groupScreen(title: String, groups: [AlbumGroup], wide: Bool, drillAlbums: Bool) -> PodMenuScreen {
        PodMenuScreen(
            title: title,
            wide: wide,
            items: groups.map { g in
                PodItem(title: g.title, leads: true, coverTrack: g.coverTrack) {
                    if drillAlbums {
                        let byAlbum = Dictionary(grouping: g.tracks) { $0.displayAlbum }
                        if byAlbum.count >= 2 {
                            let albGroups = byAlbum.keys.sorted { $0.localizedStandardCompare($1) == .orderedAscending }.map { name -> AlbumGroup in
                                let ts = (byAlbum[name] ?? []).sorted { a, b in
                                    if a.discNo != b.discNo { return a.discNo < b.discNo }
                                    return a.trackNo < b.trackNo
                                }
                                return AlbumGroup(id: "\(g.id):\(name)", title: name, subtitle: g.title, coverTrack: ts[0], tracks: ts)
                            }
                            var subItems: [PodItem] = [
                                PodItem(title: Tr("全部歌曲", "All Songs"), leads: true, coverTrack: g.coverTrack) {
                                    push(trackScreen(title: g.title, list: g.tracks))
                                }
                            ]
                            subItems.append(contentsOf: albGroups.map { alb in
                                PodItem(title: alb.title, leads: true, coverTrack: alb.coverTrack) {
                                    push(trackScreen(title: alb.title, list: alb.tracks))
                                }
                            })
                            push(PodMenuScreen(title: g.title, wide: false, items: subItems))
                            return
                        }
                    }
                    push(trackScreen(title: g.title, list: g.tracks))
                }
            }
        )
    }

    private func trackScreen(title: String, list: [Track]) -> PodMenuScreen {
        PodMenuScreen(
            title: title,
            wide: true,
            items: list.enumerated().map { idx, t in
                PodItem(title: t.displayTitle, coverTrack: t) {
                    store.play(tracks: list, startIndex: idx)
                    slideForward = true
                    layer = .now
                }
            }
        )
    }

    private func effectsMenu() -> PodMenuScreen {
        var items: [PodItem] = [
            PodItem(
                title: store.settings.vizLowRes ? Tr("画质：低清", "Quality: Low-res") : Tr("画质：高清", "Quality: HD"),
                value: { Tr("切换", "Toggle") }
            ) {
                store.settings.vizLowRes.toggle()
                slideForward = true
                layer = .viz
            }
        ]
        items.append(contentsOf: store.allVizPresets.map { p in
            PodItem(title: p.fullName) {
                store.settings.vizPresetId = p.id
                slideForward = true
                layer = .viz
            }
        })
        return PodMenuScreen(title: Tr("效果", "Effects"), wide: true, items: items)
    }

    private func settingsMenu() -> PodMenuScreen {
        PodMenuScreen(title: Tr("设置", "Settings"), wide: true, items: [
            PodItem(title: Tr("随机播放", "Shuffle"), value: { store.shuffle ? Tr("开", "On") : Tr("关", "Off") }) {
                store.toggleShuffle()
            },
            PodItem(title: Tr("重复", "Repeat"), value: {
                switch store.repeatMode {
                case .all: return Tr("全部", "All")
                case .one: return Tr("一首", "One")
                case .off: return Tr("关", "Off")
                }
            }) {
                store.cycleRepeat()
            },
            PodItem(title: Tr("滴答振动", "Clicker"), value: { store.settings.wheelClicks ? Tr("开", "On") : Tr("关", "Off") }) {
                store.settings.wheelClicks.toggle()
            },
            PodItem(
                title: Tr("震动强度", "Haptic Strength"),
                value: { store.settings.wheelClicks ? "\(Int((store.settings.wheelHapticIntensity * 100).rounded()))%" : Tr("关", "Off") }
            ) {
                let levels: [Double] = [0.25, 0.50, 0.75, 1.0]
                if !store.settings.wheelClicks {
                    store.settings.wheelClicks = true
                    WheelHaptics.shared.fireTick(intensity: store.settings.wheelHapticIntensity)
                } else {
                    let cur = store.settings.wheelHapticIntensity
                    let next = levels.first { $0 > cur + 0.04 } ?? levels[0]
                    store.settings.wheelHapticIntensity = next
                    WheelHaptics.shared.fireTick(intensity: next)
                }
            },
            PodItem(title: Tr("歌词读音", "Pronunciation"), value: { store.settings.showReading ? Tr("开", "On") : Tr("关", "Off") }) { store.settings.showReading.toggle() },
            PodItem(title: Tr("歌词翻译", "Translation"), value: { store.settings.showTranslation ? Tr("开", "On") : Tr("关", "Off") }) { store.settings.showTranslation.toggle() },
            PodItem(title: Tr("唱歌", "Sing"), value: { store.singEnabled ? Tr("开", "On") : Tr("关", "Off") }) {
                store.setSing(enabled: !store.singEnabled)
            },
            PodItem(title: Tr("人声音量", "Vocals"), value: { "\(Int((store.settings.singVocalLevel * 100).rounded()))%" }) {
                let level = store.settings.singVocalLevel
                store.setSing(enabled: store.singEnabled, vocalLevel: level > 0.95 ? 0 : ((level * 5).rounded() + 1) / 5)
            },
            PodItem(title: "Selfie Sing") { store.showSelfieSing = true },
            PodItem(title: Tr("播放速度", "Playback Speed"), value: { String(format: "%.2gx", store.settings.playbackSpeed) }) {
                let speeds: [Double] = [0.75, 1.0, 1.25, 1.5, 2.0]
                let cur = store.settings.playbackSpeed
                let idx = speeds.firstIndex { abs($0 - cur) < 0.01 } ?? 1
                store.setPlaybackSpeed(speeds[(idx + 1) % speeds.count])
            },
            PodItem(title: Tr("睡眠定时", "Sleep Timer"), value: { store.sleepText }) {
                if store.sleepStopAfterTrack {
                    store.cancelSleepTimer()
                } else if let rem = store.sleepRemainingSeconds {
                    let mins = rem / 60
                    if mins <= 15 { store.setSleepMinutes(30) }
                    else if mins <= 30 { store.setSleepMinutes(60) }
                    else { store.setSleepAfterCurrentTrack() }
                } else {
                    store.setSleepMinutes(15)
                }
            },
            PodItem(title: Tr("播放队列", "Queues"), leads: true) { push(queuesMenu()) },
            PodItem(title: Tr("片段循环 (A-B)", "Repeat A-B"), leads: true) {
                push(PodMenuScreen(title: Tr("片段循环", "Repeat A-B"), wide: true, items: [
                    PodItem(title: Tr("从这里开始", "Start Here"), value: { store.sound.loopText }) { store.sound.markLoopStart() },
                    PodItem(title: Tr("到这里为止", "End Here")) { store.sound.markLoopEnd() },
                    PodItem(title: Tr("取消循环", "Stop Repeating")) { store.sound.clearLoop() }
                ]))
            },
            PodItem(title: Tr("编辑歌词", "Edit Lyrics"), leads: true) { store.desk.edit() },
            PodItem(title: Tr("书签", "Bookmarks"), leads: true) {
                let own = store.sound.bookmarks.filter { $0.trackId == store.currentTrack?.id }
                push(PodMenuScreen(title: Tr("书签", "Bookmarks"), wide: true, items: [
                    PodItem(title: Tr("在这里加书签", "Bookmark This Place")) { store.sound.addBookmark() }
                ] + own.map { b in PodItem(title: "\(Track.formatTime(ms: b.positionMs))  \(b.name)") { store.sound.open(b) } }))
            },
            PodItem(title: Tr("歌曲信息", "Track Info"), leads: true) { store.infoTrack = store.currentTrack },
            PodItem(title: Tr("皮肤", "Skin"), leads: true) {
                push(PodMenuScreen(
                    title: Tr("皮肤", "Skin"),
                    wide: true,
                    items: SkinId.allCases.map { s in
                        PodItem(title: s.title, value: { store.settings.skin == s ? "✓" : "" }) {
                            store.settings.skin = s
                        }
                    }
                ))
            },
            PodItem(title: Tr("同步系统媒体库", "Sync System Media Library")) {
                Task { await store.syncMediaLibrary(enableIfNeeded: true) }
            },
            PodItem(title: Tr("导入音乐文件夹", "Import Music Folder")) {
                store.showFolderImporter = true
            },
            PodItem(title: Tr("重新扫描音乐", "Scan for Music")) {
                Task { await store.rescan(force: true) }
            },
            PodItem(title: Tr("声音与更多…", "Sound and More…")) {
                store.showSettingsSheet = true
            }
        ])
    }
}

// MARK: - Adjustable Taptic Engine Click Wheel Haptics

@MainActor
final class WheelHaptics {
    static let shared = WheelHaptics()

    private let light = UIImpactFeedbackGenerator(style: .light)
    private let rigid = UIImpactFeedbackGenerator(style: .rigid)
    private let medium = UIImpactFeedbackGenerator(style: .medium)

    private init() {}

    func prepare(intensity: Double) {
        guard intensity > 0.01 else { return }
        if intensity <= 0.40 {
            light.prepare()
            rigid.prepare()
        } else {
            rigid.prepare()
            medium.prepare()
        }
    }

    func fireTick(intensity: Double) {
        guard intensity > 0.01 else { return }
        let v = min(1.0, max(0.0, intensity))
        if v <= 0.40 {
            light.impactOccurred(intensity: CGFloat(0.25 + (v / 0.40) * 0.75))
        } else {
            rigid.impactOccurred(intensity: CGFloat(0.45 + ((v - 0.40) / 0.60) * 0.55))
        }
    }

    func fireClick(intensity: Double) {
        guard intensity > 0.01 else { return }
        let v = min(1.0, max(0.0, intensity))
        if v <= 0.50 {
            rigid.impactOccurred(intensity: CGFloat(0.35 + (v / 0.50) * 0.65))
        } else {
            medium.impactOccurred(intensity: CGFloat(0.55 + ((v - 0.50) / 0.50) * 0.45))
        }
    }
}

// MARK: - Sculpted Matte-White Click Wheel

private struct IpodClickWheel: View {
    let diameter: CGFloat
    let clicks: Bool
    let hapticIntensity: Double
    let onTurn: (Int) -> Void
    let onHold: (PodWheelKey) -> Void
    let onPress: (PodWheelKey) -> Void

    @State private var activeKey: PodWheelKey? = nil

    private static let holeFraction: CGFloat = 0.36

    var body: some View {
        ZStack {
            Canvas { ctx, size in
                let r = min(size.width, size.height) / 2.0
                let c = CGPoint(x: size.width / 2.0, y: size.height / 2.0)
                let holeR = r * Self.holeFraction
                let outerRect = CGRect(x: c.x - r, y: c.y - r, width: r * 2, height: r * 2)

                // Recessed groove in the aluminum case
                let grooveGrad = Gradient(colors: [Color.black.opacity(0.45), Color.white.opacity(0.65)])
                ctx.fill(
                    Path(ellipseIn: outerRect),
                    with: .linearGradient(grooveGrad, startPoint: CGPoint(x: c.x, y: c.y - r), endPoint: CGPoint(x: c.x, y: c.y + r))
                )

                // Sculpted matte-white wheel ring
                let ringR = r * 0.988
                let ringRect = CGRect(x: c.x - ringR, y: c.y - ringR, width: ringR * 2, height: ringR * 2)
                let ringGrad = Gradient(colors: [Color(hex: 0xFDFDFE), Color(hex: 0xE4E7EB)])
                ctx.fill(
                    Path(ellipseIn: ringRect),
                    with: .linearGradient(ringGrad, startPoint: CGPoint(x: c.x, y: c.y - ringR), endPoint: CGPoint(x: c.x, y: c.y + ringR))
                )

                // Subtle blue-gray radial highlight when pressing a cardinal button
                if let key = activeKey, key != .centre {
                    let offsetDir: CGPoint
                    switch key {
                    case .menu: offsetDir = CGPoint(x: 0, y: -1)
                    case .playPause: offsetDir = CGPoint(x: 0, y: 1)
                    case .next: offsetDir = CGPoint(x: 1, y: 0)
                    case .previous: offsetDir = CGPoint(x: -1, y: 0)
                    case .centre: offsetDir = .zero
                    }
                    let hx = c.x + offsetDir.x * r * 0.68
                    let hy = c.y + offsetDir.y * r * 0.68
                    let spot = CGPoint(x: hx, y: hy)
                    let spotR = r * 0.50
                    var clippedCtx = ctx
                    clippedCtx.clip(to: Path(ellipseIn: ringRect))
                    clippedCtx.fill(
                        Path(ellipseIn: CGRect(x: hx - spotR, y: hy - spotR, width: spotR * 2, height: spotR * 2)),
                        with: .radialGradient(
                            Gradient(colors: [Color(hex: 0x406090, alpha: 0.30), Color(hex: 0x406090, alpha: 0.0)]),
                            center: spot,
                            startRadius: 0,
                            endRadius: spotR
                        )
                    )
                }

                // Center button bevel ring
                let bevelR = holeR * 1.03
                let bevelRect = CGRect(x: c.x - bevelR, y: c.y - bevelR, width: bevelR * 2, height: bevelR * 2)
                let bevelGrad = Gradient(colors: [Color(hex: 0x303844, alpha: 0.44), Color.white.opacity(0.75)])
                ctx.fill(
                    Path(ellipseIn: bevelRect),
                    with: .linearGradient(bevelGrad, startPoint: CGPoint(x: c.x, y: c.y - bevelR), endPoint: CGPoint(x: c.x, y: c.y + bevelR))
                )

                // Center metallic select button
                let holeRect = CGRect(x: c.x - holeR, y: c.y - holeR, width: holeR * 2, height: holeR * 2)
                let centerPressed = (activeKey == .centre)
                let centerTop = centerPressed ? Color(hex: 0xB4BAC2) : Color(hex: 0xCFD3D9)
                let centerBot = centerPressed ? Color(hex: 0xD0D4DA) : Color(hex: 0xF2F4F6)
                ctx.fill(
                    Path(ellipseIn: holeRect),
                    with: .linearGradient(Gradient(colors: [centerTop, centerBot]), startPoint: CGPoint(x: c.x, y: c.y - holeR), endPoint: CGPoint(x: c.x, y: c.y + holeR))
                )

                // Vector legends in authentic muted gray
                let ink = Color(hex: 0x828994)

                // Top: MENU
                let menuText = Text("MENU")
                    .font(.system(size: r * 0.125, weight: .bold))
                    .tracking(0.8)
                    .foregroundColor(ink)
                ctx.draw(menuText, at: CGPoint(x: c.x, y: c.y - r * 0.77), anchor: .center)

                // Right: ►►|
                let iconW = r * 0.088
                let iconH = r * 0.095
                let barW = max(2.0, r * 0.022)
                let rightX = c.x + r * 0.77
                drawSkipGlyph(ctx: &ctx, center: CGPoint(x: rightX, y: c.y), triW: iconW, h: iconH, barW: barW, forward: true, color: ink)

                // Left: |◄◄
                let leftX = c.x - r * 0.77
                drawSkipGlyph(ctx: &ctx, center: CGPoint(x: leftX, y: c.y), triW: iconW, h: iconH, barW: barW, forward: false, color: ink)

                // Bottom: ► ||
                let bottomY = c.y + r * 0.78
                let playCenterX = c.x - r * 0.062
                var playTri = Path()
                playTri.move(to: CGPoint(x: playCenterX - iconW * 0.55, y: bottomY - iconH * 0.52))
                playTri.addLine(to: CGPoint(x: playCenterX + iconW * 0.55, y: bottomY))
                playTri.addLine(to: CGPoint(x: playCenterX - iconW * 0.55, y: bottomY + iconH * 0.52))
                playTri.closeSubpath()
                ctx.fill(playTri, with: .color(ink))

                let pauseStartX = c.x + r * 0.028
                let pTop = bottomY - iconH * 0.48
                ctx.fill(Path(CGRect(x: pauseStartX, y: pTop, width: barW * 1.15, height: iconH * 0.96)), with: .color(ink))
                ctx.fill(Path(CGRect(x: pauseStartX + barW * 2.0, y: pTop, width: barW * 1.15, height: iconH * 0.96)), with: .color(ink))
            }
            .allowsHitTesting(false)

            WheelTouchOverlay(
                clicks: clicks,
                hapticIntensity: hapticIntensity,
                onTurn: onTurn,
                onHold: onHold,
                onPress: onPress,
                onActiveKeyChange: { key in
                    if activeKey != key {
                        activeKey = key
                    }
                }
            )
            .clipShape(Circle())
        }
        .frame(width: diameter, height: diameter)
        .shadow(color: .black.opacity(0.14), radius: 6, y: 3)
    }

    private func drawSkipGlyph(
        ctx: inout GraphicsContext,
        center: CGPoint,
        triW: CGFloat,
        h: CGFloat,
        barW: CGFloat,
        forward: Bool,
        color: Color
    ) {
        let dir: CGFloat = forward ? 1.0 : -1.0
        let totalW = triW * 1.65 + barW
        let startEdge = center.x - dir * (totalW / 2.0)
        let topY = center.y - h * 0.5
        let botY = center.y + h * 0.5

        let t1Base = startEdge
        let t1Tip = t1Base + dir * triW * 0.85
        var p1 = Path()
        p1.move(to: CGPoint(x: t1Base, y: topY))
        p1.addLine(to: CGPoint(x: t1Tip, y: center.y))
        p1.addLine(to: CGPoint(x: t1Base, y: botY))
        p1.closeSubpath()
        ctx.fill(p1, with: .color(color))

        let t2Base = startEdge + dir * triW * 0.80
        let t2Tip = t2Base + dir * triW * 0.85
        var p2 = Path()
        p2.move(to: CGPoint(x: t2Base, y: topY))
        p2.addLine(to: CGPoint(x: t2Tip, y: center.y))
        p2.addLine(to: CGPoint(x: t2Base, y: botY))
        p2.closeSubpath()
        ctx.fill(p2, with: .color(color))

        let barX = forward ? (t2Tip - 0.5) : (t2Tip - barW + 0.5)
        ctx.fill(Path(CGRect(x: barX, y: topY, width: barW, height: h)), with: .color(color))
    }
}

private struct WheelTouchOverlay: UIViewRepresentable {
    let clicks: Bool
    let hapticIntensity: Double
    let onTurn: (Int) -> Void
    let onHold: (PodWheelKey) -> Void
    let onPress: (PodWheelKey) -> Void
    let onActiveKeyChange: (PodWheelKey?) -> Void

    func makeUIView(context: Context) -> WheelTouchView {
        let view = WheelTouchView()
        view.clicks = clicks
        view.hapticIntensity = hapticIntensity
        view.onTurn = onTurn
        view.onHold = onHold
        view.onPress = onPress
        view.onActiveKeyChange = onActiveKeyChange
        return view
    }

    func updateUIView(_ uiView: WheelTouchView, context: Context) {
        uiView.clicks = clicks
        uiView.hapticIntensity = hapticIntensity
        uiView.onTurn = onTurn
        uiView.onHold = onHold
        uiView.onPress = onPress
        uiView.onActiveKeyChange = onActiveKeyChange
    }
}

/// Raw UIKit touch engine for the iPod Classic Click Wheel:
/// zero SwiftUI gesture-arbitration latency, no per-frame SwiftUI re-renders while spinning,
/// tight ±28° cardinal button sectors with an inner buffer zone (diagonal corners are pure scroll),
/// zero-deadzone scroll entry, velocity acceleration, inertial glide, and 600 ms MENU/Play holds.
private final class WheelTouchView: UIView {
    var clicks: Bool = true
    var hapticIntensity: Double = 0.65
    var onTurn: ((Int) -> Void)?
    var onHold: ((PodWheelKey) -> Void)?
    var onPress: ((PodWheelKey) -> Void)?
    var onActiveKeyChange: ((PodWheelKey?) -> Void)?

    private let holeFraction: CGFloat = 0.36
    private let ringButtonMinFraction: CGFloat = 0.44
    private let stepDegrees: Double = 12.0

    private weak var trackingTouch: UITouch?
    private var candidateKey: PodWheelKey?
    private var isScrolling = false
    private var didHold = false
    private var startPoint: CGPoint = .zero
    private var startTime: TimeInterval = 0
    private var lastTime: TimeInterval = 0
    private var lastAngleDeg: Double = 0
    private var cumulativeAngleDeg: Double = 0
    private var absAngleTravelDeg: Double = 0
    private var stepRemainderDeg: Double = 0
    private var angularVelocity: Double = 0
    private var holdTask: Task<Void, Never>?
    private var glideTask: Task<Void, Never>?

    override init(frame: CGRect) {
        super.init(frame: frame)
        backgroundColor = .clear
        isMultipleTouchEnabled = false
        isExclusiveTouch = true
    }

    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    deinit {
        holdTask?.cancel()
        glideTask?.cancel()
    }

    override func willMove(toWindow newWindow: UIWindow?) {
        super.willMove(toWindow: newWindow)
        if newWindow == nil {
            holdTask?.cancel()
            glideTask?.cancel()
        }
    }

    private func shortestAngleDiff(_ a: Double, _ b: Double) -> Double {
        var d = a - b
        while d > 180.0 { d -= 360.0 }
        while d < -180.0 { d += 360.0 }
        return d
    }

    private func buttonKey(at point: CGPoint) -> PodWheelKey? {
        let r = min(bounds.width, bounds.height) / 2.0
        guard r > 1 else { return nil }
        let dx = point.x - bounds.midX
        let dy = point.y - bounds.midY
        let dist = hypot(dx, dy)
        if dist > r * 1.04 { return nil }
        if dist < r * holeFraction { return .centre }
        if dist < r * ringButtonMinFraction { return nil } // buffer zone: never mis-trigger

        let angleDeg = atan2(Double(dy), Double(dx)) * 180.0 / .pi
        if abs(shortestAngleDiff(angleDeg, -90.0)) <= 28.0 { return .menu }
        if abs(shortestAngleDiff(angleDeg, 0.0)) <= 28.0 { return .next }
        if abs(shortestAngleDiff(angleDeg, 90.0)) <= 28.0 { return .playPause }
        if abs(shortestAngleDiff(angleDeg, 180.0)) <= 28.0 { return .previous }
        return nil // diagonal ring sectors are pure scroll zones
    }

    override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent?) {
        guard trackingTouch == nil, let touch = touches.first else { return }
        let loc = touch.location(in: self)
        let r = min(bounds.width, bounds.height) / 2.0
        let dx = loc.x - bounds.midX
        let dy = loc.y - bounds.midY
        guard hypot(dx, dy) <= r * 1.04 else { return }

        glideTask?.cancel()
        holdTask?.cancel()
        if clicks {
            WheelHaptics.shared.prepare(intensity: hapticIntensity)
        }

        trackingTouch = touch
        startPoint = loc
        startTime = touch.timestamp
        lastTime = touch.timestamp
        lastAngleDeg = atan2(Double(dy), Double(dx)) * 180.0 / .pi
        cumulativeAngleDeg = 0
        absAngleTravelDeg = 0
        stepRemainderDeg = 0
        angularVelocity = 0
        isScrolling = false
        didHold = false

        let key = buttonKey(at: loc)
        candidateKey = key
        onActiveKeyChange?(key)

        if key == .menu || key == .playPause, let holdKey = key {
            holdTask = Task { @MainActor [weak self] in
                try? await Task.sleep(nanoseconds: 600_000_000)
                guard let self, !Task.isCancelled, !self.isScrolling, self.candidateKey == holdKey else { return }
                self.didHold = true
                self.onActiveKeyChange?(nil)
                if self.clicks { WheelHaptics.shared.fireClick(intensity: self.hapticIntensity) }
                self.onHold?(holdKey)
            }
        }
    }

    override func touchesMoved(_ touches: Set<UITouch>, with event: UIEvent?) {
        guard let active = trackingTouch, touches.contains(active), !didHold else { return }
        let loc = active.location(in: self)
        let movedDist = hypot(loc.x - startPoint.x, loc.y - startPoint.y)

        if candidateKey == .centre {
            if movedDist > 14.0 {
                candidateKey = nil
                onActiveKeyChange?(nil)
            }
            return
        }

        let r = min(bounds.width, bounds.height) / 2.0
        let dx = loc.x - bounds.midX
        let dy = loc.y - bounds.midY
        let dist = hypot(dx, dy)
        guard dist >= r * 0.24 else { return }

        let nowAngle = atan2(Double(dy), Double(dx)) * 180.0 / .pi
        let delta = shortestAngleDiff(nowAngle, lastAngleDeg)
        let dt = max(0.004, active.timestamp - lastTime)
        lastAngleDeg = nowAngle
        lastTime = active.timestamp

        if abs(delta) > 0.0001 {
            cumulativeAngleDeg += delta
            absAngleTravelDeg += abs(delta)
            angularVelocity = angularVelocity * 0.55 + 0.45 * (delta / dt)
        }

        if !isScrolling && (movedDist >= 6.0 || absAngleTravelDeg >= 4.0) {
            isScrolling = true
            holdTask?.cancel()
            candidateKey = nil
            onActiveKeyChange?(nil)
            emitScrollSteps(deltaDeg: cumulativeAngleDeg)
        } else if isScrolling && abs(delta) > 0.0001 {
            emitScrollSteps(deltaDeg: delta)
        }
    }

    override func touchesEnded(_ touches: Set<UITouch>, with event: UIEvent?) {
        guard let active = trackingTouch, touches.contains(active) else { return }
        holdTask?.cancel()

        let loc = active.location(in: self)
        let movedDist = hypot(loc.x - startPoint.x, loc.y - startPoint.y)
        let elapsed = active.timestamp - startTime
        let sinceMove = active.timestamp - lastTime
        let key = candidateKey
        let wasScrolling = isScrolling
        let wasHeld = didHold
        let travel = absAngleTravelDeg
        let velocity = angularVelocity

        trackingTouch = nil
        candidateKey = nil
        isScrolling = false
        didHold = false
        onActiveKeyChange?(nil)

        if !wasScrolling && !wasHeld, let key {
            let maxMove: CGFloat = (key == .centre) ? 14.0 : 8.0
            if movedDist <= maxMove && (key == .centre || travel <= 4.0) && elapsed < 0.45 {
                if clicks { WheelHaptics.shared.fireClick(intensity: hapticIntensity) }
                onPress?(key)
            }
            return
        }

        if wasScrolling && sinceMove < 0.08 && abs(velocity) > 180.0 {
            let startSpeed = max(-1300.0, min(1300.0, velocity))
            glideTask?.cancel()
            glideTask = Task { @MainActor [weak self] in
                var speed = startSpeed
                while let self, !Task.isCancelled && abs(speed) >= 55.0 {
                    try? await Task.sleep(nanoseconds: 16_000_000)
                    guard !Task.isCancelled else { break }
                    speed *= 0.92
                    self.emitScrollSteps(deltaDeg: speed * 0.016, speedOverride: speed)
                }
            }
        }
    }

    override func touchesCancelled(_ touches: Set<UITouch>, with event: UIEvent?) {
        guard let active = trackingTouch, touches.contains(active) else { return }
        holdTask?.cancel()
        trackingTouch = nil
        candidateKey = nil
        isScrolling = false
        didHold = false
        onActiveKeyChange?(nil)
    }

    private func emitScrollSteps(deltaDeg: Double, speedOverride: Double? = nil) {
        stepRemainderDeg += deltaDeg
        let rawSteps = Int(stepRemainderDeg / stepDegrees)
        guard rawSteps != 0 else { return }
        stepRemainderDeg -= Double(rawSteps) * stepDegrees

        let absSpeed = abs(speedOverride ?? angularVelocity)
        let boost: Int
        if absSpeed > 1100.0 { boost = 5 }
        else if absSpeed > 780.0 { boost = 3 }
        else if absSpeed > 480.0 { boost = 2 }
        else { boost = 1 }

        if clicks {
            WheelHaptics.shared.fireTick(intensity: hapticIntensity)
        }
        onTurn?(rawSteps * boost)
    }
}
