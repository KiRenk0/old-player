import CarPlay
import Combine
import OldPlayerCore
import UIKit

/// UIKit scene delegate for Apple CarPlay (`CPTemplateApplicationSceneSessionRoleApplication`).
/// Requires Apple's `com.apple.developer.carplay-audio` entitlement when signed for real vehicles,
/// and works directly in Xcode's CarPlay Simulator.
final class CarPlaySceneDelegate: UIResponder, CPTemplateApplicationSceneDelegate {
    private var coordinator: CarPlayCoordinator?

    func templateApplicationScene(
        _ templateApplicationScene: CPTemplateApplicationScene,
        didConnect interfaceController: CPInterfaceController
    ) {
        MainActor.assumeIsolated {
            let coordinator = CarPlayCoordinator(interfaceController: interfaceController, store: PlayerStore.shared)
            self.coordinator = coordinator
            coordinator.start()
        }
    }

    func templateApplicationScene(
        _ templateApplicationScene: CPTemplateApplicationScene,
        didDisconnectInterfaceController interfaceController: CPInterfaceController
    ) {
        MainActor.assumeIsolated {
            coordinator?.stop()
            coordinator = nil
        }
    }
}

@MainActor
private final class CarPlayCoordinator: NSObject, CPNowPlayingTemplateObserver {
    private weak var interfaceController: CPInterfaceController?
    private let store: PlayerStore
    private var cancellables = Set<AnyCancellable>()
    private var artworkTasks: [Task<Void, Never>] = []

    private var quickTab: CPListTemplate?
    private var libraryTab: CPListTemplate?
    private var playlistsTab: CPListTemplate?
    private var queueTab: CPListTemplate?
    private var tabBar: CPTabBarTemplate?

    private var itemCap: Int {
        min(100, max(12, CPListTemplate.maximumItemCount))
    }

    init(interfaceController: CPInterfaceController, store: PlayerStore) {
        self.interfaceController = interfaceController
        self.store = store
        super.init()
    }

    func start() {
        let nowPlaying = CPNowPlayingTemplate.shared
        nowPlaying.isUpNextButtonEnabled = true
        nowPlaying.upNextTitle = Tr("播放队列", "Up Next")
        nowPlaying.isAlbumArtistButtonEnabled = true
        nowPlaying.add(self)
        updateNowPlayingButtons()

        let quick = CPListTemplate(title: Tr("精选", "Quick"), sections: [])
        quick.tabTitle = Tr("精选", "Quick")
        quick.tabImage = UIImage(systemName: "clock.arrow.circlepath")

        let library = CPListTemplate(title: Tr("曲库", "Library"), sections: [])
        library.tabTitle = Tr("曲库", "Library")
        library.tabImage = UIImage(systemName: "music.note.list")

        let playlists = CPListTemplate(title: Tr("播放列表", "Playlists"), sections: [])
        playlists.tabTitle = Tr("播放列表", "Playlists")
        playlists.tabImage = UIImage(systemName: "text.badge.star")

        let queue = CPListTemplate(title: Tr("播放队列", "Queue"), sections: [])
        queue.tabTitle = Tr("队列", "Queue")
        queue.tabImage = UIImage(systemName: "list.bullet")

        quickTab = quick
        libraryTab = library
        playlistsTab = playlists
        queueTab = queue

        let tabs = CPTabBarTemplate(templates: [quick, library, playlists, queue])
        tabBar = tabs
        refreshAllTabs()

        interfaceController?.setRootTemplate(tabs, animated: true, completion: nil)
        bindStore()
    }

    func stop() {
        CPNowPlayingTemplate.shared.remove(self)
        cancellables.removeAll()
        cancelArtworkTasks()
        quickTab = nil
        libraryTab = nil
        playlistsTab = nil
        queueTab = nil
        tabBar = nil
        interfaceController = nil
    }

    private func cancelArtworkTasks() {
        for task in artworkTasks { task.cancel() }
        artworkTasks.removeAll()
    }

    private func bindStore() {
        let contentChanges: AnyPublisher<Void, Never> = Publishers.MergeMany(
            store.$currentTrack.map { _ in () }.eraseToAnyPublisher(),
            store.$playbackState.map { _ in () }.eraseToAnyPublisher(),
            store.$tracks.map { _ in () }.eraseToAnyPublisher(),
            store.$playlists.map { _ in () }.eraseToAnyPublisher(),
            store.$smartPlaylists.map { _ in () }.eraseToAnyPublisher(),
            store.$queueItems.map { _ in () }.eraseToAnyPublisher(),
            store.settings.$isEnglish.map { _ in () }.eraseToAnyPublisher()
        ).eraseToAnyPublisher()

        contentChanges
            .debounce(for: .milliseconds(120), scheduler: RunLoop.main)
            .sink { [weak self] _ in
                self?.refreshTabTitlesAndNowPlaying()
                self?.refreshAllTabs()
            }
            .store(in: &cancellables)

        Publishers.Merge3(
            store.$shuffle.map { _ in () }.eraseToAnyPublisher(),
            store.$repeatMode.map { _ in () }.eraseToAnyPublisher(),
            store.$currentTrack.map { _ in () }.eraseToAnyPublisher()
        )
        .sink { [weak self] _ in
            self?.updateNowPlayingButtons()
        }
        .store(in: &cancellables)
    }

    private func refreshTabTitlesAndNowPlaying() {
        let nowPlaying = CPNowPlayingTemplate.shared
        nowPlaying.upNextTitle = Tr("播放队列", "Up Next")
        quickTab?.tabTitle = Tr("精选", "Quick")
        libraryTab?.tabTitle = Tr("曲库", "Library")
        playlistsTab?.tabTitle = Tr("播放列表", "Playlists")
        queueTab?.tabTitle = Tr("队列", "Queue")
        updateNowPlayingButtons()
    }

    private func updateNowPlayingButtons() {
        let shuffleBtn = CPNowPlayingShuffleButton { [weak self] _ in
            self?.store.toggleShuffle()
        }
        let repeatBtn = CPNowPlayingRepeatButton { [weak self] _ in
            self?.store.cycleRepeat()
        }
        let isFav = (store.currentTrack?.rating ?? 0) >= 4
        let starName = isFav ? "star.fill" : "star"
        let starImage = UIImage(systemName: starName) ?? UIImage()
        let favBtn = CPNowPlayingImageButton(image: starImage) { [weak self] _ in
            self?.store.toggleFavoriteCurrentTrack()
        }
        CPNowPlayingTemplate.shared.updateNowPlayingButtons([shuffleBtn, repeatBtn, favBtn])
    }

    private func refreshAllTabs() {
        cancelArtworkTasks()
        quickTab?.updateSections(buildQuickSections())
        libraryTab?.updateSections(buildLibrarySections())
        playlistsTab?.updateSections(buildPlaylistSections())
        queueTab?.updateSections(buildQueueSections())
    }

    // MARK: - Root Tabs

    private func buildQuickSections() -> [CPListSection] {
        var actionItems: [CPListItem] = []

        if let current = store.currentTrack {
            let item = CPListItem(
                text: Tr("正在播放：\(current.displayTitle)", "Now Playing: \(current.displayTitle)"),
                detailText: current.displayArtist,
                image: initialImage(for: current, fallbackSymbol: "play.circle.fill")
            )
            item.isPlaying = store.playbackState == .playing
            item.playingIndicatorLocation = .trailing
            item.accessoryType = .disclosureIndicator
            item.handler = { [weak self] _, completion in
                self?.pushNowPlayingIfNeeded()
                completion()
            }
            loadThumbnailAsync(for: current, into: item)
            actionItems.append(item)
        }

        let shuffleItem = CPListItem(
            text: Tr("随机播放全部", "Shuffle All"),
            detailText: store.tracks.isEmpty
                ? Tr("曲库暂无歌曲", "Library is empty")
                : store.songCount(store.tracks.count),
            image: UIImage(systemName: "shuffle")
        )
        shuffleItem.handler = { [weak self] _, completion in
            guard let self else { completion(); return }
            if self.store.playCarPlayMedia(id: CarPlayBrowser.shuffleAllId) {
                self.pushNowPlayingIfNeeded()
            }
            completion()
        }
        actionItems.append(shuffleItem)

        let favCount = store.tracks.filter { $0.rating >= 4 }.count
        let favItem = CPListItem(
            text: Tr("我喜欢的", "Favorites"),
            detailText: store.songCount(favCount),
            image: UIImage(systemName: "star.fill")
        )
        favItem.accessoryType = .disclosureIndicator
        favItem.handler = { [weak self] _, completion in
            self?.pushNodeList(parentId: CarPlayBrowser.favoritesId, title: Tr("我喜欢的", "Favorites"))
            completion()
        }
        actionItems.append(favItem)

        var sections = [CPListSection(items: actionItems)]

        let recentCap = max(1, min(20, itemCap - actionItems.count))
        let recentNodes = store.carPlayChildren(parentId: CarPlayBrowser.recentId, limit: recentCap)
        if !recentNodes.isEmpty {
            let recentItems = recentNodes.map { makeItem(for: $0) }
            sections.append(CPListSection(items: recentItems, header: Tr("最近播放", "Recently Played"), sectionIndexTitle: nil))
        }
        return sections
    }

    private func buildLibrarySections() -> [CPListSection] {
        let entries: [(id: String, title: String, count: Int, symbol: String)] = [
            (CarPlayBrowser.albumsId, Tr("专辑", "Albums"), store.albums.count, "square.stack"),
            (CarPlayBrowser.artistsId, Tr("艺术家", "Artists"), store.artists.count, "person.2"),
            (CarPlayBrowser.songsId, Tr("歌曲", "Songs"), store.tracks.count, "music.note"),
            (CarPlayBrowser.genresId, Tr("流派", "Genres"), store.genres.count, "guitars")
        ]

        let items = entries.map { entry -> CPListItem in
            let item = CPListItem(
                text: entry.title,
                detailText: Tr("\(entry.count) 项", "\(entry.count) items"),
                image: UIImage(systemName: entry.symbol)
            )
            item.accessoryType = .disclosureIndicator
            item.handler = { [weak self] _, completion in
                self?.pushNodeList(parentId: entry.id, title: entry.title)
                completion()
            }
            return item
        }
        return [CPListSection(items: items)]
    }

    private func buildPlaylistSections() -> [CPListSection] {
        let nodes = store.carPlayChildren(parentId: CarPlayBrowser.playlistsId, limit: itemCap)
        if nodes.isEmpty {
            let empty = CPListItem(
                text: Tr("暂无播放列表", "No Playlists"),
                detailText: Tr("可在手机端创建或导入播放列表", "Create or import playlists on iPhone")
            )
            empty.handler = { _, completion in completion() }
            return [CPListSection(items: [empty])]
        }
        let items = nodes.map { makeItem(for: $0) }
        return [CPListSection(items: items)]
    }

    private func buildQueueSections() -> [CPListSection] {
        let entries = Array(store.queueItems.prefix(itemCap))
        if entries.isEmpty {
            let empty = CPListItem(
                text: Tr("播放队列为空", "Queue is empty"),
                detailText: Tr("请从精选或曲库选择歌曲", "Pick a song from Quick or Library")
            )
            empty.handler = { _, completion in completion() }
            return [CPListSection(items: [empty])]
        }
        let items = entries.map { entry -> CPListItem in
            let isCurrent = entry.key == store.currentKey
            let item = CPListItem(
                text: entry.track.displayTitle,
                detailText: entry.track.displayArtist,
                image: initialImage(for: entry.track, fallbackSymbol: "music.note")
            )
            item.isPlaying = isCurrent && store.playbackState == .playing
            item.playingIndicatorLocation = .trailing
            item.handler = { [weak self] _, completion in
                guard let self else { completion(); return }
                self.store.playEntry(entry)
                self.pushNowPlayingIfNeeded()
                completion()
            }
            loadThumbnailAsync(for: entry.track, into: item)
            return item
        }
        return [CPListSection(items: items)]
    }

    // MARK: - Navigation & Items

    private func pushNodeList(parentId: String, title: String) {
        let nodes = store.carPlayChildren(parentId: parentId, limit: itemCap)
        let items: [CPListItem]
        if nodes.isEmpty {
            let empty = CPListItem(text: Tr("暂无内容", "Empty"), detailText: nil)
            empty.handler = { _, completion in completion() }
            items = [empty]
        } else {
            items = nodes.map { makeItem(for: $0) }
        }
        let template = CPListTemplate(title: title, sections: [CPListSection(items: items)])
        interfaceController?.pushTemplate(template, animated: true, completion: nil)
    }

    private func makeItem(for node: CarPlayNode) -> CPListItem {
        let symbol: String
        switch node.kind {
        case .album: symbol = "square.stack"
        case .artist: symbol = "person"
        case .genre: symbol = "guitars"
        case .playlist: symbol = "music.note.list"
        case .smartPlaylist: symbol = "sparkles"
        case .song: symbol = "music.note"
        case .folder, .action: symbol = "folder"
        }
        let item = CPListItem(
            text: node.title,
            detailText: node.subtitle.isEmpty ? nil : node.subtitle,
            image: initialImage(for: node.coverTrack, fallbackSymbol: symbol)
        )
        if node.isBrowsable {
            item.accessoryType = .disclosureIndicator
            item.handler = { [weak self] _, completion in
                self?.pushNodeList(parentId: node.id, title: node.title)
                completion()
            }
        } else if node.isPlayable {
            let isCurrent = node.track != nil && node.track?.id == store.currentTrack?.id
            item.isPlaying = isCurrent && store.playbackState == .playing
            item.playingIndicatorLocation = .trailing
            item.handler = { [weak self] _, completion in
                guard let self else { completion(); return }
                if self.store.playCarPlayMedia(id: node.id) {
                    self.pushNowPlayingIfNeeded()
                }
                completion()
            }
        }
        if let coverTrack = node.coverTrack {
            loadThumbnailAsync(for: coverTrack, into: item)
        }
        return item
    }

    private func pushNowPlayingIfNeeded() {
        guard let ic = interfaceController else { return }
        if ic.topTemplate === CPNowPlayingTemplate.shared { return }
        ic.pushTemplate(CPNowPlayingTemplate.shared, animated: true, completion: nil)
    }

    // MARK: - CPNowPlayingTemplateObserver

    func nowPlayingTemplateUpNextButtonTapped(_ nowPlayingTemplate: CPNowPlayingTemplate) {
        let template = CPListTemplate(title: Tr("播放队列", "Up Next"), sections: buildQueueSections())
        interfaceController?.pushTemplate(template, animated: true, completion: nil)
    }

    func nowPlayingTemplateAlbumArtistButtonTapped(_ nowPlayingTemplate: CPNowPlayingTemplate) {
        guard let cur = store.currentTrack else { return }
        let albums = store.carPlayChildren(parentId: CarPlayBrowser.albumsId, limit: 0)
        if let match = albums.first(where: { $0.title.lowercased() == cur.displayAlbum.lowercased() }) {
            pushNodeList(parentId: match.id, title: match.title)
        }
    }

    // MARK: - Artwork Thumbnails

    private func initialImage(for track: Track?, fallbackSymbol: String) -> UIImage? {
        if let track, let cached = ArtworkCache.shared.cached(for: track.uri) {
            return resizeForCarPlay(cached)
        }
        return UIImage(systemName: fallbackSymbol)
    }

    private func loadThumbnailAsync(for track: Track, into item: CPListItem) {
        if ArtworkCache.shared.cached(for: track.uri) != nil { return }
        let task = Task { [weak self, weak item] in
            guard let self, let image = await self.store.loadArtwork(for: track), !Task.isCancelled else { return }
            let thumb = self.resizeForCarPlay(image)
            guard !Task.isCancelled else { return }
            item?.setImage(thumb)
        }
        artworkTasks.append(task)
    }

    private func resizeForCarPlay(_ image: UIImage) -> UIImage {
        let target = CPListItem.maximumImageSize
        let size = CGSize(width: max(40, target.width), height: max(40, target.height))
        let renderer = UIGraphicsImageRenderer(size: size)
        return renderer.image { _ in
            let scale = max(size.width / max(1, image.size.width), size.height / max(1, image.size.height))
            let drawW = image.size.width * scale
            let drawH = image.size.height * scale
            let origin = CGPoint(x: (size.width - drawW) / 2, y: (size.height - drawH) / 2)
            image.draw(in: CGRect(origin: origin, size: CGSize(width: drawW, height: drawH)))
        }
    }
}
