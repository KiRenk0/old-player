import CoreImage
import CoreImage.CIFilterBuiltins
import OldPlayerCore
import SwiftUI

/// What a skin brings to the car. The arrangement is the same for all, so that nobody has to search while driving: the cover fills
/// the room as soft light, nothing stands in a box, and the skin gives the colours, the letters, the slider and the play button.
/// The same looks as android/.../skins/CarMode.kt.
private struct CarLook {
    /// Lies over the blurred cover.
    let wash: AnyShapeStyle
    let ink: Color
    let accent: Color
    let fill: AnyShapeStyle
    let play: AnyShapeStyle
    let playInk: Color
    var pale = false
    /// Winamp's screen is black, whatever is playing.
    var cover = true
    var corner: CGFloat = 12
    var mono = false
    /// Thin, large letters and a hairline slider.
    var light = false
    var mirror = false
    var ring: Color?

    var dim: Color { ink.opacity(pale ? 0.68 : 0.66) }
    var faint: Color { ink.opacity(0.14) }
    var square: Bool { corner < 4 && !mirror }

    /// Top to bottom, as (place, 0xRRGGBB, how much of it).
    private static func veil(_ stops: (CGFloat, UInt32, Double)...) -> AnyShapeStyle {
        AnyShapeStyle(LinearGradient(stops: stops.map { .init(color: Color(hex: $0.1, alpha: $0.2), location: $0.0) }, startPoint: .top, endPoint: .bottom))
    }
    private static func glass(_ stops: (CGFloat, UInt32)...) -> AnyShapeStyle {
        AnyShapeStyle(LinearGradient(stops: stops.map { .init(color: Color(hex: $0.1), location: $0.0) }, startPoint: .top, endPoint: .bottom))
    }
    private static func hex(_ s: String) -> UInt32? { UInt32(s.trimmingCharacters(in: .whitespaces).replacingOccurrences(of: "#", with: ""), radix: 16).map { $0 & 0xFFFFFF } }

    static func of(_ skin: SkinId, _ theme: PluginSkinTheme?) -> CarLook {
        if let theme {
            let accent = hex(theme.accent) ?? 0xFFFFFF, frame = hex(theme.frame) ?? 0
            func part(_ v: UInt32, _ shift: UInt32) -> Double { Double((v >> shift) & 255) }
            let deep = UInt32(part(frame, 16) * 0.55) << 16 | UInt32(part(frame, 8) * 0.55) << 8 | UInt32(part(frame, 0) * 0.55)
            let bright = (0.299 * part(accent, 16) + 0.587 * part(accent, 8) + 0.114 * part(accent, 0)) > 160
            let paint = AnyShapeStyle(Color(hex: accent))
            return CarLook(wash: veil((0, deep, 0.55), (1, deep, 0.88)), ink: .white, accent: Color(hex: accent), fill: paint, play: paint, playInk: bright ? .black : .white,
                           corner: skin == .winamp || skin == .zune ? 2 : 12)
        }
        switch skin {
        case .wmp9:
            return CarLook(wash: veil((0, 0xE3EAF5, 0.85), (0.55, 0xC3CFE1, 0.88), (1, 0xA3B2CA, 0.94)), ink: Color(hex: 0x13264A), accent: Color(hex: 0x1F4FA8),
                           fill: glass((0, 0xD8FF9E), (0.48, 0x6AD942), (1, 0x2E9622)), play: glass((0, 0x98C0FA), (0.45, 0x3C76DB), (0.5, 0x1C4EB0), (1, 0x2C68CF)), playInk: .white, pale: true, ring: Color(hex: 0xF4F8FE))
        case .wmp10:
            return CarLook(wash: veil((0, 0x3E64AC, 0.48), (0.5, 0x274687, 0.66), (1, 0x132650, 0.88)), ink: .white, accent: Color(hex: 0xB9F26A),
                           fill: glass((0, 0xE2FFB0), (0.5, 0x8FDB2F), (1, 0x4C9A12)), play: glass((0, 0x8DB7F5), (0.45, 0x3A74D8), (0.5, 0x1C4FB4), (1, 0x2A66CC)), playInk: .white, ring: Color(hex: 0xC9DAF6))
        case .wmp11:
            return CarLook(wash: veil((0, 0x0B1116, 0.36), (0.5, 0x070A0D, 0.55), (1, 0x040506, 0.88)), ink: Color(hex: 0xF2F7FA), accent: Color(hex: 0x6FDDF5),
                           fill: glass((0, 0xA5F0FF), (0.5, 0x35B7DB), (1, 0x1580A8)), play: glass((0, 0x5B93D0), (0.45, 0x1C4E96), (0.5, 0x0A2C66), (1, 0x0C3C82)), playInk: .white, ring: Color(hex: 0x8CA2AF))
        case .wmp12:
            return CarLook(wash: veil((0, 0xF4F9FE, 0.81), (0.5, 0xE2EEF9, 0.85), (1, 0xC9DDF0, 0.93)), ink: Color(hex: 0x12304C), accent: Color(hex: 0x1C69BE),
                           fill: glass((0, 0xBFE4FF), (0.5, 0x4FA6EA), (1, 0x2B7FCB)), play: glass((0, 0xA8D4F8), (0.45, 0x4796DE), (0.5, 0x1E6DBE), (1, 0x2E86D8)), playInk: .white, pale: true, ring: .white)
        case .winamp:
            return CarLook(wash: glass((0, 0x1B1F24), (0.5, 0x0A0D0B), (1, 0x050705)), ink: Color(hex: 0x39FF6A), accent: Color(hex: 0x39FF6A),
                           fill: AnyShapeStyle(Color(hex: 0x39FF6A)), play: glass((0, 0x39FF6A), (1, 0x1FB84A)), playInk: Color(hex: 0x04140A), cover: false, corner: 2, mono: true)
        case .zune:
            return CarLook(wash: AnyShapeStyle(LinearGradient(colors: [Color(hex: 0x09090B, alpha: 0.55), Color(hex: 0x09090B, alpha: 0.9)], startPoint: .topLeading, endPoint: .bottomTrailing)), ink: .white, accent: Color(hex: 0xFF4F8B),
                           fill: AnyShapeStyle(LinearGradient(colors: [Color(hex: 0xE52E71), Color(hex: 0xFF7A4A)], startPoint: .leading, endPoint: .trailing)), play: AnyShapeStyle(Color(hex: 0xE52E71)), playInk: .white, corner: 0, light: true)
        case .iphone:
            return CarLook(wash: veil((0, 0, 0.32), (0.5, 0, 0.52), (1, 0, 0.9)), ink: .white, accent: Color(hex: 0x5FB2FF),
                           fill: glass((0, 0xA9D8FF), (0.5, 0x3E96F0), (1, 0x1767CE)), play: glass((0, 0xFFFFFF), (0.5, 0xE4E8EE), (0.51, 0xCDD3DB), (1, 0xE6EAEF)), playInk: Color(hex: 0x15181C), corner: 6, mirror: true)
        case .ipod:
            return CarLook(wash: veil((0, 0xFFFFFF, 0.9), (0.5, 0xF1F4F8, 0.92), (1, 0xD3DAE3, 0.96)), ink: Color(hex: 0x14181E), accent: Color(hex: 0x1764CB),
                           fill: glass((0, 0x8AD0FF), (0.5, 0x2C89F0), (1, 0x1562C4)), play: glass((0, 0xFFFFFF), (1, 0xDDE3EB)), playInk: Color(hex: 0x2A313B), pale: true, corner: 2, mirror: true, ring: Color(hex: 0xB4BDC9))
        }
    }
}

private enum CarPage: String, CaseIterable {
    case playing, library, queue
    var title: String {
        switch self {
        case .playing: return Tr("正在播放", "Now playing")
        case .library: return Tr("曲库", "Library")
        case .queue: return Tr("待播", "Up next")
        }
    }
    var symbol: String {
        switch self {
        case .playing: return "music.note"
        case .library: return "square.stack.fill"
        case .queue: return "list.bullet"
        }
    }
}

private enum CarShelf: CaseIterable {
    case recent, favourites, albums, artists, playlists
    var title: String {
        switch self {
        case .recent: return Tr("最近", "Recent")
        case .favourites: return Tr("喜欢", "Favourites")
        case .albums: return Tr("专辑", "Albums")
        case .artists: return Tr("艺术家", "Artists")
        case .playlists: return Tr("播放列表", "Playlists")
        }
    }
}

/// An album, an artist or a playlist.
private struct CarGroup: Identifiable {
    let id: String, title: String, subtitle: String
    let cover: Track?
    let songs: () -> [Track]
}

/// Letters and buttons grow with the screen: a dashboard is read from further away than a phone.
private struct CarFit {
    var look = CarLook.of(.iphone, nil)
    var k: CGFloat = 1
    func font(_ size: CGFloat, bold: Bool = false) -> Font { .system(size: size * k, weight: look.light ? .light : bold ? .bold : .medium, design: look.mono ? .monospaced : .default) }
}

private struct CarFitKey: EnvironmentKey { static let defaultValue = CarFit() }
private extension EnvironmentValues { var fit: CarFit { get { self[CarFitKey.self] } set { self[CarFitKey.self] = newValue } } }

/// Dims what a finger is on.
private struct CarPress: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View { configuration.label.contentShape(Rectangle()).opacity(configuration.isPressed ? 0.45 : 1) }
}

/// The screen for the car, in the clothes of the chosen skin. Not a skin itself: for a phone in a holder, for mirrored screens, and
/// beside CarPlay, whose own screen is drawn by the system (`CarPlaySceneDelegate`).
struct CarModeView: View {
    @EnvironmentObject private var store: PlayerStore
    @State private var page: CarPage = CarPage(rawValue: SelfieTest.carPage) ?? .playing
    @State private var shelf = CarShelf.albums
    @State private var opened: CarGroup?

    var body: some View {
        let look = CarLook.of(store.settings.skin, store.activePluginTheme)
        GeometryReader { room in
            let wide = room.size.width > room.size.height
            let fit = CarFit(look: look, k: min(1.7, max(0.86, min(room.size.width, room.size.height) / 390)))
            Group {
                if wide {
                    HStack(spacing: 0) {
                        rail(fit)
                        VStack(spacing: 0) { content(wide: true, fit); foot(fit) }.padding(.trailing, 20 * fit.k)
                    }
                } else {
                    VStack(spacing: 0) {
                        VStack(spacing: 0) { content(wide: false, fit); foot(fit) }.padding(.horizontal, 20 * fit.k)
                        HStack { ForEach(CarPage.allCases, id: \.self) { nav($0, fit).frame(maxWidth: .infinity) }; CarMore().frame(maxWidth: .infinity) }
                    }
                }
            }
            .environment(\.fit, fit)
        }
        .background { CarBackdrop(look: look, track: store.currentTrack).ignoresSafeArea() }
        .environment(\.colorScheme, look.pale ? .light : .dark)
        .onAppear { UIApplication.shared.isIdleTimerDisabled = true }
        .onDisappear { UIApplication.shared.isIdleTimerDisabled = false }
    }

    @ViewBuilder
    private func content(wide: Bool, _ fit: CarFit) -> some View {
        Group {
            switch page {
            case .playing: CarPlaying(wide: wide)
            case .library: CarLibrary(shelf: $shelf, opened: $opened)
            case .queue:
                CarSongs(songs: store.queueItems.map(\.track), current: store.queueItems.firstIndex { $0.key == store.currentKey }, empty: Tr("待播清单是空的", "Nothing up next")) { store.playEntry(store.queueItems[$0]) }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    @ViewBuilder
    private func foot(_ fit: CarFit) -> some View {
        if page == .playing {
            CarPosition()
            CarTransport().padding(.vertical, 6 * fit.k)
        } else {
            CarMiniBar { page = .playing }
        }
    }

    private func rail(_ fit: CarFit) -> some View {
        VStack(spacing: 0) {
            TimelineView(.everyMinute) { now in Text(now.date, format: .dateTime.hour(.defaultDigits(amPM: .omitted)).minute()).font(fit.font(17, bold: true)).foregroundStyle(fit.look.ink).lineLimit(1).minimumScaleFactor(0.7) }
            Spacer(minLength: 0)
            ForEach(CarPage.allCases, id: \.self) { nav($0, fit) }
            Spacer(minLength: 0)
            CarMore()
        }
        .padding(.vertical, 12 * fit.k)
        .frame(width: 80 * fit.k)
    }

    private func nav(_ p: CarPage, _ fit: CarFit) -> some View {
        Button {
            if p == .library, page == p { opened = nil }
            page = p
        } label: {
            Image(systemName: p.symbol).font(.system(size: 22 * fit.k, weight: .semibold))
                .foregroundStyle(p == page ? fit.look.accent : fit.look.ink.opacity(0.8))
                .frame(width: 50 * fit.k, height: 50 * fit.k)
                .background(p == page ? fit.look.faint : .clear, in: RoundedRectangle(cornerRadius: fit.look.square ? fit.look.corner : 14 * fit.k))
                .frame(width: 60 * fit.k, height: 58 * fit.k)
        }
        .buttonStyle(CarPress())
        .accessibilityLabel(p.title)
        .accessibilityAddTraits(p == page ? .isSelected : [])
    }
}

/// The cover as light in the room. It changes slowly with the song.
private struct CarBackdrop: View {
    @EnvironmentObject private var store: PlayerStore
    let look: CarLook
    let track: Track?
    @State private var soft: UIImage?

    var body: some View {
        ZStack {
            look.pale ? Color.white : Color.black
            if look.cover, let soft {
                GeometryReader { room in
                    Image(uiImage: soft).resizable().interpolation(.high).scaledToFill().frame(width: room.size.width, height: room.size.height).clipped()
                }
                .overlay(Color.black.opacity(look.pale ? 0 : 0.2))
                .id(ObjectIdentifier(soft))
                .transition(.opacity)
            } else if look.cover { // no cover: the skin's own light
                RadialGradient(colors: [look.accent.opacity(0.55), .clear], center: UnitPoint(x: 0.25, y: 0), startRadius: 0, endRadius: 700)
            }
            Rectangle().fill(look.wash)
        }
        .task(id: track?.uri) {
            guard look.cover else { return }
            var image: UIImage?
            if let track { image = await store.loadArtwork(for: track) }
            let made = await Task.detached(priority: .utility) { image.flatMap(Self.blurred) }.value
            guard !Task.isCancelled else { return }
            withAnimation(.easeInOut(duration: 0.9)) { soft = made }
        }
    }

    /// Small and soft. The graphics chip makes it large again.
    private nonisolated static func blurred(_ image: UIImage) -> UIImage? {
        let side: CGFloat = 96
        let format = UIGraphicsImageRendererFormat()
        format.scale = 1
        let small = UIGraphicsImageRenderer(size: CGSize(width: side, height: side), format: format).image { _ in image.draw(in: CGRect(x: 0, y: 0, width: side, height: side)) }
        guard let from = CIImage(image: small) else { return nil }
        let blur = CIFilter.gaussianBlur()
        blur.inputImage = from.clampedToExtent()
        blur.radius = 10
        guard let out = blur.outputImage, let made = CIContext().createCGImage(out, from: from.extent) else { return nil }
        return UIImage(cgImage: made)
    }
}

private struct CarMore: View {
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.fit) private var fit

    var body: some View {
        Menu {
            Section(store.carConnectionLabel) {
                if store.lyricsHaveMore {
                    Toggle(Tr("显示读音", "Show pronunciation"), isOn: Binding(get: { store.settings.showReading }, set: { store.settings.showReading = $0 }))
                    Toggle(Tr("显示翻译", "Show translation"), isOn: Binding(get: { store.settings.showTranslation }, set: { store.settings.showTranslation = $0 }))
                }
                Picker(Tr("皮肤", "Skin"), selection: Binding(get: { store.settings.skin }, set: { store.settings.activePluginThemeId = ""; store.settings.skin = $0 })) {
                    ForEach(SkinId.allCases) { Text($0.title).tag($0) }
                }
                .pickerStyle(.menu)
                Button(Tr("设置", "Settings"), systemImage: "gearshape") { store.showSettingsSheet = true }
                Button(Tr("退出车载界面", "Leave the car screen"), systemImage: "xmark") { store.exitCarMode() }
            }
        } label: {
            Image(systemName: "ellipsis").font(.system(size: 22 * fit.k, weight: .bold)).foregroundStyle(fit.look.ink.opacity(0.8)).frame(width: 60 * fit.k, height: 58 * fit.k).contentShape(Rectangle())
        }
        .accessibilityLabel(Tr("更多", "More"))
    }
}

private struct CarPlaying: View {
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.fit) private var fit
    let wide: Bool

    var body: some View {
        let look = fit.look, words = !store.lyrics.lines.isEmpty
        let tall: CGFloat = look.mirror ? 1.16 : 1
        GeometryReader { room in
            if wide {
                let side = min((room.size.height - 26 * fit.k) / tall, room.size.width * 0.42)
                HStack(spacing: 28 * fit.k) {
                    sleeve.frame(width: side, height: side * tall)
                    VStack(alignment: .leading, spacing: 0) {
                        title(words ? 25 : 34, centred: false)
                        if words { LyricsView(color: look.ink, fontSize: 21 * fit.k, tools: false).padding(.leading, -16).padding(.top, 6 * fit.k) } // level with the title
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
                .padding(.top, 14 * fit.k)
                .frame(width: room.size.width, height: room.size.height)
            } else {
                let side = min(room.size.width * (words ? 0.72 : 0.88), room.size.height * (words ? 0.46 : 0.66))
                VStack(spacing: 0) {
                    sleeve.frame(width: side, height: side * tall).padding(.top, 12 * fit.k)
                    title(25, centred: true).padding(.top, (look.mirror ? 6 : 18) * fit.k)
                    if words { LyricsView(color: look.ink, fontSize: 20 * fit.k, tools: false).padding(.top, 8 * fit.k) }
                }
                .frame(width: room.size.width, height: room.size.height)
            }
        }
    }

    @ViewBuilder
    private var sleeve: some View {
        if fit.look.mirror {
            ReflectedArtworkView(track: store.currentTrack, reflectionFraction: 0.16)
        } else {
            TrackArtworkView(track: store.currentTrack, cornerRadius: fit.look.corner)
                .overlay { if fit.look.mono { Rectangle().stroke(fit.look.ink.opacity(0.5), lineWidth: 1) } }
                .shadow(color: .black.opacity(fit.look.mono ? 0 : 0.35), radius: 16, y: 8)
        }
    }

    private func title(_ size: CGFloat, centred: Bool) -> some View {
        let track = store.currentTrack
        return VStack(alignment: centred ? .center : .leading, spacing: 3 * fit.k) {
            Text(track?.displayTitle ?? Tr("还没有选歌", "Nothing playing")).font(fit.font(fit.look.light ? size + 6 : size, bold: true)).foregroundStyle(fit.look.ink).lineLimit(centred ? 1 : 2)
            Text(track.map { [$0.displayArtist, $0.displayAlbum].filter { !$0.isEmpty }.joined(separator: " — ") } ?? Tr("从曲库里挑一首", "Pick a song from the library")).font(fit.font(17)).foregroundStyle(fit.look.dim).lineLimit(1)
        }
        .multilineTextAlignment(centred ? .center : .leading)
    }
}

private struct CarPosition: View {
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.fit) private var fit
    @State private var held: Double?

    var body: some View {
        let look = fit.look
        HStack(spacing: 12 * fit.k) {
            time(held.map { Int64($0 * Double(store.durationMs)) } ?? store.positionMs, .leading)
            GeometryReader { room in
                let share = held ?? store.progress
                let high: CGFloat = (look.light ? 3 : look.mono ? 8 : 5) * (held == nil ? 1 : 1.6)
                let round: CGFloat = look.mono || look.light ? 0 : high / 2
                ZStack(alignment: .leading) {
                    RoundedRectangle(cornerRadius: round).fill(look.ink.opacity(0.2)).frame(height: high)
                    RoundedRectangle(cornerRadius: round).fill(look.fill).frame(width: room.size.width * share, height: high)
                    if look.mono { Rectangle().fill(look.ink).frame(width: 6, height: 18).offset(x: room.size.width * share - 3) }
                    else {
                        let knob: CGFloat = held == nil ? 14 : 22
                        Circle().fill(look.pale ? look.accent : .white).frame(width: knob, height: knob).offset(x: room.size.width * share - knob / 2)
                    }
                }
                .frame(maxHeight: .infinity)
                .contentShape(Rectangle())
                .gesture(DragGesture(minimumDistance: 0)
                    .onChanged { held = min(1, max(0, $0.location.x / max(1, room.size.width))) }
                    .onEnded { _ in if let held { store.seek(progress: held) }; held = nil })
            }
            .frame(height: 36 * fit.k)
            .accessibilityElement()
            .accessibilityLabel(Tr("播放进度", "Position"))
            .accessibilityValue(Track.formatTime(ms: store.positionMs))
            .accessibilityAdjustableAction { store.seek(progress: store.progress + ($0 == .increment ? 0.05 : -0.05)) }
            time(store.durationMs, .trailing)
        }
    }

    private func time(_ ms: Int64, _ side: Alignment) -> some View {
        Text(Track.formatTime(ms: ms)).font(fit.font(14)).monospacedDigit().foregroundStyle(fit.look.dim).frame(minWidth: 38 * fit.k, alignment: side)
    }
}

private struct CarKey: View {
    @Environment(\.fit) private var fit
    let name: String, symbol: String, size: CGFloat
    var tint: Color?
    var on = false
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: size * fit.k, weight: .semibold)).foregroundStyle(tint ?? fit.look.ink).frame(maxWidth: 60 * fit.k).frame(height: 60 * fit.k)
        }
        .buttonStyle(CarPress())
        .accessibilityLabel(name)
        .accessibilityAddTraits(on ? .isSelected : [])
    }
}

private struct CarPlayKey: View {
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.fit) private var fit
    let size: CGFloat

    var body: some View {
        let look = fit.look, playing = store.playbackState == .playing
        let shape = RoundedRectangle(cornerRadius: look.mono ? 4 : size * fit.k / 2)
        Button { store.togglePlayPause() } label: {
            // The triangle's weight lies left of its middle.
            Image(systemName: playing ? "pause.fill" : "play.fill").font(.system(size: size * 0.38 * fit.k)).foregroundStyle(look.playInk).offset(x: playing ? 0 : size * 0.03 * fit.k)
                .frame(width: size * fit.k, height: size * fit.k)
                .background(look.play, in: shape)
                .overlay { if let ring = look.ring { shape.strokeBorder(ring, lineWidth: 2 * fit.k) } }
                .shadow(color: .black.opacity(look.light || look.mono ? 0 : 0.3), radius: 6, y: 3)
        }
        .buttonStyle(CarPress())
        .accessibilityLabel(playing ? Tr("暂停", "Pause") : Tr("播放", "Play"))
    }
}

private struct CarTransport: View {
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.fit) private var fit

    var body: some View {
        let look = fit.look, quiet = look.ink.opacity(0.62)
        let loved = (store.currentTrack?.rating ?? 0) >= 4, again = store.repeatMode != .off, speed = store.settings.playbackSpeed
        HStack(spacing: 0) {
            CarKey(name: Tr("喜欢", "Favourite"), symbol: loved ? "star.fill" : "star", size: 21, tint: loved ? look.accent : quiet, on: loved) { store.toggleFavoriteCurrentTrack() }
            Spacer(minLength: 0)
            CarKey(name: Tr("随机播放", "Shuffle"), symbol: "shuffle", size: 20, tint: store.shuffle ? look.accent : quiet, on: store.shuffle) { store.toggleShuffle() }
            Spacer(minLength: 0)
            CarKey(name: Tr("上一首", "Previous"), symbol: "backward.end.fill", size: 28) { store.previousTrack() }
            Spacer(minLength: 0)
            CarPlayKey(size: 72)
            Spacer(minLength: 0)
            CarKey(name: Tr("下一首", "Next"), symbol: "forward.end.fill", size: 28) { store.nextTrack() }
            Spacer(minLength: 0)
            CarKey(name: Tr("循环模式", "Repeat"), symbol: store.repeatMode == .one ? "repeat.1" : "repeat", size: 20, tint: again ? look.accent : quiet, on: again) { store.cycleRepeat() }
            Spacer(minLength: 0)
            Button { store.cyclePlaybackSpeed() } label: {
                Text(verbatim: "\(speed.formatted())×").font(fit.font(18, bold: true)).foregroundStyle(speed == 1 ? quiet : look.accent).lineLimit(1).minimumScaleFactor(0.6).frame(maxWidth: 60 * fit.k).frame(height: 60 * fit.k)
            }
            .buttonStyle(CarPress())
            .accessibilityLabel(Tr("播放速度", "Playback speed"))
        }
    }
}

/// What is playing, under the lists.
private struct CarMiniBar: View {
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.fit) private var fit
    let open: () -> Void

    var body: some View {
        HStack(spacing: 4 * fit.k) {
            Button(action: open) {
                HStack(spacing: 14 * fit.k) {
                    TrackArtworkView(track: store.currentTrack, cornerRadius: min(fit.look.corner, 8)).frame(width: 54 * fit.k, height: 54 * fit.k)
                    VStack(alignment: .leading, spacing: 2) {
                        Text(store.currentTrack?.displayTitle ?? Tr("还没有选歌", "Nothing playing")).font(fit.font(18, bold: true)).foregroundStyle(fit.look.ink)
                        Text(store.currentTrack?.displayArtist ?? "").font(fit.font(15)).foregroundStyle(fit.look.dim)
                    }
                    .lineLimit(1)
                    Spacer(minLength: 0)
                }
            }
            .buttonStyle(CarPress())
            CarKey(name: Tr("上一首", "Previous"), symbol: "backward.end.fill", size: 23) { store.previousTrack() }
            CarPlayKey(size: 56)
            CarKey(name: Tr("下一首", "Next"), symbol: "forward.end.fill", size: 23) { store.nextTrack() }
        }
        .padding(.vertical, 6 * fit.k)
    }
}

private struct CarRow<Side: View>: View {
    @Environment(\.fit) private var fit
    let title: String, subtitle: String
    let cover: Track?
    var round = false
    var on = false
    @ViewBuilder let side: () -> Side
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            HStack(spacing: 14 * fit.k) {
                TrackArtworkView(track: cover, cornerRadius: round ? 27 * fit.k : min(fit.look.corner, 8)).frame(width: 54 * fit.k, height: 54 * fit.k)
                VStack(alignment: .leading, spacing: 2) {
                    Text(title).font(fit.font(18, bold: true)).foregroundStyle(on ? fit.look.accent : fit.look.ink)
                    Text(subtitle).font(fit.font(15)).foregroundStyle(fit.look.dim)
                }
                .lineLimit(1)
                Spacer(minLength: 0)
                side()
            }
            .padding(.vertical, 6 * fit.k)
        }
        .buttonStyle(CarPress())
        .accessibilityAddTraits(on ? .isSelected : [])
    }
}

private struct CarGrid<Content: View>: View {
    @Environment(\.fit) private var fit
    let least: CGFloat, gap: CGFloat
    var start: Int?
    @ViewBuilder let content: () -> Content

    var body: some View {
        ScrollViewReader { reader in
            ScrollView {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: least * fit.k), spacing: 18 * fit.k, alignment: .top)], spacing: gap * fit.k, content: content).padding(.vertical, 16 * fit.k)
            }
            .scrollIndicators(.hidden)
            // The ends of a list melt away instead of being cut.
            .mask(VStack(spacing: 0) {
                LinearGradient(colors: [.clear, .black], startPoint: .top, endPoint: .bottom).frame(height: 16 * fit.k)
                Color.black
                LinearGradient(colors: [.black, .clear], startPoint: .top, endPoint: .bottom).frame(height: 16 * fit.k)
            })
            .onAppear { if let start { reader.scrollTo(start, anchor: .center) } }
        }
    }
}

private struct CarSongs: View {
    @Environment(\.fit) private var fit
    let songs: [Track]
    let current: Int?
    let empty: String
    let play: (Int) -> Void

    var body: some View {
        if songs.isEmpty {
            Text(empty).font(fit.font(20)).foregroundStyle(fit.look.dim).frame(maxWidth: .infinity, maxHeight: .infinity)
        } else {
            CarGrid(least: 290, gap: 2, start: current) {
                ForEach(songs.indices, id: \.self) { i in
                    CarRow(title: songs[i].displayTitle, subtitle: songs[i].displayArtist, cover: songs[i], on: i == current) {
                        Text(Track.formatTime(ms: songs[i].durationMs)).font(fit.font(14)).monospacedDigit().foregroundStyle(fit.look.dim)
                    } action: { play(i) }
                }
            }
        }
    }
}

private struct CarChip: View {
    @Environment(\.fit) private var fit
    let text: String
    var symbol: String?
    let on: Bool
    let action: () -> Void

    var body: some View {
        let look = fit.look
        Button(action: action) {
            HStack(spacing: 7 * fit.k) {
                if let symbol { Image(systemName: symbol).font(.system(size: 14 * fit.k, weight: .bold)) }
                Text(text).font(fit.font(16, bold: true)).lineLimit(1).fixedSize()
            }
            .foregroundStyle(!on ? look.ink : look.pale ? .white : Color(hex: 0x101215))
            .padding(.horizontal, 17 * fit.k)
            .frame(height: 44 * fit.k)
            .background(on ? look.ink : look.faint, in: RoundedRectangle(cornerRadius: look.square ? look.corner : 22 * fit.k))
        }
        .buttonStyle(CarPress())
        .accessibilityAddTraits(on && symbol == nil ? .isSelected : [])
    }
}

private struct CarLibrary: View {
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.fit) private var fit
    @Binding var shelf: CarShelf
    @Binding var opened: CarGroup?

    var body: some View {
        VStack(spacing: 0) {
            if let opened {
                let songs = opened.songs()
                HStack(spacing: 10 * fit.k) {
                    CarKey(name: Tr("返回", "Back"), symbol: "chevron.left", size: 22) { self.opened = nil }
                    VStack(alignment: .leading, spacing: 2) {
                        Text(opened.title).font(fit.font(22, bold: true)).foregroundStyle(fit.look.ink)
                        Text(opened.subtitle).font(fit.font(15)).foregroundStyle(fit.look.dim)
                    }
                    .lineLimit(1)
                    Spacer(minLength: 0)
                    if !songs.isEmpty {
                        CarChip(text: Tr("播放", "Play"), symbol: "play.fill", on: true) { store.play(tracks: songs) }
                        CarChip(text: Tr("随机", "Shuffle"), symbol: "shuffle", on: false) {
                            if !store.shuffle { store.toggleShuffle() }
                            store.play(tracks: songs, startIndex: Int.random(in: songs.indices))
                        }
                    }
                }
                .padding(.top, 6 * fit.k)
                list(songs, Tr("这里还没有歌曲", "No songs here"))
            } else {
                ScrollView(.horizontal) {
                    HStack(spacing: 8 * fit.k) { ForEach(CarShelf.allCases, id: \.self) { s in CarChip(text: s.title, on: s == shelf) { shelf = s } } }
                }
                .scrollIndicators(.hidden)
                .padding(.top, 10 * fit.k)
                shelfContent
            }
        }
    }

    private func list(_ songs: [Track], _ empty: String) -> some View {
        CarSongs(songs: songs, current: songs.firstIndex { $0.uri == store.currentTrack?.uri }, empty: empty) { store.play(tracks: songs, startIndex: $0) }
    }

    @ViewBuilder
    private var shelfContent: some View {
        switch shelf {
        case .recent: list(store.recentTracks, Tr("还没有听过歌", "Nothing played yet"))
        case .favourites: list(store.tracksForSection(.favorites), Tr("点播放页的星星来收藏", "Tap the star while a song plays"))
        case .albums, .artists: groups((shelf == .albums ? store.albums : store.artists).map { g in CarGroup(id: g.id, title: g.title, subtitle: g.subtitle, cover: g.coverTrack) { g.tracks } }, Tr("曲库里还没有歌曲", "The library is empty"))
        case .playlists:
            groups(store.carPlayChildren(parentId: CarPlayBrowser.playlistsId, limit: 0).map { n in
                CarGroup(id: n.id, title: n.title, subtitle: n.subtitle, cover: n.coverTrack) { store.carPlayChildren(parentId: n.id, limit: 0).compactMap(\.track) }
            }, Tr("还没有播放列表", "No playlists yet"))
        }
    }

    @ViewBuilder
    private func groups(_ all: [CarGroup], _ empty: String) -> some View {
        if all.isEmpty {
            Text(empty).font(fit.font(20)).foregroundStyle(fit.look.dim).frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if shelf == .albums {
            CarGrid(least: 126, gap: 16) {
                ForEach(all) { g in
                    Button { opened = g } label: {
                        VStack(alignment: .leading, spacing: 2) {
                            Color.clear.aspectRatio(1, contentMode: .fit).overlay { TrackArtworkView(track: g.cover) }.clipShape(RoundedRectangle(cornerRadius: min(fit.look.corner, 10)))
                            Text(g.title).font(fit.font(16, bold: true)).foregroundStyle(fit.look.ink).padding(.top, 5 * fit.k)
                            Text(g.subtitle).font(fit.font(14)).foregroundStyle(fit.look.dim)
                        }
                        .lineLimit(1)
                    }
                    .buttonStyle(CarPress())
                }
            }
        } else {
            CarGrid(least: 290, gap: 2) {
                ForEach(all) { g in
                    CarRow(title: g.title, subtitle: g.subtitle, cover: g.cover, round: shelf == .artists) {
                        Image(systemName: "chevron.right").font(.system(size: 15 * fit.k, weight: .semibold)).foregroundStyle(fit.look.dim)
                    } action: { opened = g }
                }
            }
        }
    }
}
