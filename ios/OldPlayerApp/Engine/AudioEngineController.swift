import AudioToolbox
import AVFoundation
import Foundation
import MediaPlayer
import OldPlayerCore
import os
import UIKit

/// Zero-allocation, zero-latency AUAudioUnit wrapping `OldPlayerCore.VocalRemover`.
/// Only reads parameters via `OSAllocatedUnfairLock.withLockIfAvailable` on the render thread.
final class VocalRemoverAudioUnit: AUAudioUnit {
    struct Params: Sendable {
        var enabled: Bool = false
        var vocalLevel: Float = 1.0
    }

    static let componentDesc = AudioComponentDescription(
        componentType: kAudioUnitType_Effect,
        componentSubType: 0x7663726D,       // 'vcrm'
        componentManufacturer: 0x4F4C4450,  // 'OLDP'
        componentFlags: 0,
        componentFlagsMask: 0
    )

    static let isRegistered: Bool = {
        AUAudioUnit.registerSubclass(
            VocalRemoverAudioUnit.self,
            as: componentDesc,
            name: "OldPlayerVocalRemover",
            version: 1
        )
        return true
    }()

    private let paramLock = OSAllocatedUnfairLock(initialState: Params())
    private var inputBus: AUAudioUnitBus!
    private var outputBus: AUAudioUnitBus!
    private var _inputBusses: AUAudioUnitBusArray!
    private var _outputBusses: AUAudioUnitBusArray!
    private var dsp: VocalRemover?
    private var pullBuffer: AVAudioPCMBuffer?

    override init(componentDescription: AudioComponentDescription, options: AudioComponentInstantiationOptions = []) throws {
        try super.init(componentDescription: componentDescription, options: options)
        let defaultFormat = AVAudioFormat(standardFormatWithSampleRate: 44100, channels: 2)!
        inputBus = try AUAudioUnitBus(format: defaultFormat)
        outputBus = try AUAudioUnitBus(format: defaultFormat)
        _inputBusses = AUAudioUnitBusArray(audioUnit: self, busType: .input, busses: [inputBus])
        _outputBusses = AUAudioUnitBusArray(audioUnit: self, busType: .output, busses: [outputBus])
        maximumFramesToRender = 4096
    }

    override var inputBusses: AUAudioUnitBusArray { _inputBusses }
    override var outputBusses: AUAudioUnitBusArray { _outputBusses }

    func setSing(enabled: Bool, vocalLevel: Float) {
        let clamped = min(1.0, max(0.0, vocalLevel))
        paramLock.withLock { state in
            state.enabled = enabled
            state.vocalLevel = clamped
        }
    }

    override func allocateRenderResources() throws {
        try super.allocateRenderResources()
        let fmt = outputBus.format
        dsp = VocalRemover(rate: Int(fmt.sampleRate.rounded()), channels: Int(fmt.channelCount))
        pullBuffer = AVAudioPCMBuffer(pcmFormat: fmt, frameCapacity: maximumFramesToRender)
    }

    override func deallocateRenderResources() {
        dsp = nil
        pullBuffer = nil
        super.deallocateRenderResources()
    }

    override var internalRenderBlock: AUInternalRenderBlock {
        let localLock = paramLock
        let localDsp = dsp
        let localPull = pullBuffer
        return { actionFlags, timestamp, frameCount, _, outputData, _, pullInputBlock in
            guard let pullInputBlock else { return kAudioUnitErr_NoConnection }

            var abl = UnsafeMutableAudioBufferListPointer(outputData)
            if abl.count > 0 && abl[0].mData == nil, let buf = localPull, frameCount <= buf.frameCapacity {
                let srcList = UnsafeMutableAudioBufferListPointer(buf.mutableAudioBufferList)
                for i in 0..<min(abl.count, srcList.count) {
                    abl[i].mData = srcList[i].mData
                    abl[i].mDataByteSize = frameCount * UInt32(MemoryLayout<Float>.size)
                }
            }

            let status = pullInputBlock(actionFlags, timestamp, frameCount, 0, outputData)
            if status != noErr { return status }

            guard let remover = localDsp else { return noErr }
            if let p = localLock.withLockIfAvailable({ $0 }) {
                remover.set(enabled: p.enabled, vocalLevel: p.vocalLevel)
            }
            if !remover.enabled || remover.vocalLevel >= 0.999 { return noErr }

            if abl.count >= 2,
               let lPtr = abl[0].mData?.assumingMemoryBound(to: Float.self),
               let rPtr = abl[1].mData?.assumingMemoryBound(to: Float.self) {
                remover.processNonInterleaved(left: lPtr, right: rPtr, frameCount: Int(frameCount))
            } else if abl.count >= 1,
                      let lPtr = abl[0].mData?.assumingMemoryBound(to: Float.self) {
                remover.processNonInterleaved(left: lPtr, right: nil, frameCount: Int(frameCount))
            }
            return noErr
        }
    }
}

/// Native AVAudioEngine playback controller:
/// PlayerNode -> TimePitch (0.5x..2.0x) -> 10-band EQ -> mainMixer (with AudioTap) -> Output.
/// Supports CUE ranges, gapless pre-scheduling, background audio, lock-screen controls, and scrobble threshold.
@MainActor
final class AudioEngineController {
    let audioTap = AudioTap(capacity: AudioAnalyzer.snapshotSize)

    private let engine = AVAudioEngine()
    private let playerA = AVAudioPlayerNode()
    private let playerB = AVAudioPlayerNode()
    private let deckMixer = AVAudioMixerNode()
    private let timePitch = AVAudioUnitTimePitch()
    private let eqNode = AVAudioUnitEQ(numberOfBands: Equalizer.bands)
    private let parametricEqNode = AVAudioUnitEQ(numberOfBands: 16)
    private var vocalRemoverAVUnit: AVAudioUnit?
    private var vocalRemoverUnit: VocalRemoverAudioUnit?
    private var pendingSingState: (enabled: Bool, vocalLevel: Float) = (false, 0.15)
    private var activeDeckIsA = true
    private var playerNode: AVAudioPlayerNode { activeDeckIsA ? playerA : playerB }
    private var standbyNode: AVAudioPlayerNode { activeDeckIsA ? playerB : playerA }
    private var crossfadeTimer: Timer?
    private var isCrossfading = false
    private var crossfadeSeconds: Double = 0.0
    private var replayGainPreampDb: Double = 0.0
    private var currentReplayGainMode: ReplayGainMode = .off
    private var isUsingSystemMusicPlayer = false
    private var systemPlayerSawPlaying = false
    private var systemMusicPlayer: MPMusicPlayerController { MPMusicPlayerController.applicationMusicPlayer }

    private var currentFile: AVAudioFile?
    private var currentResolvedUrl: URL?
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
    private var queueIndex: Int?
    private var queueCount: Int?

    var onStateChange: ((PlaybackState) -> Void)?
    var onProgress: ((Int64, Int64) -> Void)?
    var onTrackFinished: (() -> Void)?
    var onGaplessTransition: ((Track) -> Void)?
    var onScrobble: ((Track, Int64) -> Void)?
    var onRemoteCommand: ((RemoteAction) -> Void)?
    var onNextTrackQuery: (() -> Track?)?

    enum RemoteAction {
        case play, pause, toggle, next, previous, seek(Int64), toggleShuffle, cycleRepeat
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

        engine.attach(playerA)
        engine.attach(playerB)
        engine.attach(deckMixer)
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

        engine.connect(playerA, to: deckMixer, format: nil)
        engine.connect(playerB, to: deckMixer, format: nil)
        engine.connect(deckMixer, to: timePitch, format: nil)
        engine.connect(timePitch, to: eqNode, format: nil)
        engine.connect(eqNode, to: parametricEqNode, format: nil)
        engine.connect(parametricEqNode, to: engine.mainMixerNode, format: nil)

        _ = VocalRemoverAudioUnit.isRegistered
        AVAudioUnit.instantiate(with: VocalRemoverAudioUnit.componentDesc, options: []) { [weak self] avUnit, _ in
            guard let avUnit else { return }
            Task { @MainActor [weak self] in
                guard let self else { return }
                let wasRunning = self.engine.isRunning
                if wasRunning { self.engine.pause() }
                self.engine.disconnectNodeOutput(self.parametricEqNode)
                self.engine.attach(avUnit)
                self.engine.connect(self.parametricEqNode, to: avUnit, format: nil)
                self.engine.connect(avUnit, to: self.engine.mainMixerNode, format: nil)
                self.vocalRemoverAVUnit = avUnit
                self.vocalRemoverUnit = avUnit.auAudioUnit as? VocalRemoverAudioUnit
                self.vocalRemoverUnit?.setSing(enabled: self.pendingSingState.enabled, vocalLevel: self.pendingSingState.vocalLevel)
                if wasRunning { try? self.engine.start() }
            }
        }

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
        crossfadeSeconds = min(8.0, max(0.0, seconds))
    }

    func applyReplayGainPreamp(db: Double) {
        replayGainPreampDb = min(6.0, max(-6.0, db))
    }

    func applySing(enabled: Bool, vocalLevel: Float) {
        let clamped = min(1.0, max(0.0, vocalLevel))
        pendingSingState = (enabled, clamped)
        vocalRemoverUnit?.setSing(enabled: enabled, vocalLevel: clamped)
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
        if let nodeTime = playerNode.lastRenderTime,
           let playerTime = playerNode.playerTime(forNodeTime: nodeTime),
           sampleRate > 0 {
            let framesPlayed = baseFrameOffset + max(0, playerTime.sampleTime)
            let ms = Int64(Double(framesPlayed) / sampleRate * 1000.0)
            return min(durationMs, max(0, ms))
        }
        return positionMs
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

        guard let file = try? AVAudioFile(forReading: fileUrl) else {
            ErrorLog.shared.record("Audio", "Failed to open \(fileUrl.lastPathComponent)")
            return false
        }

        configureAudioSession()
        ensureEngineRunning()

        cancelCrossfade()
        playerA.stop()
        playerB.stop()
        activeDeckIsA = true
        currentReplayGainMode = replayGainMode
        scheduledNextTrack = nil
        scheduledNextFile = nil
        isGaplessQueued = false
        currentFile = file
        currentResolvedUrl = resolvedFileUrl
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
        playerNode.volume = min(1.5, rg.linear(mode: replayGainMode, preampDb: replayGainPreampDb))
        standbyNode.volume = 0.0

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

    func playMediaLibraryItem(_ item: MPMediaItem, track: Track, startMs: Int64 = 0) -> Bool {
        releaseScope()
        cancelCrossfade()
        playerA.stop()
        playerB.stop()
        audioTap.reset()
        scheduledNextTrack = nil
        scheduledNextFile = nil
        isGaplessQueued = false
        currentFile = nil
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
        playerA.pause()
        playerB.pause()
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
        playerNode.play()
        if isCrossfading { standbyNode.play() }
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
        cancelCrossfade()
        playerA.stop()
        playerB.stop()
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
        if isUsingSystemMusicPlayer {
            let clamped = max(0, min(durationMs, toMs))
            systemMusicPlayer.currentPlaybackTime = Double(clamped) / 1000.0
            positionMs = clamped
            onProgress?(positionMs, durationMs)
            updateNowPlayingTimeOnly(track: track)
            return
        }
        let wasPlaying = (state == .playing)
        // Another place in the same song: what was heard of it still counts.
        let heard = scrobbleAccumulatedMs
        let counted = scrobbleFiredForCurrent
        _ = play(track: track, resolvedFileUrl: currentResolvedUrl, startMs: toMs, replayGainMode: replayGainMode)
        scrobbleAccumulatedMs = heard
        scrobbleFiredForCurrent = counted
        if !wasPlaying {
            pause()
        }
    }

    /// How long the song was heard without counting as played. Asked for once, when it is left.
    func takeUncountedMs() -> Int64 {
        defer { scrobbleAccumulatedMs = 0 }
        return scrobbleFiredForCurrent ? 0 : Int64(scrobbleAccumulatedMs)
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

        // Crossfade or gapless pre-scheduling near track end.
        let triggerWindowMs = crossfadeSeconds > 0.1 ? Int64(crossfadeSeconds * 1000.0) : 5000
        if !isGaplessQueued && !isCrossfading, durationMs - positionMs <= triggerWindowMs, durationMs > triggerWindowMs + 1000 {
            if crossfadeSeconds > 0.1 {
                tryStartCrossfadeNext()
            } else {
                tryScheduleGaplessNext()
            }
        }

        if let t = currentTrack {
            updateNowPlayingTimeOnly(track: t)
        }
    }

    private func cancelCrossfade() {
        crossfadeTimer?.invalidate()
        crossfadeTimer = nil
        isCrossfading = false
    }

    private func tryStartCrossfadeNext() {
        guard let next = onNextTrackQuery?(),
              let url = URL(string: next.uri), url.isFileURL,
              let nextFile = try? AVAudioFile(forReading: url) else {
            return
        }
        let nextSr = nextFile.processingFormat.sampleRate > 0 ? nextFile.processingFormat.sampleRate : 44100.0
        let startFrame = AVAudioFramePosition(Double(next.cueStartMs) / 1000.0 * nextSr)
        let endFrame = next.cueEndMs.map { min(nextFile.length, AVAudioFramePosition(Double($0) / 1000.0 * nextSr)) } ?? nextFile.length
        let count = AVAudioFrameCount(max(0, endFrame - startFrame))
        guard count > 0 else { return }

        let fadingOut = playerNode
        let fadingIn = standbyNode
        let outStartVol = fadingOut.volume
        let rgIn = ReplayGain(trackDb: next.trackGain, trackPeak: next.trackPeak, albumDb: next.albumGain, albumPeak: next.albumPeak)
        let inTargetVol = min(1.5, rgIn.linear(mode: currentReplayGainMode, preampDb: replayGainPreampDb))

        fadingIn.stop()
        fadingIn.volume = 0.0
        fadingIn.scheduleSegment(nextFile, startingFrame: startFrame, frameCount: count, at: nil, completionHandler: nil)
        fadingIn.play()

        isCrossfading = true
        let totalDur = max(0.25, crossfadeSeconds)
        let startTime = Date()
        crossfadeTimer?.invalidate()
        crossfadeTimer = Timer.scheduledTimer(withTimeInterval: 0.05, repeats: true) { [weak self] _ in
            Task { @MainActor [weak self] in
                guard let self else { return }
                let k = Float(min(1.0, max(0.0, Date().timeIntervalSince(startTime) / totalDur)))
                fadingOut.volume = outStartVol * (1.0 - k)
                fadingIn.volume = inTargetVol * k
                if k >= 1.0 {
                    self.cancelCrossfade()
                    fadingOut.stop()
                    self.activeDeckIsA.toggle()
                    self.currentTrack = next
                    self.currentFile = nextFile
                    self.currentResolvedUrl = url
                    self.sampleRate = nextSr
                    self.baseFrameOffset = 0
                    self.positionMs = 0
                    self.durationMs = max(1, next.durationMs > 0 ? next.durationMs : Int64(Double(count) / nextSr * 1000.0))
                    self.scrobbleAccumulatedMs = 0
                    self.scrobbleFiredForCurrent = false
                    self.lastTickDate = Date()
                    self.onGaplessTransition?(next)
                    self.updateNowPlaying(track: next)
                }
            }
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
