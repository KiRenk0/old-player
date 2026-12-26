import AVFoundation
import OldPlayerCore
import SwiftUI

/// Full-screen Selfie Sing camera stage powered by GPU-composited `AVCaptureVideoPreviewLayer`.
/// `automaticallyConfiguresApplicationAudioSession = false` ensures `AVAudioEngine` playback is never interrupted.
struct SelfieSingView: View {
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.dismiss) private var dismiss

    @State private var cameraAuth: AVAuthorizationStatus = AVCaptureDevice.authorizationStatus(for: .video)
    @State private var useFrontCamera = true
    @State private var showHud = true
    @State private var cameraAvailable = true

    var body: some View {
        let filter = store.settings.selfieFilter

        ZStack {
            // Artwork concert stage backdrop fallback
            Color(hex: 0x0A0C12).ignoresSafeArea()
            if let track = store.currentTrack {
                TrackArtworkView(track: track, cornerRadius: 0)
                    .scaledToFill()
                    .ignoresSafeArea()
                    .blur(radius: 26)
                    .opacity(0.58)
            }
            RadialGradient(
                colors: [Color(hex: 0x2E154A).opacity(0.45), Color(hex: 0x0A0C12).opacity(0.86)],
                center: .center,
                startRadius: 60,
                endRadius: 520
            )
            .ignoresSafeArea()

            // Live GPU-composited camera preview when authorized
            if cameraAuth == .authorized && cameraAvailable {
                SelfieCameraPreviewView(
                    useFront: useFrontCamera,
                    filter: filter,
                    onUnavailable: { cameraAvailable = false }
                )
                .saturation(filter == .noir ? 0.0 : (filter == .retroKtv ? 1.25 : 1.0))
                .contrast(filter == .noir ? 1.18 : 1.0)
                .ignoresSafeArea()
            }

            // Lightweight GPU filter tint & scanline overlays
            filterOverlayView(filter: filter)
                .ignoresSafeArea()
                .allowsHitTesting(false)

            // Readability scrim
            LinearGradient(
                stops: [
                    .init(color: Color.black.opacity(0.58), location: 0.0),
                    .init(color: Color.black.opacity(0.16), location: 0.28),
                    .init(color: Color.black.opacity(0.32), location: 0.62),
                    .init(color: Color.black.opacity(0.86), location: 1.0)
                ],
                startPoint: .top,
                endPoint: .bottom
            )
            .ignoresSafeArea()
            .allowsHitTesting(false)

            // Karaoke lyrics stage
            LyricsScrollView(
                primaryColor: .white,
                secondaryColor: .white.opacity(0.62),
                fontSize: 25,
                showControlsBar: false
            )
            .padding(.top, showHud ? 68 : 20)
            .padding(.bottom, showHud ? 210 : 30)

            // HUD Overlay
            VStack(spacing: 0) {
                if showHud {
                    topHud
                    if cameraAuth != .authorized || !cameraAvailable {
                        permissionBanner
                            .padding(.top, 8)
                    }
                    Spacer()
                    bottomHud(filter: filter)
                } else {
                    HStack {
                        Spacer()
                        Button {
                            withAnimation(.easeInOut(duration: 0.2)) { showHud = true }
                        } label: {
                            Text(Tr("显示控制", "Show HUD"))
                                .font(.system(size: 12, weight: .semibold))
                                .foregroundColor(.white)
                                .padding(.horizontal, 12)
                                .padding(.vertical, 6)
                                .background(Color.black.opacity(0.55), in: Capsule())
                        }
                        .padding(.trailing, 16)
                        .padding(.top, 12)
                    }
                    Spacer()
                }
            }
        }
        .onAppear {
            cameraAuth = AVCaptureDevice.authorizationStatus(for: .video)
            if cameraAuth == .notDetermined {
                AVCaptureDevice.requestAccess(for: .video) { granted in
                    DispatchQueue.main.async {
                        cameraAuth = granted ? .authorized : .denied
                    }
                }
            }
            UIApplication.shared.isIdleTimerDisabled = true
        }
        .onDisappear {
            UIApplication.shared.isIdleTimerDisabled = false
        }
    }

    private var topHud: some View {
        HStack(spacing: 8) {
            VStack(alignment: .leading, spacing: 1) {
                Text(store.currentTrack?.displayTitle ?? "Selfie Sing")
                    .font(.system(size: 14, weight: .bold))
                    .foregroundColor(.white)
                    .lineLimit(1)
                if let artist = store.currentTrack?.displayArtist {
                    Text(artist)
                        .font(.system(size: 11.5))
                        .foregroundColor(.white.opacity(0.78))
                        .lineLimit(1)
                }
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 6)
            .background(Color.black.opacity(0.48), in: Capsule())

            Spacer()

            if cameraAuth == .authorized && cameraAvailable {
                Button {
                    useFrontCamera.toggle()
                } label: {
                    Image(systemName: "arrow.triangle.2.circlepath.camera")
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundColor(.white)
                        .padding(8)
                        .background(Color.black.opacity(0.48), in: Circle())
                }
            }

            Button {
                withAnimation(.easeInOut(duration: 0.2)) { showHud = false }
            } label: {
                Image(systemName: "eye.slash")
                    .font(.system(size: 14, weight: .semibold))
                    .foregroundColor(.white)
                    .padding(8)
                    .background(Color.black.opacity(0.48), in: Circle())
            }

            Button {
                store.showSelfieSing = false
                dismiss()
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 14, weight: .bold))
                    .foregroundColor(.white)
                    .padding(8)
                    .background(Color.black.opacity(0.48), in: Circle())
            }
        }
        .padding(.horizontal, 14)
        .padding(.top, 10)
    }

    private var permissionBanner: some View {
        HStack(spacing: 10) {
            Text(
                !cameraAvailable
                    ? Tr("当前设备无可用摄像头，已启用舞台封面背景", "No camera available; using artwork stage backdrop")
                    : Tr("开启摄像头权限体验 Selfie Sing 实时舞台", "Allow camera access for the live Selfie Sing stage")
            )
            .font(.system(size: 11.5, weight: .medium))
            .foregroundColor(Color(hex: 0xFFE599))
            if cameraAvailable && cameraAuth == .denied {
                Button(Tr("去设置", "Settings")) {
                    if let url = URL(string: UIApplication.openSettingsURLString) {
                        UIApplication.shared.open(url)
                    }
                }
                .font(.system(size: 11.5, weight: .bold))
                .foregroundColor(.white)
                .padding(.horizontal, 10)
                .padding(.vertical, 4)
                .background(Color(hex: 0xFF3B6B), in: Capsule())
            }
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 6)
        .background(Color(hex: 0x161C2B).opacity(0.75), in: Capsule())
        .overlay(Capsule().stroke(Color(hex: 0xFFD266).opacity(0.4), lineWidth: 1))
    }

    private func bottomHud(filter: SelfieFilter) -> some View {
        VStack(spacing: 10) {
            // Filters + Lyric style switcher
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 6) {
                    ForEach(SelfieFilter.allCases) { f in
                        Button {
                            store.settings.selfieFilter = f
                        } label: {
                            Text(f.title)
                                .font(.system(size: 11.5, weight: f == filter ? .bold : .medium))
                                .foregroundColor(.white)
                                .padding(.horizontal, 10)
                                .padding(.vertical, 5)
                                .background(f == filter ? Color(hex: 0xFF3B6B).opacity(0.9) : Color.white.opacity(0.16), in: Capsule())
                        }
                    }

                    Button {
                        store.settings.lyricStyle = store.settings.lyricStyle.next
                    } label: {
                        Text(store.settings.lyricStyle.title)
                            .font(.system(size: 11.5, weight: .semibold))
                            .foregroundColor(.white)
                            .padding(.horizontal, 10)
                            .padding(.vertical, 5)
                            .background(Color.white.opacity(0.22), in: Capsule())
                    }
                }
            }

            // Sing toggle + Vocal level slider
            HStack(spacing: 8) {
                Button {
                    store.setSing(enabled: !store.singEnabled)
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "music.mic")
                            .font(.system(size: 12, weight: .semibold))
                        Text(Tr("唱歌", "Sing"))
                            .font(.system(size: 12, weight: .bold))
                    }
                    .foregroundColor(.white)
                    .padding(.horizontal, 11)
                    .padding(.vertical, 6)
                    .background(store.singEnabled ? Color(hex: 0xFF3B6B) : Color.white.opacity(0.2), in: Capsule())
                }

                Text(Tr("人声", "Vocal"))
                    .font(.system(size: 11.5))
                    .foregroundColor(.white.opacity(0.8))

                Slider(
                    value: Binding(
                        get: { Double(store.settings.singVocalLevel) },
                        set: { store.setSing(enabled: true, vocalLevel: Float($0)) }
                    ),
                    in: 0...1
                )
                .tint(Color(hex: 0xFF3B6B))

                Text("\(Int((store.settings.singVocalLevel * 100).rounded()))%")
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundColor(.white)
                    .monospacedDigit()
                    .frame(width: 38, alignment: .trailing)
            }

            // Transport + Seek bar
            let dur = max(1.0, Double(store.durationMs) / 1000.0)
            let pos = min(dur, max(0.0, Double(store.positionMs) / 1000.0))
            HStack(spacing: 12) {
                Button { store.previousTrack() } label: {
                    Image(systemName: "backward.fill")
                        .font(.system(size: 18))
                        .foregroundColor(.white)
                }
                Button { store.togglePlayPause() } label: {
                    Image(systemName: store.playbackState == .playing ? "pause.fill" : "play.fill")
                        .font(.system(size: 19))
                        .foregroundColor(.black)
                        .frame(width: 40, height: 40)
                        .background(Color.white, in: Circle())
                }
                Button { store.nextTrack() } label: {
                    Image(systemName: "forward.fill")
                        .font(.system(size: 18))
                        .foregroundColor(.white)
                }

                Slider(
                    value: Binding(
                        get: { pos / dur },
                        set: { store.seek(toMs: Int64($0 * dur * 1000.0)) }
                    ),
                    in: 0...1
                )
                .tint(.white)

                Text(formatClock(pos))
                    .font(.system(size: 11))
                    .foregroundColor(.white.opacity(0.8))
                    .monospacedDigit()
            }
        }
        .padding(14)
        .background(.ultraThinMaterial.opacity(0.5), in: RoundedRectangle(cornerRadius: 20))
        .background(Color(hex: 0x0A0E17).opacity(0.68), in: RoundedRectangle(cornerRadius: 20))
        .overlay(RoundedRectangle(cornerRadius: 20).stroke(Color.white.opacity(0.18), lineWidth: 1))
        .padding(.horizontal, 12)
        .padding(.bottom, 10)
    }

    @ViewBuilder
    private func filterOverlayView(filter: SelfieFilter) -> some View {
        switch filter {
        case .stageNeon:
            LinearGradient(
                colors: [Color(hex: 0x7A00FF).opacity(0.28), Color(hex: 0x00D4FF).opacity(0.26)],
                startPoint: .topLeading,
                endPoint: .bottomTrailing
            )
        case .retroKtv:
            ZStack {
                LinearGradient(
                    colors: [Color(hex: 0xFF3399).opacity(0.20), Color(hex: 0x00CCFF).opacity(0.20)],
                    startPoint: .top,
                    endPoint: .bottom
                )
                Canvas { ctx, size in
                    var y: CGFloat = 0
                    while y < size.height {
                        ctx.fill(Path(CGRect(x: 0, y: y, width: size.width, height: 2)), with: .color(.black.opacity(0.18)))
                        y += 6
                    }
                }
            }
        case .warmConcert:
            RadialGradient(
                colors: [Color(hex: 0xFFC65C).opacity(0.12), Color(hex: 0x3A1604).opacity(0.42)],
                center: .center,
                startRadius: 80,
                endRadius: 500
            )
        case .noir, .natural:
            Color.clear
        }
    }

    private func formatClock(_ sec: Double) -> String {
        let s = max(0, Int(sec))
        return String(format: "%d:%02d", s / 60, s % 60)
    }
}

/// Video-only `AVCaptureSession` backed by GPU `AVCaptureVideoPreviewLayer`.
struct SelfieCameraPreviewView: UIViewRepresentable {
    var useFront: Bool
    var filter: SelfieFilter
    var onUnavailable: () -> Void

    func makeCoordinator() -> Coordinator { Coordinator() }

    func makeUIView(context: Context) -> PreviewContainerView {
        let view = PreviewContainerView()
        context.coordinator.configure(view: view, useFront: useFront, onUnavailable: onUnavailable)
        return view
    }

    func updateUIView(_ uiView: PreviewContainerView, context: Context) {
        if context.coordinator.useFront != useFront {
            context.coordinator.switchCamera(view: uiView, to: useFront, onUnavailable: onUnavailable)
        }
    }

    static func dismantleUIView(_ uiView: PreviewContainerView, coordinator: Coordinator) {
        coordinator.stop()
    }

    final class PreviewContainerView: UIView {
        let previewLayer = AVCaptureVideoPreviewLayer()

        override init(frame: CGRect) {
            super.init(frame: frame)
            previewLayer.videoGravity = .resizeAspectFill
            layer.addSublayer(previewLayer)
        }

        required init?(coder: NSCoder) {
            super.init(coder: coder)
            previewLayer.videoGravity = .resizeAspectFill
            layer.addSublayer(previewLayer)
        }

        override func layoutSubviews() {
            super.layoutSubviews()
            previewLayer.frame = bounds
        }
    }

    final class Coordinator {
        private let session = AVCaptureSession()
        private let queue = DispatchQueue(label: "com.oldplayer.selfie-cam")
        private(set) var useFront = true

        func configure(view: PreviewContainerView, useFront: Bool, onUnavailable: @escaping () -> Void) {
            self.useFront = useFront
            view.previewLayer.session = session

            queue.async { [weak self] in
                guard let self else { return }
                self.session.automaticallyConfiguresApplicationAudioSession = false
                self.session.beginConfiguration()
                self.session.sessionPreset = .hd1280x720
                let attached = self.attachInput(useFront: useFront)
                self.session.commitConfiguration()
                if attached {
                    self.session.startRunning()
                    DispatchQueue.main.async {
                        if let conn = view.previewLayer.connection, conn.isVideoMirroringSupported {
                            conn.automaticallyAdjustsVideoMirroring = false
                            conn.isVideoMirrored = useFront
                        }
                    }
                } else {
                    DispatchQueue.main.async { onUnavailable() }
                }
            }
        }

        func switchCamera(view: PreviewContainerView, to front: Bool, onUnavailable: @escaping () -> Void) {
            self.useFront = front
            queue.async { [weak self] in
                guard let self else { return }
                self.session.beginConfiguration()
                for input in self.session.inputs { self.session.removeInput(input) }
                let attached = self.attachInput(useFront: front)
                self.session.commitConfiguration()
                DispatchQueue.main.async {
                    if attached {
                        if let conn = view.previewLayer.connection, conn.isVideoMirroringSupported {
                            conn.automaticallyAdjustsVideoMirroring = false
                            conn.isVideoMirrored = front
                        }
                    } else {
                        onUnavailable()
                    }
                }
            }
        }

        private func attachInput(useFront: Bool) -> Bool {
            let pos: AVCaptureDevice.Position = useFront ? .front : .back
            let device = AVCaptureDevice.default(.builtInWideAngleCamera, for: .video, position: pos)
                ?? AVCaptureDevice.default(for: .video)
            guard let device, let input = try? AVCaptureDeviceInput(device: device), session.canAddInput(input) else {
                return false
            }
            session.addInput(input)
            return true
        }

        func stop() {
            queue.async { [session] in
                if session.isRunning { session.stopRunning() }
            }
        }
    }
}
