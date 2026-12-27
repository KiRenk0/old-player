import AVFoundation
import CoreImage
import OldPlayerCore
import UIKit

/// Records Selfie Sing into an MP4: the picture of `SelfieStage` with the lyrics on it, the song as it is heard, and the
/// microphone. Everything stays on this device.
final class TakeRecorder: NSObject, AVCaptureAudioDataOutputSampleBufferDelegate, @unchecked Sendable {
    /// What the lyrics need to know about the song at one moment.
    struct Scene {
        var lyrics = LyricDocument.empty
        var ms = 0.0
        var speed = 0.0
        var singing = false
        var look = LyricLook()
        var taken = CACurrentMediaTime()
    }

    private static let block = 1024
    let url: URL
    private let stage: SelfieStage
    private let audio: AudioEngineController
    private let scene: @MainActor () -> Scene
    private let size: CGSize
    private let rate: Int
    private let mixer: TakeMixer
    private let queue = DispatchQueue(label: "com.oldplayer.take", qos: .userInitiated)
    private let renderer = CIContext(options: SelfieStage.options)

    // Used on the queue only, once started.
    private var writer: AVAssetWriter!
    private var video: AVAssetWriterInput!
    private var sound: AVAssetWriterInput!
    private var pictures: AVAssetWriterInputPixelBufferAdaptor!
    private var timer: DispatchSourceTimer?
    private var lines: LyricPainter?
    private var lineSource = LyricDocument.empty
    private var now = Scene()
    private var lastTime = -1.0
    private var sent = 0 // frames
    private var length = Double.infinity
    private var done: ((Error?) -> Void)?
    private var soundFormat: CMAudioFormatDescription?

    private var microphone: AVCaptureSession?
    private var converter: AVAudioConverter?
    private let start: Double
    var seconds: Double { CACurrentMediaTime() - start }
    var hasMicrophone: Bool { microphone != nil }

    @MainActor
    init(url: URL, stage: SelfieStage, audio: AudioEngineController, wide: Bool, microphone wanted: Bool, echoCancellation: Bool = true, scene: @escaping @MainActor () -> Scene) throws {
        self.url = url
        self.stage = stage
        self.audio = audio
        self.scene = scene
        size = wide ? CGSize(width: 1280, height: 720) : CGSize(width: 720, height: 1280)
        audio.recordsVoice = wanted
        rate = audio.sampleRate
        mixer = TakeMixer(sampleRate: rate)
        mixer.echoCancellation = echoCancellation && !audio.hasHeadphones
        start = CACurrentMediaTime()
        now = scene()
        super.init()

        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        writer = try AVAssetWriter(outputURL: url, fileType: .mp4)
        video = AVAssetWriterInput(mediaType: .video, outputSettings: [
            AVVideoCodecKey: AVVideoCodecType.h264, AVVideoWidthKey: size.width, AVVideoHeightKey: size.height,
            AVVideoCompressionPropertiesKey: [AVVideoAverageBitRateKey: 6_000_000, AVVideoMaxKeyFrameIntervalDurationKey: 1]
        ])
        sound = AVAssetWriterInput(mediaType: .audio, outputSettings: [
            AVFormatIDKey: kAudioFormatMPEG4AAC, AVSampleRateKey: rate == 44100 ? 44100 : 48000, AVNumberOfChannelsKey: 2, AVEncoderBitRateKey: 192_000
        ])
        pictures = AVAssetWriterInputPixelBufferAdaptor(assetWriterInput: video, sourcePixelBufferAttributes: [
            kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA, kCVPixelBufferWidthKey as String: Int(size.width), kCVPixelBufferHeightKey as String: Int(size.height),
            kCVPixelBufferIOSurfacePropertiesKey as String: [String: Any]()
        ])
        for input in [video!, sound!] {
            input.expectsMediaDataInRealTime = true
            guard writer.canAdd(input) else { throw CocoaError(.fileWriteUnknown) }
            writer.add(input)
        }
        guard writer.startWriting() else { throw writer.error ?? CocoaError(.fileWriteUnknown) }
        writer.startSession(atSourceTime: .zero)

        if wanted { openMicrophone() }
        audio.listen { [weak self] stereo, time in
            guard let self else { return }
            self.mixer.addMusic(stereo, elapsed: time - self.start)
        }
        let timer = DispatchSource.makeTimerSource(queue: queue)
        timer.schedule(deadline: .now(), repeating: 1.0 / 30, leeway: .milliseconds(2))
        timer.setEventHandler { [weak self] in self?.tick() }
        self.timer = timer
        timer.resume()
    }

    /// `finished` is called on the main queue, with an error when there is no usable file.
    @MainActor
    func stop(_ finished: @escaping (Error?) -> Void) {
        let end = seconds
        microphone?.stopRunning()
        audio.stopListening()
        audio.recordsVoice = false
        queue.async {
            guard self.done == nil else { return }
            self.done = finished
            self.length = end
        }
    }

    // MARK: - Microphone

    private func openMicrophone() {
        let session = AVCaptureSession()
        session.automaticallyConfiguresApplicationAudioSession = false
        let output = AVCaptureAudioDataOutput()
        guard let device = AVCaptureDevice.default(for: .audio), let input = try? AVCaptureDeviceInput(device: device), session.canAddInput(input), session.canAddOutput(output) else { return }
        session.addInput(input)
        session.addOutput(output)
        output.setSampleBufferDelegate(self, queue: DispatchQueue(label: "com.oldplayer.take-voice", qos: .userInitiated))
        microphone = session
        queue.async { session.startRunning() }
    }

    func captureOutput(_ output: AVCaptureOutput, didOutput sample: CMSampleBuffer, from connection: AVCaptureConnection) {
        guard let description = CMSampleBufferGetFormatDescription(sample) else { return }
        let from = AVAudioFormat(cmAudioFormatDescription: description)
        let count = AVAudioFrameCount(CMSampleBufferGetNumSamples(sample))
        guard count > 0, let raw = AVAudioPCMBuffer(pcmFormat: from, frameCapacity: count) else { return }
        raw.frameLength = count
        guard CMSampleBufferCopyPCMDataIntoAudioBufferList(sample, at: 0, frameCount: Int32(count), into: raw.mutableAudioBufferList) == noErr,
              let mono = AVAudioFormat(commonFormat: .pcmFormatFloat32, sampleRate: Double(rate), channels: 1, interleaved: false) else { return }
        if converter == nil || converter?.inputFormat != from { converter = AVAudioConverter(from: from, to: mono) }
        guard let converter, let out = AVAudioPCMBuffer(pcmFormat: mono, frameCapacity: AVAudioFrameCount(Double(count) * Double(rate) / from.sampleRate) + 64) else { return }
        var given = false
        converter.convert(to: out, error: nil) { _, status in
            status.pointee = given ? .noDataNow : .haveData
            defer { given = true }
            return given ? nil : raw
        }
        guard out.frameLength > 0, let samples = out.floatChannelData?[0] else { return }
        var stereo = [Float](repeating: 0, count: Int(out.frameLength) * 2)
        for i in 0..<Int(out.frameLength) { (stereo[2 * i], stereo[2 * i + 1]) = (samples[i], samples[i]) }
        // When it reached the microphone, on the clock everything else goes by.
        var time = CMSampleBufferGetPresentationTimeStamp(sample)
        if let clock = microphone?.synchronizationClock { time = CMSyncConvertTime(time, from: clock, to: CMClockGetHostTimeClock()) }
        mixer.addVoice(stereo, elapsed: time.seconds + Double(count) / from.sampleRate - start)
    }

    // MARK: - Picture and file

    private func tick() {
        let elapsed = seconds
        if writer.status == .failed { return finish(writer.error) }
        if elapsed < length, video.isReadyForMoreMediaData, elapsed > lastTime {
            DispatchQueue.main.async { [weak self] in
                guard let self else { return }
                let next = MainActor.assumeIsolated { self.scene() }
                self.queue.async { self.now = next }
            }
            draw(elapsed)
        }
        while sound.isReadyForMoreMediaData, Double(sent) / Double(rate) < length, let piece = mixer.take(frames: Self.block, elapsed: elapsed) {
            if let sample = sampleBuffer(piece) { sound.append(sample) }
            sent += Self.block
        }
        if length.isFinite, Double(sent) / Double(rate) >= length || elapsed > length + 5 { finish(nil) }
    }

    private func finish(_ error: Error?) {
        timer?.cancel()
        timer = nil
        let done = done
        if let error {
            writer.cancelWriting()
            DispatchQueue.main.async { done?(error) }
            return
        }
        video.markAsFinished()
        sound.markAsFinished()
        writer.endSession(atSourceTime: CMTime(seconds: length, preferredTimescale: 600))
        writer.finishWriting { [writer] in
            let error = writer?.status == .completed ? nil : writer?.error ?? CocoaError(.fileWriteUnknown)
            DispatchQueue.main.async { done?(error) }
        }
    }

    private func draw(_ elapsed: Double) {
        guard let pool = pictures.pixelBufferPool else { return }
        var made: CVPixelBuffer?
        CVPixelBufferPoolCreatePixelBuffer(nil, pool, &made)
        guard let buffer = made else { return }
        var image = stage.picture(size)
        if let words = words(max(0, lastTime < 0 ? 0 : elapsed - lastTime)) { image = CIImage(cgImage: words).composited(over: image) }
        renderer.render(image, to: buffer, bounds: CGRect(origin: .zero, size: size), colorSpace: nil)
        if pictures.append(buffer, withPresentationTime: CMTime(seconds: lastTime < 0 ? 0 : elapsed, preferredTimescale: 600)) { lastTime = elapsed }
    }

    /// The lyrics now, for the lower end of the picture.
    private func words(_ dt: Double) -> CGImage? {
        let height = Int(size.width > size.height ? size.height * 2 / 3 : size.height * 3 / 5)
        guard let space = CGColorSpace(name: CGColorSpace.sRGB),
              let c = CGContext(data: nil, width: Int(size.width), height: height, bitsPerComponent: 8, bytesPerRow: 0, space: space, bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue),
              let shade = CGGradient(colorsSpace: space, colors: [CGColor(srgbRed: 0, green: 0, blue: 0, alpha: 0), CGColor(srgbRed: 0, green: 0, blue: 0, alpha: 0.6)] as CFArray, locations: nil) else { return nil }
        c.translateBy(x: 0, y: CGFloat(height))
        c.scaleBy(x: 1, y: -1)
        c.drawLinearGradient(shade, start: .zero, end: CGPoint(x: 0, y: height), options: [])
        let em = size.width > size.height ? 46.0 : 50
        if lines == nil || now.lyrics != lineSource {
            lineSource = now.lyrics
            lines = LyricPainter(lineSource, width: size.width, em: em, side: 40, plain: true, look: now.look)
        }
        if let lines, lineSource.synced {
            let top = Double(height) * 0.18, tall = Double(height) - top - 24
            let ms = now.ms + (CACurrentMediaTime() - now.taken) * 1000 * now.speed
            lines.motion.step(min(0.1, dt), ms: ms, speed: now.speed, view: tall, em: em, browsing: false)
            c.translateBy(x: 0, y: top)
            var ink = PictureInk(c)
            lines.draw(&ink, height: tall, byWord: now.singing)
        }
        return c.makeImage()
    }

    private func sampleBuffer(_ stereo: [Float]) -> CMSampleBuffer? {
        if soundFormat == nil {
            var about = AudioStreamBasicDescription(
                mSampleRate: Double(rate), mFormatID: kAudioFormatLinearPCM, mFormatFlags: kAudioFormatFlagIsSignedInteger | kAudioFormatFlagIsPacked,
                mBytesPerPacket: 4, mFramesPerPacket: 1, mBytesPerFrame: 4, mChannelsPerFrame: 2, mBitsPerChannel: 16, mReserved: 0
            )
            CMAudioFormatDescriptionCreate(allocator: nil, asbd: &about, layoutSize: 0, layout: nil, magicCookieSize: 0, magicCookie: nil, extensions: nil, formatDescriptionOut: &soundFormat)
        }
        guard let soundFormat else { return nil }
        let pcm = stereo.map { Int16(min(1, max(-1, $0)) * 32767) }
        let bytes = pcm.count * 2
        var block: CMBlockBuffer?
        CMBlockBufferCreateWithMemoryBlock(allocator: nil, memoryBlock: nil, blockLength: bytes, blockAllocator: nil, customBlockSource: nil, offsetToData: 0, dataLength: bytes, flags: kCMBlockBufferAssureMemoryNowFlag, blockBufferOut: &block)
        guard let block else { return nil }
        _ = pcm.withUnsafeBytes { CMBlockBufferReplaceDataBytes(with: $0.baseAddress!, blockBuffer: block, offsetIntoDestination: 0, dataLength: bytes) }
        var sample: CMSampleBuffer?
        CMAudioSampleBufferCreateReadyWithPacketDescriptions(allocator: nil, dataBuffer: block, formatDescription: soundFormat, sampleCount: stereo.count / 2, presentationTimeStamp: CMTime(value: CMTimeValue(sent), timescale: CMTimeScale(rate)), packetDescriptions: nil, sampleBufferOut: &sample)
        return sample
    }
}
