import Foundation
import OldPlayerCore

/// Stage 6 networking & connect state for iOS (all opt-in, default off).
@MainActor
final class UiStage6: ObservableObject {
    private static let lbTokenKey = "listenbrainz.token"
    private let settings: AppSettings

    @Published var stations: [RadioStation]
    @Published var feeds: [PodcastFeed]
    @Published var lanAuth = LanAuth()
    @Published var lanEnabled: Bool
    @Published var lanShareLibrary: Bool
    @Published var upnpRendererEnabled: Bool
    @Published var lbEnabled: Bool
    @Published var lbUser: String
    @Published var lbHasToken: Bool
    @Published var lbPendingCount: Int = 0
    private var lbQueue: [PendingListen] = []

    init(settings: AppSettings) {
        self.settings = settings
        self.stations = RadioPodcastStore.readStations(settings.radioStationsJson)
        self.feeds = RadioPodcastStore.readFeeds(settings.podcastFeedsJson)
        self.lanEnabled = settings.lanRemoteEnabled
        self.lanShareLibrary = settings.lanShareLibrary
        self.lanAuth.shareLibrary = settings.lanShareLibrary
        self.upnpRendererEnabled = settings.upnpRendererEnabled
        self.lbEnabled = settings.listenBrainzEnabled
        self.lbUser = settings.listenBrainzUser
        self.lbHasToken = !(KeychainStore.load(key: Self.lbTokenKey) ?? "").isEmpty
    }

    func addStation(name: String, url: String) -> String? {
        let clean = url.trimmingCharacters(in: .whitespacesAndNewlines)
        guard RadioPlaylistParser.isStreamUrl(clean) else {
            return Tr("流地址必须以 http:// 或 https:// 开头", "Stream URL must start with http:// or https://")
        }
        let title = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let id = String(UUID().uuidString.prefix(8))
        stations.append(RadioStation(id: id, name: title.isEmpty ? clean : title, url: clean))
        settings.radioStationsJson = RadioPodcastStore.writeStations(stations)
        return nil
    }

    func removeStation(id: String) {
        stations.removeAll { $0.id == id }
        settings.radioStationsJson = RadioPodcastStore.writeStations(stations)
    }

    func subscribeFeed(urlString: String) async -> Result<PodcastFeed, Error> {
        let clean = urlString.trimmingCharacters(in: .whitespacesAndNewlines)
        guard RadioPlaylistParser.isStreamUrl(clean), let url = URL(string: clean) else {
            return .failure(NSError(domain: "OldPlayer", code: -1, userInfo: [NSLocalizedDescriptionKey: Tr("订阅地址必须以 http:// 或 https:// 开头", "Feed URL must start with http:// or https://")]))
        }
        do {
            let (data, response) = try await URLSession.shared.data(from: url)
            if let http = response as? HTTPURLResponse, !(200...299).contains(http.statusCode) {
                throw NSError(domain: "OldPlayer", code: http.statusCode, userInfo: [NSLocalizedDescriptionKey: "HTTP \(http.statusCode)"])
            }
            let xml = String(decoding: data, as: UTF8.self)
            let parsed = try PodcastParser.parse(xml: xml, feedUrl: clean)
            feeds.removeAll { $0.feedUrl == clean }
            feeds.append(parsed)
            settings.podcastFeedsJson = RadioPodcastStore.writeFeeds(feeds)
            return .success(parsed)
        } catch {
            return .failure(error)
        }
    }

    func removeFeed(id: String) {
        feeds.removeAll { $0.id == id }
        settings.podcastFeedsJson = RadioPodcastStore.writeFeeds(feeds)
    }

    func setUpnpRenderer(_ on: Bool) {
        upnpRendererEnabled = on
        settings.upnpRendererEnabled = on
    }

    func setLanOptions(enabled: Bool, shareLibrary: Bool) {
        lanEnabled = enabled
        lanShareLibrary = shareLibrary
        lanAuth.shareLibrary = shareLibrary
        settings.lanRemoteEnabled = enabled
        settings.lanShareLibrary = shareLibrary
    }

    func rotateLanCode() -> String {
        let code = lanAuth.rotateCode()
        objectWillChange.send()
        return code
    }

    func saveListenBrainz(enabled: Bool, user: String, token: String) {
        lbEnabled = enabled
        lbUser = user.trimmingCharacters(in: .whitespacesAndNewlines)
        settings.listenBrainzEnabled = enabled
        settings.listenBrainzUser = lbUser
        let trimmed = token.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmed.isEmpty {
            KeychainStore.save(key: Self.lbTokenKey, value: trimmed)
            lbHasToken = true
        }
    }

    func clearListenBrainz() {
        lbEnabled = false
        lbUser = ""
        lbHasToken = false
        settings.listenBrainzEnabled = false
        settings.listenBrainzUser = ""
        KeychainStore.delete(key: Self.lbTokenKey)
        lbQueue.removeAll()
        lbPendingCount = 0
    }

    func submitListen(track: Track, listenedAtSec: Int64) async {
        guard lbEnabled, let token = KeychainStore.load(key: Self.lbTokenKey), !token.isEmpty else { return }
        let item = PendingListen(artist: track.displayArtist, title: track.displayTitle, album: track.displayAlbum, durationMs: track.durationMs, listenedAtSec: listenedAtSec)
        let payload = ListenBrainzClient.buildPayloadJson(listenType: "single", artist: item.artist, title: item.title, album: item.album, durationMs: item.durationMs, listenedAtSec: item.listenedAtSec)
        do {
            try await ListenBrainzClient().submit(token: token, payloadJson: payload)
        } catch {
            lbQueue.append(item)
            lbPendingCount = lbQueue.count
        }
    }

    func flushListenBrainz() async -> (submitted: Int, remaining: Int) {
        guard let token = KeychainStore.load(key: Self.lbTokenKey), !token.isEmpty else {
            return (0, lbPendingCount)
        }
        let copy = lbQueue
        var submitted = 0
        var remaining: [PendingListen] = []
        let client = ListenBrainzClient()
        for item in copy {
            let payload = ListenBrainzClient.buildPayloadJson(listenType: "single", artist: item.artist, title: item.title, album: item.album, durationMs: item.durationMs, listenedAtSec: item.listenedAtSec)
            do {
                try await client.submit(token: token, payloadJson: payload)
                submitted += 1
            } catch {
                remaining.append(item)
            }
        }
        lbQueue = remaining
        lbPendingCount = remaining.count
        return (submitted, remaining.count)
    }
}
