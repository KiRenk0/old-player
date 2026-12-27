import OldPlayerCore
import SwiftUI

enum WmpStyle {
    case nine, ten, eleven, twelve, winamp, zune

    var title: String {
        switch self {
        case .nine: return "Old Player — WMP 9"
        case .ten: return "Old Player — WMP 10"
        case .eleven: return "Old Player — WMP 11"
        case .twelve: return "Old Player — WMP 12"
        case .winamp: return "Old Player — Winamp"
        case .zune: return "Old Player — Zune"
        }
    }
}

private enum WmpTab {
    case nowPlaying, library, lyrics, viz, queue
}

private struct WmpPalette {
    let frame: LinearGradient
    let tabs: LinearGradient
    let tabOn: LinearGradient
    let tabOnText: Color
    let tabLine: Color
    let bar: LinearGradient
    let barText: Color
    let barDim: Color
    let paneBack: Color
    let paneText: Color
    let paneDim: Color
    let line: Color
    let accent: Color
    let trackBack: Color
    let fill: LinearGradient
    let lcdHighlight: Color
    let orb: LinearGradient
    let hasXpTitleBar: Bool
    let hasLeftTaskBar: Bool
    let darkContent: Bool

    static func parseHex(_ s: String, fallback: Color) -> Color {
        let cleaned = s.trimmingCharacters(in: .whitespaces).replacingOccurrences(of: "#", with: "")
        guard let v = UInt32(cleaned, radix: 16) else { return fallback }
        return Color(hex: v)
    }

    func applying(theme: PluginSkinTheme?) -> WmpPalette {
        guard let theme else { return self }
        let f = Self.parseHex(theme.frame, fallback: paneBack)
        let b = Self.parseHex(theme.barBack, fallback: paneBack)
        let pb = Self.parseHex(theme.paneBack, fallback: paneBack)
        let pt = Self.parseHex(theme.paneText, fallback: paneText)
        let pd = Self.parseHex(theme.paneDim, fallback: paneDim)
        let acc = Self.parseHex(theme.accent, fallback: accent)
        return WmpPalette(
            frame: LinearGradient(colors: [f, f], startPoint: .top, endPoint: .bottom),
            tabs: LinearGradient(colors: [b, b], startPoint: .top, endPoint: .bottom),
            tabOn: LinearGradient(colors: [acc.opacity(0.42), acc.opacity(0.24)], startPoint: .top, endPoint: .bottom),
            tabOnText: .white,
            tabLine: acc,
            bar: LinearGradient(colors: [b, b], startPoint: .top, endPoint: .bottom),
            barText: pt,
            barDim: pd,
            paneBack: pb,
            paneText: pt,
            paneDim: pd,
            line: line,
            accent: acc,
            trackBack: trackBack,
            fill: LinearGradient(colors: [acc, acc.opacity(0.75)], startPoint: .top, endPoint: .bottom),
            lcdHighlight: acc,
            orb: LinearGradient(colors: [acc.opacity(0.85), acc], startPoint: .top, endPoint: .bottom),
            hasXpTitleBar: hasXpTitleBar,
            hasLeftTaskBar: hasLeftTaskBar,
            darkContent: darkContent
        )
    }

    func applyingAppearance(look: LookPrefs, palette: AccentPalette?) -> WmpPalette {
        guard look.darkMode || (look.coverColor && palette != nil) else { return self }
        let acc = (look.coverColor && palette != nil) ? Color(hex: palette!.accent.value) : accent
        let dark = look.darkMode
        return WmpPalette(
            frame: dark ? vGrad(0x14171C, 0x101318) : frame,
            tabs: dark ? vGrad(0x1B1F26, 0x14171C) : tabs,
            tabOn: (look.coverColor && palette != nil) ? LinearGradient(colors: [acc.opacity(0.35), acc.opacity(0.2)], startPoint: .top, endPoint: .bottom) : tabOn,
            tabOnText: dark ? .white : tabOnText,
            tabLine: (look.coverColor && palette != nil) ? acc : tabLine,
            bar: dark ? vGrad(0x161A20, 0x101318) : bar,
            barText: dark ? Color(hex: 0xECF1F7) : barText,
            barDim: dark ? Color(hex: 0x98A4B3) : barDim,
            paneBack: dark ? Color(hex: 0x1A1E25) : paneBack,
            paneText: dark ? Color(hex: 0xECF1F7) : paneText,
            paneDim: dark ? Color(hex: 0x98A4B3) : paneDim,
            line: dark ? Color(hex: 0x303845) : line,
            accent: acc,
            trackBack: dark ? Color(hex: 0x11151B) : trackBack,
            fill: (look.coverColor && palette != nil) ? LinearGradient(colors: [acc, acc.opacity(0.8)], startPoint: .top, endPoint: .bottom) : fill,
            lcdHighlight: acc,
            orb: (look.coverColor && palette != nil) ? LinearGradient(colors: [acc.opacity(0.9), acc], startPoint: .top, endPoint: .bottom) : orb,
            hasXpTitleBar: hasXpTitleBar,
            hasLeftTaskBar: hasLeftTaskBar,
            darkContent: dark || darkContent
        )
    }

    static func forStyle(_ style: WmpStyle) -> WmpPalette {
        switch style {
        case .nine:
            return WmpPalette(
                frame: vGrad((0.0, 0xE6ECF5), (0.06, 0xC9D3E2), (0.5, 0xAEBACD), (1.0, 0x8C9AB1)),
                tabs: vGrad((0.0, 0xF2F6FC), (0.5, 0xD4DCE9), (1.0, 0xADB9CD)),
                tabOn: vGrad((0.0, 0xFFFFFF), (0.48, 0xD2E2F8), (1.0, 0xA7C2E8)),
                tabOnText: Color(hex: 0x13264A),
                tabLine: Color(hex: 0x465877),
                bar: vGrad((0.0, 0xEEF3FA), (0.07, 0xD2DBE9), (0.48, 0xB6C3D8), (0.52, 0x9EADC4), (1.0, 0x7D8FA9)),
                barText: Color(hex: 0x1A2B48),
                barDim: Color(hex: 0x4D6080),
                paneBack: .white,
                paneText: Color(hex: 0x162238),
                paneDim: Color(hex: 0x5B6D88),
                line: Color(hex: 0xC3CFE0),
                accent: Color(hex: 0x2A5EB8),
                trackBack: Color(hex: 0x1B263B),
                fill: vGrad((0.0, 0xD8FF9E), (0.48, 0x6AD942), (1.0, 0x2E9622)),
                lcdHighlight: Color(hex: 0x9EFF7A),
                orb: vGrad((0.0, 0x98C0FA), (0.45, 0x3C76DB), (0.5, 0x1C4EB0), (1.0, 0x2C68CF)),
                hasXpTitleBar: true,
                hasLeftTaskBar: true,
                darkContent: false
            )
        case .ten:
            return WmpPalette(
                frame: vGrad((0.0, 0x8FAEDC), (0.04, 0x5C83C4), (0.5, 0x3E64AC), (1.0, 0x2C4C8E)),
                tabs: vGrad(0x6E94D4, 0x33569C),
                tabOn: vGrad((0.0, 0xF9FBFF), (0.5, 0xC9DAF5), (1.0, 0xA9C3EC)),
                tabOnText: Color(hex: 0x14305F),
                tabLine: Color(hex: 0x1B3266),
                bar: vGrad((0.0, 0xC6D8F4), (0.08, 0x88A9DD), (0.5, 0x5B82C6), (0.52, 0x4A70B8), (1.0, 0x2F5198)),
                barText: .white,
                barDim: Color(hex: 0xCFDDF5),
                paneBack: Color(hex: 0x1E2F55),
                paneText: Color(hex: 0xE6EEFC),
                paneDim: Color(hex: 0x93AAD6),
                line: Color(hex: 0x3A5389),
                accent: Color(hex: 0xA9CBFF),
                trackBack: Color(hex: 0x1C3263),
                fill: vGrad((0.0, 0xE2FFB0), (0.5, 0x8FDB2F), (1.0, 0x4C9A12)),
                lcdHighlight: Color(hex: 0xFFE08A),
                orb: vGrad((0.0, 0x8DB7F5), (0.45, 0x3A74D8), (0.5, 0x1C4FB4), (1.0, 0x2A66CC)),
                hasXpTitleBar: false,
                hasLeftTaskBar: false,
                darkContent: true
            )
        case .eleven:
            return WmpPalette(
                frame: vGrad(0x0B0C0E, 0x16191D),
                tabs: vGrad((0.0, 0x2E3238), (0.5, 0x15171A), (0.51, 0x08090A), (1.0, 0x121417)),
                tabOn: vGrad((0.0, 0x5E9FB8), (0.5, 0x1C6078), (0.51, 0x083A4C), (1.0, 0x1F8AA6)),
                tabOnText: .white,
                tabLine: Color(hex: 0x2E9DBE),
                bar: vGrad((0.0, 0x5A616A), (0.06, 0x2C3036), (0.48, 0x191B1F), (0.5, 0x060607), (1.0, 0x101215)),
                barText: Color(hex: 0xE9EEF2),
                barDim: Color(hex: 0x98A2AB),
                paneBack: .white,
                paneText: Color(hex: 0x1C2126),
                paneDim: Color(hex: 0x6C757D),
                line: Color(hex: 0xD6DBE0),
                accent: Color(hex: 0x1583A8),
                trackBack: Color(hex: 0x1A1D21),
                fill: vGrad((0.0, 0xA5F0FF), (0.5, 0x35B7DB), (1.0, 0x1580A8)),
                lcdHighlight: Color(hex: 0x62E2FF),
                orb: vGrad((0.0, 0x5B93D0), (0.45, 0x1C4E96), (0.5, 0x0A2C66), (1.0, 0x0C3C82)),
                hasXpTitleBar: false,
                hasLeftTaskBar: false,
                darkContent: false
            )
        case .twelve:
            return WmpPalette(
                frame: vGrad(0xD9E8F6, 0xC6DCF1),
                tabs: vGrad((0.0, 0xFBFDFF), (0.5, 0xEAF2FA), (0.51, 0xDDE9F5), (1.0, 0xE6F0F9)),
                tabOn: vGrad((0.0, 0xFFFFFF), (0.5, 0xDCEBFA), (1.0, 0xC4DEF6)),
                tabOnText: Color(hex: 0x1E4E80),
                tabLine: Color(hex: 0xA9C3DC),
                bar: vGrad((0.0, 0xFFFFFF), (0.03, 0xEAF3FB), (0.48, 0xD4E4F4), (0.5, 0xBDD5EC), (1.0, 0xD2E4F4)),
                barText: Color(hex: 0x26435F),
                barDim: Color(hex: 0x5F7C98),
                paneBack: .white,
                paneText: Color(hex: 0x1E2B38),
                paneDim: Color(hex: 0x6D7F91),
                line: Color(hex: 0xDBE5EF),
                accent: Color(hex: 0x2A6EBB),
                trackBack: Color(hex: 0xF2F7FB),
                fill: vGrad((0.0, 0xBFE4FF), (0.5, 0x4FA6EA), (1.0, 0x2B7FCB)),
                lcdHighlight: Color(hex: 0x8ED4FF),
                orb: vGrad((0.0, 0xA8D4F8), (0.45, 0x4796DE), (0.5, 0x1E6DBE), (1.0, 0x2E86D8)),
                hasXpTitleBar: false,
                hasLeftTaskBar: false,
                darkContent: false
            )
        case .winamp:
            return WmpPalette(
                frame: vGrad(0x1F2227, 0x14161A),
                tabs: vGrad(0x2B2F36, 0x191B20),
                tabOn: vGrad(0x1C3A26, 0x0F2216),
                tabOnText: Color(hex: 0x39FF6A),
                tabLine: Color(hex: 0x2E6B42),
                bar: vGrad((0.0, 0x343840), (0.5, 0x22252A), (1.0, 0x14161A)),
                barText: Color(hex: 0xD6E6DA),
                barDim: Color(hex: 0x6FA67F),
                paneBack: Color(hex: 0x121417),
                paneText: Color(hex: 0xD5F2DA),
                paneDim: Color(hex: 0x7BA085),
                line: Color(hex: 0x2D333B),
                accent: Color(hex: 0x39FF6A),
                trackBack: Color(hex: 0x090B0D),
                fill: vGrad((0.0, 0x88FFA6), (0.5, 0x39D968), (1.0, 0x1B8A3C)),
                lcdHighlight: Color(hex: 0x39FF6A),
                orb: vGrad((0.0, 0x49D972), (0.5, 0x1E8A3D), (1.0, 0x0F4D21)),
                hasXpTitleBar: false,
                hasLeftTaskBar: false,
                darkContent: true
            )
        case .zune:
            return WmpPalette(
                frame: vGrad(0x0E0E10, 0x0A0A0C),
                tabs: vGrad(0x141418, 0x0E0E10),
                tabOn: vGrad(0x3B1829, 0x220F18),
                tabOnText: .white,
                tabLine: Color(hex: 0xE52E71),
                bar: vGrad(0x1A1A1F, 0x0D0D10),
                barText: Color(hex: 0xF4F4F6),
                barDim: Color(hex: 0x9A9AA6),
                paneBack: Color(hex: 0x111114),
                paneText: Color(hex: 0xF2F2F5),
                paneDim: Color(hex: 0x8E8E9B),
                line: Color(hex: 0x27272E),
                accent: Color(hex: 0xE52E71),
                trackBack: Color(hex: 0x232329),
                fill: vGrad((0.0, 0xFF6FA0), (0.5, 0xE52E71), (1.0, 0xA3194D)),
                lcdHighlight: Color(hex: 0xFF5F96),
                orb: vGrad((0.0, 0xFF5F96), (0.5, 0xC92260), (1.0, 0x7D113A)),
                hasXpTitleBar: false,
                hasLeftTaskBar: false,
                darkContent: true
            )
        }
    }
}

/// Pure-code desktop player skins: WMP 9 / 10 / 11 / 12, Winamp Classic, and Zune,
/// with optional `PluginSkinTheme` JSON override.
struct WmpSkin: View {
    @EnvironmentObject private var store: PlayerStore
    let style: WmpStyle
    var pluginTheme: PluginSkinTheme? = nil

    @State private var tab: WmpTab = .nowPlaying
    @State private var place = LibraryPlace()
    @State private var selecting = false
    @State private var selectedIds: Set<Int64> = []

    private func paneTint(_ p: WmpPalette) -> LibraryTint {
        LibraryTint(text: p.paneText, dim: p.paneDim, accent: p.accent, back: p.paneBack, line: p.line, head: p.accent.opacity(0.1))
    }

    private var look: WmpPalette {
        WmpPalette.forStyle(style)
            .applying(theme: pluginTheme)
            .applyingAppearance(look: store.stage5.look, palette: store.stage5.coverPalette)
    }

    var body: some View {
        let p = look
        let layout = store.stage5.wmpLayout
        let showMeters = store.stage5.meterMode != .off || layout.get(WmpPanelId.meters).visible
        let metersTop = layout.get(WmpPanelId.meters).dock == "top"
        let showNav = layout.get(WmpPanelId.nav).visible
        VStack(spacing: 0) {
            if p.hasXpTitleBar {
                xpTitleBar(p)
            } else {
                topTabStrip(p)
            }

            if showMeters && metersTop {
                MeterPanelView(mode: store.stage5.meterMode, accent: p.accent, background: p.paneBack, lowSpec: store.stage5.look.lowSpecMode)
                    .padding(.horizontal, 6)
                    .padding(.vertical, 2)
            }

            HStack(spacing: 0) {
                if p.hasLeftTaskBar && showNav {
                    wmp9TaskBar(p)
                }
                mainContent(p)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }

            if showMeters && !metersTop {
                MeterPanelView(mode: store.stage5.meterMode, accent: p.accent, background: p.paneBack, lowSpec: store.stage5.look.lowSpecMode)
                    .padding(.horizontal, 6)
                    .padding(.vertical, 2)
            }

            transportBar(p)
        }
        .background(p.frame.ignoresSafeArea())
    }

    private func xpTitleBar(_ p: WmpPalette) -> some View {
        HStack(spacing: 8) {
            Image(systemName: "play.circle.fill")
                .font(.system(size: 16))
                .foregroundColor(Color(hex: 0x8CE3FF))
            Text(style.title)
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

    private func wmp9TaskBar(_ p: WmpPalette) -> some View {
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

    private func topTabStrip(_ p: WmpPalette) -> some View {
        HStack(spacing: 5) {
            tabPill(.nowPlaying, title: Tr("正在播放", "Now"), p: p)
            tabPill(.library, title: Tr("媒体库", "Library"), p: p)
            tabPill(.lyrics, title: Tr("歌词", "Lyrics"), p: p)
            tabPill(.viz, title: Tr("效果", "Viz"), p: p)
            tabPill(.queue, title: Tr("队列", "Queue"), p: p)
            Spacer()
            Button { store.showSettingsSheet = true } label: {
                Image(systemName: "gearshape.fill")
                    .font(.system(size: 15))
                    .foregroundColor(p.barText)
                    .padding(6)
            }
        }
        .padding(.horizontal, 8)
        .frame(height: 40)
        .background(p.tabs)
    }

    private func tabPill(_ target: WmpTab, title: String, p: WmpPalette) -> some View {
        let on = tab == target
        return Button { tab = target } label: {
            Text(title)
                .font(.system(size: 11.5, weight: .semibold))
                .foregroundColor(on ? p.tabOnText : p.barText)
                .lineLimit(1)
                .padding(.horizontal, 9)
                .padding(.vertical, 6)
                .background(on ? p.tabOn : p.tabs, in: RoundedRectangle(cornerRadius: 4))
                .overlay(RoundedRectangle(cornerRadius: 4).stroke(on ? p.tabLine : Color.black.opacity(0.35), lineWidth: 1))
        }
        .buttonStyle(.plain)
    }

    @ViewBuilder
    private func mainContent(_ p: WmpPalette) -> some View {
        switch tab {
        case .nowPlaying:
            VStack(spacing: 12) {
                if store.tracks.isEmpty {
                    EmptyLibraryView(textColor: p.darkContent ? .white : p.paneText)
                } else {
                    ReflectedArtworkView(track: store.currentTrack, reflectionFraction: 0.2)
                        .padding(.horizontal, 36)
                        .padding(.top, 16)
                    VStack(spacing: 3) {
                        Text(store.currentTrack?.displayTitle ?? Tr("准备就绪", "Ready"))
                            .font(.system(size: 17, weight: .bold))
                            .foregroundColor(p.lcdHighlight)
                            .lineLimit(1)
                        Text(store.currentTrack?.displayArtist ?? "")
                            .font(.system(size: 13))
                            .foregroundColor(.white.opacity(0.75))
                            .lineLimit(1)
                        if let t = store.currentTrack {
                            StarRatingView(rating: t.rating, activeColor: p.lcdHighlight) { r in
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
            .background(style == .nine ? vGrad(0x162642, 0x0E192D) : vGrad(0x0B0F17, 0x020305))

        case .library:
            VStack(spacing: 0) {
                HStack(spacing: 8) {
                    Image(systemName: "magnifyingglass")
                        .foregroundColor(p.paneDim)
                    TextField(Tr("搜索", "Search"), text: $store.searchQuery)
                        .font(.system(size: 13))
                        .foregroundColor(p.paneText)
                    Spacer()
                    Button {
                        selecting.toggle()
                        if !selecting { selectedIds.removeAll() }
                    } label: {
                        Image(systemName: selecting ? "checkmark.circle.fill" : "checklist")
                            .foregroundColor(p.accent)
                    }
                    Menu {
                        SongListOptions()
                        Divider()
                        Menu(Tr("视图", "View")) {
                            ForEach(LibrarySection.allCases) { s in
                                Button { place.go(s) } label: { Label(s.title, systemImage: place.section == s ? "checkmark" : s.icon) }
                            }
                        }
                    } label: {
                        Image(systemName: "arrow.up.arrow.down")
                            .foregroundColor(p.accent)
                    }
                }
                .padding(8)
                .background(p.paneBack)
                .overlay(Rectangle().frame(height: 1).foregroundColor(p.line), alignment: .bottom)

                if place.section != .songs || !place.trail.isEmpty { placeBar(p) }
                libraryBody(p)
            }
            .background(p.paneBack)

        case .lyrics:
            LyricsView(fontSize: 26)
                .background(style == .nine ? Color(hex: 0x121F36) : Color.black)

        case .viz:
            VizStageView()

        case .queue:
            QueueListView(
                textColor: p.darkContent ? p.paneText : .white,
                dimColor: .white.opacity(0.62),
                accentColor: p.lcdHighlight,
                rowBgEven: Color.white.opacity(0.06),
                rowBgOdd: Color.white.opacity(0.02)
            )
            .background(style == .nine ? Color(hex: 0x1B2B4A) : Color(hex: 0x0E1218))
        }
    }

    /// Where the listener is, once it is not the plain list of songs.
    private func placeBar(_ p: WmpPalette) -> some View {
        HStack(spacing: 8) {
            Button {
                if place.trail.isEmpty { place.go(.songs) } else { place.up() }
            } label: {
                Image(systemName: "chevron.left")
                    .font(.system(size: 13, weight: .bold))
                    .foregroundColor(p.accent)
                    .frame(width: 34, height: 30)
            }
            .buttonStyle(.plain)
            .accessibilityLabel(Tr("返回", "Back"))
            Text(place.title)
                .font(.system(size: 13.5, weight: .bold))
                .foregroundColor(p.paneText)
                .lineLimit(1)
            Spacer()
        }
        .background(p.accent.opacity(0.1))
        .overlay(Rectangle().frame(height: 1).foregroundColor(p.line), alignment: .bottom)
    }

    @ViewBuilder
    private func libraryBody(_ p: WmpPalette) -> some View {
        if store.tracks.isEmpty {
            EmptyLibraryView(textColor: p.paneText)
        } else if let rows = store.shelf.rows(at: place) {
            StopList(rows: rows, tint: paneTint(p)) { place.open($0) }
        } else {
            songList(store.shelf.page(of: place), p)
        }
    }

    private func songList(_ page: LibraryShelf.Page, _ p: WmpPalette) -> some View {
        let list = page.tracks
        return VStack(spacing: 0) {
            PageHead(place: $place, page: page, tint: paneTint(p))
            if selecting {
                BatchSelectionBar(
                    selectedTracks: list.filter { selectedIds.contains($0.id) },
                    allTracks: list,
                    onSelectAll: { selectedIds = Set(list.map(\.id)) },
                    onCancel: { selecting = false; selectedIds.removeAll() },
                    accentColor: p.accent,
                    backgroundColor: p.paneBack.opacity(0.95),
                    textColor: p.paneText
                )
            }
            List {
                if page.isGrouped {
                    ForEach(page.blocks) { block in
                        Section {
                            ForEach(Array(block.tracks.enumerated()), id: \.element.id) { idx, t in songRow(t, at: block.start + idx, in: list, p) }
                        } header: {
                            Text(block.title ?? "").font(.system(size: 13, weight: .bold)).foregroundColor(p.accent)
                        }
                    }
                } else {
                    ForEach(Array(list.enumerated()), id: \.element.id) { idx, t in songRow(t, at: idx, in: list, p) }
                }
            }
            .listStyle(.plain)
            .scrollContentBackground(.hidden)
        }
    }

    private func songRow(_ t: Track, at idx: Int, in list: [Track], _ p: WmpPalette) -> some View {
        let isCur = t.id == store.currentTrack?.id
        let isPicked = selectedIds.contains(t.id)
        return Button {
            if selecting {
                if isPicked { selectedIds.remove(t.id) } else { selectedIds.insert(t.id) }
            } else {
                store.play(tracks: list, startIndex: idx)
                tab = .nowPlaying
            }
        } label: {
            HStack(spacing: 8) {
                if selecting {
                    Image(systemName: isPicked ? "checkmark.circle.fill" : "circle")
                        .foregroundColor(p.accent)
                }
                VStack(alignment: .leading, spacing: 2) {
                    Text(t.displayTitle)
                        .font(.system(size: 14, weight: isCur ? .bold : .medium))
                        .foregroundColor(isCur ? p.accent : p.paneText)
                        .lineLimit(1)
                    Text(store.shelf.line(of: t))
                        .font(.system(size: 11.5))
                        .foregroundColor(p.paneDim)
                        .lineLimit(1)
                }
                Spacer()
                Text(t.durationText)
                    .font(.system(size: 12))
                    .foregroundColor(p.paneDim)
            }
        }
        .listRowBackground(p.paneBack)
        .contextMenu { TrackContextMenuContent(track: t) }
    }

    private func transportBar(_ p: WmpPalette) -> some View {
        VStack(spacing: 6) {
            if store.stage5.waveformSeek {
                WaveformSeekBar(
                    progress: store.progress,
                    peaks: store.stage5.currentWaveform,
                    accent: p.accent,
                    trackColor: p.line.opacity(0.6),
                    onSeek: { store.seek(progress: $0) }
                )
                .padding(.horizontal, 12)
            } else {
            GeometryReader { geo in
                let w = geo.size.width
                let r: CGFloat = 8
                let usable = max(1, w - 2 * r)
                let x = r + usable * store.progress
                ZStack(alignment: .leading) {
                    Capsule()
                        .fill(p.trackBack)
                        .frame(height: 8)
                    Capsule()
                        .fill(p.fill)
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
            }

            HStack {
                Text(store.currentTrack?.displayTitle ?? "Old Player")
                    .font(.system(size: 11.5, weight: .bold))
                    .foregroundColor(p.lcdHighlight)
                    .lineLimit(1)
                Spacer()
                Text("\(Track.formatTime(ms: store.positionMs)) / \(Track.formatTime(ms: store.durationMs))")
                    .font(.system(size: 11, weight: .bold).monospacedDigit())
                    .foregroundColor(p.lcdHighlight)
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 4)
            .background(Color(hex: 0x0B131E), in: RoundedRectangle(cornerRadius: 4))
            .overlay(RoundedRectangle(cornerRadius: 4).stroke(Color(hex: 0x485975), lineWidth: 1))
            .padding(.horizontal, 12)

            HStack(spacing: 16) {
                Button { store.toggleShuffle() } label: {
                    Image(systemName: "shuffle")
                        .font(.system(size: 15))
                        .foregroundColor(store.shuffle ? p.accent : p.barDim)
                }
                Button { store.cycleRepeat() } label: {
                    Image(systemName: store.repeatMode == .one ? "repeat.1" : "repeat")
                        .font(.system(size: 15))
                        .foregroundColor(store.repeatMode == .off ? p.barDim : p.accent)
                }
                Spacer()
                Button { store.previousTrack() } label: {
                    Image(systemName: "backward.fill")
                        .font(.system(size: 18))
                        .foregroundColor(p.barText)
                        .frame(width: 38, height: 34)
                        .background(p.bar, in: Capsule())
                        .overlay(Capsule().stroke(Color.black.opacity(0.35), lineWidth: 1))
                }
                Button { store.togglePlayPause() } label: {
                    ZStack {
                        Circle()
                            .fill(p.orb)
                            .frame(width: 52, height: 52)
                            .overlay(Circle().stroke(Color.white.opacity(0.65), lineWidth: 1.5))
                            .shadow(color: p.accent.opacity(0.75), radius: 8)
                        Image(systemName: store.playbackState == .playing ? "pause.fill" : "play.fill")
                            .font(.system(size: 22, weight: .bold))
                            .foregroundColor(.white)
                            .offset(x: store.playbackState == .playing ? 0 : 2)
                    }
                }
                Button { store.nextTrack() } label: {
                    Image(systemName: "forward.fill")
                        .font(.system(size: 18))
                        .foregroundColor(p.barText)
                        .frame(width: 38, height: 34)
                        .background(p.bar, in: Capsule())
                        .overlay(Capsule().stroke(Color.black.opacity(0.35), lineWidth: 1))
                }
                Spacer()
                Button {
                    store.settings.vizLowRes.toggle()
                } label: {
                    Text(store.settings.vizLowRes ? "LO" : "HD")
                        .font(.system(size: 10, weight: .bold))
                        .foregroundColor(p.barText)
                        .padding(.horizontal, 7)
                        .padding(.vertical, 4)
                        .overlay(RoundedRectangle(cornerRadius: 4).stroke(p.barDim, lineWidth: 1))
                }
            }
            .padding(.horizontal, 14)
        }
        .padding(.vertical, 9)
        .background(p.bar)
    }
}
