import AVFoundation
import CoreImage
import CoreImage.CIFilterBuiltins
import MetalKit
import OldPlayerCore
import SwiftUI

/// The picture of Selfie Sing: the camera with an effect, or the blurred cover where there is none. Shown by `StageScreen`,
/// recorded by `TakeRecorder`. The capture session leaves the audio session alone, so the music goes on.
final class SelfieStage: NSObject, ObservableObject, AVCaptureVideoDataOutputSampleBufferDelegate, @unchecked Sendable {
    @Published private(set) var cameraOn = false
    @Published private(set) var problem: String?

    let session = AVCaptureSession()
    private let queue = DispatchQueue(label: "com.oldplayer.selfie")
    private let output = AVCaptureVideoDataOutput()
    private let lock = NSLock()
    private var latest: CIImage?
    private var still: CIImage?
    private var matrix = SelfieEffect.all[0].matrix
    private var turning: [NSKeyValueObservation] = []
    private var coordinator: AVCaptureDevice.RotationCoordinator?
    private var onFrame: (() -> Void)?

    /// Numbers are taken as they are, as on the other platforms, not turned into linear light first.
    static let options: [CIContextOption: Any] = [.workingColorSpace: NSNull(), .outputColorSpace: NSNull(), .cacheIntermediates: false]

    static var hasBothSides: Bool {
        AVCaptureDevice.default(.builtInWideAngleCamera, for: .video, position: .front) != nil && AVCaptureDevice.default(.builtInWideAngleCamera, for: .video, position: .back) != nil
    }

    func use(_ effect: SelfieEffect) {
        lock.lock()
        matrix = effect.matrix
        lock.unlock()
    }

    func watch(_ frame: @escaping () -> Void) { onFrame = frame }

    /// What stands in for the camera.
    func setStill(_ cover: UIImage?) {
        var picture: CIImage?
        if let cover, let whole = CIImage(image: cover) {
            let soft = whole.clampedToExtent().applyingGaussianBlur(sigma: whole.extent.width * 0.07).cropped(to: whole.extent)
            let small = soft.transformed(by: CGAffineTransform(scaleX: 160 / whole.extent.width, y: 160 / whole.extent.width))
            // Drawn once and kept, not anew for every frame.
            if let done = CIContext(options: Self.options).createCGImage(Self.coloured(small, [0.7, 0, 0, 0, 0, 0.7, 0, 0, 0, 0, 0.7, 0]), from: small.extent) { picture = CIImage(cgImage: done) }
        }
        lock.lock()
        still = picture
        lock.unlock()
        DispatchQueue.main.async { self.onFrame?() }
    }

    private static func coloured(_ image: CIImage, _ m: [Double]) -> CIImage {
        let f = CIFilter.colorMatrix()
        f.inputImage = image
        f.rVector = CIVector(x: m[0], y: m[1], z: m[2], w: 0)
        f.gVector = CIVector(x: m[4], y: m[5], z: m[6], w: 0)
        f.bVector = CIVector(x: m[8], y: m[9], z: m[10], w: 0)
        f.biasVector = CIVector(x: m[3], y: m[7], z: m[11], w: 0)
        return f.outputImage ?? image
    }

    /// The picture now, filling `size` and cut off where it sticks out.
    func picture(_ size: CGSize) -> CIImage {
        lock.lock()
        let camera = latest, still = still, matrix = matrix
        lock.unlock()
        let area = CGRect(origin: .zero, size: size)
        let black = CIImage(color: .black).cropped(to: area)
        guard let image = camera.map({ Self.coloured($0, matrix) }) ?? still else { return black }
        let from = image.extent
        let scale = max(size.width / from.width, size.height / from.height)
        return image
            .transformed(by: CGAffineTransform(translationX: -from.midX, y: -from.midY).concatenating(CGAffineTransform(scaleX: scale, y: scale)).concatenating(CGAffineTransform(translationX: area.midX, y: area.midY)))
            .cropped(to: area)
            .composited(over: black)
    }

    /// `layer` knows how the screen is turned.
    func start(front: Bool, layer: AVCaptureVideoPreviewLayer) {
        queue.async { [self] in
            session.automaticallyConfiguresApplicationAudioSession = false
            session.beginConfiguration()
            session.sessionPreset = .hd1280x720
            for input in session.inputs { session.removeInput(input) }
            let device = AVCaptureDevice.default(.builtInWideAngleCamera, for: .video, position: front ? .front : .back) ?? AVCaptureDevice.default(for: .video)
            guard let device, let input = try? AVCaptureDeviceInput(device: device), session.canAddInput(input) else {
                session.commitConfiguration()
                tell(Tr("没有可用的摄像头，以封面作背景", "No camera, the cover is the background"))
                return
            }
            session.addInput(input)
            if !session.outputs.contains(output), session.canAddOutput(output) {
                output.videoSettings = [kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA]
                output.alwaysDiscardsLateVideoFrames = true
                output.setSampleBufferDelegate(self, queue: queue)
                session.addOutput(output)
            }
            session.commitConfiguration()
            if let c = output.connection(with: .video), c.isVideoMirroringSupported {
                c.automaticallyAdjustsVideoMirroring = false
                c.isVideoMirrored = device.position == .front // like a mirror, as people expect
            }
            let coordinator = AVCaptureDevice.RotationCoordinator(device: device, previewLayer: layer)
            self.coordinator = coordinator
            turning = [coordinator.observe(\.videoRotationAngleForHorizonLevelPreview, options: [.initial, .new]) { [weak self] c, _ in
                let angle = c.videoRotationAngleForHorizonLevelPreview
                self?.queue.async {
                    if let connection = self?.output.connection(with: .video), connection.isVideoRotationAngleSupported(angle) { connection.videoRotationAngle = angle }
                }
            }]
            if !session.isRunning { session.startRunning() }
            tell(nil)
        }
    }

    func stop() {
        queue.async { [self] in
            turning = []
            coordinator = nil
            if session.isRunning { session.stopRunning() }
            lock.lock()
            latest = nil
            lock.unlock()
            DispatchQueue.main.async {
                self.cameraOn = false
                self.onFrame?()
            }
        }
    }

    private func tell(_ text: String?) { DispatchQueue.main.async { self.problem = text } }

    func captureOutput(_ output: AVCaptureOutput, didOutput sampleBuffer: CMSampleBuffer, from connection: AVCaptureConnection) {
        guard session.isRunning, let buffer = CMSampleBufferGetImageBuffer(sampleBuffer) else { return }
        lock.lock()
        let first = latest == nil
        latest = CIImage(cvPixelBuffer: buffer)
        lock.unlock()
        DispatchQueue.main.async {
            if first { self.cameraOn = true }
            self.onFrame?()
        }
    }
}

/// Shows the stage, drawn anew whenever the camera has a picture.
struct StageScreen: UIViewRepresentable {
    let stage: SelfieStage
    /// The camera to use, nil for none.
    let front: Bool?

    final class Screen: MTKView {
        let turned = AVCaptureVideoPreviewLayer()
        var stage: SelfieStage?
        var front: Bool??
        private lazy var commands = device?.makeCommandQueue()
        private lazy var renderer = commands.map { CIContext(mtlCommandQueue: $0, options: SelfieStage.options) }

        override func layoutSubviews() {
            super.layoutSubviews()
            turned.frame = bounds
            setNeedsDisplay()
        }

        override func draw(_ rect: CGRect) {
            guard let stage, let renderer, let drawable = currentDrawable, let buffer = commands?.makeCommandBuffer(), drawableSize.width > 1 else { return }
            let area = CGRect(origin: .zero, size: drawableSize)
            renderer.render(stage.picture(drawableSize), to: drawable.texture, commandBuffer: buffer, bounds: area, colorSpace: CGColorSpaceCreateDeviceRGB())
            buffer.present(drawable)
            buffer.commit()
        }
    }

    func makeUIView(context: Context) -> Screen {
        let view = Screen(frame: .zero, device: MTLCreateSystemDefaultDevice())
        view.framebufferOnly = false
        view.isPaused = true
        view.enableSetNeedsDisplay = true
        view.colorPixelFormat = .bgra8Unorm
        view.stage = stage
        // Never seen itself; the rotation of the camera is worked out from where it lies.
        view.turned.session = stage.session
        view.turned.opacity = 0
        view.layer.addSublayer(view.turned)
        stage.watch { [weak view] in view?.setNeedsDisplay() }
        return view
    }

    func updateUIView(_ view: Screen, context: Context) {
        guard view.front != .some(front) else { return }
        view.front = .some(front)
        if let front { stage.start(front: front, layer: view.turned) } else { stage.stop() }
    }

    static func dismantleUIView(_ view: Screen, coordinator: ()) { view.stage?.stop() }
}
