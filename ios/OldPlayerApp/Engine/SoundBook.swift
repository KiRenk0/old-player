import AVFoundation
import Foundation
import OldPlayerCore

/// Effects and their presets, the device they belong to, repeated passages, places in songs and bookmarks.
@MainActor
final class SoundBook: ObservableObject {
    struct Device: Equatable {
        let id: String
        let name: String
    }

    private unowned let store: PlayerStore
    private var settings: AppSettings { store.settings }
    private var audio: AudioEngineController { store.audio }

    @Published private(set) var effects: [EffectSpec]
    @Published private(set) var presets: [SoundPreset]
    @Published private(set) var device = Device(id: "", name: "")
    @Published private(set) var loop: (from: Double, to: Double?)?
    @Published private(set) var bookmarks: [Bookmark] = []
    /// Where songs were left since the library was read.
    private var places: [Int64: Int64] = [:]
    private var cursor: Track?

    init(store: PlayerStore) {
        self.store = store
        effects = EffectBook.read(store.settings.effects)
        presets = SoundPreset.read(store.settings.soundPresets)
    }

    func start() {
        audio.applyEffects(effects)
        applyTransitions()
        audio.onAlbumQuery = { [weak self] in self?.inAlbum($0) ?? false }
        audio.onPlaceQuery = { [weak self] t in Double(self?.place(of: t) ?? 0) / 1000 }
        NotificationCenter.default.addObserver(forName: AVAudioSession.routeChangeNotification, object: nil, queue: .main) { [weak self] _ in
            Task { @MainActor in self?.look() }
        }
        look()
        reloadBookmarks()
    }

    // MARK: - Effects and presets

    /// Heard at once. `keep` is false while a slider is on the move.
    func setEffects(_ chain: [EffectSpec], keep: Bool = true) {
        effects = chain
        audio.applyEffects(chain)
        if keep { settings.effects = EffectBook.write(chain) }
    }

    func now(_ name: String = "") -> SoundPreset {
        SoundPreset(name: name, effects: effects, eqOn: settings.eqEnabled, eqPreamp: settings.eqPreampDb, eqGains: settings.eqGains,
                    peqOn: settings.parametricEqEnabled, peq: AutoEqParser.parse(settings.parametricEqText))
    }

    var presetInUse: SoundPreset? {
        let sound = now()
        return presets.first { $0.matches(sound) }
    }

    func keep(_ name: String) {
        if let at = presets.firstIndex(where: { $0.name == name }) { presets[at] = now(name) } else { presets.append(now(name)) }
        settings.soundPresets = SoundPreset.write(presets)
    }

    func delete(_ name: String) {
        presets.removeAll { $0.name == name }
        settings.soundPresets = SoundPreset.write(presets)
        settings.deviceSounds = settings.deviceSounds.filter { $0.value != name }
    }

    func use(_ p: SoundPreset) {
        settings.eqEnabled = p.eqOn
        settings.eqPreampDb = p.eqPreamp
        settings.eqGains = p.eqGains
        settings.eqPresetId = "custom"
        store.updateEq()
        store.applyAutoEq(text: AutoEqParser.write(p.peq), enabled: p.peqOn)
        setEffects(p.effects)
    }

    /// What a backup brought.
    func restore(effects chain: String?, presets kept: String?) {
        if let chain { setEffects(EffectBook.read(chain)) }
        guard let kept else { return }
        presets = SoundPreset.read(kept)
        settings.soundPresets = SoundPreset.write(presets)
    }

    // MARK: - Devices

    func usePreset(_ name: String?, for device: Device) {
        guard !device.id.isEmpty else { return }
        settings.deviceSounds[device.id] = name
        if let p = presets.first(where: { $0.name == name }) { use(p) }
    }

    /// Only a change of device brings its preset, so that what is changed by hand afterwards stays.
    func look() {
        guard let out = AVAudioSession.sharedInstance().currentRoute.outputs.first else { return }
        let found: Device
        switch out.portType {
        case .builtInSpeaker, .builtInReceiver: found = Device(id: "speaker", name: Tr("手机扬声器", "Phone speaker"))
        case .headphones, .lineOut: found = Device(id: "wired", name: Tr("有线耳机", "Wired headphones"))
        case .bluetoothA2DP, .bluetoothLE, .bluetoothHFP: found = Device(id: "bluetooth:\(out.portName)", name: out.portName)
        case .usbAudio: found = Device(id: "usb:\(out.portName)", name: out.portName)
        default: found = Device(id: "\(out.portType.rawValue):\(out.portName)", name: out.portName)
        }
        if found != device { device = found }
        guard found.id != settings.soundDevice else { return }
        settings.soundDevice = found.id
        guard let name = settings.deviceSounds[found.id], let p = presets.first(where: { $0.name == name }), !p.matches(now()) else { return }
        use(p)
        store.toast(Tr("已换用“\(found.name)”的音效预设“\(name)”", "Using “\(name)”, the sound preset for \(found.name)"))
    }

    // MARK: - Impulse responses

    /// Only the name counts: a backup of another machine may bring a whole path.
    nonisolated static func impulseUrl(_ file: String) -> URL {
        let folder = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("impulses", isDirectory: true)
        return folder.appendingPathComponent(file.components(separatedBy: CharacterSet(charactersIn: "/\\")).last ?? "")
    }

    static func hasImpulse(_ file: String) -> Bool { !file.isEmpty && FileManager.default.fileExists(atPath: impulseUrl(file).path) }

    /// Copies the file and puts it into the effect at this place of the chain.
    func importImpulse(from url: URL, at index: Int) {
        let scoped = url.startAccessingSecurityScopedResource()
        defer { if scoped { url.stopAccessingSecurityScopedResource() } }
        guard effects.indices.contains(index), effects[index].kind == .convolution else { return }
        do {
            guard try AVAudioFile(forReading: url).length > 0 else { throw CocoaError(.fileReadCorruptFile) }
            let bytes = try Data(contentsOf: url)
            let stem = url.deletingPathExtension().lastPathComponent, end = url.pathExtension
            // Another file under a name in use gets a name of its own, or the chain would go on with the old sound.
            var name = url.lastPathComponent, n = 1
            while let there = try? Data(contentsOf: Self.impulseUrl(name)), there != bytes {
                n += 1
                name = "\(stem) \(n).\(end)"
            }
            let target = Self.impulseUrl(name)
            try FileManager.default.createDirectory(at: target.deletingLastPathComponent(), withIntermediateDirectories: true)
            try bytes.write(to: target, options: .atomic)
            var chain = effects
            chain[index].file = name
            setEffects(chain)
        } catch {
            ErrorLog.shared.record("Impulse", error.localizedDescription)
            store.toast(Tr("无法读取这个文件", "This file cannot be read"))
        }
    }

    // MARK: - How it plays

    func applyTransitions() {
        audio.applyTransitions(fadeMs: settings.fadeMs, smartCrossfade: settings.smartCrossfade, skipSilence: settings.skipSilence)
    }

    var path: [String] {
        guard let t = store.currentTrack, store.playbackState != .stopped else { return [Tr("现在没有播放", "Nothing is playing")] }
        let file = [t.codec, t.sampleRate > 0 ? String(format: "%g kHz", Double(t.sampleRate) / 1000) : "", t.bitDepth > 0 ? "\(t.bitDepth) bit" : ""].filter { !$0.isEmpty }.joined(separator: " · ")
        let steps = audio.path(volume: Double(store.loudness))
        return [Tr("文件：", "File: ") + (file.isEmpty ? t.fileName : file)] + (steps.isEmpty ? [Tr("播放器未做任何处理", "Not changed by the player")] : steps)
            + [Tr("输出：", "Output: ") + device.name]
    }

    private func inAlbum(_ t: Track) -> Bool {
        let items = store.queue.items
        guard !t.album.isEmpty, let at = items.firstIndex(where: { $0.track.id == t.id && $0.track.uri == t.uri }) else { return false }
        return (at > 0 && t.continues(items[at - 1].track)) || (at + 1 < items.count && items[at + 1].track.continues(t))
    }

    // MARK: - Places in songs

    func place(of t: Track) -> Int64 { settings.rememberPlaces.remembers(t) ? places[t.id] ?? t.resumeMs : 0 }

    /// Called when a song is left. `ms` is nil when it was heard to its end.
    func leave(_ t: Track, at ms: Int64?) {
        guard settings.rememberPlaces.remembers(t) else { return }
        let kept = ms.map { PlaceMemory.place($0, of: t) } ?? 0
        places[t.id] = kept
        try? store.db?.setResume(id: t.id, positionMs: kept)
    }

    // MARK: - Playback that follows the cursor

    /// Tells which song is marked. Only once it has been played does the queue go on from there.
    func setCursor(_ t: Track?) { if settings.followCursor { cursor = t } }

    /// Puts the marked song next in the queue, once.
    func claimCursor() {
        guard settings.followCursor, let t = cursor else { return }
        cursor = nil
        if t.id != store.queue.current?.track.id { store.queue.mark(t) }
    }

    // MARK: - A passage again and again

    var loopText: String {
        guard let l = loop else { return "" }
        return Self.time(l.from) + " – " + (l.to.map(Self.time) ?? "…")
    }
    static func time(_ seconds: Double) -> String { Track.formatTime(ms: Int64(seconds * 1000)) }

    func markLoopStart() {
        guard store.playbackState != .stopped else { return }
        audio.clearLoop()
        let at = Double(audio.currentPrecisePositionMs()) / 1000
        loop = (at, nil)
        store.toast(Tr("循环从 \(Self.time(at)) 开始，到结尾处再设终点", "Repeats from \(Self.time(at)); now set the end"))
    }

    func markLoopEnd() {
        guard store.playbackState != .stopped else { return }
        let from = loop?.from ?? 0, to = Double(audio.currentPrecisePositionMs()) / 1000
        guard to - from >= 0.5 else {
            store.toast(Tr("终点要在起点之后至少半秒", "The end must be at least half a second after the start"))
            return
        }
        guard audio.setLoop(from: from, to: to, replayGainMode: settings.replayGainMode) else {
            store.toast(Tr("由系统播放的歌曲不能循环片段", "Songs the system plays cannot repeat a passage"))
            return
        }
        loop = (from, to)
        store.toast(Tr("循环播放 \(loopText)", "Repeating \(loopText)"))
    }

    func clearLoop() {
        audio.clearLoop()
        loop = nil
    }

    /// Another song has begun.
    func songChanged() { if loop != nil { clearLoop() } }

    // MARK: - Bookmarks

    func reloadBookmarks() { bookmarks = (try? store.db?.bookmarks()) ?? [] }

    func addBookmark() {
        guard let t = store.currentTrack, t.id > 0 else { return }
        let at = store.playbackState == .playing ? audio.currentPrecisePositionMs() : store.positionMs
        try? store.db?.addBookmark(trackId: t.id, positionMs: at, name: "")
        reloadBookmarks()
        store.toast(Tr("已在 \(Track.formatTime(ms: at)) 加书签", "Bookmark at \(Track.formatTime(ms: at))"))
    }

    func rename(_ b: Bookmark, to name: String) {
        try? store.db?.addBookmark(trackId: b.trackId, positionMs: b.positionMs, name: name, createdAt: b.createdAt) // takes the place of the old one
        reloadBookmarks()
    }

    func delete(_ b: Bookmark) {
        try? store.db?.deleteBookmark(id: b.id)
        reloadBookmarks()
    }

    func open(_ b: Bookmark) {
        if store.currentTrack?.id == b.trackId, store.playbackState != .stopped { store.seek(toMs: b.positionMs) }
        else if let t = store.everyTrack.first(where: { $0.id == b.trackId }) { store.play(tracks: [t], startMs: b.positionMs) }
    }
}
