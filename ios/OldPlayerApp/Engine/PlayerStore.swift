import Combine
import Foundation
import OldPlayerCore
import SwiftUI

struct AlbumGroup: Identifiable, Hashable {
    let id: String
    let title: String
    let subtitle: String
    let coverTrack: Track
    let tracks: [Track]
}

enum LibrarySection: String, CaseIterable, Identifiable {
    case playlists, artists, songs, albums, genres, recentAdded, recentPlayed, favorites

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
    let settings = AppSettings()
    let audio = AudioEngineController()
    let queue = PlaybackQueue()
    private let scanner = LibraryScanner()
    private var db: LibraryDb?

    @Published private(set) var tracks: [Track] = []
    @Published private(set) var playlists: [Playlist] = []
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
    @Published var searchQuery: String = ""
    @Published var scanningText: String? = nil
    @Published var toastMessage: String? = nil
    @Published var showSettingsSheet: Bool = false
    @Published var showFolderImporter: Bool = false
    @Published var showFileImporter: Bool = false
    @Published var sleepRemainingSeconds: Int? = nil
    @Published var sleepStopAfterTrack: Bool = false

    let vizBook: VizBook
    let eqPresets: [EqPreset]

    private var sleepTimer: Timer?
    private var toastTask: Task<Void, Never>?
    private var lyricsTask: Task<Void, Never>?

    init() {
        self.vizBook = Self.loadVizBook()
        self.eqPresets = Self.loadEqPresets()

        let dbUrl = LibraryScanner.documentsDirectory().appendingPathComponent("library.db")
        self.db = try? LibraryDb(path: dbUrl.path)

        queue.shuffle = settings.shuffle
        queue.repeatMode = settings.repeatMode
        shuffle = settings.shuffle
        repeatMode = settings.repeatMode

        audio.applyEq(enabled: settings.eqEnabled, preampDb: settings.eqPreampDb, gainsDb: settings.eqGains)
        audio.applySpeed(settings.playbackSpeed)
        audio.applyVolume(settings.volume)

        wireAudioCallbacks()
        reloadFromDb()
        restoreLastQueue()

        Task { await rescan(force: false) }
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
        audio.onStateChange = { [weak self] st in
            self?.playbackState = st
        }
        audio.onProgress = { [weak self] pos, dur in
            guard let self else { return }
            self.positionMs = pos
            self.durationMs = dur
            if pos > 0 { self.settings.lastPositionMs = pos }
        }
        audio.onTrackFinished = { [weak self] in
            guard let self else { return }
            if let next = self.queue.advance(manual: false) {
                self.startEntry(next, startMs: 0)
            } else {
                self.sleepStopAfterTrack = self.queue.sleepStopAfterTrack
                self.audio.stop()
                self.toast(Tr("队列已播完", "End of queue"))
            }
        }
        audio.onGaplessTransition = { [weak self] track in
            guard let self else { return }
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
            guard let self, let idx = self.queue.peekNextIndex(manual: false) else { return nil }
            return self.queue.items[idx].track
        }
        audio.onScrobble = { [weak self] track, listenedMs in
            guard let self, let db = self.db else { return }
            try? db.recordPlay(id: track.id, listenedMs: listenedMs)
            self.reloadFromDb()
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
            }
        }
    }

    // MARK: - Computed Helpers

    var currentVizPreset: VizPreset? {
        vizBook.presets.first { $0.id == settings.vizPresetId } ?? vizBook.presets.first
    }

    var progress: Double {
        guard durationMs > 0 else { return 0 }
        return min(1.0, max(0.0, Double(positionMs) / Double(durationMs)))
    }

    var filteredTracks: [Track] {
        let q = searchQuery.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let sorted = sortTracks(tracks, by: settings.sortOrder)
        if q.isEmpty { return sorted }
        return sorted.filter {
            $0.displayTitle.lowercased().contains(q)
                || $0.displayArtist.lowercased().contains(q)
                || $0.displayAlbum.lowercased().contains(q)
        }
    }

    var sleepText: String {
        if sleepStopAfterTrack { return Tr("播完这首停止", "After current track") }
        guard let sec = sleepRemainingSeconds, sec > 0 else { return Tr("关闭", "Off") }
        let m = sec / 60
        let s = sec % 60
        return String(format: "%d:%02d", m, s)
    }

    private func sortTracks(_ list: [Track], by order: OldPlayerCore.SortOrder) -> [Track] {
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

    func play(tracks list: [Track], startIndex: Int = 0) {
        guard !list.isEmpty else { return }
        queue.setQueue(list, startIndex: startIndex)
        syncQueuePublished()
        if let entry = queue.current {
            startEntry(entry, startMs: 0)
        }
    }

    func playEntry(_ entry: QueueEntry) {
        if let e = queue.playEntry(key: entry.key) {
            syncQueuePublished()
            startEntry(e, startMs: 0)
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
        guard let next = queue.advance(manual: true) else { return }
        syncQueuePublished()
        startEntry(next, startMs: 0)
    }

    func previousTrack() {
        if positionMs > 3000 {
            seek(toMs: 0)
            return
        }
        guard let prev = queue.stepBack() else { return }
        syncQueuePublished()
        startEntry(prev, startMs: 0)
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
    }

    func cycleRepeat() {
        repeatMode = repeatMode.next
        queue.repeatMode = repeatMode
        settings.repeatMode = repeatMode
    }

    func setVolume(_ value: Float) {
        let v = min(1.0, max(0.0, value))
        settings.volume = v
        audio.applyVolume(v)
    }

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

    private func startEntry(_ entry: QueueEntry, startMs: Int64) {
        currentTrack = entry.track
        currentKey = entry.key
        durationMs = max(1, entry.track.durationMs)
        positionMs = startMs
        loadLyrics(for: entry.track)
        persistQueueState()
        if !audio.play(track: entry.track, startMs: startMs, replayGainMode: settings.replayGainMode) {
            toast(Tr("无法播放此文件", "Unable to play this file"))
        }
    }

    private func syncQueuePublished() {
        queueItems = queue.items
        currentKey = queue.current?.key
    }

    private func persistQueueState() {
        settings.lastQueueUris = queue.serializedUris()
        settings.lastQueueIndex = queue.currentIndex ?? 0
        settings.lastPositionMs = positionMs
    }

    private func restoreLastQueue() {
        let uris = settings.lastQueueUris
        guard !uris.isEmpty else { return }
        let byUri = Dictionary(grouping: tracks, by: \.uri).compactMapValues(\.first)
        queue.restore(uris: uris, currentIndex: settings.lastQueueIndex, tracksByUri: byUri)
        syncQueuePublished()
        if let cur = queue.current {
            currentTrack = cur.track
            durationMs = max(1, cur.track.durationMs)
            positionMs = min(max(0, settings.lastPositionMs), max(0, durationMs - 1000))
            loadLyrics(for: cur.track)
        }
    }

    // MARK: - Library & File Import

    func reloadFromDb() {
        guard let db else { return }
        let loaded = (try? db.allTracks()) ?? []
        tracks = loaded
        playlists = (try? db.allPlaylists()) ?? []
        recentTracks = (try? db.recent(limit: 100)) ?? []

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
    }

    func rescan(force: Bool) async {
        guard let db else { return }
        scanningText = Tr("正在扫描音乐…", "Scanning music…")
        let roots = resolveBookmarkUrls()
        let report = await scanner.scan(db: db, extraRoots: roots, forceRescan: force)
        scanningText = nil
        reloadFromDb()
        if report.addedOrUpdated > 0 || report.removed > 0 || force {
            toast(Tr("已更新 \(report.addedOrUpdated) 首歌曲", "Updated \(report.addedOrUpdated) tracks"))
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
        let docs = LibraryScanner.documentsDirectory()
        let target = docs.appendingPathComponent(url.lastPathComponent)
        let scoped = url.startAccessingSecurityScopedResource()
        defer { if scoped { url.stopAccessingSecurityScopedResource() } }
        if !FileManager.default.fileExists(atPath: target.path) {
            try? FileManager.default.copyItem(at: url, to: target)
        }
        Task {
            await rescan(force: false)
            if let match = tracks.first(where: { URL(string: $0.uri)?.lastPathComponent == target.lastPathComponent }) {
                play(tracks: [match], startIndex: 0)
            }
        }
    }

    func removeImportedFolder(at index: Int) {
        guard index >= 0 && index < settings.importedBookmarks.count else { return }
        settings.importedBookmarks.remove(at: index)
        Task { await rescan(force: false) }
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

    func adjustLyricOffset(by deltaMs: Int) {
        guard var track = currentTrack, let db else { return }
        track.lyricOffsetMs += deltaMs
        try? db.setLyricOffset(id: track.id, offsetMs: track.lyricOffsetMs)
        currentTrack = track
        reloadFromDb()
        let sign = track.lyricOffsetMs >= 0 ? "+" : ""
        toast(Tr("歌词偏移：\(sign)\(track.lyricOffsetMs) ms", "Lyric offset: \(sign)\(track.lyricOffsetMs) ms"))
    }

    private func loadLyrics(for track: Track) {
        lyricsTask?.cancel()
        lyrics = .empty
        let allowOnline = settings.onlineLyricsEnabled
        lyricsTask = Task {
            let doc = await LyricsLoader.load(for: track, allowOnline: allowOnline)
            if !Task.isCancelled && self.currentTrack?.id == track.id {
                self.lyrics = doc
            }
        }
    }

    func createPlaylist(name: String, tracks initial: [Track] = []) {
        guard let db else { return }
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        if let pid = try? db.createPlaylist(name: trimmed) {
            if !initial.isEmpty {
                try? db.setPlaylistTracks(playlistId: pid, trackIds: initial.map(\.id))
            }
            reloadFromDb()
            toast(Tr("已创建播放列表：\(trimmed)", "Created playlist: \(trimmed)"))
        }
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
        audio.applySpeed(speed)
    }

    func stepVizPreset(by delta: Int) {
        guard !vizBook.presets.isEmpty else { return }
        let idx = vizBook.presets.firstIndex { $0.id == settings.vizPresetId } ?? 0
        let next = (idx + delta + vizBook.presets.count) % vizBook.presets.count
        settings.vizPresetId = vizBook.presets[next].id
        toast(vizBook.presets[next].fullName)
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

    func toast(_ message: String) {
        toastTask?.cancel()
        toastMessage = message
        toastTask = Task {
            try? await Task.sleep(nanoseconds: 2_200_000_000)
            if !Task.isCancelled { toastMessage = nil }
        }
    }
}
