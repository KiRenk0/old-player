import AVFoundation
import Foundation
import MediaPlayer
import OldPlayerCore
import UIKit

/// Native AVAudioEngine playback controller:
/// PlayerNode -> TimePitch (0.5x..2.0x) -> 10-band EQ -> mainMixer (with AudioTap) -> Output.
/// Supports CUE ranges, gapless pre-scheduling, background audio, lock-screen controls, and scrobble threshold.
@MainActor
final class AudioEngineController {
    let audioTap = AudioTap(capacity: AudioAnalyzer.snapshotSize)

    private let engine = AVAudioEngine()
    private let playerNode = AVAudioPlayerNode()
    private let timePitch = AVAudioUnitTimePitch()
    private let eqNode = AVAudioUnitEQ(numberOfBands: Equalizer.bands)

    private var currentFile: AVAudioFile?
    private var currentTrack: Track?
    private var nextTrackProvider: (() -> Track?)?
    private var activeSegmentStartFrame: AVAudioFramePosition = 0
    private var activeSegmentFrameCount: AVAudioFrameCount = 0
    private var baseFrameOffset: AVAudioFramePosition = 0
    private var sampleRate: Double = 44100.0
    private var scheduledNextTrack: Track?
    private var scheduledNextFile: AVAudioFile?
    private var isGaplessQueued = false
    private var isEngineConfigured = false
    private var activeScopedUrl: URL?

    private var progressTimer: Timer?
    private var scrobbleAccumulatedMs: Double = 0
    private var scrobbleFiredForCurrent = false
    private var lastTickDate = Date()

    private(set) var state: PlaybackState = .stopped
    private(set) var positionMs: Int64 = 0
    private(set) var durationMs: Int64 = 0

    var onStateChange: ((PlaybackState) -> Void)?
    var onProgress: ((Int64, Int64) -> Void)?
    var onTrackFinished: (() -> Void)?
    var onGaplessTransition: ((Track) -> Void)?
    var onScrobble: ((Track, Int64) -> Void)?
    var onRemoteCommand: ((RemoteAction) -> Void)?
    var onNextTrackQuery: (() -> Track?)?

    enum RemoteAction {
        case play, pause, toggle, next, previous, seek(Int64)
    }

    init() {
        configureAudioSession()
        configureEngine()
        configureRemoteCommands()
        observeNotifications()
    }

    private func configureAudioSession() {
        let session = AVAudioSession.sharedInstance()
        do {
            try session.setCategory(.playback, mode: .default, options: [])
            try session.setActive(true)
        } catch {
            // Non-fatal in simulator/headless checks.
        }
    }

    private func configureEngine() {
        guard !isEngineConfigured else { return }
        isEngineConfigured = true

        engine.attach(playerNode)
        engine.attach(timePitch)
        engine.attach(eqNode)

        for i in 0..<Equalizer.bands {
            let band = eqNode.bands[i]
            band.filterType = .parametric
            band.frequency = Float(Equalizer.frequencies[i])
            band.bandwidth = 1.0
            band.gain = 0.0
            band.bypass = true
        }

        engine.connect(playerNode, to: timePitch, format: nil)
        engine.connect(timePitch, to: eqNode, format: nil)
        engine.connect(eqNode, to: engine.mainMixerNode, format: nil)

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

    func applySpeed(_ speed: Double) {
        let clamped = Float(min(2.0, max(0.5, speed)))
        timePitch.rate = clamped
        timePitch.pitch = 0.0
        timePitch.bypass = abs(clamped - 1.0) < 0.001
    }

    func applyVolume(_ volume: Float) {
        engine.mainMixerNode.outputVolume = min(1.0, max(0.0, volume))
    }

    func play(track: Track, startMs: Int64 = 0, replayGainMode: ReplayGainMode = .off) -> Bool {
        releaseScope()
        guard let url = URL(string: track.uri), url.isFileURL else { return false }
        if url.startAccessingSecurityScopedResource() {
            activeScopedUrl = url
        }

        guard let file = try? AVAudioFile(forReading: url) else {
            return false
        }

        configureAudioSession()
        ensureEngineRunning()

        playerNode.stop()
        scheduledNextTrack = nil
        scheduledNextFile = nil
        isGaplessQueued = false
        currentFile = file
        currentTrack = track
        sampleRate = file.processingFormat.sampleRate > 0 ? file.processingFormat.sampleRate : 44100.0

        let totalFileFrames = file.length
        let cueStartFrames = AVAudioFramePosition(Double(track.cueStartMs) / 1000.0 * sampleRate)
        let cueEndFrames: AVAudioFramePosition
        if let endMs = track.cueEndMs {
            cueEndFrames = min(totalFileFrames, AVAudioFramePosition(Double(endMs) / 1000.0 * sampleRate))
        } else {
            cueEndFrames = totalFileFrames
        }

        let trackFrameLen = max(0, cueEndFrames - cueStartFrames)
        let computedDurMs = track.durationMs > 0 ? track.durationMs : Int64(Double(trackFrameLen) / sampleRate * 1000.0)
        durationMs = max(1, computedDurMs)

        let clampedStartMs = min(max(0, startMs), max(0, durationMs - 200))
        let offsetFrames = AVAudioFramePosition(Double(clampedStartMs) / 1000.0 * sampleRate)
        let startFrame = min(cueEndFrames, cueStartFrames + offsetFrames)
        let frameCount = AVAudioFrameCount(max(0, cueEndFrames - startFrame))

        activeSegmentStartFrame = startFrame
        activeSegmentFrameCount = frameCount
        baseFrameOffset = offsetFrames
        positionMs = clampedStartMs
        scrobbleAccumulatedMs = 0
        scrobbleFiredForCurrent = false
        lastTickDate = Date()

        // Apply ReplayGain directly to playerNode volume (clamped gently to avoid clipping).
        let rg = ReplayGain(trackDb: track.trackGain, trackPeak: track.trackPeak, albumDb: track.albumGain, albumPeak: track.albumPeak)
        playerNode.volume = min(1.5, rg.linear(mode: replayGainMode))

        guard frameCount > 0 else { return false }
        let token = track.uri + "#\(track.cueStartMs)"
        playerNode.scheduleSegment(
            file,
            startingFrame: startFrame,
            frameCount: frameCount,
            at: nil,
            completionCallbackType: .dataPlayedBack
        ) { [weak self] _ in
            Task { @MainActor [weak self] in
                guard let self, self.state == .playing else { return }
                let currentKey = self.currentTrack.map { $0.uri + "#\($0.cueStartMs)" }
                guard currentKey == token else { return }
                if self.isGaplessQueued, let next = self.scheduledNextTrack {
                    self.currentTrack = next
                    self.currentFile = self.scheduledNextFile
                    self.scheduledNextTrack = nil
                    self.scheduledNextFile = nil
                    self.isGaplessQueued = false
                    self.baseFrameOffset = 0
                    self.positionMs = 0
                    self.durationMs = max(1, next.durationMs)
                    self.scrobbleAccumulatedMs = 0
                    self.scrobbleFiredForCurrent = false
                    self.lastTickDate = Date()
                    self.onGaplessTransition?(next)
                    self.updateNowPlaying(track: next)
                } else {
                    self.onTrackFinished?()
                }
            }
        }

        playerNode.play()
        state = .playing
        onStateChange?(.playing)
        startTimer()
        updateNowPlaying(track: track)
        return true
    }

    func pause() {
        guard state == .playing else { return }
        updatePositionFromNode()
        playerNode.pause()
        state = .paused
        stopTimer()
        onStateChange?(.paused)
        if let t = currentTrack { updateNowPlaying(track: t) }
    }

    func resume() {
        guard state == .paused else { return }
        configureAudioSession()
        ensureEngineRunning()
        playerNode.play()
        lastTickDate = Date()
        state = .playing
        startTimer()
        onStateChange?(.playing)
        if let t = currentTrack { updateNowPlaying(track: t) }
    }

    func stop() {
        playerNode.stop()
        stopTimer()
        audioTap.reset()
        scheduledNextTrack = nil
        scheduledNextFile = nil
        isGaplessQueued = false
        state = .stopped
        positionMs = 0
        onStateChange?(.stopped)
        MPNowPlayingInfoCenter.default().nowPlayingInfo = nil
    }

    func seek(toMs: Int64, replayGainMode: ReplayGainMode) {
        guard let track = currentTrack else { return }
        let wasPlaying = (state == .playing)
        _ = play(track: track, startMs: toMs, replayGainMode: replayGainMode)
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

        // Pre-schedule next track within 5s of track end for gapless playback.
        if !isGaplessQueued, durationMs - positionMs < 5000, durationMs > 5000 {
            tryScheduleGaplessNext()
        }

        if let t = currentTrack {
            updateNowPlayingTimeOnly(track: t)
        }
    }

    private func tryScheduleGaplessNext() {
        guard let next = onNextTrackQuery?(),
              let url = URL(string: next.uri), url.isFileURL,
              let curFmt = currentFile?.processingFormat,
              let nextFile = try? AVAudioFile(forReading: url),
              nextFile.processingFormat.sampleRate == curFmt.sampleRate,
              nextFile.processingFormat.channelCount == curFmt.channelCount else {
            return
        }
        let sr = nextFile.processingFormat.sampleRate
        let startFrame = AVAudioFramePosition(Double(next.cueStartMs) / 1000.0 * sr)
        let endFrame = next.cueEndMs.map { min(nextFile.length, AVAudioFramePosition(Double($0) / 1000.0 * sr)) } ?? nextFile.length
        let count = AVAudioFrameCount(max(0, endFrame - startFrame))
        guard count > 0 else { return }

        scheduledNextTrack = next
        scheduledNextFile = nextFile
        isGaplessQueued = true
        playerNode.scheduleSegment(nextFile, startingFrame: startFrame, frameCount: count, at: nil, completionHandler: nil)
    }

    private func updatePositionFromNode() {
        guard let nodeTime = playerNode.lastRenderTime,
              let playerTime = playerNode.playerTime(forNodeTime: nodeTime),
              sampleRate > 0 else { return }
        let framesPlayed = baseFrameOffset + max(0, playerTime.sampleTime)
        let ms = Int64(Double(framesPlayed) / sampleRate * 1000.0)
        positionMs = min(durationMs, max(0, ms))
    }

    func updateNowPlaying(track: Track) {
        var info: [String: Any] = [
            MPMediaItemPropertyTitle: track.displayTitle,
            MPMediaItemPropertyArtist: track.displayArtist,
            MPMediaItemPropertyAlbumTitle: track.displayAlbum,
            MPMediaItemPropertyPlaybackDuration: Double(durationMs) / 1000.0,
            MPNowPlayingInfoPropertyElapsedPlaybackTime: Double(positionMs) / 1000.0,
            MPNowPlayingInfoPropertyPlaybackRate: state == .playing ? Double(timePitch.rate) : 0.0
        ]
        if let cached = ArtworkCache.shared.cached(for: track.uri) {
            info[MPMediaItemPropertyArtwork] = MPMediaItemArtwork(boundsSize: cached.size) { _ in cached }
        } else {
            Task { [weak self] in
                if let img = await ArtworkCache.shared.load(for: track), self?.currentTrack?.uri == track.uri {
                    var current = MPNowPlayingInfoCenter.default().nowPlayingInfo ?? info
                    current[MPMediaItemPropertyArtwork] = MPMediaItemArtwork(boundsSize: img.size) { _ in img }
                    MPNowPlayingInfoCenter.default().nowPlayingInfo = current
                }
            }
        }
        MPNowPlayingInfoCenter.default().nowPlayingInfo = info
    }

    private func updateNowPlayingTimeOnly(track: Track) {
        guard var info = MPNowPlayingInfoCenter.default().nowPlayingInfo else {
            updateNowPlaying(track: track)
            return
        }
        info[MPNowPlayingInfoPropertyElapsedPlaybackTime] = Double(positionMs) / 1000.0
        info[MPNowPlayingInfoPropertyPlaybackRate] = state == .playing ? Double(timePitch.rate) : 0.0
        MPNowPlayingInfoCenter.default().nowPlayingInfo = info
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
    }

    private func observeNotifications() {
        NotificationCenter.default.addObserver(forName: AVAudioSession.routeChangeNotification, object: nil, queue: .main) { [weak self] note in
            guard let raw = note.userInfo?[AVAudioSessionRouteChangeReasonKey] as? UInt,
                  let reason = AVAudioSession.RouteChangeReason(rawValue: raw),
                  reason == .oldDeviceUnavailable else { return }
            Task { @MainActor in
                self?.pause()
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
