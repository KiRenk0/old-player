import AVFoundation
import Foundation
import MediaPlayer
import OldPlayerCore
import UIKit

/// A file on this device, converted to the rate of the stream.
private final class FileSource: PcmSource {
    private let file: AVAudioFile
    private let converter: AVAudioConverter?
    private let input: AVAudioPCMBuffer
    private let output: AVAudioPCMBuffer
    private var failure: Error?

    init(url: URL, rate: Int) throws {
        file = try AVAudioFile(forReading: url)
        let format = file.processingFormat
        guard format.sampleRate > 0, let input = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: 4096) else { throw CocoaError(.fileReadCorruptFile) }
        self.input = input
        if Int(format.sampleRate.rounded()) == rate, format.channelCount <= 2 {
            converter = nil
            output = input
        } else {
            guard let target = AVAudioFormat(standardFormatWithSampleRate: Double(rate), channels: min(2, format.channelCount)),
                  let converter = AVAudioConverter(from: format, to: target),
                  let output = AVAudioPCMBuffer(pcmFormat: target, frameCapacity: 2048) else { throw CocoaError(.fileReadCorruptFile) }
            converter.downmix = format.channelCount > 2
            converter.sampleRateConverterQuality = AVAudioQuality.high.rawValue
            self.converter = converter
            self.output = output
        }
    }

    var seconds: Double { Double(file.length) / file.processingFormat.sampleRate }

    func seek(to seconds: Double) {
        file.framePosition = min(file.length, max(0, AVAudioFramePosition((seconds * file.processingFormat.sampleRate).rounded())))
        converter?.reset()
    }

    /// Returns false at the end.
    private func fill(_ frames: AVAudioFrameCount) throws -> Bool {
        guard file.framePosition < file.length else { return false }
        try file.read(into: input, frameCount: min(frames, input.frameCapacity))
        return input.frameLength > 0
    }

    func read(into buffer: UnsafeMutablePointer<Float>, frames: Int) throws -> Int {
        let wanted = min(AVAudioFrameCount(frames), output.frameCapacity)
        if let converter {
            output.frameLength = 0
            guard let piece = wanted == output.frameCapacity ? output : AVAudioPCMBuffer(pcmFormat: output.format, frameCapacity: wanted) else { return 0 }
            var error: NSError?
            let status = converter.convert(to: piece, error: &error) { [self] count, state in
                do {
                    if try fill(count) {
                        state.pointee = .haveData
                        return input
                    }
                } catch { failure = error }
                state.pointee = .endOfStream
                return nil
            }
            if let failure { throw failure }
            if status == .error { throw error ?? CocoaError(.fileReadCorruptFile) }
            return copy(piece, into: buffer)
        }
        return try fill(wanted) ? copy(input, into: buffer) : 0
    }

    private func copy(_ from: AVAudioPCMBuffer, into buffer: UnsafeMutablePointer<Float>) -> Int {
        guard let channels = from.floatChannelData else { return 0 }
        let left = channels[0], right = from.format.channelCount > 1 ? channels[1] : channels[0]
        for i in 0..<Int(from.frameLength) {
            buffer[i * 2] = left[i]
            buffer[i * 2 + 1] = right[i]
        }
        return Int(from.frameLength)
    }
}

/// Native AVAudioEngine playback controller:
/// SongStream (gapless, crossfade, Sing) -> TimePitch (0.5x..2.0x) -> 10-band EQ -> parametric EQ -> mainMixer (with AudioTap) -> Output.
/// Supports CUE ranges, background audio, lock-screen controls, and scrobble threshold.
@MainActor
final class AudioEngineController {
    let audioTap = AudioTap(capacity: AudioAnalyzer.snapshotSize)

    private let engine = AVAudioEngine()
    private var stream: SongStream!
    private let timePitch = AVAudioUnitTimePitch()
    private let eqNode = AVAudioUnitEQ(numberOfBands: Equalizer.bands)
    private let parametricEqNode = AVAudioUnitEQ(numberOfBands: 16)
    private var outputLatency = 0.0
    private var replayGainPreampDb: Double = 0.0
    private var currentReplayGainMode: ReplayGainMode = .off
    private var isUsingSystemMusicPlayer = false
    private var systemPlayerSawPlaying = false
    private var systemMusicPlayer: MPMusicPlayerController { MPMusicPlayerController.applicationMusicPlayer }

    private var currentResolvedUrl: URL?
    private var currentTrack: Track?
    private var isEngineConfigured = false
    private var activeScopedUrl: URL?

    private var progressTimer: Timer?
    private var scrobbleAccumulatedMs: Double = 0
    private var scrobbleFiredForCurrent = false
    private var lastTickDate = Date()

    private(set) var state: PlaybackState = .stopped
    private(set) var positionMs: Int64 = 0
    private(set) var durationMs: Int64 = 0
    private var queueIndex: Int?
    private var queueCount: Int?

    var onStateChange: ((PlaybackState) -> Void)?
    var onProgress: ((Int64, Int64) -> Void)?
    var onTrackFinished: (() -> Void)?
    var onGaplessTransition: ((Track) -> Void)?
    var onScrobble: ((Track, Int64) -> Void)?
    var onRemoteCommand: ((RemoteAction) -> Void)?
    var onNextTrackQuery: (() -> Track?)?
    var onSingState: ((SingState) -> Void)?

    /// Protected Apple Music songs are played by the system, which hands out no samples.
    var canSing: Bool { !isUsingSystemMusicPlayer }

    var onCarAudioRouteChange: ((Bool) -> Void)?

    var isCarAudioRouteActive: Bool {
        AVAudioSession.sharedInstance().currentRoute.outputs.contains { $0.portType == .carAudio }
    }

    enum RemoteAction {
        case play, pause, toggle, next, previous, seek(Int64), toggleShuffle, cycleRepeat
    }

    init() {
        configureAudioSession()
        configureEngine()
        configureRemoteCommands()
        observeNotifications()
    }

    /// The microphone is wanted beside the music.
    var recordsVoice = false {
        didSet {
            guard recordsVoice != oldValue else { return }
            configureAudioSession()
            if state == .playing, !isUsingSystemMusicPlayer { ensureEngineRunning() }
        }
    }

    var hasHeadphones: Bool {
        let own: Set<AVAudioSession.Port> = [.builtInSpeaker, .builtInReceiver, .airPlay, .HDMI]
        return AVAudioSession.sharedInstance().currentRoute.outputs.contains { !own.contains($0.portType) }
    }

    /// Of what `listen` hands out.
    var sampleRate: Int { stream.rate }

    /// Hands out the song as it is heard, in stereo, with the time its last sample sounds. On a thread of its own.
    func listen(_ heard: @escaping ([Float], TimeInterval) -> Void) {
        updatePositionFromNode()
        ensureEngineRunning()
        Self.tap(parametricEqNode, latency: outputLatency, heard)
    }

    func stopListening() { parametricEqNode.removeTap(onBus: 0) }

    private nonisolated static func tap(_ node: AVAudioNode, latency: Double, _ heard: @escaping ([Float], TimeInterval) -> Void) {
        node.installTap(onBus: 0, bufferSize: 1024, format: nil) { buffer, time in
            guard let data = buffer.floatChannelData, time.isHostTimeValid else { return }
            let frames = Int(buffer.frameLength), right = buffer.format.channelCount > 1 ? 1 : 0
            var stereo = [Float](repeating: 0, count: frames * 2)
            for i in 0..<frames { (stereo[2 * i], stereo[2 * i + 1]) = (data[0][i], data[right][i]) }
            heard(stereo, AVAudioTime.seconds(forHostTime: time.hostTime) + Double(frames) / buffer.format.sampleRate + latency)
        }
    }

    private func configureAudioSession() {
        let session = AVAudioSession.sharedInstance()
        do {
            if recordsVoice { try session.setCategory(.playAndRecord, mode: .default, options: [.defaultToSpeaker, .allowBluetoothA2DP, .allowAirPlay]) }
            else { try session.setCategory(.playback, mode: .default, options: []) }
            try session.setActive(true)
        } catch {
            // Non-fatal in simulator/headless checks.
        }
    }

    private func configureEngine() {
        guard !isEngineConfigured else { return }
        isEngineConfigured = true

        let hardwareRate = AVAudioSession.sharedInstance().sampleRate
        let rate = hardwareRate >= 32000 && hardwareRate <= 96000 ? hardwareRate.rounded() : 48000
        let stream = SongStream(rate: Int(rate)) { [weak self] track in
            MainActor.assumeIsolated { self?.nextItem(after: track) }
        } cutter: { try Self.voiceCutter(rate: $0) }
        self.stream = stream
        stream.onStarted = { [weak self] track, seconds in
            MainActor.assumeIsolated { self?.streamMoved(to: track, seconds: seconds) }
        }
        stream.onFinished = { [weak self] in
            MainActor.assumeIsolated {
                guard let self, self.state == .playing, !self.isUsingSystemMusicPlayer else { return }
                self.onTrackFinished?()
            }
        }
        stream.onFailed = { track, error in
            ErrorLog.shared.record("Audio", "\(track.uri): \(error.localizedDescription)")
        }
        stream.onSingState = { [weak self] s in
            MainActor.assumeIsolated { self?.onSingState?(s) }
        }
        let format = AVAudioFormat(standardFormatWithSampleRate: rate, channels: 2)!
        let source = Self.sourceNode(stream, format: format)
        engine.attach(source)
        engine.attach(timePitch)
        engine.attach(eqNode)
        engine.attach(parametricEqNode)

        for i in 0..<Equalizer.bands {
            let band = eqNode.bands[i]
            band.filterType = .parametric
            band.frequency = Float(Equalizer.frequencies[i])
            band.bandwidth = 1.0
            band.gain = 0.0
            band.bypass = true
        }
        for i in 0..<parametricEqNode.bands.count {
            parametricEqNode.bands[i].bypass = true
        }

        engine.connect(source, to: timePitch, format: format)
        engine.connect(timePitch, to: eqNode, format: format)
        engine.connect(eqNode, to: parametricEqNode, format: format)
        engine.connect(parametricEqNode, to: engine.mainMixerNode, format: format)

        engine.mainMixerNode.installTap(onBus: 0, bufferSize: 2048, format: nil) { [weak self] buffer, _ in
            guard let self, let channelData = buffer.floatChannelData else { return }
            let frames = Int(buffer.frameLength)
            guard frames > 0 else { return }
            let left = channelData[0]
            let right = buffer.format.channelCount >= 2 ? channelData[1] : nil
            let sr = Int(buffer.format.sampleRate.rounded())
            self.audioTap.write(leftPtr: left, rightPtr: right, frameCount: frames, sampleRate: sr)
        }
    }

    // The next two run on threads of their own.
    private nonisolated static func voiceCutter(rate: Int) throws -> VoiceCutter {
        guard let model = Bundle.main.url(forResource: "voice", withExtension: "bin") else { throw CocoaError(.fileNoSuchFile) }
        return try NativeVoiceCutter(model: model, rate: rate)
    }

    private nonisolated static func sourceNode(_ stream: SongStream, format: AVAudioFormat) -> AVAudioSourceNode {
        AVAudioSourceNode(format: format) { silence, _, frames, list in
            let out = UnsafeMutableAudioBufferListPointer(list)
            guard out.count > 1, let left = out[0].mData?.assumingMemoryBound(to: Float.self), let right = out[1].mData?.assumingMemoryBound(to: Float.self) else { return noErr }
            if !stream.render(left, right, frames: Int(frames)) { silence.pointee = true }
            return noErr
        }
    }

    private func ensureEngineRunning() {
        if !engine.isRunning {
            try? engine.start()
        }
    }

    func applyEq(enabled: Bool, preampDb: Double, gainsDb: [Double]) {
        eqNode.globalGain = enabled ? Float(preampDb) : 0.0
        for i in 0..<Equalizer.bands {
            let g = i < gainsDb.count ? gainsDb[i] : 0.0
            eqNode.bands[i].gain = enabled ? Float(g) : 0.0
            eqNode.bands[i].bypass = !enabled || abs(g) < 0.01
        }
    }

    func applyParametricEq(enabled: Bool, profile: ParametricProfile) {
        parametricEqNode.globalGain = enabled ? Float(profile.preampDb) : 0.0
        let activeBands = enabled ? profile.bands.filter { $0.enabled && $0.frequency > 0 && $0.q > 0 && abs($0.gainDb) >= 0.01 } : []
        for i in 0..<parametricEqNode.bands.count {
            let node = parametricEqNode.bands[i]
            if i < activeBands.count {
                let b = activeBands[i]
                switch b.kind {
                case .lowShelf: node.filterType = .lowShelf
                case .highShelf: node.filterType = .highShelf
                case .peaking: node.filterType = .parametric
                }
                node.frequency = Float(min(20000, max(20, b.frequency)))
                node.gain = Float(min(24, max(-24, b.gainDb)))
                // Approximate bandwidth in octaves from Q
                node.bandwidth = Float(max(0.05, min(5.0, 1.442695 / max(0.1, b.q))))
                node.bypass = false
            } else {
                node.bypass = true
            }
        }
    }

    func applySpeed(_ speed: Double) {
        let clamped = Float(min(2.0, max(0.5, speed)))
        timePitch.rate = clamped
        timePitch.pitch = 0.0
        timePitch.bypass = abs(clamped - 1.0) < 0.001
    }

    func applyVolume(_ volume: Float) {
        engine.mainMixerNode.outputVolume = min(1.0, max(0.0, volume))
    }

    func applyCrossfade(seconds: Double) {
        stream.setCrossfade(seconds: min(8.0, max(0.0, seconds)))
    }

    /// Joins songs by beat, key and voice; the plain crossfade rests meanwhile.
    func applySmartMix(_ on: Bool) {
        stream.setMixer(on ? SmartMix.mixer(model: Bundle.main.url(forResource: "voice", withExtension: "bin")) : nil)
    }

    func applyReplayGainPreamp(db: Double) {
        replayGainPreampDb = min(6.0, max(-6.0, db))
    }

    /// Separates the voice from the music while it plays; 1 leaves it alone, 0 takes it out.
    func applySing(enabled: Bool, vocalLevel: Float) {
        stream.setSing(enabled, level: vocalLevel)
    }

    /// Reads the current render position directly for smooth 60 fps karaoke rendering.
    func currentPrecisePositionMs() -> Int64 {
        guard state == .playing else { return positionMs }
        if isUsingSystemMusicPlayer {
            let t = systemMusicPlayer.currentPlaybackTime
            if t.isFinite && t >= 0 {
                return min(durationMs, Int64((t * 1000.0).rounded()))
            }
            return positionMs
        }
        return streamPositionMs
    }

    func play(track: Track, resolvedFileUrl: URL? = nil, startMs: Int64 = 0, replayGainMode: ReplayGainMode = .off) -> Bool {
        if isUsingSystemMusicPlayer {
            systemMusicPlayer.stop()
            isUsingSystemMusicPlayer = false
            systemPlayerSawPlaying = false
        }
        releaseScope()
        let fileUrl: URL
        if let resolvedFileUrl {
            fileUrl = resolvedFileUrl
        } else if let url = URL(string: track.uri), url.isFileURL {
            fileUrl = url
            if url.startAccessingSecurityScopedResource() {
                activeScopedUrl = url
            }
        } else {
            return false
        }

        configureAudioSession()
        ensureEngineRunning()

        currentReplayGainMode = replayGainMode
        let start = Double(max(0, track.durationMs > 0 ? min(startMs, track.durationMs - 200) : startMs)) / 1000.0
        do {
            try stream.play(item(for: track, url: fileUrl), from: start)
        } catch {
            ErrorLog.shared.record("Audio", "Failed to open \(fileUrl.lastPathComponent)")
            return false
        }
        currentResolvedUrl = resolvedFileUrl
        begin(track, atMs: Int64(start * 1000.0), seconds: stream.duration)
        state = .playing
        onStateChange?(.playing)
        startTimer()
        updateNowPlaying(track: track)
        return true
    }

    private func item(for track: Track, url: URL) -> StreamItem {
        // Clamped gently to avoid clipping.
        let rg = ReplayGain(trackDb: track.trackGain, trackPeak: track.trackPeak, albumDb: track.albumGain, albumPeak: track.albumPeak)
        return StreamItem(
            track: track,
            start: Double(track.cueStartMs) / 1000.0,
            end: track.cueEndMs.map { Double($0) / 1000.0 },
            gain: min(1.5, rg.linear(mode: currentReplayGainMode, preampDb: replayGainPreampDb)),
            mix: MixInfo(album: track.album.isEmpty ? "" : "\(track.albumArtist)|\(track.album)", number: track.discNo * 1000 + track.trackNo)
        ) { rate in try FileSource(url: url, rate: rate) }
    }

    /// Only files that are here already; anything else is started when this one has ended.
    private func nextItem(after track: Track) -> StreamItem? {
        guard let next = onNextTrackQuery?(), let url = URL(string: next.uri), url.isFileURL else { return nil }
        return item(for: next, url: url)
    }

    private func streamMoved(to track: Track, seconds: Double) {
        currentResolvedUrl = nil
        begin(track, atMs: 0, seconds: seconds)
        onGaplessTransition?(track)
        updateNowPlaying(track: track)
    }

    private func begin(_ track: Track, atMs: Int64, seconds: Double) {
        currentTrack = track
        durationMs = max(1, track.durationMs > 0 ? track.durationMs : Int64(seconds * 1000.0))
        positionMs = atMs
        scrobbleAccumulatedMs = 0
        scrobbleFiredForCurrent = false
        lastTickDate = Date()
    }

    func playMediaLibraryItem(_ item: MPMediaItem, track: Track, startMs: Int64 = 0) -> Bool {
        releaseScope()
        stream.stop()
        audioTap.reset()
        currentResolvedUrl = nil
        currentTrack = track
        isUsingSystemMusicPlayer = true
        systemPlayerSawPlaying = false

        configureAudioSession()

        let itemDurMs = Int64((item.playbackDuration * 1000.0).rounded())
        durationMs = max(1, track.durationMs > 0 ? track.durationMs : itemDurMs)
        let clampedStartMs = min(max(0, startMs), max(0, durationMs - 200))
        positionMs = clampedStartMs
        scrobbleAccumulatedMs = 0
        scrobbleFiredForCurrent = false
        lastTickDate = Date()

        let mp = systemMusicPlayer
        mp.repeatMode = .none
        mp.shuffleMode = .off
        mp.setQueue(with: MPMediaItemCollection(items: [item]))
        mp.prepareToPlay()
        if clampedStartMs > 0 {
            mp.currentPlaybackTime = Double(clampedStartMs) / 1000.0
        }
        mp.play()

        state = .playing
        onStateChange?(.playing)
        startTimer()
        updateNowPlaying(track: track)
        return true
    }

    func pause() {
        guard state == .playing else { return }
        if isUsingSystemMusicPlayer {
            systemMusicPlayer.pause()
            state = .paused
            stopTimer()
            onStateChange?(.paused)
            if let t = currentTrack { updateNowPlaying(track: t) }
            return
        }
        updatePositionFromNode()
        stream.pause()
        state = .paused
        stopTimer()
        onStateChange?(.paused)
        if let t = currentTrack { updateNowPlaying(track: t) }
    }

    func resume() {
        guard state == .paused else { return }
        configureAudioSession()
        if isUsingSystemMusicPlayer {
            systemMusicPlayer.play()
            lastTickDate = Date()
            state = .playing
            startTimer()
            onStateChange?(.playing)
            if let t = currentTrack { updateNowPlaying(track: t) }
            return
        }
        ensureEngineRunning()
        stream.resume()
        lastTickDate = Date()
        state = .playing
        startTimer()
        onStateChange?(.playing)
        if let t = currentTrack { updateNowPlaying(track: t) }
    }

    func stop() {
        if isUsingSystemMusicPlayer {
            systemMusicPlayer.stop()
            isUsingSystemMusicPlayer = false
            systemPlayerSawPlaying = false
            stopTimer()
            state = .stopped
            positionMs = 0
            onStateChange?(.stopped)
            MPNowPlayingInfoCenter.default().nowPlayingInfo = nil
            return
        }
        stream.stop()
        stopTimer()
        audioTap.reset()
        state = .stopped
        positionMs = 0
        onStateChange?(.stopped)
        MPNowPlayingInfoCenter.default().nowPlayingInfo = nil
    }

    func seek(toMs: Int64, replayGainMode: ReplayGainMode) {
        guard let track = currentTrack else { return }
        if isUsingSystemMusicPlayer {
            let clamped = max(0, min(durationMs, toMs))
            systemMusicPlayer.currentPlaybackTime = Double(clamped) / 1000.0
            positionMs = clamped
            onProgress?(positionMs, durationMs)
            updateNowPlayingTimeOnly(track: track)
            return
        }
        let wasPlaying = (state == .playing)
        _ = play(track: track, resolvedFileUrl: currentResolvedUrl, startMs: toMs, replayGainMode: replayGainMode)
        if !wasPlaying {
            pause()
        }
    }

    private func startTimer() {
        stopTimer()
        progressTimer = Timer.scheduledTimer(withTimeInterval: 0.25, repeats: true) { [weak self] _ in
            Task { @MainActor [weak self] in
                self?.tick()
            }
        }
    }

    private func stopTimer() {
        progressTimer?.invalidate()
        progressTimer = nil
    }

    private func tick() {
        guard state == .playing else { return }
        let now = Date()
        let deltaMs = now.timeIntervalSince(lastTickDate) * 1000.0
        lastTickDate = now

        if isUsingSystemMusicPlayer {
            let mp = systemMusicPlayer
            let t = mp.currentPlaybackTime
            if t.isFinite && t >= 0 {
                positionMs = min(durationMs, Int64((t * 1000.0).rounded()))
            }
            onProgress?(positionMs, durationMs)
            if let track = currentTrack {
                scrobbleAccumulatedMs += max(0, min(1000, deltaMs))
                let threshold = min(Double(durationMs) * 0.5, 240_000.0)
                if !scrobbleFiredForCurrent && threshold > 0 && scrobbleAccumulatedMs >= threshold {
                    scrobbleFiredForCurrent = true
                    onScrobble?(track, Int64(scrobbleAccumulatedMs))
                }
                updateNowPlayingTimeOnly(track: track)
            }
            let mpState = mp.playbackState
            if mpState == .playing {
                systemPlayerSawPlaying = true
            }
            if systemPlayerSawPlaying && (mpState == .stopped || (mpState == .paused && durationMs > 2000 && positionMs >= durationMs - 1500)) {
                systemPlayerSawPlaying = false
                stopTimer()
                onTrackFinished?()
            }
            return
        }

        updatePositionFromNode()
        onProgress?(positionMs, durationMs)

        if let t = currentTrack {
            scrobbleAccumulatedMs += max(0, min(1000, deltaMs))
            let threshold = min(Double(durationMs) * 0.5, 240_000.0)
            if !scrobbleFiredForCurrent && threshold > 0 && scrobbleAccumulatedMs >= threshold {
                scrobbleFiredForCurrent = true
                onScrobble?(t, Int64(scrobbleAccumulatedMs))
            }
        }

        if let t = currentTrack {
            updateNowPlayingTimeOnly(track: t)
        }
    }

    private var streamPositionMs: Int64 {
        let seconds = stream.position(latency: outputLatency * Double(timePitch.rate), speed: Double(timePitch.rate))
        return min(durationMs, max(0, Int64(seconds * 1000.0)))
    }

    private func updatePositionFromNode() {
        let latency = AVAudioSession.sharedInstance().outputLatency // half a second and more over the air
        outputLatency = latency.isFinite ? min(3, max(0, latency)) : 0
        positionMs = streamPositionMs
    }

    func updateNowPlayingQueue(index: Int?, count: Int?) {
        queueIndex = index
        queueCount = count
        guard var info = MPNowPlayingInfoCenter.default().nowPlayingInfo else { return }
        if let index, let count, count > 0 {
            info[MPNowPlayingInfoPropertyPlaybackQueueIndex] = index
            info[MPNowPlayingInfoPropertyPlaybackQueueCount] = count
        } else {
            info.removeValue(forKey: MPNowPlayingInfoPropertyPlaybackQueueIndex)
            info.removeValue(forKey: MPNowPlayingInfoPropertyPlaybackQueueCount)
        }
        MPNowPlayingInfoCenter.default().nowPlayingInfo = info
    }

    func updateRemoteModes(shuffle: Bool, repeatMode: RepeatMode) {
        let cc = MPRemoteCommandCenter.shared()
        cc.changeShuffleModeCommand.currentShuffleType = shuffle ? .items : .off
        switch repeatMode {
        case .off: cc.changeRepeatModeCommand.currentRepeatType = .off
        case .all: cc.changeRepeatModeCommand.currentRepeatType = .all
        case .one: cc.changeRepeatModeCommand.currentRepeatType = .one
        }
    }

    func updateNowPlaying(track: Track) {
        var info: [String: Any] = [
            MPMediaItemPropertyTitle: track.displayTitle,
            MPMediaItemPropertyArtist: track.displayArtist,
            MPMediaItemPropertyAlbumTitle: track.displayAlbum,
            MPMediaItemPropertyPlaybackDuration: Double(durationMs) / 1000.0,
            MPNowPlayingInfoPropertyElapsedPlaybackTime: Double(positionMs) / 1000.0,
            MPNowPlayingInfoPropertyDefaultPlaybackRate: Double(timePitch.rate),
            MPNowPlayingInfoPropertyPlaybackRate: state == .playing ? Double(timePitch.rate) : 0.0
        ]
        if let idx = queueIndex, let cnt = queueCount, cnt > 0 {
            info[MPNowPlayingInfoPropertyPlaybackQueueIndex] = idx
            info[MPNowPlayingInfoPropertyPlaybackQueueCount] = cnt
        }
        if let cached = ArtworkCache.shared.cached(for: track.uri) {
            info[MPMediaItemPropertyArtwork] = MPMediaItemArtwork(boundsSize: cached.size) { _ in cached }
        } else if let pid = MediaLibraryUri.parse(track.uri) {
            Task { [weak self] in
                let img = await Task.detached(priority: .utility) {
                    MediaLibrarySync.artwork(forPersistentId: pid)
                }.value
                if let img, self?.currentTrack?.uri == track.uri {
                    ArtworkCache.shared.store(img, for: track.uri)
                    var current = MPNowPlayingInfoCenter.default().nowPlayingInfo ?? info
                    current[MPMediaItemPropertyArtwork] = MPMediaItemArtwork(boundsSize: img.size) { _ in img }
                    MPNowPlayingInfoCenter.default().nowPlayingInfo = current
                }
            }
        } else {
            Task { [weak self] in
                if let img = await ArtworkCache.shared.load(for: track), self?.currentTrack?.uri == track.uri {
                    var current = MPNowPlayingInfoCenter.default().nowPlayingInfo ?? info
                    current[MPMediaItemPropertyArtwork] = MPMediaItemArtwork(boundsSize: img.size) { _ in img }
                    MPNowPlayingInfoCenter.default().nowPlayingInfo = current
                }
            }
        }
        let center = MPNowPlayingInfoCenter.default()
        center.nowPlayingInfo = info
        center.playbackState = state == .playing ? .playing : (state == .paused ? .paused : .stopped)
    }

    private func updateNowPlayingTimeOnly(track: Track) {
        guard var info = MPNowPlayingInfoCenter.default().nowPlayingInfo else {
            updateNowPlaying(track: track)
            return
        }
        info[MPNowPlayingInfoPropertyElapsedPlaybackTime] = Double(positionMs) / 1000.0
        info[MPNowPlayingInfoPropertyDefaultPlaybackRate] = Double(timePitch.rate)
        info[MPNowPlayingInfoPropertyPlaybackRate] = state == .playing ? Double(timePitch.rate) : 0.0
        if let idx = queueIndex, let cnt = queueCount, cnt > 0 {
            info[MPNowPlayingInfoPropertyPlaybackQueueIndex] = idx
            info[MPNowPlayingInfoPropertyPlaybackQueueCount] = cnt
        }
        let center = MPNowPlayingInfoCenter.default()
        center.nowPlayingInfo = info
        center.playbackState = state == .playing ? .playing : (state == .paused ? .paused : .stopped)
    }

    private func configureRemoteCommands() {
        let cc = MPRemoteCommandCenter.shared()
        cc.playCommand.addTarget { [weak self] _ in
            Task { @MainActor in self?.onRemoteCommand?(.play) }
            return .success
        }
        cc.pauseCommand.addTarget { [weak self] _ in
            Task { @MainActor in self?.onRemoteCommand?(.pause) }
            return .success
        }
        cc.togglePlayPauseCommand.addTarget { [weak self] _ in
            Task { @MainActor in self?.onRemoteCommand?(.toggle) }
            return .success
        }
        cc.nextTrackCommand.addTarget { [weak self] _ in
            Task { @MainActor in self?.onRemoteCommand?(.next) }
            return .success
        }
        cc.previousTrackCommand.addTarget { [weak self] _ in
            Task { @MainActor in self?.onRemoteCommand?(.previous) }
            return .success
        }
        cc.changePlaybackPositionCommand.addTarget { [weak self] event in
            guard let e = event as? MPChangePlaybackPositionCommandEvent else { return .commandFailed }
            let ms = Int64(e.positionTime * 1000.0)
            Task { @MainActor in self?.onRemoteCommand?(.seek(ms)) }
            return .success
        }
        cc.changeShuffleModeCommand.isEnabled = true
        cc.changeShuffleModeCommand.addTarget { [weak self] _ in
            Task { @MainActor in self?.onRemoteCommand?(.toggleShuffle) }
            return .success
        }
        cc.changeRepeatModeCommand.isEnabled = true
        cc.changeRepeatModeCommand.addTarget { [weak self] _ in
            Task { @MainActor in self?.onRemoteCommand?(.cycleRepeat) }
            return .success
        }
    }

    private func observeNotifications() {
        // Another output with another rate stops the engine.
        NotificationCenter.default.addObserver(forName: .AVAudioEngineConfigurationChange, object: engine, queue: .main) { [weak self] _ in
            Task { @MainActor in
                guard let self, self.state == .playing, !self.isUsingSystemMusicPlayer else { return }
                self.ensureEngineRunning()
            }
        }
        NotificationCenter.default.addObserver(forName: AVAudioSession.routeChangeNotification, object: nil, queue: .main) { [weak self] note in
            let raw = note.userInfo?[AVAudioSessionRouteChangeReasonKey] as? UInt
            let reason = raw.flatMap(AVAudioSession.RouteChangeReason.init(rawValue:))
            Task { @MainActor in
                guard let self else { return }
                self.onCarAudioRouteChange?(self.isCarAudioRouteActive)
                if reason == .oldDeviceUnavailable {
                    self.pause()
                }
            }
        }
        NotificationCenter.default.addObserver(forName: AVAudioSession.interruptionNotification, object: nil, queue: .main) { [weak self] note in
            guard let raw = note.userInfo?[AVAudioSessionInterruptionTypeKey] as? UInt,
                  let type = AVAudioSession.InterruptionType(rawValue: raw) else { return }
            Task { @MainActor in
                if type == .began {
                    self?.pause()
                }
            }
        }
    }

    private func releaseScope() {
        if let url = activeScopedUrl {
            url.stopAccessingSecurityScopedResource()
            activeScopedUrl = nil
        }
    }
}
