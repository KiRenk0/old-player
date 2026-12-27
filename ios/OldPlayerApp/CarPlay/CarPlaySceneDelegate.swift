import CarPlay
import Combine
import OldPlayerCore
import UIKit

/// UIKit scene delegate for Apple CarPlay (`CPTemplateApplicationSceneSessionRoleApplication`).
/// Follows Apple Human Interface Guidelines for CarPlay Audio Apps using system templates only
/// (`CPTabBarTemplate`, `CPListTemplate`, `CPListImageRowItem`, `CPNowPlayingTemplate`).
/// Requires Apple's `com.apple.developer.carplay-audio` entitlement when signed for real vehicles,
/// and works directly in Xcode's CarPlay Simulator.
final class CarPlaySceneDelegate: UIResponder, CPTemplateApplicationSceneDelegate {
    private var coordinator: CarPlayCoordinator?

    func templateApplicationScene(
        _ templateApplicationScene: CPTemplateApplicationScene,
        didConnect interfaceController: CPInterfaceController
    ) {
        MainActor.assumeIsolated {
            let store = PlayerStore.shared
            store.setCarPlayConnected(true)
            let coordinator = CarPlayCoordinator(interfaceController: interfaceController, store: store)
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
            PlayerStore.shared.setCarPlayConnected(false)
        }
    }
}

@MainActor
private final class CarPlayCoordinator: NSObject, CPNowPlayingTemplateObserver {
    private weak var interfaceController: CPInterfaceController?
    private let store: PlayerStore
    private var cancellables = Set<AnyCancellable>()
    private var artworkTasks: [Task<Void, Never>] = []

    private var listenNowTab: CPListTemplate?
    private var libraryTab: CPListTemplate?
    private var playlistsTab: CPListTemplate?
    private var upNextTab: CPListTemplate?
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
        nowPlaying.upNextTitle = Tr("待播清单", "Up Next")
        nowPlaying.isAlbumArtistButtonEnabled = true
        nowPlaying.add(self)
        updateNowPlayingButtons()

        let listenNow = CPListTemplate(title: Tr("立即收听", "Listen Now"), sections: [])
        listenNow.tabTitle = Tr("立即收听", "Listen Now")
        listenNow.tabImage = UIImage(systemName: "house.fill")
        listenNow.emptyViewTitleVariants = [Tr("曲库暂无歌曲", "No Music Yet")]
        listenNow.emptyViewSubtitleVariants = [Tr("请在 iPhone 上导入或同步音乐", "Import or sync music on iPhone")]

        let library = CPListTemplate(title: Tr("资料库", "Library"), sections: [])
        library.tabTitle = Tr("资料库", "Library")
        library.tabImage = UIImage(systemName: "music.note.list")
        library.emptyViewTitleVariants = [Tr("资料库为空", "Library Is Empty")]
        library.emptyViewSubtitleVariants = [Tr("请在 iPhone 上添加音乐", "Add music on iPhone")]

        let playlists = CPListTemplate(title: Tr("播放列表", "Playlists"), sections: [])
        playlists.tabTitle = Tr("播放列表", "Playlists")
        playlists.tabImage = UIImage(systemName: "text.badge.star")
        playlists.emptyViewTitleVariants = [Tr("暂无播放列表", "No Playlists")]
        playlists.emptyViewSubtitleVariants = [Tr("可在 iPhone 上创建或导入播放列表", "Create or import playlists on iPhone")]

        let upNext = CPListTemplate(title: Tr("待播清单", "Up Next"), sections: [])
        upNext.tabTitle = Tr("待播", "Up Next")
        upNext.tabImage = UIImage(systemName: "list.bullet")
        upNext.emptyViewTitleVariants = [Tr("待播清单为空", "Nothing Up Next")]
        upNext.emptyViewSubtitleVariants = [Tr("从立即收听或资料库中选择歌曲", "Pick music from Listen Now or Library")]

        listenNowTab = listenNow
        libraryTab = library
        playlistsTab = playlists
        upNextTab = upNext

        let tabs = CPTabBarTemplate(templates: [listenNow, library, playlists, upNext])
        tabBar = tabs
        refreshAllTabs()

        interfaceController?.setRootTemplate(tabs, animated: true, completion: nil)
        bindStore()
    }

    func stop() {
        CPNowPlayingTemplate.shared.remove(self)
        cancellables.removeAll()
        cancelArtworkTasks()
        listenNowTab = nil
        libraryTab = nil
        playlistsTab = nil
        upNextTab = nil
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
        nowPlaying.upNextTitle = Tr("待播清单", "Up Next")
        listenNowTab?.tabTitle = Tr("立即收听", "Listen Now")
        libraryTab?.tabTitle = Tr("资料库", "Library")
        playlistsTab?.tabTitle = Tr("播放列表", "Playlists")
        upNextTab?.tabTitle = Tr("待播", "Up Next")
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
        let starImage = UIImage(systemName: starName)?.withRenderingMode(.alwaysTemplate) ?? UIImage()
        let favBtn = CPNowPlayingImageButton(image: starImage) { [weak self] _ in
            self?.store.toggleFavoriteCurrentTrack()
        }
        let rateBtn = CPNowPlayingPlaybackRateButton { [weak self] _ in
            self?.store.cyclePlaybackSpeed()
        }
        CPNowPlayingTemplate.shared.updateNowPlayingButtons([shuffleBtn, repeatBtn, favBtn, rateBtn])
    }

    private func refreshAllTabs() {
        cancelArtworkTasks()
        listenNowTab?.updateSections(buildListenNowSections())
        libraryTab?.updateSections(buildLibrarySections())
        playlistsTab?.updateSections(buildPlaylistSections())
        upNextTab?.updateSections(buildUpNextSections())
    }

    // MARK: - Root Tabs (Apple CarPlay HIG)

    private func buildListenNowSections() -> [CPListSection] {
        guard !store.tracks.isEmpty else { return [] }

        var actionItems: [CPListItem] = []

        if let current = store.currentTrack {
            let item = CPListItem(
                text: current.displayTitle,
                detailText: Tr("正在播放 · \(current.displayArtist)", "Now Playing · \(current.displayArtist)"),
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
            detailText: store.songCount(store.tracks.count),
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

        var sections: [CPListSection] = [CPListSection(items: actionItems)]

        // Covers first: what was heard lately, then the rest of the library.
        var seen = Set<String>()
        let lately = store.recentTracks.compactMap { t in seen.insert(t.displayAlbum).inserted ? store.albums.first { $0.title == t.displayAlbum } : nil }
        for (title, albums) in [(Tr("最近听过的专辑", "Recently played albums"), lately), (Tr("全部专辑", "All albums"), store.albums.filter { a in !lately.prefix(8).contains { $0.id == a.id } })] {
            if !albums.isEmpty, sections.count < CPListTemplate.maximumSectionCount - 1 { sections.append(CPListSection(items: [shelf(title, albums)])) }
        }

        // Quick Favorites & Recently Played
        if sections.count < CPListTemplate.maximumSectionCount {
            var quickItems: [CPListItem] = []
            let favCount = store.tracks.filter { $0.rating >= 4 }.count
            let favItem = CPListItem(
                text: Tr("我喜欢的", "Favorites"),
                detailText: store.songCount(favCount),
                image: UIImage(systemName: "star.fill")
            )
            favItem.accessoryType = .disclosureIndicator
            favItem.handler = { [weak self] _, completion in
                self?.pushNodeList(parentId: CarPlayBrowser.favoritesId, title: Tr("我喜欢的", "Favorites"), includeShuffle: true)
                completion()
            }
            quickItems.append(favItem)

            let recentCap = max(1, min(12, itemCap - actionItems.count - 2))
            let recentNodes = store.carPlayChildren(parentId: CarPlayBrowser.recentId, limit: recentCap)
            quickItems.append(contentsOf: recentNodes.map { makeItem(for: $0) })

            sections.append(CPListSection(items: quickItems, header: Tr("最近收听", "Recently Played"), sectionIndexTitle: nil))
        }
        return sections
    }

    /// A row of covers. A tap on a cover plays the album, a tap on the heading opens the list of all.
    private func shelf(_ title: String, _ all: [AlbumGroup]) -> CPListImageRowItem {
        let albums = Array(all.prefix(max(1, min(CPMaximumNumberOfGridImages, 8))))
        var images = albums.map { ArtworkCache.shared.cached(for: $0.coverTrack.uri).map(shelfTile) ?? placeholderShelfTile(title: $0.title) }
        let row: CPListImageRowItem
        if #available(iOS 17.4, *) { row = CPListImageRowItem(text: title, images: images, imageTitles: albums.map(\.title)) } else { row = CPListImageRowItem(text: title, images: images) }
        row.listImageRowHandler = { [weak self] _, index, completion in
            if let self, albums.indices.contains(index) {
                self.store.play(tracks: albums[index].tracks, startIndex: 0)
                self.pushNowPlayingIfNeeded()
            }
            completion()
        }
        row.handler = { [weak self] _, completion in
            self?.pushNodeList(parentId: CarPlayBrowser.albumsId, title: Tr("专辑", "Albums"), includeShuffle: false)
            completion()
        }
        artworkTasks.append(Task { [weak self, weak row] in
            for (i, album) in albums.enumerated() where ArtworkCache.shared.cached(for: album.coverTrack.uri) == nil {
                guard let self, let cover = await self.store.loadArtwork(for: album.coverTrack), !Task.isCancelled else { continue }
                images[i] = self.shelfTile(cover)
                row?.update(images)
            }
        })
        return row
    }

    private func buildLibrarySections() -> [CPListSection] {
        guard !store.tracks.isEmpty else { return [] }
        let entries: [(id: String, title: String, count: Int, symbol: String, shuffle: Bool)] = [
            (CarPlayBrowser.albumsId, Tr("专辑", "Albums"), store.albums.count, "square.stack", false),
            (CarPlayBrowser.artistsId, Tr("艺术家", "Artists"), store.artists.count, "person.2", false),
            (CarPlayBrowser.songsId, Tr("歌曲", "Songs"), store.tracks.count, "music.note", true),
            (CarPlayBrowser.genresId, Tr("流派", "Genres"), store.genres.count, "guitars", false)
        ]

        let items = entries.map { entry -> CPListItem in
            let item = CPListItem(
                text: entry.title,
                detailText: Tr("\(entry.count) 项", "\(entry.count) items"),
                image: UIImage(systemName: entry.symbol)
            )
            item.accessoryType = .disclosureIndicator
            item.handler = { [weak self] _, completion in
                self?.pushNodeList(parentId: entry.id, title: entry.title, includeShuffle: entry.shuffle)
                completion()
            }
            return item
        }
        return [CPListSection(items: items)]
    }

    private func buildPlaylistSections() -> [CPListSection] {
        let nodes = store.carPlayChildren(parentId: CarPlayBrowser.playlistsId, limit: itemCap)
        guard !nodes.isEmpty else { return [] }
        return [CPListSection(items: nodes.map { makeItem(for: $0) })]
    }

    private func buildUpNextSections() -> [CPListSection] {
        let entries = Array(store.queueItems.prefix(itemCap))
        guard !entries.isEmpty else { return [] }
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

    private func pushNodeList(parentId: String, title: String, includeShuffle: Bool) {
        let reserve = includeShuffle ? 1 : 0
        let nodes = store.carPlayChildren(parentId: parentId, limit: max(1, itemCap - reserve))
        var items: [CPListItem] = []

        let playableTracks = nodes.compactMap(\.track)
        if includeShuffle && !playableTracks.isEmpty {
            let shuffleItem = CPListItem(
                text: Tr("随机播放", "Shuffle"),
                detailText: store.songCount(playableTracks.count),
                image: UIImage(systemName: "shuffle")
            )
            shuffleItem.handler = { [weak self] _, completion in
                guard let self else { completion(); return }
                var copy = playableTracks
                copy.shuffle()
                self.store.queue.shuffle = true
                self.store.play(tracks: copy, startIndex: 0)
                self.pushNowPlayingIfNeeded()
                completion()
            }
            items.append(shuffleItem)
        }

        items.append(contentsOf: nodes.map { makeItem(for: $0) })

        let template = CPListTemplate(title: title, sections: items.isEmpty ? [] : [CPListSection(items: items)])
        template.emptyViewTitleVariants = [Tr("暂无内容", "Empty")]
        template.emptyViewSubtitleVariants = [Tr("此分类下没有可播放的曲目", "No playable items in this section")]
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
            let showShuffle = node.kind == .album || node.kind == .playlist || node.kind == .smartPlaylist || node.kind == .genre
            item.handler = { [weak self] _, completion in
                self?.pushNodeList(parentId: node.id, title: node.title, includeShuffle: showShuffle)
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
        let template = CPListTemplate(title: Tr("待播清单", "Up Next"), sections: buildUpNextSections())
        template.emptyViewTitleVariants = [Tr("待播清单为空", "Nothing Up Next")]
        interfaceController?.pushTemplate(template, animated: true, completion: nil)
    }

    func nowPlayingTemplateAlbumArtistButtonTapped(_ nowPlayingTemplate: CPNowPlayingTemplate) {
        guard let cur = store.currentTrack else { return }
        let albums = store.carPlayChildren(parentId: CarPlayBrowser.albumsId, limit: 0)
        if let match = albums.first(where: { $0.title.lowercased() == cur.displayAlbum.lowercased() }) {
            pushNodeList(parentId: match.id, title: match.title, includeShuffle: true)
        }
    }

    // MARK: - Artwork Helpers

    private func initialImage(for track: Track?, fallbackSymbol: String) -> UIImage? {
        if let track, let cached = ArtworkCache.shared.cached(for: track.uri) {
            return resizeImage(cached, to: CPListItem.maximumImageSize)
        }
        return UIImage(systemName: fallbackSymbol)
    }

    private func loadThumbnailAsync(for track: Track, into item: CPListItem) {
        if ArtworkCache.shared.cached(for: track.uri) != nil { return }
        let task = Task { [weak self, weak item] in
            guard let self, let image = await self.store.loadArtwork(for: track), !Task.isCancelled else { return }
            let thumb = self.resizeImage(image, to: CPListItem.maximumImageSize)
            guard !Task.isCancelled else { return }
            item?.setImage(thumb)
        }
        artworkTasks.append(task)
    }

    private func shelfTile(_ image: UIImage) -> UIImage { resizeImage(image, to: CPListImageRowItem.maximumImageSize) }

    /// A coloured sleeve for an album without a cover; the same colour every time.
    private func placeholderShelfTile(title: String) -> UIImage {
        let size = CPListImageRowItem.maximumImageSize
        let hue = CGFloat(title.unicodeScalars.reduce(UInt32(7)) { ($0 &* 31 &+ $1.value) % 360 }) / 360
        return renderer(size).image { context in
            let colors = [UIColor(hue: hue, saturation: 0.5, brightness: 0.62, alpha: 1).cgColor, UIColor(hue: (hue + 0.12).truncatingRemainder(dividingBy: 1), saturation: 0.65, brightness: 0.28, alpha: 1).cgColor]
            if let fade = CGGradient(colorsSpace: nil, colors: colors as CFArray, locations: nil) {
                context.cgContext.drawLinearGradient(fade, start: .zero, end: CGPoint(x: size.width, y: size.height), options: [])
            }
            let note = UIImage(systemName: "music.note", withConfiguration: UIImage.SymbolConfiguration(pointSize: size.height * 0.4, weight: .semibold))?.withTintColor(.white.withAlphaComponent(0.6), renderingMode: .alwaysOriginal)
            if let note { note.draw(at: CGPoint(x: (size.width - note.size.width) / 2, y: (size.height - note.size.height) / 2)) }
        }
    }

    /// As sharp as the car's screen, not as the phone's.
    private func renderer(_ size: CGSize) -> UIGraphicsImageRenderer {
        let format = UIGraphicsImageRendererFormat()
        format.scale = max(1, interfaceController?.carTraitCollection.displayScale ?? 2)
        return UIGraphicsImageRenderer(size: size, format: format)
    }

    private func resizeImage(_ image: UIImage, to target: CGSize) -> UIImage {
        let size = CGSize(width: max(40, target.width), height: max(40, target.height))
        return renderer(size).image { _ in
            let scale = max(size.width / max(1, image.size.width), size.height / max(1, image.size.height))
            let drawn = CGSize(width: image.size.width * scale, height: image.size.height * scale)
            image.draw(in: CGRect(origin: CGPoint(x: (size.width - drawn.width) / 2, y: (size.height - drawn.height) / 2), size: drawn))
        }
    }
}
