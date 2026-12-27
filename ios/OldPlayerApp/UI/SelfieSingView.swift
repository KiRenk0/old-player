import AVFoundation
import AVKit
import OldPlayerCore
import SwiftUI

/// Selfie Sing: the camera with the lyrics on it, the volume of the vocals, and a button that records a clip.
struct SelfieSingView: View {
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.dismiss) private var dismiss
    @Environment(\.scenePhase) private var phase
    @StateObject private var stage = SelfieStage()

    @State private var allowed = AVCaptureDevice.authorizationStatus(for: .video)
    @State private var front = true
    @State private var effect = 0
    @State private var echoCancel = true
    @State private var take: TakeRecorder?
    @State private var finishing = false
    @State private var made: URL?
    @State private var watching: URL?
    @State private var status: String?

    var body: some View {
        GeometryReader { room in
            let low = room.size.height < 480
            ZStack {
                StageScreen(stage: stage, front: allowed == .authorized && phase != .background ? front : nil).ignoresSafeArea()
                LinearGradient(stops: [.init(color: .black.opacity(0.4), location: 0), .init(color: .clear, location: 0.2), .init(color: .clear, location: 0.4), .init(color: .black.opacity(0.65), location: 1)], startPoint: .top, endPoint: .bottom)
                    .ignoresSafeArea().allowsHitTesting(false)

                VStack(spacing: 0) {
                    Spacer(minLength: 0)
                    LyricsView(fontSize: low ? 25 : 30, tools: false)
                        .frame(height: room.size.height * (low ? 0.68 : 0.56) - (low ? 60 : 96))
                        .padding(.trailing, low ? 60 : 0)
                        .padding(.bottom, low ? 60 : 96)
                }

                VStack(alignment: .leading, spacing: 10) {
                    top
                    if allowed != .authorized { pill(Tr("打开摄像头", "Turn the camera on"), action: askForCamera) }
                    if let text = status ?? stage.problem { Text(text).font(.system(size: 12.5)).foregroundColor(.white.opacity(0.85)) }
                    Spacer(minLength: 0)
                }
                .padding(12)

                bottom(low: low, wide: room.size.width > room.size.height).padding(.horizontal, 20).padding(.bottom, 14)
                if let made { result(made).padding(.bottom, 100).frame(maxHeight: .infinity, alignment: .bottom) }
            }
        }
        .background(Color.black.ignoresSafeArea())
        .preferredColorScheme(.dark)
        .onAppear {
            UIApplication.shared.isIdleTimerDisabled = true
            if allowed == .notDetermined, !SelfieTest.running { askForCamera() }
        }
        .onDisappear {
            UIApplication.shared.isIdleTimerDisabled = false
            end()
        }
        .onChange(of: phase) { _, now in if now == .background { end() } }
        .onChange(of: effect) { _, now in stage.use(SelfieEffect.all[now]) }
        .task(id: store.currentTrack?.uri) {
            guard let track = store.currentTrack else { return stage.setStill(nil) }
            stage.setStill(await store.loadArtwork(for: track))
        }
        .task { await SelfieTest.run(record: { toggle() }) }
        .fullScreenCover(item: Binding(get: { watching.map(Clip.init) }, set: { watching = $0?.url })) { clip in
            VideoPlayer(player: AVPlayer(url: clip.url)).ignoresSafeArea()
                .overlay(alignment: .topLeading) { RoundButton(symbol: "xmark", name: Tr("关闭", "Close")) { watching = nil }.padding(14) }
        }
    }

    private struct Clip: Identifiable {
        let url: URL
        var id: URL { url }
    }

    private var top: some View {
        HStack(spacing: 10) {
            RoundButton(symbol: "xmark", name: Tr("关闭", "Close")) { if take != nil { end() } else { dismiss() } }
            VStack(alignment: .leading, spacing: 1) {
                Text(store.currentTrack?.displayTitle ?? "Selfie Sing").font(.system(size: 15, weight: .bold))
                Text(store.currentTrack?.displayArtist ?? "").font(.system(size: 12.5)).opacity(0.75)
            }
            .foregroundColor(.white).lineLimit(1)
            Spacer(minLength: 0)
            pill(Tr("效果：\(SelfieEffect.all[effect].chinese)", "Effect: \(SelfieEffect.all[effect].english)")) { effect = (effect + 1) % SelfieEffect.all.count }
            pill(echoCancel ? Tr("回声消除", "AEC On") : Tr("原声", "AEC Off")) { echoCancel.toggle() }
            if allowed == .authorized, SelfieStage.hasBothSides {
                RoundButton(symbol: "arrow.triangle.2.circlepath.camera.fill", name: Tr("换摄像头", "Switch camera")) { front.toggle() }
            }
        }
    }

    private func bottom(low: Bool, wide: Bool) -> some View {
        ZStack(alignment: .bottom) {
            HStack(alignment: .bottom) {
                RoundButton(symbol: store.playbackState == .playing ? "pause.fill" : "play.fill", name: store.playbackState == .playing ? Tr("暂停", "Pause") : Tr("播放", "Play")) { store.togglePlayPause() }
                Spacer()
                VocalControl(tall: low ? 150 : 172)
            }
            VStack(spacing: 8) {
                if let take {
                    TimelineView(.periodic(from: .now, by: 0.25)) { _ in
                        Text(String(format: "%d:%02d", Int(take.seconds) / 60, Int(take.seconds) % 60)).font(.system(size: 13, weight: .bold)).monospacedDigit().foregroundColor(.white)
                            .padding(.horizontal, 9).padding(.vertical, 3).background(Color(hex: 0xE5302B), in: RoundedRectangle(cornerRadius: 7))
                    }
                }
                Button { toggle(wide: wide) } label: {
                    ZStack {
                        Circle().stroke(.white, lineWidth: 4)
                        RoundedRectangle(cornerRadius: take != nil ? 6 : 24).fill(Color(hex: 0xE5302B)).frame(width: take != nil ? 26 : 48, height: take != nil ? 26 : 48)
                    }
                    .frame(width: 60, height: 60)
                    .animation(.easeOut(duration: 0.2), value: take != nil)
                }
                .buttonStyle(.plain)
                .disabled(finishing)
                .accessibilityLabel(take != nil ? Tr("停止录制", "Stop recording") : Tr("录制（戴耳机时，录下的人声最干净）", "Record (with headphones on, your voice comes out cleanest)"))
            }
        }
        .frame(maxHeight: .infinity, alignment: .bottom)
    }

    private func result(_ url: URL) -> some View {
        VStack(spacing: 12) {
            Text(Tr("已保存到“文件”App：Old Player/Selfie Sing", "Saved in the Files app: Old Player/Selfie Sing")).font(.system(size: 13.5)).foregroundColor(.white)
            HStack(spacing: 8) {
                pill(Tr("播放", "Play")) {
                    if store.playbackState == .playing { store.togglePlayPause() }
                    watching = url
                }
                ShareLink(item: url) { label(Tr("分享", "Share")) }.buttonStyle(.plain)
                pill(Tr("好", "Done")) { made = nil }
            }
        }
        .padding(16)
        .background(Color(hex: 0x202228).opacity(0.94), in: RoundedRectangle(cornerRadius: 18))
    }

    private func label(_ text: String) -> some View {
        Text(text).font(.system(size: 13)).foregroundColor(.white).padding(.horizontal, 15).frame(height: 44).background(Color.white.opacity(0.22), in: Capsule())
    }

    private func pill(_ text: String, action: @escaping () -> Void) -> some View {
        Button(action: action) { label(text) }.buttonStyle(.plain)
    }

    private func askForCamera() {
        if allowed == .denied || allowed == .restricted {
            if let url = URL(string: UIApplication.openSettingsURLString) { UIApplication.shared.open(url) }
            return
        }
        Task { @MainActor in
            _ = await AVCaptureDevice.requestAccess(for: .video)
            allowed = AVCaptureDevice.authorizationStatus(for: .video)
        }
    }

    // MARK: - Recording

    private func toggle(wide: Bool = false) {
        if finishing { return }
        if take != nil { return end() }
        if SelfieTest.running { return begin(wide: wide, microphone: false) }
        Task { @MainActor in
            let microphone = await AVCaptureDevice.requestAccess(for: .audio)
            begin(wide: wide, microphone: microphone)
        }
    }

    private func begin(wide: Bool, microphone: Bool) {
        guard take == nil else { return }
        made = nil
        let format = DateFormatter()
        format.locale = Locale(identifier: "en_US_POSIX")
        format.dateFormat = "yyyy-MM-dd HH.mm.ss"
        let title = (store.currentTrack?.displayTitle ?? "Selfie Sing").components(separatedBy: CharacterSet(charactersIn: "/\\:*?\"<>|").union(.controlCharacters)).joined(separator: "_").prefix(80)
        let url = LibraryScanner.documentsDirectory().appendingPathComponent("Selfie Sing/\(title) \(format.string(from: Date())).mp4")
        do {
            let recorder = try TakeRecorder(url: url, stage: stage, audio: store.audio, wide: wide, microphone: microphone, echoCancellation: echoCancel) { [store] in store.takeScene() }
            take = recorder
            if !store.audio.canSing { status = Tr("这首歌受保护，由系统播放，录不进短片", "This song is protected and played by the system, so it cannot be recorded") }
            else if !recorder.hasMicrophone { status = Tr("没有可用的麦克风，只录歌曲和画面", "No microphone: only the song and the picture are recorded") }
            else { status = store.audio.hasHeadphones ? nil : Tr("戴上耳机，录下的人声更干净", "With headphones on, your voice comes out cleaner") }
            if store.playbackState != .playing { store.togglePlayPause() }
        } catch {
            ErrorLog.shared.record("Selfie Sing", error.localizedDescription)
            store.audio.recordsVoice = false
            status = Tr("无法录制：\(error.localizedDescription)", "Cannot record: \(error.localizedDescription)")
        }
    }

    private func end() {
        guard let recorder = take, !finishing else { return }
        finishing = true
        recorder.stop { error in
            take = nil
            finishing = false
            if let error {
                ErrorLog.shared.record("Selfie Sing", error.localizedDescription)
                try? FileManager.default.removeItem(at: recorder.url)
                status = Tr("录制失败：\(error.localizedDescription)", "Recording failed: \(error.localizedDescription)")
            } else {
                status = nil
                made = recorder.url
            }
        }
    }
}

/// Lets the build server look at Selfie Sing in a simulator: with OP_TEST_SONG set, a debug build plays that file with the voice
/// turned down and records a few seconds without camera and microphone.
@MainActor
enum SelfieTest {
    #if DEBUG
    static let song = ProcessInfo.processInfo.environment["OP_TEST_SONG"]
    #else
    static let song: String? = nil
    #endif
    static var running: Bool { song != nil }
    /// Which page to show: "lyrics", one of `TestPage`, or Selfie Sing when nothing is said.
    static var page: String { running ? ProcessInfo.processInfo.environment["OP_TEST_PAGE"] ?? "" : "" }
    static var lyricsOnly: Bool { !page.isEmpty }

    /// "playing", "library" or "queue" of the car screen; nothing without it.
    static var carPage: String { running ? ProcessInfo.processInfo.environment["OP_TEST_CAR"] ?? "" : "" }

    static func begin(_ store: PlayerStore) async {
        guard let song else { return }
        let from = URL(fileURLWithPath: song)
        let folder = LibraryScanner.documentsDirectory()
        for ext in [from.pathExtension, "lrc"] {
            let file = from.deletingPathExtension().appendingPathExtension(ext)
            try? FileManager.default.copyItem(at: file, to: folder.appendingPathComponent(file.lastPathComponent))
        }
        await store.rescan(force: true)
        if let track = store.tracks.first { store.play(tracks: [track]) }
        while store.repeatMode != .all { store.cycleRepeat() }
        if !carPage.isEmpty {
            store.settings.skin = SkinId(rawValue: ProcessInfo.processInfo.environment["OP_TEST_SKIN"] ?? "") ?? .wmp11
            store.enterCarMode()
            (UIApplication.shared.connectedScenes.first as? UIWindowScene)?.requestGeometryUpdate(.iOS(interfaceOrientations: ProcessInfo.processInfo.environment["OP_TEST_UPRIGHT"] == nil ? .landscapeRight : .portrait))
            return
        }
        store.setSing(enabled: true, vocalLevel: 0.3)
        try? await Task.sleep(nanoseconds: 1_000_000_000)
        store.showSelfieSing = !lyricsOnly
        guard lyricsOnly, page != "lyrics" else { return }
        store.setSing(enabled: false)
        try? await Task.sleep(nanoseconds: 6_000_000_000)
        switch page {
        case "edit": store.desk.edit()
        case "card": store.desk.card()
        case "look": store.desk.sheet = .look
        case "settings": store.showSettingsSheet = true
        default: TestPage.shared.shown = true
        }
    }

    static func run(record: () -> Void) async {
        guard running else { return }
        try? await Task.sleep(nanoseconds: 5_000_000_000)
        record()
        try? await Task.sleep(nanoseconds: 25_000_000_000)
        record()
    }
}

/// Pages that lie deeper in the settings, for the build server to look at.
@MainActor
final class TestPage: ObservableObject {
    static let shared = TestPage()
    @Published var shown = false
}

struct TestPages: ViewModifier {
    @EnvironmentObject private var store: PlayerStore
    @ObservedObject private var test = TestPage.shared

    func body(content: Content) -> some View {
        content.sheet(isPresented: $test.shown) {
            NavigationStack {
                switch SelfieTest.page {
                case "tools": FileToolList(songs: store.tracks, desk: store.fileDesk)
                case "convert": BatchView(songs: store.tracks, desk: store.fileDesk, converting: true)
                case "files": BatchView(songs: store.tracks, desk: store.fileDesk, converting: false)
                case "tags": TagStepsView(songs: store.tracks, desk: store.fileDesk)
                case "lookup": TagSearchView(songs: store.tracks, desk: store.fileDesk)
                case "check": AudioCheckView(songs: store.tracks, desk: store.fileDesk)
                case "compare": if let track = store.tracks.first { ListeningView(songs: [track, track], desk: store.fileDesk) }
                case "effects": EffectsView(sound: store.sound)
                case "playback": PlaybackView(sound: store.sound)
                case "bookmarks": BookmarksView(sound: store.sound)
                default: LibraryRulesView()
                }
            }
        }
    }
}
