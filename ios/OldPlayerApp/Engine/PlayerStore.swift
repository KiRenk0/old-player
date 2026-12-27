import AVFoundation
import Combine
import Foundation
import MediaPlayer
import OldPlayerCore
import SwiftUI
import UIKit

struct AlbumGroup: Identifiable, Hashable {
    let id: String
    let title: String
    let subtitle: String
    let coverTrack: Track
    let tracks: [Track]
}

enum LibrarySection: String, CaseIterable, Identifiable {
    case playlists, artists, songs, albums, genres, recentAdded, recentPlayed, favorites
    case folders, albumArtists, composers, years, decades

    var id: String { rawValue }

    var title: String {
        switch self {
        case .playlists: return Tr("播放列表", "Playlists")
        case .artists: return Tr("艺术家", "Artists")
        case .songs: return Tr("歌曲", "Songs")
        case .albums: return Tr("专辑", "Albums")
        case .genres: return Tr("流派", "Genres")
        case .recentAdded: return Tr("最近添加", "Recently Added")
        case .recentPlayed: return Tr("最近播放", "Recently Played")
        case .favorites: return Tr("我喜欢的", "Favorites")
        case .folders: return Tr("文件夹", "Folders")
        case .albumArtists: return Tr("专辑艺术家", "Album Artists")
        case .composers: return Tr("作曲", "Composers")
        case .years: return Tr("年份", "Years")
        case .decades: return Tr("年代", "Decades")
        }
    }
}

enum StatsRange: String, CaseIterable, Identifiable {
    case week, month, quarter, year, all

    var id: String { rawValue }

    var title: String {
        switch self {
        case .week: return Tr("7 天", "7 Days")
        case .month: return Tr("30 天", "30 Days")
        case .quarter: return Tr("90 天", "90 Days")
        case .year: return Tr("今年", "This Year")
        case .all: return Tr("全部", "All Time")
        }
    }

    var sinceMs: Int64 {
        let now = Date()
        let cal = Calendar.current
        switch self {
        case .week: return Int64((now.timeIntervalSince1970 - 7 * 86400) * 1000)
        case .month: return Int64((now.timeIntervalSince1970 - 30 * 86400) * 1000)
        case .quarter: return Int64((now.timeIntervalSince1970 - 90 * 86400) * 1000)
        case .year:
            let comps = cal.dateComponents([.year], from: now)
            return Int64((cal.date(from: comps)?.timeIntervalSince1970 ?? 0) * 1000)
        case .all: return 0
        }
    }
}

/// Central @MainActor state store coordinating LibraryDb, Scanner, AudioEngineController, Queue, VizBook, and UI sheets.
@MainActor
final class PlayerStore: ObservableObject {
    static let shared = PlayerStore()

    let settings = AppSettings()
    let audio = AudioEngineController()
    let queue = PlaybackQueue()
    let remoteCache = RemoteAudioCache()
    let pluginManager = PluginManager()
    let castServer = CastMediaServer()
    let lastFmClient = LastFmClient()
    let lastFmScrobbler: LastFmScrobbler
    private let scanner = LibraryScanner()
    private(set) var db: LibraryDb?
    private(set) lazy var shelf = LibraryShelf(store: self)
    @Published var toolSelection: ToolSelection?
    private(set) lazy var fileDesk = FileDesk(self)
    private(set) lazy var sound = SoundBook(store: self)
    private(set) lazy var desk = LyricDesk(store: self)
    private(set) lazy var stage5 = UiStage5(settings: settings)
    private(set) lazy var stage6 = UiStage6(settings: settings)
    private(set) lazy var auv3Host = AuV3Host(settings: settings)

    /// The songs to show; `everyTrack` has the hidden ones too.
    @Published private(set) var tracks: [Track] = []
    private(set) var everyTrack: [Track] = []
    @Published private(set) var playlists: [Playlist] = []
    @Published private(set) var smartPlaylists: [SmartPlaylist] = []
    @Published private(set) var albums: [AlbumGroup] = []
    @Published private(set) var artists: [AlbumGroup] = []
    @Published private(set) var genres: [AlbumGroup] = []
    @Published private(set) var recentTracks: [Track] = []

    @Published private(set) var queueItems: [QueueEntry] = []
    @Published private(set) var currentTrack: Track?
    @Published private(set) var currentKey: UInt64?
    @Published private(set) var playbackState: PlaybackState = .stopped
    @Published private(set) var positionMs: Int64 = 0
    @Published private(set) var durationMs: Int64 = 0
    @Published private(set) var shuffle: Bool = false
    @Published private(set) var repeatMode: RepeatMode = .off

    @Published var lyrics: LyricDocument = .empty
    @Published private(set) var singEnabled = false
    /// Singing is on, but the first seconds are not separated yet.
    @Published private(set) var singPreparing = false
    @Published var showSelfieSing: Bool = false
    private(set) var lastPositionTimestamp: Date = Date()
    @Published var searchQuery: String = ""
    @Published var scanningText: String? = nil
    /// Protected downloads the last scan left out, by streaming client.
    @Published var lockedDownloads: [String: Int] = [:]
    @Published var toastMessage: String? = nil
    @Published var showSettingsSheet: Bool = false
    @Published var showFolderImporter: Bool = false
    @Published var showFileImporter: Bool = false
    @Published var showPluginImporter: Bool = false
    @Published var showBackupImporter: Bool = false
    @Published var showM3uImporter: Bool = false
    @Published var showAutoEqImporter: Bool = false
    @Published var lastFmPendingCount: Int = 0
    @Published var lastFmStats: LastFmStats? = nil
    @Published var sleepRemainingSeconds: Int? = nil
    @Published var sleepStopAfterTrack: Bool = false
    @Published var castDevices: [CastDevice] = []
    @Published var activeCastDevice: CastDevice? = nil
    @Published var isDiscoveringCast: Bool = false
    @Published var catalogEntries: [PluginCatalogEntry] = []
    @Published var latestRelease: ReleaseInfo? = nil
    @Published var promptedUpdateRelease: ReleaseInfo? = nil
    @Published var updateStatusMessage: String? = nil
    @Published var isMeasuringLoudness: Bool = false
    @Published var infoTrack: Track? = nil
    @Published var isSyncingMediaLibrary: Bool = false
    @Published var mediaLibraryStatusText: String? = nil
    @Published private(set) var isCarPlayConnected: Bool = false
    @Published private(set) var isCarAudioConnected: Bool = false
    @Published private(set) var manualCarMode: Bool = false
    @Published private(set) var carModeDismissed: Bool = false

    var isCarConnected: Bool { isCarPlayConnected || isCarAudioConnected }

    var carConnectionLabel: String {
        if isCarPlayConnected { return "CarPlay" }
        if isCarAudioConnected { return Tr("车载音频", "Car Audio") }
        return Tr("车载预览", "Car Preview")
    }

    var isCarModeActive: Bool {
        manualCarMode || (isCarConnected && settings.autoCarMode && !carModeDismissed)
    }

    let vizBook: VizBook
    let eqPresets: [EqPreset]

    private var sleepTimer: Timer?
    private var toastTask: Task<Void, Never>?
    private var lyricsTask: Task<Void, Never>?
    private var remotePlayTask: Task<Void, Never>?
    private var mediaLibraryPlayTask: Task<Void, Never>?
    private var mediaLibraryObserver: NSObjectProtocol?
    private var currentTrackStartedAtMs: Int64 = 0
    /// A song that was asked for and is still being fetched.
    private var openingKey: UInt64?
    private var cancellables = Set<AnyCancellable>()

    init() {
        Readings.use(Bundle.main.url(forResource: "readings", withExtension: "dat"))
        let docs = LibraryScanner.documentsDirectory()
        ErrorLog.shared.configure(fileUrl: docs.appendingPathComponent("oldplayer-error.log"))
        self.lastFmScrobbler = LastFmScrobbler(queueUrl: docs.appendingPathComponent("lastfm-queue.json"))
        self.vizBook = Self.loadVizBook()
        self.eqPresets = Self.loadEqPresets()

        let dbUrl = docs.appendingPathComponent("library.db")
        self.db = try? LibraryDb(path: dbUrl.path)

        queue.shuffle = settings.shuffle
        queue.repeatMode = settings.repeatMode
        shuffle = settings.shuffle
        repeatMode = settings.repeatMode

        audio.applyEq(enabled: settings.eqEnabled, preampDb: settings.eqPreampDb, gainsDb: settings.eqGains)
        audio.applyParametricEq(enabled: settings.parametricEqEnabled, profile: AutoEqParser.parse(settings.parametricEqText))
        audio.applySpeed(settings.playbackSpeed, semitones: settings.pitchSemitones)
        audio.applyVolume(loudness)
        audio.applyCrossfade(seconds: settings.crossfadeSeconds)
        audio.applySmartMix(settings.smartMix)
        audio.applyReplayGainPreamp(db: settings.replayGainPreampDb)
        audio.applySing(enabled: false, vocalLevel: settings.singVocalLevel)
        audio.updateRemoteModes(shuffle: shuffle, repeatMode: repeatMode)
        isCarAudioConnected = audio.isCarAudioRouteActive
        lastFmPendingCount = lastFmScrobbler.pendingCount

        wireAudioCallbacks()
        sound.start()
        desk.clearOldActivities()
        pluginManager.attach(store: self)
        settings.objectWillChange
            .sink { [weak publisher = objectWillChange] _ in
                publisher?.send()
            }
            .store(in: &cancellables)
        pluginManager.objectWillChange
            .sink { [weak publisher = objectWillChange] _ in
                publisher?.send()
            }
            .store(in: &cancellables)
        shelf.objectWillChange
            .sink { [weak publisher = objectWillChange] _ in
                publisher?.send()
            }
            .store(in: &cancellables)
        stage5.objectWillChange
            .sink { [weak publisher = objectWillChange] _ in
                publisher?.send()
            }
            .store(in: &cancellables)
        stage6.objectWillChange
            .sink { [weak publisher = objectWillChange] _ in
                publisher?.send()
            }
            .store(in: &cancellables)
        auv3Host.objectWillChange
            .sink { [weak publisher = objectWillChange] _ in
                publisher?.send()
            }
            .store(in: &cancellables)
        $currentTrack
            .removeDuplicates(by: { $0?.uri == $1?.uri && $0?.cueStartMs == $1?.cueStartMs })
            .sink { [weak self] tr in
                guard let self else { return }
                self.stage5.refreshWaveform(for: tr)
                self.stage5.refreshAccent(from: tr.flatMap { ArtworkCache.shared.cached(for: $0.uri) })
            }
            .store(in: &cancellables)
        reloadFromDb()
        restoreLastQueue()

        Task { await rescan(force: false) }
        if settings.mediaLibrarySyncEnabled && MediaLibrarySync.authorizationStatus() == .authorized {
            startMediaLibraryObserver()
            Task { await syncMediaLibrary() }
        }
        if settings.autoCheckUpdates {
            Task {
                try? await Task.sleep(nanoseconds: 2_000_000_000)
                await checkForUpdates(automatic: true)
            }
        }
    }

    private static func loadVizBook() -> VizBook {
        if let url = Bundle.main.url(forResource: "viz-presets", withExtension: "json"),
           let json = try? String(contentsOf: url, encoding: .utf8),
           let book = try? VizBook.load(json: json) {
            return book
        }
        return VizBook(alchemy: AlchemyBook(shortest: 7, longest: 14, blend: 1.6, warps: [], casts: []), presets: [])
    }

    private static func loadEqPresets() -> [EqPreset] {
        if let url = Bundle.main.url(forResource: "eq-presets", withExtension: "json"),
           let json = try? String(contentsOf: url, encoding: .utf8),
           let presets = try? EqPreset.load(json: json) {
            return presets
        }
        return []
    }

    private func wireAudioCallbacks() {
        audio.onSingState = { [weak self] state in self?.singChanged(state) }
        audio.onStateChange = { [weak self] st in
            guard let self else { return }
            self.playbackState = st
            self.desk.tell()
            self.pluginManager.emitEvent(name: "state", data: ["playing": st == .playing])
        }
        audio.onProgress = { [weak self] pos, dur in
            guard let self else { return }
            self.positionMs = pos
            self.durationMs = dur
            self.lastPositionTimestamp = Date()
            self.desk.tell()
            if pos > 0 { self.settings.lastPositionMs = pos }
        }
        audio.onTrackFinished = { [weak self] in
            guard let self else { return }
            if let ended = self.currentTrack { self.sound.leave(ended, at: nil) }
            self.sound.claimCursor()
            if let next = self.queue.advance(manual: false) {
                self.startEntry(next, leaving: false)
            } else {
                self.sleepStopAfterTrack = self.queue.sleepStopAfterTrack
                self.audio.stop()
                self.toast(Tr("队列已播完", "End of queue"))
            }
        }
        audio.onGaplessTransition = { [weak self] track in
            guard let self else { return }
            if let ended = self.currentTrack { self.sound.leave(ended, at: nil) }
            self.sound.songChanged()
            if let advanced = self.queue.advance(manual: false) {
                self.syncQueuePublished()
                self.currentTrack = advanced.track
                self.currentKey = advanced.key
                self.loadLyrics(for: advanced.track)
                self.persistQueueState()
            } else {
                self.currentTrack = track
                self.loadLyrics(for: track)
            }
        }
        audio.onNextTrackQuery = { [weak self] in
            guard let self else { return nil }
            self.sound.claimCursor()
            guard let idx = self.queue.peekNextIndex(manual: false) else { return nil }
            return self.queue.items[idx].track
        }
        audio.onScrobble = { [weak self] track, listenedMs in
            guard let self, let db = self.db else { return }
            try? db.recordPlay(id: track.id, listenedMs: listenedMs)
            self.reloadFromDb()
            self.pluginManager.emitEvent(name: "played", data: [
                "track": PluginSandbox.trackDict(track),
                "startedAt": self.currentTrackStartedAtMs,
                "listenedMs": listenedMs
            ])
            if self.settings.lastFmEnabled {
                self.lastFmScrobbler.enqueue(track: track, startedAtSec: self.currentTrackStartedAtMs / 1000)
                self.lastFmPendingCount = self.lastFmScrobbler.pendingCount
                Task { await self.flushLastFmQueue(silent: true) }
            }
        }
        audio.onRemoteCommand = { [weak self] action in
            guard let self else { return }
            switch action {
            case .play: if self.playbackState == .paused { self.audio.resume() } else if let e = self.queue.current { self.startEntry(e, startMs: self.positionMs) }
            case .pause: self.audio.pause()
            case .toggle: self.togglePlayPause()
            case .next: self.nextTrack()
            case .previous: self.previousTrack()
            case .seek(let ms): self.seek(toMs: ms)
            case .toggleShuffle: self.toggleShuffle()
            case .cycleRepeat: self.cycleRepeat()
            }
        }
        audio.onCarAudioRouteChange = { [weak self] connected in
            self?.setCarAudioConnected(connected)
        }
    }

    // MARK: - Computed Helpers

    var allVizPresets: [VizPreset] {
        vizBook.presets + pluginManager.allEffects
    }

    var allEqPresets: [EqPreset] {
        eqPresets + pluginManager.allEqPresets
    }

    var currentVizPreset: VizPreset? {
        allVizPresets.first { $0.id == settings.vizPresetId } ?? vizBook.presets.first
    }

    var progress: Double {
        guard durationMs > 0 else { return 0 }
        return min(1.0, max(0.0, Double(positionMs) / Double(durationMs)))
    }

    var filteredTracks: [Track] {
        shelf.search(searchQuery, in: tracks) { sortTracks($0, by: settings.sortOrder) }.tracks
    }

    var sleepText: String {
        if sleepStopAfterTrack { return Tr("播完这首停止", "After current track") }
        guard let sec = sleepRemainingSeconds, sec > 0 else { return Tr("关闭", "Off") }
        let m = sec / 60
        let s = sec % 60
        return String(format: "%d:%02d", m, s)
    }

    func sortTracks(_ list: [Track], by order: OldPlayerCore.SortOrder) -> [Track] {
        switch order {
        case .title: return list.sorted { $0.displayTitle.localizedStandardCompare($1.displayTitle) == .orderedAscending }
        case .artist: return list.sorted { $0.displayArtist.localizedStandardCompare($1.displayArtist) == .orderedAscending }
        case .album: return list.sorted {
            let cmp = $0.displayAlbum.localizedStandardCompare($1.displayAlbum)
            if cmp != .orderedSame { return cmp == .orderedAscending }
            if $0.discNo != $1.discNo { return $0.discNo < $1.discNo }
            return $0.trackNo < $1.trackNo
        }
        case .year: return list.sorted { $0.year > $1.year }
        case .addedAt: return list.sorted { $0.addedAt > $1.addedAt }
        case .playCount: return list.sorted { $0.playCount > $1.playCount }
        }
    }

    func tracksForSection(_ section: LibrarySection) -> [Track] {
        switch section {
        case .songs: return filteredTracks
        case .recentAdded: return tracks.sorted { $0.addedAt > $1.addedAt }
        case .recentPlayed: return recentTracks
        case .favorites: return tracks.filter { $0.rating >= 4 }.sorted { $0.rating > $1.rating }
        default: return filteredTracks
        }
    }

    // MARK: - Playback Controls

    /// Begins at `startMs`, or without it where the song was left if it remembers that.
    func playStreamUrl(_ url: String, title: String = "", artist: String = "", album: String = "") {
        let clean = url.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !clean.isEmpty else { return }
        let t = Track(
            uri: clean,
            title: title.isEmpty ? clean : title,
            artist: artist.isEmpty ? Tr("网络流", "Stream") : artist,
            album: album,
            codec: "STREAM"
        )
        play(tracks: [t], startIndex: 0)
    }

    func play(tracks list: [Track], startIndex: Int = 0, startMs: Int64? = nil) {
        guard !list.isEmpty else { return }
        queue.setQueue(list, startIndex: startIndex)
        syncQueuePublished()
        if let entry = queue.current {
            startEntry(entry, startMs: startMs)
        }
    }

    func playEntry(_ entry: QueueEntry) {
        if let e = queue.playEntry(key: entry.key) {
            syncQueuePublished()
            startEntry(e)
        }
    }

    func shuffleAll() {
        guard !tracks.isEmpty else { return }
        var copy = tracks
        copy.shuffle()
        queue.shuffle = true
        shuffle = true
        settings.shuffle = true
        play(tracks: copy, startIndex: 0)
    }

    func togglePlayPause() {
        switch playbackState {
        case .playing:
            audio.pause()
        case .paused:
            audio.resume()
        case .stopped:
            if let entry = queue.current {
                startEntry(entry, startMs: positionMs)
            } else if !tracks.isEmpty {
                play(tracks: tracks, startIndex: 0)
            }
        }
    }

    func nextTrack() {
        sound.claimCursor()
        guard let next = queue.advance(manual: true) else { return }
        if let left = currentTrack, LibraryDb.countsAsSkip(listenedMs: audio.takeUncountedMs(), durationMs: left.durationMs) {
            try? db?.recordSkip(id: left.id)
        }
        syncQueuePublished()
        startEntry(next)
    }

    func previousTrack() {
        if positionMs > 3000 {
            seek(toMs: 0)
            return
        }
        guard let prev = queue.stepBack() else { return }
        syncQueuePublished()
        startEntry(prev)
    }

    func seek(toMs: Int64) {
        audio.seek(toMs: toMs, replayGainMode: settings.replayGainMode)
        positionMs = toMs
        settings.lastPositionMs = toMs
    }

    func seek(progress: Double) {
        let ms = Int64(Double(durationMs) * min(1.0, max(0.0, progress)))
        seek(toMs: ms)
    }

    func toggleShuffle() {
        shuffle.toggle()
        queue.shuffle = shuffle
        settings.shuffle = shuffle
        audio.updateRemoteModes(shuffle: shuffle, repeatMode: repeatMode)
    }

    func cycleRepeat() {
        repeatMode = repeatMode.next
        queue.repeatMode = repeatMode
        settings.repeatMode = repeatMode
        audio.updateRemoteModes(shuffle: shuffle, repeatMode: repeatMode)
    }

    func setVolume(_ value: Float) {
        let v = min(1.0, max(0.0, value))
        settings.volume = v
        audio.applyVolume(loudness)
    }

    /// What the volume control comes to under its limit.
    var loudness: Float { settings.volume * Float(settings.volumeLimit) }

    func addNext(_ track: Track) {
        queue.addNext(track)
        syncQueuePublished()
        toast(Tr("已添加到下一首播放", "Added to play next"))
    }

    func appendToQueue(_ list: [Track]) {
        queue.append(list)
        syncQueuePublished()
        toast(Tr("已加入播放队列", "Added to queue"))
    }

    func moveInQueue(from source: IndexSet, to destination: Int) {
        guard let from = source.first else { return }
        let target = destination > from ? destination - 1 : destination
        queue.move(from: from, to: target)
        syncQueuePublished()
        persistQueueState()
    }

    func removeFromQueue(at index: Int) {
        queue.remove(at: index)
        syncQueuePublished()
        persistQueueState()
    }

    func clearQueue() {
        if let left = currentTrack, playbackState != .stopped { sound.leave(left, at: positionMs) }
        queue.clear()
        syncQueuePublished()
        audio.stop()
        currentTrack = nil
        currentKey = nil
        durationMs = 0
        lyrics = .empty
        cancelSleepTimer()
        persistQueueState()
    }

    /// `leaving` is false when the song before was heard to its end.
    private func startEntry(_ entry: QueueEntry, startMs wanted: Int64? = nil, leaving: Bool = true) {
        if leaving, let left = currentTrack, playbackState != .stopped { sound.leave(left, at: positionMs) }
        let startMs = wanted ?? sound.place(of: entry.track)
        sound.songChanged()
        remotePlayTask?.cancel()
        mediaLibraryPlayTask?.cancel()
        openingKey = nil
        currentTrack = entry.track
        currentKey = entry.key
        durationMs = max(1, entry.track.durationMs)
        positionMs = startMs
        currentTrackStartedAtMs = Int64(Date().timeIntervalSince1970 * 1000.0)
        loadLyrics(for: entry.track)
        persistQueueState()
        pluginManager.emitEvent(name: "track", data: PluginSandbox.trackDict(entry.track))

        if settings.lastFmEnabled && settings.lastFmNowPlaying {
            let cfg = currentLastFmConfig()
            Task { try? await lastFmClient.updateNowPlaying(config: cfg, track: entry.track) }
        }

        if let persistentId = MediaLibraryUri.parse(entry.track.uri) {
            let targetTrack = entry.track
            let targetKey = entry.key
            switch MediaLibrarySync.resolvePlaybackTarget(persistentId: persistentId) {
            case .missing:
                toast(Tr("系统媒体库中未找到此歌曲，请重新同步", "Track not found in System Media Library; please re-sync"))
            case .systemMusicPlayer(let item):
                if !audio.playMediaLibraryItem(item, track: targetTrack, startMs: startMs) {
                    toast(Tr("无法播放此系统媒体库歌曲", "Unable to play this Media Library track"))
                } else {
                    toast(Tr("正在通过系统音乐引擎播放（受保护曲目）", "Playing via Apple Music engine (protected track)"))
                }
            case .localAsset(let assetUrl, let item):
                openingKey = targetKey
                mediaLibraryPlayTask = Task {
                    defer { if self.openingKey == targetKey { self.openingKey = nil } }
                    do {
                        let localUrl = try await MediaLibraryAudioCache.shared.resolveLocalFile(persistentId: persistentId, assetUrl: assetUrl)
                        guard !Task.isCancelled && self.currentKey == targetKey else { return }
                        if !self.audio.play(track: targetTrack, resolvedFileUrl: localUrl, startMs: startMs, replayGainMode: self.settings.replayGainMode) {
                            _ = self.audio.playMediaLibraryItem(item, track: targetTrack, startMs: startMs)
                        }
                    } catch {
                        ErrorLog.shared.record("MediaLibrary", error.localizedDescription)
                        guard !Task.isCancelled && self.currentKey == targetKey else { return }
                        _ = self.audio.playMediaLibraryItem(item, track: targetTrack, startMs: startMs)
                    }
                }
            }
            return
        }

        if SourceUri.isRemote(entry.track.uri) {
            toast(Tr("正在缓冲网络音频…", "Buffering remote track…"))
            let targetTrack = entry.track
            let targetKey = entry.key
            let sources = settings.networkSources
            openingKey = targetKey
            remotePlayTask = Task {
                defer { if self.openingKey == targetKey { self.openingKey = nil } }
                do {
                    let localUrl = try await remoteCache.resolveLocalFile(for: targetTrack, sources: sources)
                    guard !Task.isCancelled && self.currentKey == targetKey else { return }
                    if !self.audio.play(track: targetTrack, resolvedFileUrl: localUrl, startMs: startMs, replayGainMode: self.settings.replayGainMode) {
                        self.toast(Tr("无法播放此网络文件", "Unable to play remote file"))
                    }
                } catch {
                    ErrorLog.shared.record("RemotePlay", error.localizedDescription)
                    if !Task.isCancelled {
                        self.toast(Tr("网络音频加载失败", "Failed to load remote track"))
                    }
                }
            }
            return
        }

        if !audio.play(track: entry.track, startMs: startMs, replayGainMode: settings.replayGainMode) {
            toast(Tr("无法播放此文件", "Unable to play this file"))
        }
    }

    private func syncQueuePublished() {
        queueItems = queue.items
        currentKey = queue.current?.key
        audio.updateNowPlayingQueue(index: queue.currentIndex, count: queue.items.count)
    }

    func setCarPlayConnected(_ connected: Bool) {
        isCarPlayConnected = connected
        if !isCarConnected { carModeDismissed = false }
    }

    func setCarAudioConnected(_ connected: Bool) {
        isCarAudioConnected = connected
        if !isCarConnected { carModeDismissed = false }
    }

    func enterCarMode() {
        manualCarMode = true
        carModeDismissed = false
    }

    func exitCarMode() {
        manualCarMode = false
        if isCarConnected { carModeDismissed = true }
    }

    func cyclePlaybackSpeed() {
        let steps: [Double] = [1.0, 1.25, 1.5, 0.75]
        let cur = settings.playbackSpeed
        let idx = steps.firstIndex { abs($0 - cur) < 0.05 } ?? 0
        let next = steps[(idx + 1) % steps.count]
        setPlaybackSpeed(next)
        toast(Tr("播放速度：\(next)x", "Playback speed: \(next)x"))
    }

    func toggleFavoriteCurrentTrack() {
        guard let cur = currentTrack else { return }
        let nextRating = cur.rating >= 4 ? 0 : 5
        setRating(track: cur, rating: nextRating)
        toast(nextRating >= 4 ? Tr("已加入我喜欢", "Added to Favorites") : Tr("已取消喜欢", "Removed from Favorites"))
    }

    func carPlayChildren(parentId: String, limit: Int = 100) -> [CarPlayNode] {
        guard let db else { return [] }
        return CarPlayBrowser.children(db: db, parentId: parentId, limit: limit, rules: settings.libraryRules)
    }

    @discardableResult
    func playCarPlayMedia(id: String) -> Bool {
        if id == CarPlayBrowser.shuffleAllId {
            guard !tracks.isEmpty else { return false }
            shuffleAll()
            return true
        }
        guard let db, let resolved = CarPlayBrowser.resolveQueue(db: db, mediaId: id, rules: settings.libraryRules) else { return false }
        play(tracks: resolved.tracks, startIndex: resolved.startIndex)
        return true
    }

    private func persistQueueState() {
        settings.lastQueueUris = queue.serializedUris()
        settings.lastQueueIndex = queue.currentIndex ?? 0
        settings.lastPositionMs = positionMs
    }

    private func restoreLastQueue() {
        let uris = settings.lastQueueUris
        guard !uris.isEmpty else { return }
        let byUri = Dictionary(grouping: everyTrack, by: \.uri).compactMapValues(\.first)
        queue.restore(uris: uris, currentIndex: settings.lastQueueIndex, tracksByUri: byUri)
        syncQueuePublished()
        showCurrent(at: settings.lastPositionMs)
    }

    /// Shows the current song at its place without playing it.
    private func showCurrent(at place: Int64) {
        guard let cur = queue.current else { return }
        currentTrack = cur.track
        durationMs = max(1, cur.track.durationMs)
        positionMs = min(max(0, place), max(0, durationMs - 1000))
        loadLyrics(for: cur.track)
    }

    /// Takes up another queue where it was left. It plays on when something was playing.
    func switchQueue(tracks list: [Track], index: Int, positionMs place: Int64) {
        let playing = playbackState == .playing || openingKey != nil // a song still being fetched is on its way
        queue.setQueue(list, startIndex: index)
        syncQueuePublished()
        guard let entry = queue.current else {
            remotePlayTask?.cancel()
            mediaLibraryPlayTask?.cancel()
            openingKey = nil
            audio.stop()
            currentTrack = nil
            currentKey = nil
            positionMs = 0
            durationMs = 0
            lyrics = .empty
            persistQueueState()
            return
        }
        // The end of a song is no place to go on from.
        let length = entry.track.durationMs
        let start = place < 0 || (length > 0 && place >= length - 1000) ? 0 : place
        if playing {
            startEntry(entry, startMs: start)
        } else {
            audio.stop()
            showCurrent(at: start)
            persistQueueState()
        }
    }

    // MARK: - Library & File Import

    func reloadFromDb() {
        guard let db else { return }
        let rules = settings.libraryRules
        everyTrack = (try? db.allTracks()) ?? []
        let refreshed = Dictionary(uniqueKeysWithValues: everyTrack.map { ($0.id, $0) })
        queue.refreshTracks(refreshed)
        queueItems = queue.items
        if let currentTrack, let update = refreshed[currentTrack.id], update != currentTrack { self.currentTrack = update }
        let loaded = everyTrack.filter { rules.shows($0) }
        tracks = loaded
        playlists = (try? db.allPlaylists()) ?? []
        smartPlaylists = (try? db.allSmartPlaylists()) ?? []
        recentTracks = ((try? db.recent(limit: 100)) ?? []).filter { rules.shows($0) }
        shelf.refresh()

        // Build album, artist, genre groups
        let albumDict = Dictionary(grouping: loaded) { $0.displayAlbum }
        albums = albumDict.keys.sorted { $0.localizedStandardCompare($1) == .orderedAscending }.map { key in
            let ts = (albumDict[key] ?? []).sorted { a, b in
                if a.discNo != b.discNo { return a.discNo < b.discNo }
                return a.trackNo < b.trackNo
            }
            return AlbumGroup(id: "alb:\(key)", title: key, subtitle: ts.first?.displayAlbumArtist ?? "", coverTrack: ts[0], tracks: ts)
        }

        let artistDict = Dictionary(grouping: loaded) { $0.displayArtist }
        artists = artistDict.keys.sorted { $0.localizedStandardCompare($1) == .orderedAscending }.map { key in
            let ts = (artistDict[key] ?? []).sorted { $0.displayTitle.localizedStandardCompare($1.displayTitle) == .orderedAscending }
            return AlbumGroup(id: "art:\(key)", title: key, subtitle: songCount(ts.count), coverTrack: ts[0], tracks: ts)
        }

        let genreDict = Dictionary(grouping: loaded) { $0.genre.isEmpty ? Tr("未知流派", "Unknown Genre") : $0.genre }
        genres = genreDict.keys.sorted { $0.localizedStandardCompare($1) == .orderedAscending }.map { key in
            let ts = genreDict[key] ?? []
            return AlbumGroup(id: "gen:\(key)", title: key, subtitle: songCount(ts.count), coverTrack: ts[0], tracks: ts)
        }
        // Names are only taken apart when the listener wants it.
        if !rules.artistSeparators.isEmpty { artists = shelf.grouped(by: .artist, prefix: "art") }
        if rules.splitGenres { genres = shelf.grouped(by: .genre, prefix: "gen") }
    }

    func rescan(force: Bool) async {
        guard let db else { return }
        scanningText = Tr("正在扫描音乐…", "Scanning music…")
        let roots = resolveBookmarkUrls()
        let report = await scanner.scan(db: db, extraRoots: roots, forceRescan: force, rules: settings.libraryRules)
        scanningText = nil
        lockedDownloads = report.locked
        reloadFromDb()
        if report.addedOrUpdated > 0 || report.removed > 0 || force {
            let locked = force && !report.locked.isEmpty
                ? Tr("\n加密文件不能播放：", "\nProtected, not playable: ") + StreamingDownloads.describe(report.locked) : ""
            toast(Tr("已更新 \(report.addedOrUpdated) 首歌曲", "Updated \(report.addedOrUpdated) tracks") + locked)
        }
    }

    func handleImportedUrls(_ urls: [URL]) {
        var added = 0
        for url in urls {
            let scoped = url.startAccessingSecurityScopedResource()
            defer { if scoped { url.stopAccessingSecurityScopedResource() } }
            if let bookmark = try? url.bookmarkData(options: [], includingResourceValuesForKeys: nil, relativeTo: nil) {
                if !settings.importedBookmarks.contains(bookmark) {
                    settings.importedBookmarks.append(bookmark)
                    added += 1
                }
            }
        }
        if added > 0 {
            toast(Tr("已添加 \(added) 个音乐来源", "Added \(added) music source(s)"))
        }
        Task { await rescan(force: true) }
    }

    func openExternalFile(_ url: URL) {
        if let app = StreamingDownloads.lockedBy(url.lastPathComponent) {
            toast(Tr("这是\(app.name)的加密下载文件，只能在原来的软件里播放", "This is a protected download of \(app.name) and only plays in its own app"))
            return
        }
        let docs = LibraryScanner.documentsDirectory()
        let target = docs.appendingPathComponent(url.lastPathComponent)
        let scoped = url.startAccessingSecurityScopedResource()
        defer { if scoped { url.stopAccessingSecurityScopedResource() } }
        if !FileManager.default.fileExists(atPath: target.path) {
            try? FileManager.default.copyItem(at: url, to: target)
        }
        Task {
            await rescan(force: false)
            if let match = everyTrack.first(where: { URL(string: $0.uri)?.lastPathComponent == target.lastPathComponent }) {
                play(tracks: [match], startIndex: 0)
            }
        }
    }

    func removeImportedFolder(at index: Int) {
        guard index >= 0 && index < settings.importedBookmarks.count else { return }
        settings.importedBookmarks.remove(at: index)
        Task { await rescan(force: false) }
        if settings.mediaLibrarySyncEnabled && MediaLibrarySync.authorizationStatus() == .authorized {
            startMediaLibraryObserver()
            Task { await syncMediaLibrary() }
        }
        if settings.autoCheckUpdates {
            Task {
                try? await Task.sleep(nanoseconds: 2_000_000_000)
                await checkForUpdates(automatic: true)
            }
        }
    }

    func importedFolderNames() -> [String] {
        resolveBookmarkUrls().map { $0.lastPathComponent }
    }

    private func resolveBookmarkUrls() -> [URL] {
        var urls: [URL] = []
        for data in settings.importedBookmarks {
            var stale = false
            if let url = try? URL(resolvingBookmarkData: data, options: [], relativeTo: nil, bookmarkDataIsStale: &stale) {
                urls.append(url)
            }
        }
        return urls
    }

    // MARK: - Ratings, Lyrics, Playlists

    func setRating(track: Track, rating: Int) {
        guard let db else { return }
        try? db.setRating(id: track.id, rating: rating)
        reloadFromDb()
        if currentTrack?.id == track.id {
            var updated = track
            updated.rating = rating
            currentTrack = updated
        }
    }

    var lyricsHaveMore: Bool {
        lyrics.lines.contains { l in l.reading != nil || !(l.translation ?? "").isEmpty || l.text.unicodeScalars.contains { (0x4E00...0x9FFF).contains($0.value) } }
    }

    func setChineseReading(_ on: Bool) {
        settings.chineseReading = on
        if let track = currentTrack { loadLyrics(for: track) }
    }

    func setSing(enabled: Bool, vocalLevel: Float? = nil) {
        if enabled, !audio.canSing {
            singEnabled = false
            toast(Tr("受保护的 Apple Music 歌曲由系统播放，无法分离人声", "Protected Apple Music songs are played by the system, so their vocals cannot be separated"))
            return
        }
        settings.singVocalLevel = min(1.0, max(0.0, vocalLevel ?? settings.singVocalLevel))
        if singEnabled != enabled { singEnabled = enabled }
        if !enabled { singPreparing = false }
        audio.applySing(enabled: enabled, vocalLevel: settings.singVocalLevel)
    }

    private func singChanged(_ state: SingState) {
        singPreparing = state == .preparing
        guard state == .tooSlow || state == .failed else { return }
        singEnabled = false
        toast(state == .tooSlow
            ? Tr("这台设备来不及实时分离人声，已关闭唱歌", "This device is too slow to separate the vocals while playing. Sing is off.")
            : Tr("无法分离人声：缺少模型文件或内存不足", "Cannot separate the vocals: the model file is missing or there is too little memory."))
    }

    /// For the lyrics of a recording.
    func takeScene() -> TakeRecorder.Scene {
        TakeRecorder.Scene(
            lyrics: lyrics,
            ms: Double(interpolatedPositionMs(at: Date())) + Double(currentTrack?.lyricOffsetMs ?? 0),
            speed: playbackState == .playing ? settings.playbackSpeed : 0,
            singing: singEnabled,
            look: desk.look
        )
    }

    func interpolatedPositionMs(at date: Date) -> Int64 {
        guard playbackState == .playing else { return positionMs }
        let precise = audio.currentPrecisePositionMs()
        if precise > 0 { return precise }
        let elapsed = max(0, date.timeIntervalSince(lastPositionTimestamp) * 1000.0 * settings.playbackSpeed)
        return min(max(1, durationMs), positionMs + Int64(elapsed.rounded()))
    }

    /// The lyrics of a song were edited; its shift is in their times now.
    func lyricsChanged(of t: Track) {
        reloadFromDb()
        guard var track = currentTrack, track.id == t.id else { return }
        track.lyricOffsetMs = 0
        currentTrack = track
        loadLyrics(for: track)
    }

    func adjustLyricOffset(by deltaMs: Int) {
        guard var track = currentTrack, let db else { return }
        track.lyricOffsetMs += deltaMs
        try? db.setLyricOffset(id: track.id, offsetMs: track.lyricOffsetMs)
        currentTrack = track
        reloadFromDb()
        let sign = track.lyricOffsetMs >= 0 ? "+" : ""
        toast(Tr("歌词偏移：\(sign)\(track.lyricOffsetMs) ms", "Lyric offset: \(sign)\(track.lyricOffsetMs) ms"))
    }

    func syncMediaLibrary(enableIfNeeded: Bool = false) async {
        guard let db, !isSyncingMediaLibrary else { return }
        let status = await MediaLibrarySync.requestAuthorization()
        guard status == .authorized else {
            if enableIfNeeded {
                settings.mediaLibrarySyncEnabled = false
            }
            let msg = Tr(
                "未获得媒体库权限，请前往「设置 → 隐私与安全性 → 媒体与 Apple Music」开启。",
                "Media Library permission denied. Enable it in Settings → Privacy & Security → Media & Apple Music."
            )
            mediaLibraryStatusText = msg
            toast(msg)
            return
        }

        settings.mediaLibrarySyncEnabled = true
        startMediaLibraryObserver()
        isSyncingMediaLibrary = true
        scanningText = Tr("正在同步系统媒体库…", "Syncing System Media Library…")
        defer {
            isSyncingMediaLibrary = false
            scanningText = nil
        }

        let report = await MediaLibrarySync.sync(
            db: db,
            includeCloudItems: settings.includeCloudMediaItems,
            syncPlaylists: settings.syncMediaLibraryPlaylists
        )
        reloadFromDb()
        let summary = Tr(
            "已同步 \(report.totalImported) 首（音效引擎 \(report.dspPlayable) / 系统引擎 \(report.systemPlayerOnly)），新增列表 \(report.playlistsImported)",
            "Synced \(report.totalImported) tracks (\(report.dspPlayable) DSP / \(report.systemPlayerOnly) System), +\(report.playlistsImported) playlists"
        )
        mediaLibraryStatusText = summary
        toast(summary)
    }

    func disableMediaLibrarySync() {
        settings.mediaLibrarySyncEnabled = false
        stopMediaLibraryObserver()
        if let db {
            let stale = everyTrack.filter { MediaLibraryUri.isMediaLibrary($0.uri) }.map(\.uri)
            if !stale.isEmpty {
                try? db.remove(uris: stale)
            }
        }
        Task { await MediaLibraryAudioCache.shared.clearCache() }
        reloadFromDb()
        let msg = Tr("已关闭系统媒体库同步并移除已同步曲目", "Disabled System Media Library sync and removed synced tracks")
        mediaLibraryStatusText = msg
        toast(msg)
    }

    private func startMediaLibraryObserver() {
        guard mediaLibraryObserver == nil else { return }
        MPMediaLibrary.default().beginGeneratingLibraryChangeNotifications()
        mediaLibraryObserver = NotificationCenter.default.addObserver(
            forName: .MPMediaLibraryDidChange,
            object: MPMediaLibrary.default(),
            queue: .main
        ) { [weak self] _ in
            Task { @MainActor [weak self] in
                guard let self, self.settings.mediaLibrarySyncEnabled, !self.isSyncingMediaLibrary else { return }
                await self.syncMediaLibrary()
            }
        }
    }

    private func stopMediaLibraryObserver() {
        if let obs = mediaLibraryObserver {
            NotificationCenter.default.removeObserver(obs)
            mediaLibraryObserver = nil
            MPMediaLibrary.default().endGeneratingLibraryChangeNotifications()
        }
    }

    private func loadLyrics(for track: Track) {
        lyricsTask?.cancel()
        lyrics = .empty
        let allowOnline = settings.onlineLyricsEnabled
        let sources = settings.networkSources
        lyricsTask = Task {
            let doc: LyricDocument
            if track.id > 0, let own = (try? db?.ownLyrics(trackId: track.id)) ?? nil {
                doc = LyricParser.parse(own)
            } else if let pid = MediaLibraryUri.parse(track.uri) {
                if let embedded = await Task.detached(priority: .utility, operation: { MediaLibrarySync.lyrics(forPersistentId: pid) }).value {
                    doc = LyricParser.parse(embedded)
                } else if allowOnline {
                    let online = await LyricsLoader.fetchOnline(for: track)
                    if !online.lines.isEmpty {
                        doc = online
                    } else if let pluginText = await pluginManager.findLyrics(track: track) {
                        doc = LyricParser.parse(pluginText)
                    } else {
                        doc = .empty
                    }
                } else if let pluginText = await pluginManager.findLyrics(track: track) {
                    doc = LyricParser.parse(pluginText)
                } else {
                    doc = .empty
                }
            } else if SourceUri.isRemote(track.uri), let text = await remoteCache.fetchLyrics(for: track, sources: sources) {
                doc = LyricParser.parse(text)
            } else {
                let local = await LyricsLoader.load(for: track, allowOnline: allowOnline)
                if !local.lines.isEmpty {
                    doc = local
                } else if let pluginText = await pluginManager.findLyrics(track: track) {
                    doc = LyricParser.parse(pluginText)
                } else {
                    doc = .empty
                }
            }
            if !Task.isCancelled && self.currentTrack?.id == track.id {
                let made = doc, pinyin = self.settings.chineseReading
                let read = await Task.detached(priority: .userInitiated) { Readings.add(made, chinese: pinyin) }.value
                if !Task.isCancelled && self.currentTrack?.id == track.id { self.lyrics = read }
            }
        }
    }

    func createPlaylist(name: String, tracks initial: [Track] = []) {
        _ = createPlaylistReturningId(name: name, trackIds: initial.map(\.id))
    }

    @discardableResult
    func createPlaylistReturningId(name: String, trackIds: [Int64] = []) -> Int64 {
        guard let db else { return 0 }
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return 0 }
        guard let pid = try? db.createPlaylist(name: trimmed) else { return 0 }
        if !trackIds.isEmpty {
            try? db.setPlaylistTracks(playlistId: pid, trackIds: trackIds)
        }
        reloadFromDb()
        toast(Tr("已创建播放列表：\(trimmed)", "Created playlist: \(trimmed)"))
        return pid
    }

    func deletePlaylist(_ playlist: Playlist) {
        guard let db else { return }
        try? db.deletePlaylist(id: playlist.id)
        reloadFromDb()
    }

    func playlistTracks(_ playlist: Playlist) -> [Track] {
        guard let db else { return [] }
        return (try? db.playlistTracks(playlistId: playlist.id)) ?? []
    }

    func addTrack(_ track: Track, to playlist: Playlist) {
        guard let db else { return }
        try? db.addToPlaylist(playlistId: playlist.id, trackIds: [track.id])
        toast(Tr("已添加到「\(playlist.name)」", "Added to \"\(playlist.name)\""))
    }

    // MARK: - EQ, Viz, Speed, Sleep, Stats

    func applyEqPreset(_ preset: EqPreset) {
        settings.eqEnabled = true
        settings.eqPresetId = preset.id
        settings.eqGains = preset.gains
        audio.applyEq(enabled: true, preampDb: settings.eqPreampDb, gainsDb: preset.gains)
    }

    func updateEq() {
        audio.applyEq(enabled: settings.eqEnabled, preampDb: settings.eqPreampDb, gainsDb: settings.eqGains)
    }

    func setPlaybackSpeed(_ speed: Double) {
        settings.playbackSpeed = speed
        audio.applySpeed(speed, semitones: settings.pitchSemitones)
    }

    func setPitch(_ semitones: Double) {
        settings.pitchSemitones = min(12, max(-12, semitones))
        audio.applySpeed(settings.playbackSpeed, semitones: settings.pitchSemitones)
    }

    func stepVizPreset(by delta: Int) {
        let all = allVizPresets
        guard !all.isEmpty else { return }
        let idx = all.firstIndex { $0.id == settings.vizPresetId } ?? 0
        let next = (idx + delta + all.count) % all.count
        settings.vizPresetId = all[next].id
        toast(all[next].fullName)
    }

    // MARK: - Phase 2: Smart Playlists, Backup, M3U, Duplicates, Year Report, AutoEq

    func evaluateSmartPlaylist(_ sp: SmartPlaylist) -> [Track] {
        SmartPlaylistEngine.evaluate(tracks: tracks, spec: SmartSpec.parse(sp.rulesJson))
    }

    func saveSmartPlaylist(id: Int64? = nil, name: String, spec: SmartSpec) {
        guard let db else { return }
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        if let id {
            try? db.updateSmartPlaylist(id: id, name: trimmed, rulesJson: spec.toJson())
        } else {
            try? db.createSmartPlaylist(name: trimmed, rulesJson: spec.toJson())
        }
        reloadFromDb()
    }

    func deleteSmartPlaylist(_ sp: SmartPlaylist) {
        guard let db else { return }
        try? db.deleteSmartPlaylist(id: sp.id)
        reloadFromDb()
    }

    func buildYearReport(year: Int) -> YearReportData {
        guard let db, let report = try? YearReport.build(db: db, year: year) else {
            return YearReportData(year: year, totalPlays: 0, totalMs: 0, uniqueTracks: 0, uniqueArtists: 0, monthlyPlays: [Int](repeating: 0, count: 12), topArtists: [], topSongs: [], topAlbums: [], topGenre: "", availableYears: [year])
        }
        return report
    }

    func exportBackupJson() -> String {
        guard let db else { return "{}" }
        let s = BackupSettings(
            skin: settings.skin.rawValue,
            viz: settings.vizPresetId,
            language: settings.isEnglish ? "en" : "zh",
            eqEnabled: settings.eqEnabled,
            eqPreamp: settings.eqPreampDb,
            eqGains: settings.eqGains,
            replayGain: settings.replayGainMode.rawValue,
            crossfadeSeconds: settings.crossfadeSeconds,
            playbackSpeed: settings.playbackSpeed,
            onlineLyrics: settings.onlineLyricsEnabled,
            onlineCovers: settings.onlineCoversEnabled,
            shuffle: settings.shuffle,
            repeatMode: settings.repeatMode.rawValue,
            wheelClicks: settings.wheelClicks,
            vizLowRes: settings.vizLowRes,
            wheelHapticIntensity: settings.wheelHapticIntensity,
            showReading: settings.showReading,
            showTranslation: settings.showTranslation,
            smartMix: settings.smartMix,
            pitchSemitones: settings.pitchSemitones,
            fadeMs: settings.fadeMs,
            smartCrossfade: settings.smartCrossfade,
            skipSilence: settings.skipSilence,
            volumeLimit: settings.volumeLimit,
            rememberPlaces: settings.rememberPlaces.rawValue,
            followCursor: settings.followCursor,
            effects: EffectBook.write(sound.effects),
            soundPresets: SoundPreset.write(sound.presets),
            lyricScale: desk.look.scale,
            lyricCentered: desk.look.centered,
            lyricSpacing: desk.look.spacing,
            lyricBlur: desk.look.blur,
            lyricGlow: desk.look.glow,
            meterMode: settings.meterMode,
            waveformSeek: settings.waveformSeek,
            wmpLayout: settings.wmpLayoutJson,
            coverColor: stage5.look.coverColor,
            customFont: stage5.look.customFont,
            darkMode: stage5.look.darkMode,
            lowSpecMode: stage5.look.lowSpecMode,
            songMenu: settings.songMenuJson
        )
        return (try? Backup.exportJson(db: db, settings: s)) ?? "{}"
    }

    func importBackup(from url: URL) {
        guard let db else { return }
        let scoped = url.startAccessingSecurityScopedResource()
        defer { if scoped { url.stopAccessingSecurityScopedResource() } }
        do {
            let text = try String(contentsOf: url, encoding: .utf8)
            let data = try Backup.parse(text)
            let res = try Backup.restore(db: db, data: data)
            let s = data.settings
            if let sk = s.skin.flatMap(SkinId.init(rawValue:)) { settings.skin = sk }
            if let v = s.viz { settings.vizPresetId = v }
            if let lang = s.language { settings.isEnglish = (lang == "en") }
            if let eq = s.eqEnabled { settings.eqEnabled = eq }
            if let pre = s.eqPreamp { settings.eqPreampDb = pre }
            if let g = s.eqGains, g.count == Equalizer.bands { settings.eqGains = g }
            if let rg = s.replayGain.flatMap(ReplayGainMode.init(rawValue:)) { settings.replayGainMode = rg }
            if let sp = s.playbackSpeed { setPlaybackSpeed(sp) }
            if let ol = s.onlineLyrics { settings.onlineLyricsEnabled = ol }
            if let oc = s.onlineCovers { settings.onlineCoversEnabled = oc }
            if let wc = s.wheelClicks { settings.wheelClicks = wc }
            if let hi = s.wheelHapticIntensity { settings.wheelHapticIntensity = min(1.0, max(0.0, hi)) }
            if let lr = s.vizLowRes { settings.vizLowRes = lr }
            if let on = s.showReading { settings.showReading = on }
            if let on = s.smartMix {
                settings.smartMix = on
                audio.applySmartMix(on)
            }
            if let on = s.showTranslation { settings.showTranslation = on }
            updateEq()
            if let v = s.fadeMs { settings.fadeMs = min(5000, max(0, v)) }
            if let v = s.smartCrossfade { settings.smartCrossfade = v }
            if let v = s.skipSilence { settings.skipSilence = v }
            sound.applyTransitions()
            if let v = s.pitchSemitones { setPitch(v) }
            if let v = s.volumeLimit {
                settings.volumeLimit = min(1, max(0.1, v))
                setVolume(settings.volume)
            }
            if let v = s.rememberPlaces.flatMap(PlaceMemory.init(rawValue:)) { settings.rememberPlaces = v }
            if let v = s.followCursor { settings.followCursor = v }
            sound.restore(effects: s.effects, presets: s.soundPresets)
            var look = desk.look
            if let v = s.lyricScale { look.scale = v }
            if let v = s.lyricCentered { look.centered = v }
            if let v = s.lyricSpacing { look.spacing = v }
            if let v = s.lyricBlur { look.blur = v }
            if let v = s.lyricGlow { look.glow = v }
            desk.setLook(look)
            if let v = s.meterMode, let mm = MeterMode(rawValue: v) { stage5.setMeterMode(mm) }
            if let v = s.waveformSeek { stage5.setWaveformSeek(v, currentTrack: currentTrack) }
            if let v = s.wmpLayout { stage5.updateWmpLayout(WmpLayout.parse(v)) }
            if s.coverColor != nil || s.customFont != nil || s.darkMode != nil || s.lowSpecMode != nil {
                var n = stage5.look
                if let v = s.coverColor { n.coverColor = v }
                if let v = s.customFont { n.customFont = v }
                if let v = s.darkMode { n.darkMode = v }
                if let v = s.lowSpecMode { n.lowSpecMode = v }
                stage5.updateLook(n, coverImage: currentTrack.flatMap { ArtworkCache.shared.cached(for: $0.uri) })
            }
            if let v = s.songMenu { stage5.updateSongMenu(SongMenuConfig.parse(v)) }
            reloadFromDb()
            sound.reloadBookmarks()
            toast(Tr("已恢复：匹配 \(res.tracksMatched) 首，列表 \(res.playlistsRestored)", "Restored: \(res.tracksMatched) tracks, \(res.playlistsRestored) playlists"))
        } catch {
            ErrorLog.shared.record("BackupRestore", error.localizedDescription)
            toast(error.localizedDescription)
        }
    }

    func importM3u(from url: URL) {
        let scoped = url.startAccessingSecurityScopedResource()
        defer { if scoped { url.stopAccessingSecurityScopedResource() } }
        guard let data = try? Data(contentsOf: url) else { return }
        let entries = M3u.parse(data)
        let result = M3u.match(entries: entries, library: everyTrack)
        let name = url.deletingPathExtension().lastPathComponent
        if !result.matched.isEmpty {
            createPlaylist(name: name, tracks: result.matched)
        } else {
            toast(Tr("M3U 未匹配到曲库歌曲", "No library tracks matched M3U"))
        }
    }

    func exportM3uText(for list: [Track]) -> String {
        M3u.export(list)
    }

    func findDuplicates() -> [DuplicateGroup] {
        DuplicateFinder.find(tracks)
    }

    func applyAutoEq(text: String, enabled: Bool) {
        settings.parametricEqText = text
        settings.parametricEqEnabled = enabled
        let profile = AutoEqParser.parse(text)
        audio.applyParametricEq(enabled: enabled, profile: profile)
    }

    func importAutoEq(from url: URL) {
        let scoped = url.startAccessingSecurityScopedResource()
        defer { if scoped { url.stopAccessingSecurityScopedResource() } }
        guard let text = try? String(contentsOf: url, encoding: .utf8) else { return }
        applyAutoEq(text: text, enabled: true)
        let count = AutoEqParser.parse(text).bands.count
        toast(Tr("已导入 AutoEq（\(count) 段）", "Imported AutoEq (\(count) bands)"))
    }

    // MARK: - Phase 2: Network Sources, WebDAV Sync, Last.fm

    func addNetworkSource(_ config: SourceConfig, password: String) {
        settings.networkSources.removeAll { $0.id == config.id }
        settings.networkSources.append(config)
        KeychainStore.save(key: "source.\(config.id)", value: password)
    }

    func removeNetworkSource(_ config: SourceConfig) {
        guard let db else { return }
        settings.networkSources.removeAll { $0.id == config.id }
        KeychainStore.delete(key: "source.\(config.id)")
        let prefix = "src://\(config.id)/"
        let stale = everyTrack.filter { $0.uri.hasPrefix(prefix) }.map(\.uri)
        try? db.remove(uris: stale)
        reloadFromDb()
    }

    func testNetworkSource(_ config: SourceConfig, password: String) async throws {
        switch config.kind {
        case .webDav: try await WebDavClient(config: config, password: password).test()
        case .subsonic: try await SubsonicClient(config: config, password: password).test()
        }
    }

    func scanNetworkSource(_ config: SourceConfig) async throws -> Int {
        guard let db else { return 0 }
        let password = KeychainStore.load(key: "source.\(config.id)") ?? ""
        let found: [Track]
        switch config.kind {
        case .webDav: found = try await WebDavClient(config: config, password: password).walk()
        case .subsonic: found = try await SubsonicClient(config: config, password: password).walk()
        }
        try db.upsert(found)
        reloadFromDb()
        toast(Tr("已扫描远端 \(found.count) 首歌曲", "Scanned \(found.count) remote tracks"))
        return found.count
    }

    func syncWebDav(password: String) async throws -> SyncSummary {
        guard let db else { throw WebDavSync.SyncError.badUrl }
        KeychainStore.save(key: "webdav.sync.password", value: password)
        let summary = try await WebDavSync.sync(
            db: db,
            folderUrl: settings.webDavSyncUrl,
            user: settings.webDavSyncUser,
            password: password
        )
        reloadFromDb()
        return summary
    }

    func currentLastFmConfig() -> LastFmConfig {
        LastFmConfig(
            enabled: settings.lastFmEnabled,
            nowPlaying: settings.lastFmNowPlaying,
            apiKey: settings.lastFmApiKey,
            apiSecret: KeychainStore.load(key: "lastfm.apiSecret") ?? "",
            username: settings.lastFmUsername,
            sessionKey: KeychainStore.load(key: "lastfm.sessionKey") ?? ""
        )
    }

    func loginLastFm(apiKey: String, apiSecret: String, username: String, password: String) async throws {
        let res = try await lastFmClient.authenticate(apiKey: apiKey, apiSecret: apiSecret, username: username, password: password)
        settings.lastFmApiKey = apiKey
        settings.lastFmUsername = res.user
        KeychainStore.save(key: "lastfm.apiSecret", value: apiSecret)
        KeychainStore.save(key: "lastfm.sessionKey", value: res.sessionKey)
        toast(Tr("Last.fm 已登录：\(res.user)", "Signed in to Last.fm: \(res.user)"))
    }

    func flushLastFmQueue(silent: Bool = false) async {
        let res = await lastFmScrobbler.flush(config: currentLastFmConfig())
        lastFmPendingCount = res.remaining
        if !silent {
            if let err = res.error {
                toast(err)
            } else {
                toast(Tr("已补发 \(res.submitted) 条，剩余 \(res.remaining)", "Submitted \(res.submitted), \(res.remaining) pending"))
            }
        }
    }

    func refreshLastFmStats(period: String = "1month") async throws {
        let cfg = currentLastFmConfig()
        guard cfg.hasReadCredentials else { return }
        lastFmStats = try await lastFmClient.fetchStats(apiKey: cfg.apiKey, username: cfg.username, period: period)
    }

    func setSleepMinutes(_ minutes: Int) {
        cancelSleepTimer()
        if minutes <= 0 { return }
        sleepRemainingSeconds = minutes * 60
        sleepTimer = Timer.scheduledTimer(withTimeInterval: 1.0, repeats: true) { [weak self] _ in
            Task { @MainActor [weak self] in
                guard let self, let rem = self.sleepRemainingSeconds else { return }
                if rem <= 1 {
                    self.cancelSleepTimer()
                    self.audio.pause()
                    self.toast(Tr("睡眠定时已停止播放", "Sleep timer paused playback"))
                } else {
                    self.sleepRemainingSeconds = rem - 1
                }
            }
        }
    }

    func setSleepAfterCurrentTrack() {
        cancelSleepTimer()
        sleepStopAfterTrack = true
        queue.sleepStopAfterTrack = true
        toast(Tr("将在本曲结束后停止", "Will stop after this track"))
    }

    func cancelSleepTimer() {
        sleepTimer?.invalidate()
        sleepTimer = nil
        sleepRemainingSeconds = nil
        sleepStopAfterTrack = false
        queue.sleepStopAfterTrack = false
    }

    var activePluginTheme: PluginSkinTheme? {
        guard !settings.activePluginThemeId.isEmpty else { return nil }
        return pluginManager.allThemes.first { $0.id == settings.activePluginThemeId }
    }

    func localStats(for range: LocalStatsRange) -> LocalStatsSnapshot {
        guard let db else {
            return LocalStatsSnapshot(range: range, periodPlays: 0, periodMs: 0, uniqueTracks: 0, uniqueArtists: 0, activeDays: 0, allTimePlays: 0, allTimeMs: 0, topArtists: [], topSongs: [], topAlbums: [], topGenres: [])
        }
        return LocalStats.build(db: db, range: range)
    }

    func stats(for range: StatsRange) -> (plays: Int, listenedMs: Int64, topTracks: [PlayStat], topArtists: [PlayStat], topAlbums: [PlayStat]) {
        guard let db else { return (0, 0, [], [], []) }
        let since = range.sinceMs
        let tot = (try? db.totals(since: since)) ?? (plays: 0, listenedMs: 0)
        let tt = (try? db.topPlayed(column: "title", since: since, limit: 10)) ?? []
        let ta = (try? db.topPlayed(column: "artist", since: since, limit: 10)) ?? []
        let tal = (try? db.topPlayed(column: "album", since: since, limit: 10)) ?? []
        return (tot.plays, tot.listenedMs, tt, ta, tal)
    }

    func songCount(_ n: Int) -> String {
        Tr("\(n) 首歌曲", n == 1 ? "1 song" : "\(n) songs")
    }

    // MARK: - Phase 3: Online Covers, Loudness, Cast, Catalog, Updates

    func loadArtwork(for track: Track) async -> UIImage? {
        if let cached = ArtworkCache.shared.cached(for: track.uri) { return cached }
        if let pid = MediaLibraryUri.parse(track.uri) {
            let img = await Task.detached(priority: .utility) {
                MediaLibrarySync.artwork(forPersistentId: pid)
            }.value
            if let img {
                ArtworkCache.shared.store(img, for: track.uri)
                return img
            }
        } else if SourceUri.isRemote(track.uri) {
            if let img = await remoteCache.fetchCover(for: track, sources: settings.networkSources) {
                ArtworkCache.shared.store(img, for: track.uri)
                return img
            }
        } else if let local = await ArtworkCache.shared.load(for: track) {
            return local
        }
        if settings.onlineCoversEnabled {
            if let urlStr = await pluginManager.findCoverUrl(track: track),
               let url = URL(string: urlStr),
               let scheme = url.scheme?.lowercased(), scheme == "https" || scheme == "http",
               let (data, _) = try? await URLSession.shared.data(from: url),
               let img = UIImage(data: data) {
                ArtworkCache.shared.store(img, for: track.uri)
                return img
            }
            let caches = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
            let coverDir = caches.appendingPathComponent("online-covers", isDirectory: true)
            if let data = await OnlineCovers.shared.find(track: track, cacheFolder: coverDir),
               let img = UIImage(data: data) {
                ArtworkCache.shared.store(img, for: track.uri)
                return img
            }
        }
        return nil
    }

    func measureLibraryLoudness() async {
        guard let db, !isMeasuringLoudness else { return }
        let localTracks = tracks.filter { $0.uri.hasPrefix("file://") }
        guard !localTracks.isEmpty else {
            toast(Tr("没有可测量的本地歌曲", "No local tracks to measure"))
            return
        }
        isMeasuringLoudness = true
        defer {
            isMeasuringLoudness = false
            scanningText = nil
        }

        let byAlbum = Dictionary(grouping: localTracks) { $0.displayAlbum }
        var doneCount = 0
        var albumUpdates: [(ids: [Int64], gain: Double, peak: Double)] = []
        var trackUpdates: [(id: Int64, gain: Double, peak: Double)] = []

        for (_, group) in byAlbum {
            var albumMeters: [LoudnessMeter] = []
            var albumIds: [Int64] = []
            var albumPeak = 0.0
            for t in group {
                doneCount += 1
                scanningText = Tr("测量响度 \(doneCount)/\(localTracks.count)…", "Measuring loudness \(doneCount)/\(localTracks.count)…")
                let access = fileDesk.access
                let meterOpt: LoudnessMeter? = try? await FileDesk.background {
                    try access.use([t]) {
                        let source = try SongReader(t, channels: min(2, max(1, t.channels)))
                        let meter = LoudnessMeter(rate: source.decoder.outputRate, channels: source.decoder.outputChannels)
                        var x = [Float](repeating: 0, count: 16384)
                        while true {
                            let n = try source.read(&x)
                            if n == 0 { return meter }
                            meter.add(x, size: n)
                        }
                    }
                }

                if let m = meterOpt, let lufs = LoudnessMeter.integrated([m]) {
                    let gain = LoudnessMeter.targetLufs - lufs
                    trackUpdates.append((t.id, gain, m.peak))
                    albumMeters.append(m)
                    albumIds.append(t.id)
                    albumPeak = max(albumPeak, m.peak)
                }
            }
            if !albumMeters.isEmpty, let albLufs = LoudnessMeter.integrated(albumMeters) {
                albumUpdates.append((albumIds, LoudnessMeter.targetLufs - albLufs, albumPeak))
            }
        }

        for u in trackUpdates { try? db.setGain(id: u.id, gain: u.gain, peak: u.peak) }
        for a in albumUpdates { try? db.setAlbumGain(ids: a.ids, gain: a.gain, peak: a.peak) }
        reloadFromDb()
        toast(Tr("已完成 \(trackUpdates.count) 首响度测量", "Measured loudness for \(trackUpdates.count) tracks"))
    }

    func discoverDlnaDevices() async {
        isDiscoveringCast = true
        defer { isDiscoveringCast = false }
        let devices = await DlnaCaster.discover(timeoutMs: 2500)
        castDevices = devices
        if devices.isEmpty {
            toast(Tr("局域网未发现 DLNA 设备", "No DLNA devices found on LAN"))
        }
    }

    func castCurrentToDlna(_ device: CastDevice) async {
        guard let track = currentTrack else {
            toast(Tr("请先选择一首歌曲", "Select a track first"))
            return
        }
        do {
            let fileUrl: URL
            if let pid = MediaLibraryUri.parse(track.uri) {
                switch MediaLibrarySync.resolvePlaybackTarget(persistentId: pid) {
                case .localAsset(let assetUrl, _):
                    fileUrl = try await MediaLibraryAudioCache.shared.resolveLocalFile(persistentId: pid, assetUrl: assetUrl)
                case .systemMusicPlayer:
                    toast(Tr("受版权保护的 Apple Music 曲目不支持 DLNA 投送，请使用 AirPlay 2", "Protected Apple Music tracks cannot cast via DLNA; use AirPlay 2"))
                    return
                case .missing:
                    toast(Tr("系统媒体库中未找到此歌曲", "Track not found in System Media Library"))
                    return
                }
            } else if SourceUri.isRemote(track.uri) {
                fileUrl = try await remoteCache.resolveLocalFile(for: track, sources: settings.networkSources)
            } else if let u = URL(string: track.uri), u.isFileURL {
                fileUrl = u
            } else {
                return
            }
            let urlStr = try await castServer.setTrack(fileUrl: fileUrl)
            try await DlnaCaster.castTrack(device: device, mediaUrl: urlStr, track: track)
            activeCastDevice = device
            audio.pause()
            toast(Tr("已投送到 \(device.name)", "Casting to \(device.name)"))
        } catch {
            ErrorLog.shared.record("DLNA", error.localizedDescription)
            toast(Tr("投送失败：\(error.localizedDescription)", "Cast failed: \(error.localizedDescription)"))
        }
    }

    func dlnaPause() async {
        guard let dev = activeCastDevice else { return }
        try? await DlnaCaster.pause(device: dev)
    }

    func dlnaResume() async {
        guard let dev = activeCastDevice else { return }
        try? await DlnaCaster.resume(device: dev)
    }

    func dlnaStop() async {
        guard let dev = activeCastDevice else { return }
        try? await DlnaCaster.stop(device: dev)
        activeCastDevice = nil
        castServer.stop()
    }

    func fetchPluginCatalog() async {
        do {
            catalogEntries = try await PluginCatalog.fetch()
        } catch {
            toast(error.localizedDescription)
        }
    }

    func installCatalogPlugin(_ entry: PluginCatalogEntry) async {
        do {
            let zipData = try await PluginCatalog.downloadZip(urlString: entry.downloadUrl)
            let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("op-cat-\(entry.id).zip")
            try zipData.write(to: tmp, options: .atomic)
            pluginManager.beginInstall(zipUrl: tmp)
            try? FileManager.default.removeItem(at: tmp)
        } catch {
            toast(error.localizedDescription)
        }
    }

    func checkForUpdates(automatic: Bool = false) async {
        let current = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "1.9.2"
        if !automatic {
            updateStatusMessage = Tr("正在检查更新…", "Checking for updates…")
        }
        do {
            let rel = try await Updates.find(ending: "-ios-arm64-unsigned.ipa")
            if Updates.isNewer(rel.version, than: current) {
                latestRelease = rel
                updateStatusMessage = Tr("发现新版本 \(rel.version)（当前 \(current)）", "New version \(rel.version) available (current \(current))")
                if automatic && rel.version != settings.ignoredUpdateVersion {
                    promptedUpdateRelease = rel
                }
            } else if !automatic {
                latestRelease = nil
                updateStatusMessage = Tr("已是最新版本 (\(current))", "Up to date (\(current))")
            }
        } catch {
            if !automatic {
                updateStatusMessage = error.localizedDescription
            }
        }
    }

    func ignoreUpdate(version: String) {
        settings.ignoredUpdateVersion = version
        promptedUpdateRelease = nil
    }

    func toast(_ message: String) {
        toastTask?.cancel()
        toastMessage = message
        toastTask = Task {
            try? await Task.sleep(nanoseconds: 2_200_000_000)
            if !Task.isCancelled { toastMessage = nil }
        }
    }
}
