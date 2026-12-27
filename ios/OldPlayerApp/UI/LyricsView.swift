import OldPlayerCore
import SwiftUI

/// Keeps the painter between frames and moves it on.
@MainActor
final class LyricDriver {
    private(set) var painter: LyricPainter?
    private var document = LyricDocument.empty
    private var width = 0.0
    private var em = 0.0
    private var look = LyricLook()
    private var last: Date?
    private var browsingUntil = Date.distantPast
    private var fling = 0.0 // points per second
    private var dragged = 0.0

    /// True while the next frame will look different.
    func step(_ store: PlayerStore, size: CGSize, em: Double, look: LyricLook, at date: Date) -> Bool {
        if painter == nil || store.lyrics != document || abs(size.width - width) > 0.5 || em != self.em || look != self.look {
            (document, width, self.em, self.look) = (store.lyrics, size.width, em, look)
            painter = LyricPainter(document, width: size.width, em: em, side: 16, look: look)
        }
        guard let painter else { return false }
        let dt = min(0.1, max(0, last.map { date.timeIntervalSince($0) } ?? 0))
        last = date
        if abs(fling) > 8 {
            painter.motion.browse(by: -fling * dt)
            fling *= exp(-dt * 3)
            browsingUntil = date.addingTimeInterval(4)
        }
        let playing = store.playbackState == .playing
        let ms = Double(store.interpolatedPositionMs(at: date)) + Double(store.currentTrack?.lyricOffsetMs ?? 0)
        let browsing = date < browsingUntil
        let moving = painter.motion.step(dt, ms: ms, speed: playing ? store.settings.playbackSpeed : 0, view: size.height, em: em, browsing: browsing)
        return moving || browsing || playing
    }

    func drag(to translation: Double) {
        painter?.motion.browse(by: dragged - translation)
        dragged = translation
        fling = 0
        browsingUntil = Date().addingTimeInterval(4)
    }

    func release(velocity: Double) {
        dragged = 0
        fling = velocity
    }

    func tapped(_ store: PlayerStore, y: Double) {
        guard let line = painter?.line(at: y) else { return }
        fling = 0
        browsingUntil = .distantPast
        store.seek(toMs: Int64(max(0, line.startMs - (store.currentTrack?.lyricOffsetMs ?? 0))))
    }
}

/// Scrolling lyrics; see `LyricPainter`. `tools`: the microphone, the way to Selfie Sing and the timing.
struct LyricsView: View {
    @EnvironmentObject private var store: PlayerStore
    var color: Color = .white
    var fontSize: CGFloat = 27
    var tools = true

    var body: some View { LyricsBody(desk: store.desk, color: color, fontSize: fontSize, tools: tools) }
}

private struct LyricsBody: View {
    @EnvironmentObject private var store: PlayerStore
    @ObservedObject var desk: LyricDesk
    let color: Color
    let fontSize: CGFloat
    let tools: Bool
    @State private var driver = LyricDriver()
    @State private var still = false
    @State private var asking = false

    var body: some View {
        GeometryReader { room in
            let wide = room.size.width >= 600
            ZStack(alignment: .bottomTrailing) {
                if store.lyrics.lines.isEmpty {
                    none.frame(maxWidth: .infinity, maxHeight: .infinity)
                } else {
                    lines(em: (wide ? fontSize * 1.25 : fontSize) * desk.look.scale)
                        .padding(.trailing, wide && tools ? 56 : 0)
                }
                if tools, let track = store.currentTrack {
                    VStack(spacing: 10) {
                        VocalControl(tall: min(172, max(96, room.size.height - 144)))
                        if store.lyricsHaveMore { LinesMenu() }
                        RoundButton(symbol: "camera.fill", name: Tr("Selfie Sing：对着镜头唱，录成短片", "Selfie Sing: sing to the camera and record a clip")) { store.showSelfieSing = true }
                    }
                    .padding(12)
                    if store.lyrics.synced {
                        timing(track.lyricOffsetMs).frame(maxWidth: .infinity, alignment: .bottomLeading)
                    }
                }
            }
        }
    }

    private func lines(em: CGFloat) -> some View {
        GeometryReader { room in
            TimelineView(.animation(minimumInterval: 1.0 / 60.0, paused: still && store.playbackState != .playing)) { timeline in
                let moving = driver.step(store, size: room.size, em: em, look: desk.look, at: timeline.date)
                Canvas { context, size in
                    _ = timeline.date // a new picture for every frame
                    var ink = ScreenInk(context, color: color)
                    driver.painter?.draw(&ink, height: size.height, byWord: store.singEnabled)
                }
                .onChange(of: moving, initial: true) { _, now in still = !now }
            }
            // Lines come and go softly at the top and the bottom.
            .mask(LinearGradient(stops: [.init(color: .clear, location: 0), .init(color: .black, location: 0.12), .init(color: .black, location: 0.8), .init(color: .clear, location: 1)], startPoint: .top, endPoint: .bottom))
            .contentShape(Rectangle())
            .gesture(
                DragGesture(minimumDistance: 8)
                    .onChanged { drag in
                        driver.drag(to: drag.translation.height)
                        still = false
                    }
                    .onEnded { drag in driver.release(velocity: drag.velocity.height) }
            )
            .simultaneousGesture(SpatialTapGesture().onEnded { tap in
                driver.tapped(store, y: tap.location.y)
                still = false
            })
            .onChange(of: store.positionMs) { _, _ in if still { still = false } }
            .onChange(of: store.lyrics) { _, _ in still = false }
            .onChange(of: desk.look) { _, _ in still = false }
            .simultaneousGesture(LongPressGesture(minimumDuration: 0.6).onEnded { _ in asking = true })
            .confirmationDialog(Tr("歌词", "Lyrics"), isPresented: $asking) { LyricMenuItems(desk: desk) }
            .accessibilityElement()
            .accessibilityLabel(driver.painter.flatMap { p in store.lyrics.lines.indices.contains(p.motion.current) ? store.lyrics.lines[p.motion.current].text : nil } ?? Tr("歌词", "Lyrics"))
        }
    }

    private var none: some View {
        VStack(spacing: 10) {
            Image(systemName: "text.quote").font(.system(size: 36)).foregroundColor(color.opacity(0.45))
            Text(Tr("暂无歌词", "No lyrics")).font(.system(size: 16, weight: .semibold)).foregroundColor(color.opacity(0.8))
            if !store.settings.onlineLyricsEnabled {
                Text(Tr("可在设置中启用在线歌词查找（LRCLIB）", "Online lyrics lookup (LRCLIB) can be enabled in Settings"))
                    .font(.system(size: 12)).foregroundColor(color.opacity(0.45)).multilineTextAlignment(.center).padding(.horizontal, 60)
            }
        }
    }

    private func timing(_ offsetMs: Int) -> some View {
        HStack(spacing: 2) {
            step("−0.5", Tr("歌词晚 0.5 秒", "Lyrics 0.5 s later"), by: -500)
            Button { if offsetMs != 0 { store.adjustLyricOffset(by: -offsetMs) } } label: {
                Text(offsetMs == 0 ? "0.0 s" : String(format: "%+.1f s", Double(offsetMs) / 1000)).monospacedDigit().padding(6)
            }
            .accessibilityLabel(Tr("重置歌词时间", "Reset lyric timing"))
            step("+0.5", Tr("歌词早 0.5 秒", "Lyrics 0.5 s earlier"), by: 500)
        }
        .font(.system(size: 11))
        .foregroundColor(color.opacity(0.5))
        .padding(8)
    }

    private func step(_ text: String, _ name: String, by ms: Int) -> some View {
        Button { store.adjustLyricOffset(by: ms) } label: { Text(text).padding(8) }.accessibilityLabel(name)
    }
}

/// Which lines stand under each line of the lyrics.
struct LinesMenu: View {
    @EnvironmentObject private var store: PlayerStore

    var body: some View {
        Menu {
            Toggle(Tr("显示读音", "Show pronunciation"), isOn: Binding(get: { store.settings.showReading }, set: { store.settings.showReading = $0 }))
            Toggle(Tr("显示翻译", "Show translation"), isOn: Binding(get: { store.settings.showTranslation }, set: { store.settings.showTranslation = $0 }))
            Toggle(Tr("中文歌词也标拼音", "Pinyin for Chinese lyrics too"), isOn: Binding(get: { store.settings.chineseReading }, set: { store.setChineseReading($0) }))
        } label: {
            Text(verbatim: "文A").font(.system(size: 14, weight: .bold)).foregroundColor(.white).frame(width: 44, height: 44).background(Color.white.opacity(0.22), in: Circle())
        }
        .accessibilityLabel(Tr("读音和翻译", "Pronunciation and translation"))
    }
}

struct RoundButton: View {
    let symbol: String
    let name: String
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: 17, weight: .semibold)).foregroundColor(.white)
                .frame(width: 44, height: 44).background(Color.white.opacity(0.22), in: Circle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(name)
    }
}

/// The microphone of Sing. A tap turns singing on and off; while it is on the button grows into a tall slider for the volume of
/// the voice: drag anywhere on it.
struct VocalControl: View {
    @EnvironmentObject private var store: PlayerStore
    var tall: CGFloat = 172
    @State private var dragged = false
    @State private var faint = false

    private let round: CGFloat = 44

    var body: some View {
        let on = store.singEnabled
        let height = on ? tall : round
        let level = CGFloat(store.settings.singVocalLevel)
        ZStack(alignment: .bottom) {
            Color.white.opacity(0.22)
            Color.white.opacity(on ? 0.95 : 0).frame(height: height * level)
            microphone(.white.opacity(0.95))
            // The microphone is dark where the light stands behind it.
            if on { microphone(Color(hex: 0x20222A)).mask(alignment: .bottom) { Rectangle().frame(height: height * level) } }
        }
        .frame(width: round, height: height)
        .clipShape(Capsule())
        .contentShape(Capsule())
        .gesture(
            DragGesture(minimumDistance: 0, coordinateSpace: .local)
                .onChanged { drag in
                    if !dragged, abs(drag.translation.height) < 5 { return }
                    dragged = true
                    let bottom = store.singEnabled ? tall : round
                    store.setSing(enabled: true, vocalLevel: Float(min(1, max(0, (bottom - drag.location.y) / tall))))
                }
                .onEnded { _ in
                    if !dragged { store.setSing(enabled: !store.singEnabled) }
                    dragged = false
                }
        )
        .animation(.easeOut(duration: 0.3), value: on)
        .frame(height: tall, alignment: .bottom)
        .allowsHitTesting(true)
        .onChange(of: store.singPreparing, initial: true) { _, preparing in
            withAnimation(preparing ? .easeInOut(duration: 0.5).repeatForever(autoreverses: true) : .default) { faint = preparing }
        }
        .accessibilityElement()
        .accessibilityLabel(Tr("唱歌，人声音量", "Sing, volume of the vocals"))
        .accessibilityValue(on ? "\(Int((level * 100).rounded()))%" : Tr("关", "Off"))
        .accessibilityAddTraits(.isButton)
        .accessibilityAction { store.setSing(enabled: !store.singEnabled) }
        .accessibilityAdjustableAction { way in
            store.setSing(enabled: true, vocalLevel: store.settings.singVocalLevel + (way == .increment ? 0.1 : -0.1))
        }
    }

    private func microphone(_ color: Color) -> some View {
        Image(systemName: "mic.fill").font(.system(size: 19, weight: .semibold)).foregroundColor(color)
            .opacity(faint ? 0.35 : 1)
            .frame(width: round, height: round)
    }
}
