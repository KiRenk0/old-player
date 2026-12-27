import Foundation
import OldPlayerCore

/// Persisted iOS settings using `UserDefaults`. Online features default to OFF.
@MainActor
final class AppSettings: ObservableObject {
    private let defaults = UserDefaults.standard

    @Published var skin: SkinId {
        didSet { defaults.set(skin.rawValue, forKey: Keys.skin) }
    }
    @Published var isEnglish: Bool {
        didSet {
            AppLang.isEnglish = isEnglish
            defaults.set(isEnglish, forKey: Keys.english)
        }
    }
    @Published var vizPresetId: String {
        didSet { defaults.set(vizPresetId, forKey: Keys.vizPresetId) }
    }
    @Published var vizLowRes: Bool {
        didSet { defaults.set(vizLowRes, forKey: Keys.vizLowRes) }
    }
    @Published var eqEnabled: Bool {
        didSet { defaults.set(eqEnabled, forKey: Keys.eqEnabled) }
    }
    @Published var eqPresetId: String {
        didSet { defaults.set(eqPresetId, forKey: Keys.eqPresetId) }
    }
    @Published var eqPreampDb: Double {
        didSet { defaults.set(eqPreampDb, forKey: Keys.eqPreampDb) }
    }
    @Published var eqGains: [Double] {
        didSet { defaults.set(eqGains, forKey: Keys.eqGains) }
    }
    @Published var replayGainMode: ReplayGainMode {
        didSet { defaults.set(replayGainMode.rawValue, forKey: Keys.replayGainMode) }
    }
    @Published var replayGainPreampDb: Double {
        didSet { defaults.set(replayGainPreampDb, forKey: Keys.replayGainPreampDb) }
    }
    @Published var activePluginThemeId: String {
        didSet { defaults.set(activePluginThemeId, forKey: Keys.activePluginThemeId) }
    }
    @Published var playbackSpeed: Double {
        didSet { defaults.set(playbackSpeed, forKey: Keys.playbackSpeed) }
    }
    @Published var smartMix: Bool {
        didSet { defaults.set(smartMix, forKey: "op.smartMix") }
    }
    @Published var crossfadeSeconds: Double {
        didSet { defaults.set(crossfadeSeconds, forKey: Keys.crossfadeSeconds) }
    }
    @Published var volume: Float {
        didSet { defaults.set(volume, forKey: Keys.volume) }
    }
    @Published var wheelClicks: Bool {
        didSet { defaults.set(wheelClicks, forKey: Keys.wheelClicks) }
    }
    @Published var wheelHapticIntensity: Double {
        didSet { defaults.set(wheelHapticIntensity, forKey: Keys.wheelHapticIntensity) }
    }
    /// Strictly OFF by default (rule: no automatic network calls without user opt-in).
    @Published var onlineLyricsEnabled: Bool {
        didSet { defaults.set(onlineLyricsEnabled, forKey: Keys.onlineLyricsEnabled) }
    }
    @Published var onlineCoversEnabled: Bool {
        didSet { defaults.set(onlineCoversEnabled, forKey: Keys.onlineCoversEnabled) }
    }
    @Published var parametricEqEnabled: Bool {
        didSet { defaults.set(parametricEqEnabled, forKey: Keys.parametricEqEnabled) }
    }
    @Published var parametricEqText: String {
        didSet { defaults.set(parametricEqText, forKey: Keys.parametricEqText) }
    }
    @Published var networkSources: [SourceConfig] {
        didSet {
            if let data = try? JSONEncoder().encode(networkSources) {
                defaults.set(data, forKey: Keys.networkSources)
            }
        }
    }
    @Published var webDavSyncUrl: String {
        didSet { defaults.set(webDavSyncUrl, forKey: Keys.webDavSyncUrl) }
    }
    @Published var webDavSyncUser: String {
        didSet { defaults.set(webDavSyncUser, forKey: Keys.webDavSyncUser) }
    }
    @Published var lastFmEnabled: Bool {
        didSet { defaults.set(lastFmEnabled, forKey: Keys.lastFmEnabled) }
    }
    @Published var lastFmNowPlaying: Bool {
        didSet { defaults.set(lastFmNowPlaying, forKey: Keys.lastFmNowPlaying) }
    }
    @Published var lastFmApiKey: String {
        didSet { defaults.set(lastFmApiKey, forKey: Keys.lastFmApiKey) }
    }
    @Published var lastFmUsername: String {
        didSet { defaults.set(lastFmUsername, forKey: Keys.lastFmUsername) }
    }
    @Published var sortOrder: OldPlayerCore.SortOrder {
        didSet { defaults.set(sortOrder.rawValue, forKey: Keys.sortOrder) }
    }
    @Published var importedBookmarks: [Data] {
        didSet { defaults.set(importedBookmarks, forKey: Keys.importedBookmarks) }
    }
    /// How names are split and what is hidden.
    @Published var libraryRules: LibraryRules {
        didSet {
            if let data = try? JSONEncoder().encode(libraryRules) {
                defaults.set(data, forKey: Keys.libraryRules)
            }
        }
    }
    /// Text that heads each group of a song list, in title formatting; empty for none.
    @Published var songGrouping: String {
        didSet { defaults.set(songGrouping, forKey: Keys.songGrouping) }
    }
    /// What stands below the title of a song, in title formatting; empty for artist and album.
    @Published var songLine: String {
        didSet { defaults.set(songLine, forKey: Keys.songLine) }
    }
    @Published var filtersOpen: Bool {
        didSet { defaults.set(filtersOpen, forKey: Keys.filtersOpen) }
    }
    @Published var filterFacets: [Facet] {
        didSet { defaults.set(filterFacets.map(\.rawValue), forKey: Keys.filterFacets) }
    }
    /// Whether an open playlist shows the others as tabs above it.
    @Published var playlistTabs: Bool {
        didSet { defaults.set(playlistTabs, forKey: Keys.playlistTabs) }
    }
    /// The set aside queue in use; 0 for one without a name.
    @Published var queueSlot: Int64 {
        didSet { defaults.set(NSNumber(value: queueSlot), forKey: Keys.queueSlot) }
    }
    /// Strictly OFF by default until the user explicitly enables System Media Library sync.
    @Published var mediaLibrarySyncEnabled: Bool {
        didSet { defaults.set(mediaLibrarySyncEnabled, forKey: Keys.mediaLibrarySyncEnabled) }
    }
    @Published var includeCloudMediaItems: Bool {
        didSet { defaults.set(includeCloudMediaItems, forKey: Keys.includeCloudMediaItems) }
    }
    @Published var syncMediaLibraryPlaylists: Bool {
        didSet { defaults.set(syncMediaLibraryPlaylists, forKey: Keys.syncMediaLibraryPlaylists) }
    }
    /// Strictly OFF by default (rule: no automatic network calls without user opt-in).
    @Published var autoCheckUpdates: Bool {
        didSet { defaults.set(autoCheckUpdates, forKey: Keys.autoCheckUpdates) }
    }
    // Stage 5 UI features: all off / classic defaults.
    @Published var meterMode: String {
        didSet { defaults.set(meterMode, forKey: "op.meterMode") }
    }
    @Published var waveformSeek: Bool {
        didSet { defaults.set(waveformSeek, forKey: "op.waveformSeek") }
    }
    @Published var wmpLayoutJson: String {
        didSet { defaults.set(wmpLayoutJson, forKey: "op.wmpLayoutJson") }
    }
    @Published var lookPrefsJson: String {
        didSet { defaults.set(lookPrefsJson, forKey: "op.lookPrefsJson") }
    }
    @Published var songMenuJson: String {
        didSet { defaults.set(songMenuJson, forKey: "op.songMenuJson") }
    }
    // Stage 6 Networking & Connect: strictly off by default.
    @Published var radioStationsJson: String {
        didSet { defaults.set(radioStationsJson, forKey: "op.radioStationsJson") }
    }
    @Published var podcastFeedsJson: String {
        didSet { defaults.set(podcastFeedsJson, forKey: "op.podcastFeedsJson") }
    }
    @Published var upnpRendererEnabled: Bool {
        didSet { defaults.set(upnpRendererEnabled, forKey: "op.upnpRendererEnabled") }
    }
    @Published var lanRemoteEnabled: Bool {
        didSet { defaults.set(lanRemoteEnabled, forKey: "op.lanRemoteEnabled") }
    }
    @Published var lanShareLibrary: Bool {
        didSet { defaults.set(lanShareLibrary, forKey: "op.lanShareLibrary") }
    }
    @Published var listenBrainzEnabled: Bool {
        didSet { defaults.set(listenBrainzEnabled, forKey: "op.listenBrainzEnabled") }
    }
    @Published var listenBrainzUser: String {
        didSet { defaults.set(listenBrainzUser, forKey: "op.listenBrainzUser") }
    }
    @Published var auv3ChainJson: String {
        didSet { defaults.set(auv3ChainJson, forKey: "op.auv3ChainJson") }
    }
    @Published var showReading: Bool {
        didSet { defaults.set(showReading, forKey: "op.showReading") }
    }
    @Published var showTranslation: Bool {
        didSet { defaults.set(showTranslation, forKey: "op.showTranslation") }
    }
    /// Pinyin under Chinese lyrics. Unless chosen, only for people who use the player in English.
    @Published var chineseReading: Bool {
        didSet { defaults.set(chineseReading, forKey: "op.chineseReading") }
    }
    @Published var autoCarMode: Bool {
        didSet { defaults.set(autoCarMode, forKey: Keys.autoCarMode) }
    }
    @Published var singVocalLevel: Float {
        didSet { defaults.set(singVocalLevel, forKey: Keys.singVocalLevel) }
    }
    /// The chain as `EffectBook` writes it, and the presets as `SoundPreset` does.
    @Published var effects: String {
        didSet { defaults.set(effects, forKey: Keys.effects) }
    }
    @Published var soundPresets: String {
        didSet { defaults.set(soundPresets, forKey: Keys.soundPresets) }
    }
    @Published var pitchSemitones: Double {
        didSet { defaults.set(pitchSemitones, forKey: Keys.pitchSemitones) }
    }
    @Published var fadeMs: Int {
        didSet { defaults.set(fadeMs, forKey: Keys.fadeMs) }
    }
    @Published var smartCrossfade: Bool {
        didSet { defaults.set(smartCrossfade, forKey: Keys.smartCrossfade) }
    }
    @Published var skipSilence: Bool {
        didSet { defaults.set(skipSilence, forKey: Keys.skipSilence) }
    }
    /// What the volume control reaches at its end, from 0.1 to 1.
    @Published var volumeLimit: Double {
        didSet { defaults.set(volumeLimit, forKey: Keys.volumeLimit) }
    }
    /// Whether the song marked in a list is played next.
    @Published var followCursor: Bool {
        didSet { defaults.set(followCursor, forKey: Keys.followCursor) }
    }
    @Published var rememberPlaces: PlaceMemory {
        didSet { defaults.set(rememberPlaces.rawValue, forKey: Keys.rememberPlaces) }
    }
    /// Names of the presets that come with an output device, by its id.
    @Published var deviceSounds: [String: String] {
        didSet { defaults.set(deviceSounds, forKey: Keys.deviceSounds) }
    }
    var soundDevice: String {
        get { defaults.string(forKey: Keys.soundDevice) ?? "" }
        set { defaults.set(newValue, forKey: Keys.soundDevice) }
    }

    /// What headsets, cars and the lock screen are told; see `SessionWords`.
    @Published var sessionWords: SessionWords {
        didSet { defaults.set(sessionWords.rawValue, forKey: Keys.sessionWords) }
    }
    @Published var liveLyrics: Bool {
        didSet { defaults.set(liveLyrics, forKey: Keys.liveLyrics) }
    }
    var lyricLook: LyricLook {
        get {
            var look = LyricLook()
            func on(_ key: String, _ usual: Bool) -> Bool { defaults.object(forKey: key) as? Bool ?? usual }
            look.scale = min(2.5, max(0.5, defaults.object(forKey: Keys.lyricScale) as? Double ?? 1))
            look.spacing = min(4, max(0.3, defaults.object(forKey: Keys.lyricSpacing) as? Double ?? 1))
            look.font = defaults.string(forKey: Keys.lyricFont) ?? ""
            look.centered = on(Keys.lyricCentered, false)
            look.blur = on(Keys.lyricBlur, true)
            look.glow = on(Keys.lyricGlow, true)
            look.translation = showTranslation
            look.roman = showReading
            return look
        }
        set {
            defaults.set(newValue.scale, forKey: Keys.lyricScale)
            defaults.set(newValue.spacing, forKey: Keys.lyricSpacing)
            defaults.set(newValue.font, forKey: Keys.lyricFont)
            defaults.set(newValue.centered, forKey: Keys.lyricCentered)
            defaults.set(newValue.blur, forKey: Keys.lyricBlur)
            defaults.set(newValue.glow, forKey: Keys.lyricGlow)
            if showTranslation != newValue.translation { showTranslation = newValue.translation }
            if showReading != newValue.roman { showReading = newValue.roman }
        }
    }

    var ignoredUpdateVersion: String {
        get { defaults.string(forKey: Keys.ignoredUpdateVersion) ?? "" }
        set { defaults.set(newValue, forKey: Keys.ignoredUpdateVersion) }
    }

    var lastQueueUris: [String] {
        get { defaults.stringArray(forKey: Keys.lastQueueUris) ?? [] }
        set { defaults.set(newValue, forKey: Keys.lastQueueUris) }
    }
    var lastQueueIndex: Int {
        get { defaults.integer(forKey: Keys.lastQueueIndex) }
        set { defaults.set(newValue, forKey: Keys.lastQueueIndex) }
    }
    var lastPositionMs: Int64 {
        get { Int64(defaults.integer(forKey: Keys.lastPositionMs)) }
        set { defaults.set(Int(newValue), forKey: Keys.lastPositionMs) }
    }
    var shuffle: Bool {
        get { defaults.bool(forKey: Keys.shuffle) }
        set { defaults.set(newValue, forKey: Keys.shuffle) }
    }
    var repeatMode: RepeatMode {
        get { RepeatMode(rawValue: defaults.string(forKey: Keys.repeatMode) ?? "") ?? .off }
        set { defaults.set(newValue.rawValue, forKey: Keys.repeatMode) }
    }

    private enum Keys {
        static let skin = "op.skin"
        static let english = "op.english"
        static let vizPresetId = "op.vizPresetId"
        static let vizLowRes = "op.vizLowRes"
        static let eqEnabled = "op.eqEnabled"
        static let eqPresetId = "op.eqPresetId"
        static let eqPreampDb = "op.eqPreampDb"
        static let eqGains = "op.eqGains"
        static let replayGainMode = "op.replayGainMode"
        static let replayGainPreampDb = "op.replayGainPreampDb"
        static let activePluginThemeId = "op.activePluginThemeId"
        static let playbackSpeed = "op.playbackSpeed"
        static let crossfadeSeconds = "op.crossfadeSeconds"
        static let volume = "op.volume"
        static let wheelClicks = "op.wheelClicks"
        static let wheelHapticIntensity = "op.wheelHapticIntensity"
        static let onlineLyricsEnabled = "op.onlineLyricsEnabled"
        static let onlineCoversEnabled = "op.onlineCoversEnabled"
        static let parametricEqEnabled = "op.parametricEqEnabled"
        static let parametricEqText = "op.parametricEqText"
        static let networkSources = "op.networkSources"
        static let webDavSyncUrl = "op.webDavSyncUrl"
        static let webDavSyncUser = "op.webDavSyncUser"
        static let lastFmEnabled = "op.lastFmEnabled"
        static let lastFmNowPlaying = "op.lastFmNowPlaying"
        static let lastFmApiKey = "op.lastFmApiKey"
        static let lastFmUsername = "op.lastFmUsername"
        static let sortOrder = "op.sortOrder"
        static let libraryRules = "op.libraryRules"
        static let songGrouping = "op.songGrouping"
        static let songLine = "op.songLine"
        static let filtersOpen = "op.filtersOpen"
        static let filterFacets = "op.filterFacets"
        static let playlistTabs = "op.playlistTabs"
        static let queueSlot = "op.queueSlot"
        static let importedBookmarks = "op.importedBookmarks"
        static let mediaLibrarySyncEnabled = "op.mediaLibrarySyncEnabled"
        static let includeCloudMediaItems = "op.includeCloudMediaItems"
        static let syncMediaLibraryPlaylists = "op.syncMediaLibraryPlaylists"
        static let autoCheckUpdates = "op.autoCheckUpdates"
        static let autoCarMode = "op.autoCarMode"
        static let singVocalLevel = "op.singVocalLevel"
        static let effects = "op.effects"
        static let soundPresets = "op.soundPresets"
        static let pitchSemitones = "op.pitchSemitones"
        static let fadeMs = "op.fadeMs"
        static let smartCrossfade = "op.smartCrossfade"
        static let skipSilence = "op.skipSilence"
        static let volumeLimit = "op.volumeLimit"
        static let followCursor = "op.followCursor"
        static let rememberPlaces = "op.rememberPlaces"
        static let deviceSounds = "op.deviceSounds"
        static let soundDevice = "op.soundDevice"
        static let sessionWords = "op.sessionWords"
        static let liveLyrics = "op.liveLyrics"
        static let lyricScale = "op.lyricScale"
        static let lyricSpacing = "op.lyricSpacing"
        static let lyricFont = "op.lyricFont"
        static let lyricCentered = "op.lyricCentered"
        static let lyricBlur = "op.lyricBlur"
        static let lyricGlow = "op.lyricGlow"
        static let ignoredUpdateVersion = "op.ignoredUpdateVersion"
        static let lastQueueUris = "op.lastQueueUris"
        static let lastQueueIndex = "op.lastQueueIndex"
        static let lastPositionMs = "op.lastPositionMs"
        static let shuffle = "op.shuffle"
        static let repeatMode = "op.repeatMode"
    }

    init() {
        let english = defaults.object(forKey: Keys.english) as? Bool ?? !(Locale.preferredLanguages.first?.hasPrefix("zh") ?? true)
        AppLang.isEnglish = english
        self.isEnglish = english
        self.skin = SkinId(rawValue: defaults.string(forKey: Keys.skin) ?? "") ?? .iphone
        self.vizPresetId = defaults.string(forKey: Keys.vizPresetId) ?? "alchemy"
        self.vizLowRes = defaults.bool(forKey: Keys.vizLowRes)
        self.eqEnabled = defaults.bool(forKey: Keys.eqEnabled)
        self.eqPresetId = defaults.string(forKey: Keys.eqPresetId) ?? "flat"
        self.eqPreampDb = defaults.double(forKey: Keys.eqPreampDb)
        let savedGains = (defaults.array(forKey: Keys.eqGains) as? [Double]) ?? []
        self.eqGains = savedGains.count == Equalizer.bands ? savedGains : [Double](repeating: 0.0, count: Equalizer.bands)
        self.replayGainMode = ReplayGainMode(rawValue: defaults.string(forKey: Keys.replayGainMode) ?? "") ?? .off
        self.replayGainPreampDb = min(6.0, max(-6.0, defaults.double(forKey: Keys.replayGainPreampDb)))
        self.activePluginThemeId = defaults.string(forKey: Keys.activePluginThemeId) ?? ""
        let speed = defaults.double(forKey: Keys.playbackSpeed)
        self.playbackSpeed = speed >= 0.5 && speed <= 2.0 ? speed : 1.0
        self.smartMix = defaults.bool(forKey: "op.smartMix")
        self.crossfadeSeconds = min(8.0, max(0.0, defaults.double(forKey: Keys.crossfadeSeconds)))
        let vol = defaults.object(forKey: Keys.volume) as? Float ?? 0.9
        self.volume = min(1.0, max(0.0, vol))
        self.wheelClicks = defaults.object(forKey: Keys.wheelClicks) as? Bool ?? true
        let haptic = defaults.object(forKey: Keys.wheelHapticIntensity) as? Double ?? 0.65
        self.wheelHapticIntensity = min(1.0, max(0.0, haptic))
        self.onlineLyricsEnabled = defaults.bool(forKey: Keys.onlineLyricsEnabled)
        self.onlineCoversEnabled = defaults.bool(forKey: Keys.onlineCoversEnabled)
        self.parametricEqEnabled = defaults.bool(forKey: Keys.parametricEqEnabled)
        self.parametricEqText = defaults.string(forKey: Keys.parametricEqText) ?? ""
        if let srcData = defaults.data(forKey: Keys.networkSources),
           let decoded = try? JSONDecoder().decode([SourceConfig].self, from: srcData) {
            self.networkSources = decoded
        } else {
            self.networkSources = []
        }
        self.webDavSyncUrl = defaults.string(forKey: Keys.webDavSyncUrl) ?? ""
        self.webDavSyncUser = defaults.string(forKey: Keys.webDavSyncUser) ?? ""
        self.lastFmEnabled = defaults.bool(forKey: Keys.lastFmEnabled)
        self.lastFmNowPlaying = defaults.bool(forKey: Keys.lastFmNowPlaying)
        self.lastFmApiKey = defaults.string(forKey: Keys.lastFmApiKey) ?? ""
        self.lastFmUsername = defaults.string(forKey: Keys.lastFmUsername) ?? ""
        self.sortOrder = OldPlayerCore.SortOrder(rawValue: defaults.string(forKey: Keys.sortOrder) ?? "") ?? .title
        self.libraryRules = defaults.data(forKey: Keys.libraryRules).flatMap { try? JSONDecoder().decode(LibraryRules.self, from: $0) } ?? LibraryRules()
        self.songGrouping = defaults.string(forKey: Keys.songGrouping) ?? ""
        self.songLine = defaults.string(forKey: Keys.songLine) ?? ""
        self.filtersOpen = defaults.bool(forKey: Keys.filtersOpen)
        let columns = (defaults.stringArray(forKey: Keys.filterFacets) ?? []).compactMap { Facet(rawValue: $0) }
        self.filterFacets = columns.isEmpty ? [.genre, .artist, .album] : columns
        self.playlistTabs = defaults.bool(forKey: Keys.playlistTabs)
        self.queueSlot = (defaults.object(forKey: Keys.queueSlot) as? NSNumber)?.int64Value ?? 0
        self.importedBookmarks = (defaults.array(forKey: Keys.importedBookmarks) as? [Data]) ?? []
        self.mediaLibrarySyncEnabled = defaults.bool(forKey: Keys.mediaLibrarySyncEnabled)
        self.includeCloudMediaItems = defaults.bool(forKey: Keys.includeCloudMediaItems)
        self.syncMediaLibraryPlaylists = defaults.object(forKey: Keys.syncMediaLibraryPlaylists) as? Bool ?? true
        self.autoCheckUpdates = defaults.bool(forKey: Keys.autoCheckUpdates)
        self.meterMode = defaults.string(forKey: "op.meterMode") ?? MeterMode.off.rawValue
        self.waveformSeek = defaults.bool(forKey: "op.waveformSeek")
        self.wmpLayoutJson = defaults.string(forKey: "op.wmpLayoutJson") ?? ""
        self.lookPrefsJson = defaults.string(forKey: "op.lookPrefsJson") ?? ""
        self.songMenuJson = defaults.string(forKey: "op.songMenuJson") ?? ""
        self.radioStationsJson = defaults.string(forKey: "op.radioStationsJson") ?? ""
        self.podcastFeedsJson = defaults.string(forKey: "op.podcastFeedsJson") ?? ""
        self.upnpRendererEnabled = defaults.bool(forKey: "op.upnpRendererEnabled")
        self.lanRemoteEnabled = defaults.bool(forKey: "op.lanRemoteEnabled")
        self.lanShareLibrary = defaults.bool(forKey: "op.lanShareLibrary")
        self.listenBrainzEnabled = defaults.bool(forKey: "op.listenBrainzEnabled")
        self.listenBrainzUser = defaults.string(forKey: "op.listenBrainzUser") ?? ""
        self.auv3ChainJson = defaults.string(forKey: "op.auv3ChainJson") ?? ""
        self.showReading = defaults.object(forKey: "op.showReading") as? Bool ?? (defaults.object(forKey: "op.lyricRoman") as? Bool ?? true)
        self.showTranslation = defaults.object(forKey: "op.showTranslation") as? Bool ?? (defaults.object(forKey: "op.lyricTranslation") as? Bool ?? true)
        self.chineseReading = defaults.object(forKey: "op.chineseReading") as? Bool ?? english
        self.autoCarMode = defaults.object(forKey: Keys.autoCarMode) as? Bool ?? true
        let savedVocal = defaults.object(forKey: Keys.singVocalLevel) as? Float ?? 0.15
        self.singVocalLevel = min(1.0, max(0.0, savedVocal))
        self.effects = defaults.string(forKey: Keys.effects) ?? ""
        self.soundPresets = defaults.string(forKey: Keys.soundPresets) ?? ""
        self.pitchSemitones = min(12, max(-12, defaults.double(forKey: Keys.pitchSemitones)))
        self.fadeMs = min(5000, max(0, defaults.integer(forKey: Keys.fadeMs)))
        self.smartCrossfade = defaults.bool(forKey: Keys.smartCrossfade)
        self.skipSilence = defaults.bool(forKey: Keys.skipSilence)
        self.volumeLimit = min(1, max(0.1, defaults.object(forKey: Keys.volumeLimit) as? Double ?? 1))
        self.followCursor = defaults.bool(forKey: Keys.followCursor)
        self.sessionWords = SessionWords(rawValue: defaults.string(forKey: Keys.sessionWords) ?? "") ?? .off
        self.liveLyrics = defaults.bool(forKey: Keys.liveLyrics)
        self.rememberPlaces = PlaceMemory(rawValue: defaults.string(forKey: Keys.rememberPlaces) ?? "") ?? .off
        self.deviceSounds = defaults.dictionary(forKey: Keys.deviceSounds) as? [String: String] ?? [:]
    }
}
