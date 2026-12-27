import OldPlayerCore
import SwiftUI

private let navBlue = vGrad((0.0, 0xCBD5E1), (0.04, 0xB0BCCD), (0.5, 0x889BB3), (0.505, 0x8095AE), (1.0, 0x6D84A2))
private let navBlack = vGrad((0.0, 0x8A8A8A), (0.04, 0x4C4C4C), (0.5, 0x1F1F1F), (0.505, 0x050505), (1.0, 0x000000))
private let blueBtn = vGrad((0.0, 0x8EA4C1), (0.5, 0x5877A2), (0.51, 0x476999), (1.0, 0x4A6C9B))
private let blackBtn = vGrad((0.0, 0x707070), (0.5, 0x3A3A3A), (0.51, 0x1C1C1C), (1.0, 0x2A2A2A))

private let phoneTint = LibraryTint(text: Color(hex: 0x181C22), dim: Color(hex: 0x7F858C), accent: Color(hex: 0x058CF5), back: .white, line: Color(hex: 0xDDDFE2), head: Color(hex: 0xE8EEF6))

private enum IphoneFace: CaseIterable {
    case cover, lyrics, viz, queue
}

/// Classic iPhone OS Music skin drawn 100% in code: stitched leather strip, blue glass header,
/// dark glossy tab bar, Cover Flow in landscape or on demand, and chrome-knob sliders.
struct IphoneSkin: View {
    @EnvironmentObject private var store: PlayerStore
    @State private var place = LibraryPlace()
    @State private var showMore = false
    @State private var showPlayer = false
    @State private var showFlow = false
    @State private var face: IphoneFace = .cover
    @State private var flowIndex = 0
    @State private var flowFlipped = false
    @State private var selecting = false
    @State private var selectedIds: Set<Int64> = []

    var body: some View {
        GeometryReader { geo in
            let isLandscape = geo.size.width > geo.size.height && geo.size.height <= 460
            let isWide = geo.size.width > 700 && geo.size.height > 460

            ZStack {
                Color.black.ignoresSafeArea()

                if showFlow || (isLandscape && !store.albums.isEmpty) {
                    coverFlowOverlay(showDone: !isLandscape)
                } else {
                    VStack(spacing: 0) {
                        leatherStrip
                        if isWide {
                            HStack(spacing: 0) {
                                libraryPane(onNowPlaying: nil)
                                    .frame(width: 360)
                                Divider().background(Color.black)
                                playerPane(onBack: nil)
                            }
                        } else if showPlayer {
                            playerPane {
                                withAnimation(.easeInOut(duration: 0.28)) { showPlayer = false }
                            }
                        } else {
                            libraryPane {
                                withAnimation(.easeInOut(duration: 0.28)) { showPlayer = true }
                            }
                        }
                    }
                }
            }
        }
        .onChange(of: store.currentTrack?.id) { _, _ in
            syncFlowIndexToCurrent()
        }
    }

    private func syncFlowIndexToCurrent() {
        guard let cur = store.currentTrack else { return }
        if let idx = store.albums.firstIndex(where: { $0.tracks.contains(where: { $0.id == cur.id }) }) {
            flowIndex = idx
        }
    }

    // MARK: - Stitched Leather Strip

    private var leatherStrip: some View {
        Canvas { ctx, size in
            let grad = Gradient(colors: [Color(hex: 0x62432A), Color(hex: 0x4B321F), Color(hex: 0x352215)])
            ctx.fill(Path(CGRect(origin: .zero, size: size)), with: .linearGradient(grad, startPoint: .zero, endPoint: CGPoint(x: 0, y: size.height)))
            let y = size.height - 4
            var stitch = Path()
            stitch.move(to: CGPoint(x: 0, y: y))
            stitch.addLine(to: CGPoint(x: size.width, y: y))
            ctx.stroke(stitch, with: .color(Color(hex: 0xD9C29A)), style: StrokeStyle(lineWidth: 1.2, dash: [6, 3.6]))
        }
        .frame(height: 9)
    }

    private func glassButton(_ title: String?, icon: String? = nil, dark: Bool = false, back: Bool = false, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 4) {
                if back {
                    Image(systemName: "chevron.left")
                        .font(.system(size: 12, weight: .bold))
                }
                if let icon {
                    Image(systemName: icon)
                        .font(.system(size: 14, weight: .bold))
                        .offset(x: icon == "play.fill" && title == nil ? 1 : 0)
                }
                if let title {
                    Text(title)
                        .font(.system(size: 12, weight: .bold))
                        .lineLimit(1)
                }
            }
            .foregroundColor(.white)
            .shadow(color: .black.opacity(0.65), radius: 0, y: -1)
            .padding(.horizontal, 10)
            .frame(height: 30)
            .background(dark ? blackBtn : blueBtn, in: RoundedRectangle(cornerRadius: 6))
            .overlay(RoundedRectangle(cornerRadius: 6).stroke(Color.black.opacity(0.45), lineWidth: 1))
        }
        .buttonStyle(.plain)
    }

    // MARK: - Library Pane

    private func libraryPane(onNowPlaying: (() -> Void)?) -> some View {
        VStack(spacing: 0) {
            // Header bar
            ZStack {
                navBlue
                Text(headerTitle)
                    .font(.system(size: 18, weight: .bold))
                    .foregroundColor(.white)
                    .shadow(color: .black.opacity(0.6), radius: 0, y: -1)
                    .lineLimit(1)
                    .padding(.horizontal, 92)

                HStack {
                    if !showMore && !place.trail.isEmpty {
                        glassButton(place.backTitle, back: true) { place.up() }
                    } else if !showMore {
                        glassButton(nil, icon: "rectangle.stack.fill") {
                            syncFlowIndexToCurrent()
                            flowFlipped = false
                            showFlow = true
                        }
                    }
                    Spacer()
                    if let onNowPlaying, store.currentTrack != nil {
                        glassButton(Tr("正在播放", "Now")) {
                            onNowPlaying()
                        }
                    } else {
                        glassButton(nil, icon: "gearshape.fill") {
                            store.showSettingsSheet = true
                        }
                    }
                }
                .padding(.horizontal, 8)
            }
            .frame(height: 44)
            .overlay(Rectangle().frame(height: 1).foregroundColor(Color(hex: 0x2D3642)), alignment: .bottom)

            // Search bar
            HStack(spacing: 6) {
                Image(systemName: "magnifyingglass")
                    .font(.system(size: 13))
                    .foregroundColor(Color(hex: 0x7A8490))
                TextField(Tr("搜索歌曲、艺术家、专辑", "Search songs, artists, albums"), text: $store.searchQuery)
                    .font(.system(size: 13))
                    .foregroundColor(Color(hex: 0x1E252D))
                    .textInputAutocapitalization(.never)
                if !store.searchQuery.isEmpty {
                    Button { store.searchQuery = "" } label: {
                        Image(systemName: "xmark.circle.fill")
                            .foregroundColor(Color(hex: 0x8F98A3))
                    }
                }
                if !showMore && place.section.isPlainList {
                    Button {
                        selecting.toggle()
                        if !selecting { selectedIds.removeAll() }
                    } label: {
                        Image(systemName: selecting ? "checkmark.circle.fill" : "checklist")
                            .font(.system(size: 14))
                            .foregroundColor(selecting ? Color(hex: 0x058CF5) : Color(hex: 0x5A6675))
                    }
                }
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 6)
            .background(Color.white, in: RoundedRectangle(cornerRadius: 14))
            .padding(.horizontal, 10)
            .padding(.vertical, 6)
            .background(vGrad(0xCED5DE, 0xAEB7C4))

            // Body
            if store.tracks.isEmpty && !showMore {
                EmptyLibraryView()
                    .background(Color.white)
            } else if showMore {
                moreList
            } else {
                sectionBody
            }

            // Bottom Tab Bar
            HStack(spacing: 0) {
                tabItem(.playlists, icon: "list.bullet", label: Tr("列表", "Playlists"))
                tabItem(.artists, icon: "person.2.fill", label: Tr("艺术家", "Artists"))
                tabItem(.songs, icon: "music.note", label: Tr("歌曲", "Songs"))
                tabItem(.albums, icon: "opticaldisc.fill", label: Tr("专辑", "Albums"))
                Button {
                    showMore = true
                    place.trail = []
                } label: {
                    VStack(spacing: 2) {
                        Image(systemName: "ellipsis")
                            .font(.system(size: 18, weight: .semibold))
                        Text(Tr("更多", "More"))
                            .font(.system(size: 10, weight: .semibold))
                    }
                    .foregroundColor(showMore ? Color(hex: 0x6FB5FF) : Color(hex: 0xA8AEB6))
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .background(showMore ? Color.white.opacity(0.14) : .clear)
                }
                .buttonStyle(.plain)
            }
            .frame(height: 50)
            .background(navBlack)
        }
        .background(Color.white)
    }

    private var headerTitle: String {
        if showMore { return Tr("更多", "More") }
        return place.title
    }

    private func tabItem(_ target: LibrarySection, icon: String, label: String) -> some View {
        let active = !showMore && place.section == target
        return Button {
            showMore = false
            place.go(target)
        } label: {
            VStack(spacing: 2) {
                Image(systemName: icon)
                    .font(.system(size: 17))
                Text(label)
                    .font(.system(size: 10, weight: .semibold))
                    .lineLimit(1)
            }
            .foregroundColor(active ? Color(hex: 0x6FB5FF) : Color(hex: 0xA8AEB6))
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(active ? Color.white.opacity(0.14) : .clear)
        }
        .buttonStyle(.plain)
    }

    @ViewBuilder
    private var sectionBody: some View {
        if place.trail.isEmpty && place.section == .playlists {
            playlistList(in: nil)
        } else if case .lists(let folder)? = place.trail.last {
            playlistList(in: folder)
        } else if let rows = store.shelf.rows(at: place) {
            groupList(rows)
        } else {
            trackList(store.shelf.page(of: place))
        }
    }

    private func playlistList(in folder: PlaylistFolder?) -> some View {
        let smart = store.smartPlaylists.filter { $0.folderId == folder?.id }
        return List {
            if folder == nil {
                ForEach(store.shelf.playlistFolders) { f in
                    Button {
                        place.open(.lists(f))
                    } label: {
                        HStack {
                            Image(systemName: "folder.fill")
                                .foregroundColor(Color(hex: 0x4A6C9B))
                            Text(f.name)
                                .font(.system(size: 16, weight: .semibold))
                                .foregroundColor(Color(hex: 0x1A1E24))
                            Spacer()
                            Image(systemName: "chevron.right")
                                .font(.system(size: 12, weight: .bold))
                                .foregroundColor(Color(hex: 0xB0B6BE))
                        }
                    }
                    .contextMenu { StopMenu(stop: .lists(f)) }
                }
            }
            if !smart.isEmpty {
                Section(Tr("智能播放列表", "Smart Playlists")) {
                    ForEach(smart) { sp in
                        let matched = store.evaluateSmartPlaylist(sp)
                        Button {
                            store.play(tracks: matched, startIndex: 0)
                            showPlayer = true
                        } label: {
                            HStack {
                                Image(systemName: "sparkles")
                                    .foregroundColor(Color(hex: 0x058CF5))
                                Text(sp.name)
                                    .font(.system(size: 16, weight: .semibold))
                                    .foregroundColor(Color(hex: 0x1A1E24))
                                Spacer()
                                Text("\(matched.count)")
                                    .font(.system(size: 13))
                                    .foregroundColor(Color(hex: 0x7F858C))
                            }
                        }
                        .contextMenu { StopMenu(stop: .smart(sp)) }
                    }
                }
            }
            ForEach(store.playlists.filter { $0.folderId == folder?.id }) { pl in
                Button {
                    place.open(.playlist(pl))
                } label: {
                    HStack {
                        Image(systemName: "music.note.list")
                            .foregroundColor(Color(hex: 0x4A6C9B))
                        Text(pl.name)
                            .font(.system(size: 16, weight: .semibold))
                            .foregroundColor(Color(hex: 0x1A1E24))
                        Spacer()
                        Image(systemName: "chevron.right")
                            .font(.system(size: 12, weight: .bold))
                            .foregroundColor(Color(hex: 0xB0B6BE))
                    }
                }
                .contextMenu { StopMenu(stop: .playlist(pl)) }
                .swipeActions {
                    Button(role: .destructive) { store.deletePlaylist(pl) } label: {
                        Label(Tr("删除", "Delete"), systemImage: "trash")
                    }
                }
            }
        }
        .listStyle(.plain)
    }

    private func groupList(_ groups: [LibraryShelf.Row]) -> some View {
        let firstByBucket = Dictionary(
            groups.map { (indexBucket(for: $0.title), $0.id) },
            uniquingKeysWith: { first, _ in first }
        )
        return ScrollViewReader { proxy in
            ZStack(alignment: .trailing) {
                List(groups) { g in
                    Button {
                        place.open(g.stop)
                    } label: {
                        HStack(spacing: 12) {
                            TrackArtworkView(track: g.cover, cornerRadius: 3)
                                .frame(width: 44, height: 44)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(g.title)
                                    .font(.system(size: 15, weight: .semibold))
                                    .foregroundColor(Color(hex: 0x181C22))
                                    .lineLimit(1)
                                Text(g.subtitle)
                                    .font(.system(size: 12))
                                    .foregroundColor(Color(hex: 0x7F858C))
                                    .lineLimit(1)
                            }
                            Spacer()
                            Image(systemName: "chevron.right")
                                .font(.system(size: 12, weight: .bold))
                                .foregroundColor(Color(hex: 0xB0B6BE))
                        }
                        .padding(.trailing, 14)
                    }
                    .contextMenu { StopMenu(stop: g.stop) }
                    .id(g.id)
                }
                .listStyle(.plain)

                if groups.count > 12 {
                    IndexStrip(available: Set(firstByBucket.keys), color: Color(hex: 0x4A6C9B)) { letter in
                        if let id = firstByBucket[letter] {
                            proxy.scrollTo(id, anchor: .top)
                        }
                    }
                }
            }
        }
    }

    private func trackList(_ page: LibraryShelf.Page) -> some View {
        let list = page.tracks
        let firstByBucket = Dictionary(
            list.map { (indexBucket(for: $0.displayTitle), $0.id) },
            uniquingKeysWith: { first, _ in first }
        )
        return VStack(spacing: 0) {
            PageHead(place: $place, page: page, tint: phoneTint)
            if selecting {
                BatchSelectionBar(
                    selectedTracks: list.filter { selectedIds.contains($0.id) },
                    allTracks: list,
                    onSelectAll: { selectedIds = Set(list.map(\.id)) },
                    onCancel: { selecting = false; selectedIds.removeAll() },
                    accentColor: Color(hex: 0x058CF5),
                    backgroundColor: Color(hex: 0xE8EEF6),
                    textColor: Color(hex: 0x181C22)
                )
            }
            ScrollViewReader { proxy in
                ZStack(alignment: .trailing) {
                    List {
                        if page.isGrouped {
                            ForEach(page.blocks) { block in
                                Section(block.title ?? "") {
                                    ForEach(Array(block.tracks.enumerated()), id: \.element.id) { idx, t in trackRow(t, at: block.start + idx, in: list) }
                                }
                            }
                        } else {
                            ForEach(Array(list.enumerated()), id: \.element.id) { idx, t in trackRow(t, at: idx, in: list) }
                        }
                    }
                    .listStyle(.plain)

                    if list.count > 16 && !page.isGrouped {
                        IndexStrip(available: Set(firstByBucket.keys), color: Color(hex: 0x4A6C9B)) { letter in
                            if let id = firstByBucket[letter] {
                                proxy.scrollTo(id, anchor: .top)
                            }
                        }
                    }
                }
            }
        }
    }

    private func trackRow(_ t: Track, at idx: Int, in list: [Track]) -> some View {
        let isCurrent = t.id == store.currentTrack?.id
        let isPicked = selectedIds.contains(t.id)
        return Button {
            if selecting {
                if isPicked { selectedIds.remove(t.id) } else { selectedIds.insert(t.id) }
            } else {
                store.play(tracks: list, startIndex: idx)
                showPlayer = true
            }
        } label: {
            HStack(spacing: 10) {
                if selecting {
                    Image(systemName: isPicked ? "checkmark.circle.fill" : "circle")
                        .font(.system(size: 16))
                        .foregroundColor(Color(hex: 0x058CF5))
                } else if isCurrent {
                    Image(systemName: "speaker.wave.2.fill")
                        .font(.system(size: 12))
                        .foregroundColor(Color(hex: 0x058CF5))
                }
                VStack(alignment: .leading, spacing: 2) {
                    Text(t.displayTitle)
                        .font(.system(size: 15, weight: .semibold))
                        .foregroundColor(isCurrent ? Color(hex: 0x058CF5) : Color(hex: 0x181C22))
                        .lineLimit(1)
                    Text(store.shelf.line(of: t))
                        .font(.system(size: 12))
                        .foregroundColor(Color(hex: 0x7F858C))
                        .lineLimit(1)
                }
                Spacer()
                if t.rating > 0 {
                    Text(String(repeating: "★", count: t.rating))
                        .font(.system(size: 10))
                        .foregroundColor(Color(hex: 0xE5A900))
                }
                Text(t.durationText)
                    .font(.system(size: 12))
                    .foregroundColor(Color(hex: 0x7F858C))
            }
            .padding(.trailing, list.count > 16 ? 14 : 0)
        }
        .id(t.id)
        .contextMenu { TrackContextMenuContent(track: t) }
    }

    private var moreList: some View {
        List {
            ForEach([LibrarySection.genres] + LibrarySection.further + [.recentAdded, .recentPlayed, .favorites], id: \.id) { s in
                Button {
                    place.go(s)
                    showMore = false
                } label: {
                    HStack {
                        Text(s.title)
                            .font(.system(size: 16, weight: .semibold))
                            .foregroundColor(Color(hex: 0x181C22))
                        Spacer()
                        Image(systemName: "chevron.right")
                            .font(.system(size: 12, weight: .bold))
                            .foregroundColor(Color(hex: 0xB0B6BE))
                    }
                }
            }
            Button {
                syncFlowIndexToCurrent()
                flowFlipped = false
                showFlow = true
            } label: {
                Label("Cover Flow", systemImage: "rectangle.stack.fill")
            }
            Menu { SongListOptions() } label: {
                Label(Tr("排序、筛选与分组", "Sort, Filter & Group"), systemImage: "line.3.horizontal.decrease.circle")
            }
            Menu { QueuesMenu() } label: {
                Label(Tr("播放队列", "Queues"), systemImage: "list.number")
            }
            Menu { LoopMenu(sound: store.sound) } label: {
                Label(Tr("片段循环 (A-B)", "Repeat a Passage (A-B)"), systemImage: "repeat")
            }
            Menu { BookmarkMenu(sound: store.sound) } label: {
                Label(Tr("书签", "Bookmarks"), systemImage: "bookmark")
            }
            Button {
                Task { await store.syncMediaLibrary(enableIfNeeded: true) }
            } label: {
                Label(Tr("同步系统媒体库", "Sync System Media Library"), systemImage: "music.quarternote.3")
            }
            Button {
                store.showFolderImporter = true
            } label: {
                Label(Tr("导入音乐文件夹", "Import Music Folder"), systemImage: "folder.badge.plus")
            }
            Button {
                store.showFileImporter = true
            } label: {
                Label(Tr("导入音频文件", "Import Audio Files"), systemImage: "doc.badge.plus")
            }
            Button {
                store.showSettingsSheet = true
            } label: {
                Label(Tr("设置与统计", "Settings & Stats"), systemImage: "gearshape.fill")
            }
        }
        .listStyle(.plain)
    }

    // MARK: - Now Playing Pane

    private func playerPane(onBack: (() -> Void)?) -> some View {
        VStack(spacing: 0) {
            // Black glossy header
            ZStack {
                navBlack
                VStack(spacing: 0) {
                    Text(store.currentTrack?.displayArtist ?? "")
                        .font(.system(size: 11, weight: .medium))
                        .foregroundColor(.white.opacity(0.75))
                        .lineLimit(1)
                    Text(store.currentTrack?.displayTitle ?? "Old Player")
                        .font(.system(size: 15, weight: .bold))
                        .foregroundColor(.white)
                        .lineLimit(1)
                    Text(store.currentTrack?.displayAlbum ?? "")
                        .font(.system(size: 11))
                        .foregroundColor(.white.opacity(0.65))
                        .lineLimit(1)
                }
                .padding(.horizontal, 86)

                HStack {
                    if let onBack {
                        glassButton(Tr("返回", "Back"), dark: true, back: true, action: onBack)
                    } else {
                        glassButton(nil, icon: "gearshape.fill", dark: true) { store.showSettingsSheet = true }
                    }
                    Spacer()
                    glassButton(nil, icon: faceIconName, dark: true) {
                        cycleFace()
                    }
                }
                .padding(.horizontal, 8)
            }
            .frame(height: 50)

            // Scrubber + Face toggles
            VStack(spacing: 6) {
                HStack(spacing: 8) {
                    Text(Track.formatTime(ms: store.positionMs))
                        .font(.system(size: 11, weight: .semibold).monospacedDigit())
                        .foregroundColor(.white.opacity(0.85))
                    chromeSlider(value: Binding(
                        get: { store.progress },
                        set: { store.seek(progress: $0) }
                    ))
                    Text("-\(Track.formatTime(ms: max(0, store.durationMs - store.positionMs)))")
                        .font(.system(size: 11, weight: .semibold).monospacedDigit())
                        .foregroundColor(.white.opacity(0.85))
                }
                HStack(spacing: 14) {
                    Button { store.cycleRepeat() } label: {
                        Image(systemName: store.repeatMode == .one ? "repeat.1" : "repeat")
                            .font(.system(size: 15, weight: .semibold))
                            .foregroundColor(store.repeatMode == .off ? .white.opacity(0.55) : Color(hex: 0x5FA8FF))
                    }
                    Spacer()
                    ForEach(IphoneFace.allCases, id: \.self) { f in
                        Button { face = f } label: {
                            Image(systemName: icon(for: f))
                                .font(.system(size: 13))
                                .foregroundColor(face == f ? Color(hex: 0x5FA8FF) : .white.opacity(0.55))
                                .padding(.horizontal, 8)
                                .padding(.vertical, 3)
                                .background(face == f ? Color.white.opacity(0.14) : .clear, in: Capsule())
                        }
                    }
                    Spacer()
                    Button { store.toggleShuffle() } label: {
                        Image(systemName: "shuffle")
                            .font(.system(size: 15, weight: .semibold))
                            .foregroundColor(store.shuffle ? Color(hex: 0x5FA8FF) : .white.opacity(0.55))
                    }
                }
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 8)
            .background(Color.black.opacity(0.86))

            // Main face
            ZStack {
                Color.black
                switch face {
                case .cover:
                    VStack(spacing: 10) {
                        ReflectedArtworkView(track: store.currentTrack)
                            .padding(.horizontal, 28)
                            .padding(.top, 16)
                        if let t = store.currentTrack {
                            StarRatingView(rating: t.rating) { r in
                                store.setRating(track: t, rating: r)
                            }
                            .padding(.bottom, 10)
                        }
                    }
                    .background(RadialGradient(colors: [Color.white.opacity(0.16), Color.black.opacity(0.8)], center: .center, startRadius: 10, endRadius: 280))
                case .lyrics:
                    LyricsView()
                case .viz:
                    VizStageView()
                case .queue:
                    QueueListView()
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)

            // Transport & volume bar
            VStack(spacing: 10) {
                HStack(spacing: 40) {
                    Button { store.previousTrack() } label: {
                        Image(systemName: "backward.fill")
                            .font(.system(size: 28))
                            .foregroundStyle(vGrad((0.0, 0xFFFFFF), (0.5, 0xF2F2F2), (0.51, 0xD4D4D4), (1.0, 0xEDEDED)))
                    }
                    Button { store.togglePlayPause() } label: {
                        Image(systemName: store.playbackState == .playing ? "pause.fill" : "play.fill")
                            .font(.system(size: 32))
                            .foregroundStyle(vGrad((0.0, 0xFFFFFF), (0.5, 0xF2F2F2), (0.51, 0xD4D4D4), (1.0, 0xEDEDED)))
                            .offset(x: store.playbackState == .playing ? 0 : 2.5)
                    }
                    Button { store.nextTrack() } label: {
                        Image(systemName: "forward.fill")
                            .font(.system(size: 28))
                            .foregroundStyle(vGrad((0.0, 0xFFFFFF), (0.5, 0xF2F2F2), (0.51, 0xD4D4D4), (1.0, 0xEDEDED)))
                    }
                }
                HStack(spacing: 8) {
                    Image(systemName: "speaker.fill")
                        .font(.system(size: 13))
                        .foregroundColor(Color(hex: 0xC8C8C8))
                    chromeSlider(value: Binding(
                        get: { Double(store.settings.volume) },
                        set: { store.setVolume(Float($0)) }
                    ))
                    Image(systemName: "speaker.wave.3.fill")
                        .font(.system(size: 14))
                        .foregroundColor(Color(hex: 0xC8C8C8))
                }
                .padding(.horizontal, 26)
            }
            .padding(.vertical, 12)
            .background(navBlack)
        }
    }

    private func chromeSlider(value: Binding<Double>) -> some View {
        GeometryReader { geo in
            let w = geo.size.width
            let h: CGFloat = 9
            let r: CGFloat = 11
            let usable = max(1, w - 2 * r)
            let x = r + usable * min(1, max(0, value.wrappedValue))
            ZStack(alignment: .leading) {
                Capsule()
                    .fill(vGrad(0x8E8E8E, 0xFFFFFF))
                    .frame(height: h)
                Capsule()
                    .fill(vGrad((0.0, 0x1B48A8), (0.5, 0x3C7EE8), (1.0, 0x8EC0FF)))
                    .frame(width: max(h, x), height: h)
                Capsule()
                    .stroke(Color.black.opacity(0.65), lineWidth: 1)
                    .frame(height: h)
                Circle()
                    .fill(vGrad(0xFFFFFF, 0xC2C6CC))
                    .frame(width: r * 2, height: r * 2)
                    .overlay(Circle().stroke(Color(hex: 0x606468), lineWidth: 1))
                    .shadow(color: .black.opacity(0.5), radius: 2, y: 1)
                    .position(x: x, y: geo.size.height / 2)
            }
            .contentShape(Rectangle())
            .gesture(
                DragGesture(minimumDistance: 0)
                    .onChanged { g in
                        let v = (g.location.x - r) / usable
                        value.wrappedValue = min(1, max(0, Double(v)))
                    }
            )
        }
        .frame(height: 26)
    }

    private func icon(for f: IphoneFace) -> String {
        switch f {
        case .cover: return "photo"
        case .lyrics: return "text.quote"
        case .viz: return "waveform.path.ecg"
        case .queue: return "list.number"
        }
    }

    private var faceIconName: String { icon(for: face) }

    private func cycleFace() {
        let all = IphoneFace.allCases
        if let idx = all.firstIndex(of: face) {
            face = all[(idx + 1) % all.count]
        }
    }

    private func coverFlowOverlay(showDone: Bool) -> some View {
        ZStack {
            CoverFlowView(albums: store.albums, selectedIndex: $flowIndex, isFlipped: $flowFlipped, showBottomLabel: true)
            VStack {
                Spacer()
                HStack {
                    glassButton(nil, icon: store.playbackState == .playing ? "pause.fill" : "play.fill", dark: true) {
                        store.togglePlayPause()
                    }
                    Spacer()
                    if showDone {
                        glassButton(Tr("完成", "Done"), dark: true) {
                            flowFlipped = false
                            showFlow = false
                        }
                    }
                }
                .padding(12)
            }
        }
    }
}
