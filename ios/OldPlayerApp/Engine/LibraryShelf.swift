import Foundation
import OldPlayerCore
import SwiftUI

extension LibrarySection {
    /// Kept behind one entry, so the usual ones stay where they were.
    static let further: [LibrarySection] = [.folders, .albumArtists, .composers, .years, .decades]

    /// Lists of songs from the whole library, where a filter makes sense.
    var isPlainList: Bool { [.songs, .recentAdded, .recentPlayed, .favorites].contains(self) }

    var facet: Facet? {
        switch self {
        case .albumArtists: return .albumArtist
        case .composers: return .composer
        case .years: return .year
        case .decades: return .decade
        default: return nil
        }
    }

    var icon: String {
        switch self {
        case .playlists: return "music.note.list"
        case .artists, .albumArtists: return "person.2.fill"
        case .songs: return "music.note"
        case .albums: return "opticaldisc.fill"
        case .genres: return "tag.fill"
        case .recentAdded: return "plus"
        case .recentPlayed, .years, .decades: return "clock"
        case .favorites: return "star.fill"
        case .folders: return "folder.fill"
        case .composers: return "music.quarternote.3"
        }
    }
}

/// Something that was opened in a section.
enum LibraryStop {
    case group(AlbumGroup)
    case folder(path: String, title: String)
    case lists(PlaylistFolder)
    case playlist(Playlist)
    case smart(SmartPlaylist)

    var id: String {
        switch self {
        case .group(let g): return "group \(g.id)"
        case .folder(let path, _): return "folder \(path)"
        case .lists(let f): return "lists \(f.id)"
        case .playlist(let p): return "playlist \(p.id)"
        case .smart(let s): return "smart \(s.id)"
        }
    }

    var title: String {
        switch self {
        case .group(let g): return g.title
        case .folder(_, let title): return title
        case .lists(let f): return f.name
        case .playlist(let p): return p.name
        case .smart(let s): return s.name
        }
    }

    var isPlaylist: Bool {
        switch self {
        case .playlist, .smart: return true
        default: return false
        }
    }
}

/// Where a skin is in the library: a section, and what was opened in it.
struct LibraryPlace {
    var section: LibrarySection = .songs
    var trail: [LibraryStop] = []

    mutating func go(_ to: LibrarySection) { section = to; trail = [] }
    mutating func open(_ stop: LibraryStop) { trail.append(stop) }
    mutating func up() { _ = trail.popLast() }

    var title: String { trail.last?.title ?? section.title }
    /// What the way back leads to.
    var backTitle: String { trail.count > 1 ? trail[trail.count - 2].title : section.title }
    var id: String { ([section.rawValue] + trail.map { $0.id }).joined(separator: "\n") }
}

/// Searching, the further views, filters, groups, folders of playlists and queues set aside. `PlayerStore` only has the ways in.
@MainActor
final class LibraryShelf: ObservableObject {
    /// A list of songs as it is shown.
    struct Page {
        var tracks: [Track] = []
        var blocks: [SongBlock] = []
        var filters: [FilterColumn]?
        /// What is wrong with the search; empty when it is fine.
        var problem = ""
        var isGrouped: Bool { blocks.first?.title != nil }
    }

    /// A line that opens something.
    struct Row: Identifiable {
        let stop: LibraryStop
        let title: String
        let subtitle: String
        let cover: Track?
        var id: String { stop.id }
    }

    /// Asks for a line of text.
    struct Prompt: Identifiable {
        let id = UUID()
        let title: String
        let text: String
        var note: String?
        let done: (String) -> Void
    }

    @Published var prompt: Prompt?
    @Published private(set) var playlistFolders: [PlaylistFolder] = []
    @Published private(set) var queues: [SavedQueue] = []
    @Published private var chosen: [Facet: Set<String>] = [:]

    private unowned let store: PlayerStore
    private var settings: AppSettings { store.settings }
    private var pages: [String: Page] = [:]
    private var openable: [String: [Row]?] = [:]
    private var facetGroups: [String: [AlbumGroup]] = [:]
    private var tree: FolderNode?
    private var tagNames: Set<String> = []
    private var formats: [String: TitleFormat] = [:]

    init(store: PlayerStore) {
        self.store = store
    }

    /// The library was read again.
    func refresh() {
        pages.removeAll()
        openable.removeAll()
        facetGroups.removeAll()
        tree = nil
        tagNames = TrackQuery.names(in: store.tracks)
        playlistFolders = (try? store.db?.playlistFolders()) ?? []
        queues = (try? store.db?.savedQueues()) ?? []
    }

    func use(_ rules: LibraryRules) {
        settings.libraryRules = rules
        store.reloadFromDb()
    }

    func hideFolder(_ path: String) {
        var rules = settings.libraryRules
        rules.excludedFolders.append(path)
        use(rules)
    }

    // MARK: - Search

    /// Ordinary words look in title, artist and album, as they always have.
    func search(_ text: String, in list: [Track], usualOrder: ([Track]) -> [Track]) -> (tracks: [Track], problem: String) {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.isEmpty { return (usualOrder(list), "") }
        switch TrackQuery.parse(trimmed, tagNames: tagNames) {
        case .failed(let message):
            return ([], message)
        case .query(let query):
            let hits = query.apply(list)
            return (query.sorts ? hits : usualOrder(hits), "")
        case .plain:
            let q = trimmed.lowercased()
            let hits = list.filter {
                $0.displayTitle.lowercased().contains(q)
                    || $0.displayArtist.lowercased().contains(q)
                    || $0.displayAlbum.lowercased().contains(q)
            }
            return (usualOrder(hits), "")
        }
    }

    // MARK: - Lists of songs

    /// The screen is drawn anew several times a second while a song plays, so finished pages are kept until something changes.
    func page(of place: LibraryPlace) -> Page {
        let query = place.trail.isEmpty ? store.searchQuery : ""
        let choice = settings.filterFacets.map { f in f.rawValue + "=" + (chosen[f] ?? []).sorted().joined(separator: "\u{1}") }.joined(separator: "\u{2}")
        let key = [place.id, query, settings.sortOrder.rawValue, "\(settings.filtersOpen)", choice, settings.songGrouping, "\(settings.isEnglish)"].joined(separator: "\u{3}")
        if let kept = pages[key] { return kept }
        if pages.count > 12 { pages.removeAll() }
        let made = makePage(of: place, query: query)
        pages[key] = made
        return made
    }

    private func makePage(of place: LibraryPlace, query: String) -> Page {
        let all = songs(at: place)
        let order = settings.sortOrder
        let sorts = place.trail.isEmpty && place.section == .songs
        let found = search(query, in: all) { sorts ? store.sortTracks($0, by: order) : $0 }
        var page = Page()
        page.problem = found.problem
        page.tracks = found.tracks
        if settings.filtersOpen && place.trail.isEmpty && place.section.isPlainList {
            let narrowed = LibraryList.filter(found.tracks, by: settings.filterFacets, chosen: chosen, rules: settings.libraryRules)
            page.tracks = narrowed.tracks
            page.filters = narrowed.columns
        }
        // One open album is a group by itself.
        let inAlbum = place.section == .albums && !place.trail.isEmpty
        page.blocks = LibraryList.blocks(page.tracks, by: inAlbum ? nil : format(settings.songGrouping))
        if page.isGrouped { page.tracks = page.blocks.flatMap { $0.tracks } }
        return page
    }

    func tracks(of stop: LibraryStop) -> [Track] { songs(at: LibraryPlace(trail: [stop])) }

    private func songs(at place: LibraryPlace) -> [Track] {
        switch place.trail.last {
        case nil:
            return place.section == .songs ? store.tracks : store.tracksForSection(place.section)
        case .group(let g)?:
            return g.tracks
        case .folder(let path, _)?:
            return node(at: path).map { inPathOrder($0.allTracks) } ?? []
        case .lists?:
            return []
        case .playlist(let p)?:
            return store.playlistTracks(p)
        case .smart(let s)?:
            return store.evaluateSmartPlaylist(s)
        }
    }

    private func format(_ pattern: String) -> TitleFormat? {
        if pattern.isEmpty { return nil }
        if let kept = formats[pattern] { return kept }
        guard let made = try? TitleFormat.parse(pattern) else { return nil }
        formats[pattern] = made
        return made
    }

    /// What stands below the title of a song.
    func line(of t: Track) -> String {
        format(settings.songLine)?.apply(t) ?? "\(t.displayArtist) · \(t.displayAlbum)"
    }

    // MARK: - Filter

    func choose(_ value: FilterValue, in column: FilterColumn, adding: Bool) {
        chosen[column.facet] = LibraryList.choose(value, in: column, adding: adding)
    }

    func setFacets(_ facets: [Facet]) {
        settings.filterFacets = facets
        chosen = chosen.filter { facets.contains($0.key) }
    }

    // MARK: - Views

    /// What can be opened at this place; nil where songs are listed.
    func rows(at place: LibraryPlace) -> [Row]? {
        let key = place.id + "\(settings.isEnglish)"
        if let kept = openable[key] { return kept }
        let made = makeRows(at: place)
        openable.updateValue(made, forKey: key)
        return made
    }

    private func makeRows(at place: LibraryPlace) -> [Row]? {
        switch place.trail.last {
        case nil:
            switch place.section {
            case .playlists: return playlistRows(in: nil)
            case .artists: return store.artists.map { row($0) }
            case .albums: return store.albums.map { row($0) }
            case .genres: return store.genres.map { row($0) }
            case .folders: return folderRows(in: nil) ?? []
            default: return place.section.facet == nil ? nil : groups(place.section).map { row($0) }
            }
        case .folder(let path, _)?:
            return node(at: path).flatMap { folderRows(in: $0) }
        case .lists(let folder)?:
            return playlistRows(in: folder)
        default:
            return nil
        }
    }

    private func row(_ g: AlbumGroup) -> Row { Row(stop: .group(g), title: g.title, subtitle: g.subtitle, cover: g.coverTrack) }

    /// The groups of one of the further views.
    func groups(_ section: LibrarySection) -> [AlbumGroup] {
        guard let facet = section.facet else { return [] }
        let key = section.rawValue + "\(settings.isEnglish)"
        if let kept = facetGroups[key] { return kept }
        let made = grouped(by: facet, prefix: section.rawValue)
        facetGroups[key] = made
        return made
    }

    func grouped(by facet: Facet, prefix: String) -> [AlbumGroup] {
        LibraryViews.group(store.tracks, by: facet, rules: settings.libraryRules).compactMap { g in
            let list = inAlbumOrder(g.tracks)
            guard let first = list.first else { return nil }
            return AlbumGroup(id: "\(prefix):\(g.key.lowercased())", title: facet.title(of: g.key), subtitle: store.songCount(list.count), coverTrack: first, tracks: list)
        }
    }

    private func inAlbumOrder(_ list: [Track]) -> [Track] {
        list.sorted { a, b in
            let album = a.displayAlbum.localizedStandardCompare(b.displayAlbum)
            if album != .orderedSame { return album == .orderedAscending }
            if a.discNo != b.discNo { return a.discNo < b.discNo }
            if a.trackNo != b.trackNo { return a.trackNo < b.trackNo }
            return a.cueStartMs < b.cueStartMs
        }
    }

    private func inPathOrder(_ list: [Track]) -> [Track] {
        list.sorted { a, b in
            let place = a.uri.localizedStandardCompare(b.uri)
            return place == .orderedSame ? a.cueStartMs < b.cueStartMs : place == .orderedAscending
        }
    }

    private var root: FolderNode {
        if let tree { return tree }
        let made = FolderNode.tree(store.tracks)
        tree = made
        return made
    }

    private func node(at path: String) -> FolderNode? {
        func look(_ n: FolderNode) -> FolderNode? {
            if n.path == path { return n }
            for f in n.folders { if let hit = look(f) { return hit } }
            return nil
        }
        return look(root)
    }

    /// The last step of a folded path. A network library goes by its own name.
    private func label(of node: FolderNode) -> String {
        if node.name.hasPrefix("src://") {
            let id = String(node.name.dropFirst(6))
            if !id.contains("/") { return settings.networkSources.first { $0.id == id }?.name ?? node.name }
        }
        let last = node.name.components(separatedBy: "/").last ?? ""
        return last.isEmpty ? node.name : last
    }

    /// Everything below, then each folder. A single folder at the top is open from the start. Nil when there is no further folder.
    private func folderRows(in open: FolderNode?) -> [Row]? {
        var at = open ?? root
        if open == nil, at.tracks.isEmpty, at.folders.count == 1, let only = at.folders.first, !only.folders.isEmpty { at = only }
        if open != nil && at.folders.isEmpty { return nil }
        var rows: [Row] = []
        if !at.path.isEmpty {
            let all = inPathOrder(at.allTracks)
            if let first = all.first {
                let whole = AlbumGroup(id: "all:\(at.path)", title: Tr("全部歌曲", "All Songs"), subtitle: label(of: at), coverTrack: first, tracks: all)
                rows.append(row(whole))
            }
        }
        for f in at.folders {
            let songs = f.allTracks
            rows.append(Row(stop: .folder(path: f.path, title: label(of: f)), title: label(of: f), subtitle: store.songCount(songs.count), cover: songs.first))
        }
        return rows
    }

    // MARK: - Folders of playlists

    private func playlistRows(in folder: PlaylistFolder?) -> [Row] {
        var rows: [Row] = []
        if folder == nil {
            for f in playlistFolders {
                let n = store.playlists.filter { $0.folderId == f.id }.count + store.smartPlaylists.filter { $0.folderId == f.id }.count
                rows.append(Row(stop: .lists(f), title: f.name, subtitle: Tr("\(n) 个列表", n == 1 ? "1 playlist" : "\(n) playlists"), cover: nil))
            }
        }
        for s in store.smartPlaylists where s.folderId == folder?.id {
            let songs = store.evaluateSmartPlaylist(s)
            rows.append(Row(stop: .smart(s), title: s.name, subtitle: Tr("智能 · \(songs.count) 首", "Smart · \(songs.count) songs"), cover: songs.first))
        }
        for p in store.playlists where p.folderId == folder?.id {
            let songs = store.playlistTracks(p)
            rows.append(Row(stop: .playlist(p), title: p.name, subtitle: store.songCount(songs.count), cover: songs.first))
        }
        return rows
    }

    /// The playlists as tabs, for the skins that show them above an open one.
    var tabs: [LibraryStop] { store.smartPlaylists.map { .smart($0) } + store.playlists.map { .playlist($0) } }

    private func change(_ act: (LibraryDb) throws -> Void) {
        guard let db = store.db else { return }
        do { try act(db) } catch { ErrorLog.shared.record("Library", error.localizedDescription) }
        store.reloadFromDb()
    }

    func rename(_ playlist: Playlist) {
        prompt = Prompt(title: Tr("列表改名", "Rename Playlist"), text: playlist.name) { [weak self] name in
            self?.change { try $0.renamePlaylist(id: playlist.id, name: name) }
        }
    }

    func rename(_ folder: PlaylistFolder) {
        prompt = Prompt(title: Tr("文件夹改名", "Rename Folder"), text: folder.name) { [weak self] name in
            self?.change { try $0.renamePlaylistFolder(id: folder.id, name: name) }
        }
    }

    /// The playlists in it stay.
    func delete(_ folder: PlaylistFolder) { change { try $0.deletePlaylistFolder(id: folder.id) } }

    func move(_ stop: LibraryStop, to folder: Int64?) {
        switch stop {
        case .playlist(let p): change { try $0.movePlaylist(id: p.id, smart: false, folder: folder) }
        case .smart(let s): change { try $0.movePlaylist(id: s.id, smart: true, folder: folder) }
        default: break
        }
    }

    func moveToNewFolder(_ stop: LibraryStop) {
        prompt = Prompt(title: Tr("新建文件夹", "New Folder"), text: "") { [weak self] name in
            guard let self, let id = try? self.store.db?.createPlaylistFolder(name: name) else { return }
            self.move(stop, to: id)
        }
    }

    // MARK: - Groups and the second line

    struct Pattern: Identifiable {
        let title: String
        let text: String
        var id: String { text }

        init(_ title: String, _ text: String) {
            self.title = title
            self.text = text
        }
    }

    static var groupings: [Pattern] {
        [
            Pattern(Tr("不分组", "None"), ""),
            Pattern(Tr("专辑", "Album"), "%album artist% - %album%[ '('%date%')']"),
            Pattern(Tr("艺术家", "Artist"), "%artist%"),
            Pattern(Tr("流派", "Genre"), "%genre%"),
            Pattern(Tr("年份", "Year"), "$left(%date%,4)"),
            Pattern(Tr("文件夹", "Folder"), "%directoryname%"),
            Pattern(Tr("星级", "Rating"), "$repeat(★,%rating%)")
        ]
    }

    static var lines: [Pattern] {
        [
            Pattern(Tr("艺术家和专辑", "Artist and Album"), ""),
            Pattern(Tr("格式和码率", "Format and Bit Rate"), "%codec%[ · %samplerate% Hz][ · %bitrate% kbps]"),
            Pattern(Tr("年份和流派", "Year and Genre"), "[%date%][ · %genre%]"),
            Pattern(Tr("播放次数", "Play Count"), Tr("'播放 '$num(%play_count%,1)' 次'", "$num(%play_count%,1)' plays'")),
            Pattern(Tr("文件夹", "Folder"), "%directoryname%")
        ]
    }

    func askPattern(title: String, now: String, set: @escaping (String) -> Void) {
        let note = Tr("标题格式，例如 %artist%[ - %album%]。方括号里的字段没有内容时，整段不显示。", "Title formatting, such as %artist%[ - %album%]. A part in brackets is left out when its field is empty.")
        prompt = Prompt(title: title, text: now, note: note) { [weak self] text in
            do {
                _ = try TitleFormat.parse(text)
                set(text)
            } catch {
                self?.store.toast("⚠ " + error.localizedDescription)
            }
        }
    }

    // MARK: - Queues set aside

    private func keep(_ db: LibraryDb, _ id: Int64) throws {
        let entries = store.queueItems.filter { $0.track.id > 0 }
        let index = entries.firstIndex { $0.key == store.currentKey } ?? -1
        try db.saveQueue(id: id, trackIds: entries.map { $0.track.id }, index: index, positionMs: store.positionMs)
    }

    /// The queue in use stays under its name; one without a name gets one, so that nothing is lost.
    private func setAside(_ db: LibraryDb) throws {
        let slot = settings.queueSlot
        if slot > 0, queues.contains(where: { $0.id == slot }) {
            try keep(db, slot)
        } else if store.queueItems.contains(where: { $0.track.id > 0 }) {
            try keep(db, db.createQueue(name: Tr("原来的队列", "Earlier Queue")))
        }
    }

    private func editQueues(_ act: (LibraryDb) throws -> Void) {
        guard let db = store.db else { return }
        do { try act(db) } catch { ErrorLog.shared.record("Queue", error.localizedDescription) }
        queues = (try? db.savedQueues()) ?? []
    }

    private func take(_ db: LibraryDb, _ id: Int64) throws {
        if id == settings.queueSlot { return }
        try setAside(db)
        guard let to = try db.savedQueues().first(where: { $0.id == id }) else { return }
        let byId = Dictionary(store.everyTrack.map { ($0.id, $0) }, uniquingKeysWith: { first, _ in first })
        // Songs that are gone move the place in the queue.
        var index = 0
        if to.index >= 0, to.index < to.trackIds.count, byId[to.trackIds[to.index]] != nil {
            index = to.trackIds.prefix(to.index).filter { byId[$0] != nil }.count
        }
        settings.queueSlot = id
        store.switchQueue(tracks: to.trackIds.compactMap { byId[$0] }, index: index, positionMs: to.positionMs)
    }

    func openQueue(_ id: Int64) { editQueues { try take($0, id) } }

    func newQueue() {
        prompt = Prompt(title: Tr("新建队列", "New Queue"), text: "") { [weak self] name in
            self?.editQueues { db in try self?.take(db, db.createQueue(name: name)) }
        }
    }

    /// Starts as a copy of the queue in use, which stays as it is under its own name.
    func keepQueueAs() {
        prompt = Prompt(title: Tr("队列名称", "Name of the Queue"), text: "") { [weak self] name in
            guard let self else { return }
            self.editQueues { db in
                if self.settings.queueSlot > 0 { try self.keep(db, self.settings.queueSlot) }
                let id = try db.createQueue(name: name)
                self.settings.queueSlot = id
                try self.keep(db, id)
            }
        }
    }

    func renameQueue(_ queue: SavedQueue) {
        prompt = Prompt(title: Tr("队列名称", "Name of the Queue"), text: queue.name) { [weak self] name in
            self?.editQueues { try $0.renameQueue(id: queue.id, name: name) }
        }
    }

    /// What is playing goes on; it only has no name any more.
    func deleteQueue(_ queue: SavedQueue) {
        editQueues { try $0.deleteQueue(id: queue.id) }
        if settings.queueSlot == queue.id { settings.queueSlot = 0 }
    }
}
