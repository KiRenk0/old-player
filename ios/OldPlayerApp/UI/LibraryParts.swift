import OldPlayerCore
import SwiftUI

/// The colours the skins lend to the parts of the library they share.
struct LibraryTint {
    let text: Color
    let dim: Color
    let accent: Color
    let back: Color
    let line: Color
    let head: Color
}

/// Columns of values above a list of songs. Each lists what the columns before it leave.
struct FilterPane: View {
    @EnvironmentObject private var store: PlayerStore
    let columns: [FilterColumn]
    let tint: LibraryTint

    var body: some View {
        HStack(spacing: 0) {
            ForEach(columns) { column in
                VStack(spacing: 0) {
                    heading(column)
                    ScrollView {
                        LazyVStack(spacing: 0) {
                            ForEach(column.values) { value in row(value, in: column) }
                        }
                    }
                }
                .overlay(Rectangle().frame(width: 1).foregroundColor(tint.line), alignment: .trailing)
            }
        }
        .frame(height: 168)
        .background(tint.back)
        .overlay(Rectangle().frame(height: 1).foregroundColor(tint.line), alignment: .bottom)
    }

    private func heading(_ column: FilterColumn) -> some View {
        HStack(spacing: 0) {
            Menu { facetMenu(column.facet) } label: {
                Text(column.facet.title + " ▾")
                    .font(.system(size: 12, weight: .bold))
                    .foregroundColor(tint.text)
                    .lineLimit(1)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.leading, 8)
            }
            if column.id == columns.last?.id {
                Button { store.settings.filtersOpen = false } label: {
                    Image(systemName: "xmark")
                        .font(.system(size: 11, weight: .bold))
                        .foregroundColor(tint.dim)
                        .frame(width: 34, height: 32)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(Tr("关闭筛选", "Close the filter"))
            }
        }
        .frame(height: 32)
        .background(tint.head)
        .overlay(Rectangle().frame(height: 1).foregroundColor(tint.line), alignment: .bottom)
    }

    @ViewBuilder
    private func facetMenu(_ facet: Facet) -> some View {
        let facets = store.settings.filterFacets
        ForEach(Facet.allCases.filter { $0 == facet || !facets.contains($0) }, id: \.rawValue) { f in
            Button { store.shelf.setFacets(facets.map { $0 == facet ? f : $0 }) } label: {
                if f == facet { Label(f.title, systemImage: "checkmark") } else { Text(f.title) }
            }
        }
        Divider()
        if facets.count < 4, let next = Facet.allCases.first(where: { !facets.contains($0) }) {
            Button(Tr("增加一栏", "Add a Column")) { store.shelf.setFacets(facets.flatMap { $0 == facet ? [$0, next] : [$0] }) }
        }
        if facets.count > 1 {
            Button(Tr("去掉这一栏", "Remove This Column")) { store.shelf.setFacets(facets.filter { $0 != facet }) }
        }
    }

    private func row(_ value: FilterValue, in column: FilterColumn) -> some View {
        let on = column.isChosen(value)
        return Button { store.shelf.choose(value, in: column, adding: false) } label: {
            HStack(spacing: 4) {
                Text(value.title)
                    .font(.system(size: 12.5, weight: on ? .bold : .regular))
                    .foregroundColor(on ? tint.accent : tint.text)
                    .lineLimit(1)
                Spacer(minLength: 0)
                if value.key != nil {
                    Text("\(value.count)")
                        .font(.system(size: 11))
                        .foregroundColor(tint.dim)
                }
            }
            .padding(.horizontal, 8)
            .frame(minHeight: 32)
            .background(on ? tint.accent.opacity(0.16) : .clear)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(on ? .isSelected : [])
        .contextMenu {
            if value.key != nil {
                Button(on ? Tr("不再选中", "Take Away") : Tr("一并选中", "Add to the Choice")) { store.shelf.choose(value, in: column, adding: true) }
            }
        }
    }
}

/// Says what is wrong with a search that has conditions.
struct SearchProblemRow: View {
    let text: String
    let tint: LibraryTint

    var body: some View {
        Text("⚠ " + text)
            .font(.system(size: 13))
            .foregroundColor(tint.text)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, 12)
            .padding(.vertical, 8)
            .background(tint.back)
            .overlay(Rectangle().frame(height: 1).foregroundColor(tint.line), alignment: .bottom)
    }
}

/// The other playlists above the one that is open.
struct PlaylistTabs: View {
    @EnvironmentObject private var store: PlayerStore
    @Binding var place: LibraryPlace
    let tint: LibraryTint

    var body: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 0) {
                ForEach(store.shelf.tabs, id: \.id) { stop in
                    let on = place.trail.last?.id == stop.id
                    Button {
                        place.up()
                        place.open(stop)
                    } label: {
                        Text(stop.title)
                            .font(.system(size: 13, weight: on ? .bold : .regular))
                            .foregroundColor(on ? tint.accent : tint.text)
                            .lineLimit(1)
                            .padding(.horizontal, 12)
                            .frame(height: 36)
                            .overlay(Rectangle().frame(height: 3).foregroundColor(on ? tint.accent : .clear), alignment: .bottom)
                    }
                    .buttonStyle(.plain)
                    .accessibilityAddTraits(on ? .isSelected : [])
                }
            }
        }
        .frame(height: 36)
        .background(tint.head)
        .overlay(Rectangle().frame(height: 1).foregroundColor(tint.line), alignment: .bottom)
    }
}

/// What stands above the songs of a page when it is wanted: tabs, the filter, and what is wrong with the search.
struct PageHead: View {
    @EnvironmentObject private var store: PlayerStore
    @Binding var place: LibraryPlace
    let page: LibraryShelf.Page
    let tint: LibraryTint

    var body: some View {
        VStack(spacing: 0) {
            if store.settings.playlistTabs, place.trail.last?.isPlaylist == true { PlaylistTabs(place: $place, tint: tint) }
            if let filters = page.filters { FilterPane(columns: filters, tint: tint) }
            if !page.problem.isEmpty { SearchProblemRow(text: page.problem, tint: tint) }
        }
    }
}

/// How a list of songs is ordered and shown, for the menus of the skins.
struct SongListOptions: View {
    @EnvironmentObject private var store: PlayerStore

    var body: some View {
        let settings = store.settings
        Menu(Tr("排序", "Sort")) {
            ForEach(OldPlayerCore.SortOrder.allCases) { order in
                choice(order.title, on: settings.sortOrder == order) { settings.sortOrder = order }
            }
        }
        choice(Tr("筛选", "Filter"), on: settings.filtersOpen) { settings.filtersOpen.toggle() }
        patterns(Tr("分组", "Group By"), LibraryShelf.groupings, now: settings.songGrouping) { settings.songGrouping = $0 }
        patterns(Tr("第二行内容", "Second Line"), LibraryShelf.lines, now: settings.songLine) { settings.songLine = $0 }
    }

    private func choice(_ title: String, on: Bool, act: @escaping () -> Void) -> some View {
        Button(action: act) {
            if on { Label(title, systemImage: "checkmark") } else { Text(title) }
        }
    }

    private func patterns(_ title: String, _ usual: [LibraryShelf.Pattern], now: String, set: @escaping (String) -> Void) -> some View {
        Menu(title) {
            ForEach(usual) { p in choice(p.title, on: p.text == now) { set(p.text) } }
            Divider()
            choice(Tr("自定义…", "Custom…"), on: !usual.contains(where: { $0.text == now })) { store.shelf.askPattern(title: title, now: now, set: set) }
        }
    }
}

/// The queues that were set aside.
struct QueuesMenu: View {
    @EnvironmentObject private var store: PlayerStore

    var body: some View {
        let shelf = store.shelf
        let slot = store.settings.queueSlot
        ForEach(shelf.queues) { q in
            Button { shelf.openQueue(q.id) } label: {
                if q.id == slot { Label(q.name, systemImage: "checkmark") } else { Text(Tr("\(q.name)（\(q.trackIds.count) 首）", "\(q.name) (\(q.trackIds.count))")) }
            }
        }
        Divider()
        Button(Tr("新建空队列…", "New Empty Queue…")) { shelf.newQueue() }
        if !store.queueItems.isEmpty { Button(Tr("把当前队列另存为…", "Keep This Queue As…")) { shelf.keepQueueAs() } }
        if let now = shelf.queues.first(where: { $0.id == slot }) { Button(Tr("改名“\(now.name)”…", "Rename “\(now.name)”…")) { shelf.renameQueue(now) } }
        if !shelf.queues.isEmpty {
            Menu(Tr("删除队列", "Delete a Queue")) {
                ForEach(shelf.queues) { q in Button(q.name, role: .destructive) { shelf.deleteQueue(q) } }
            }
        }
    }
}

/// What can be done with a folder, a playlist or a group without opening it.
struct StopMenu: View {
    @EnvironmentObject private var store: PlayerStore
    let stop: LibraryStop

    var body: some View {
        switch stop {
        case .group:
            songs
        case .folder(let path, _):
            songs
            Button { store.shelf.hideFolder(path) } label: { Label(Tr("不显示这个文件夹", "Hide This Folder"), systemImage: "eye.slash") }
        case .lists(let folder):
            Button { store.shelf.rename(folder) } label: { Label(Tr("改名…", "Rename…"), systemImage: "pencil") }
            Button(role: .destructive) { store.shelf.delete(folder) } label: { Label(Tr("删除文件夹（保留列表）", "Delete Folder (Keeps Playlists)"), systemImage: "trash") }
        case .playlist(let p):
            songs
            Button { store.shelf.rename(p) } label: { Label(Tr("改名…", "Rename…"), systemImage: "pencil") }
            move(now: p.folderId)
            Button(role: .destructive) { store.deletePlaylist(p) } label: { Label(Tr("删除", "Delete"), systemImage: "trash") }
        case .smart(let s):
            songs
            move(now: s.folderId)
            Button(role: .destructive) { store.deleteSmartPlaylist(s) } label: { Label(Tr("删除", "Delete"), systemImage: "trash") }
        }
    }

    @ViewBuilder
    private var songs: some View {
        Button { store.play(tracks: store.shelf.tracks(of: stop)) } label: { Label(Tr("播放", "Play"), systemImage: "play") }
        Button { store.appendToQueue(store.shelf.tracks(of: stop)) } label: { Label(Tr("加入队列", "Add to Queue"), systemImage: "text.append") }
    }

    private func move(now: Int64?) -> some View {
        Menu(Tr("移到文件夹", "Move to Folder")) {
            Button(Tr("不放进文件夹", "No Folder")) { store.shelf.move(stop, to: nil) }.disabled(now == nil)
            ForEach(store.shelf.playlistFolders) { f in Button(f.name) { store.shelf.move(stop, to: f.id) }.disabled(now == f.id) }
            Divider()
            Button(Tr("新建文件夹…", "New Folder…")) { store.shelf.moveToNewFolder(stop) }
        }
    }
}

/// The lines of a view that open something, in the colours of a skin.
struct StopList: View {
    @EnvironmentObject private var store: PlayerStore
    let rows: [LibraryShelf.Row]
    let tint: LibraryTint
    let open: (LibraryStop) -> Void

    var body: some View {
        List(rows) { r in
            Button { open(r.stop) } label: {
                HStack(spacing: 10) {
                    if let cover = r.cover {
                        TrackArtworkView(track: cover, cornerRadius: 2).frame(width: 40, height: 40)
                    } else {
                        Image(systemName: "folder.fill").font(.system(size: 20)).foregroundColor(tint.accent).frame(width: 40, height: 40)
                    }
                    VStack(alignment: .leading, spacing: 2) {
                        Text(r.title).font(.system(size: 14, weight: .medium)).foregroundColor(tint.text).lineLimit(1)
                        Text(r.subtitle).font(.system(size: 11.5)).foregroundColor(tint.dim).lineLimit(1)
                    }
                    Spacer()
                    Image(systemName: "chevron.right").font(.system(size: 11, weight: .bold)).foregroundColor(tint.dim)
                }
            }
            .listRowBackground(tint.back)
            .contextMenu { StopMenu(stop: r.stop) }
        }
        .listStyle(.plain)
        .scrollContentBackground(.hidden)
    }
}

/// How names are split and which songs are hidden.
struct LibraryRulesView: View {
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.dismiss) private var dismiss
    @State private var split = false
    @State private var separators = ""
    @State private var exceptions = ""
    @State private var genres = false
    @State private var folders: [String] = []
    @State private var shortest = 0

    var body: some View {
        Form {
            Section {
                Toggle(Tr("拆分合写的艺术家和作曲", "Split joint artists and composers"), isOn: $split)
                if split {
                    TextField(Tr("分隔符", "Separators"), text: $separators)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                    TextField(Tr("不拆分的名字，每行一个", "Names to keep whole, one a line"), text: $exceptions, axis: .vertical)
                        .lineLimit(2...6)
                }
                Toggle(Tr("一首歌有多个流派时，分别列出", "List a song under each of its genres"), isOn: $genres)
            } header: {
                Text(Tr("艺术家和流派", "Artists and Genres"))
            } footer: {
                if split { Text(Tr("分隔符用空格隔开。不拆分的名字例如 Simon & Garfunkel。", "Put spaces between the separators. A name to keep whole is, for example, Simon & Garfunkel.")) }
            }
            Section {
                ForEach(folders, id: \.self) { Text($0).font(.footnote) }
                    .onDelete { folders.remove(atOffsets: $0) }
                Stepper(shortest == 0 ? Tr("短歌曲：全部显示", "Short songs: show all") : Tr("不显示短于 \(shortest) 秒的歌曲", "Hide songs under \(shortest) s"), value: $shortest, in: 0...600, step: 10)
            } header: {
                Text(Tr("不显示的歌曲", "Hidden Songs"))
            } footer: {
                Text(Tr("在“文件夹”视图中长按一个文件夹，可以不显示它；在这里向左滑动可以恢复。里面的新歌曲也不再读取。已有的评分和播放次数会保留，文件不受影响。",
                        "Hold a folder in the Folders view to hide it; swipe it left here to show it again. New songs in it are not read either. Ratings and play counts stay, and so do the files."))
            }
            Section(Tr("播放列表", "Playlists")) {
                Toggle(Tr("打开播放列表时，用标签页显示其他列表", "Show the other playlists as tabs above an open one"), isOn: Binding(
                    get: { store.settings.playlistTabs },
                    set: { store.settings.playlistTabs = $0 }
                ))
            }
        }
        .navigationTitle(Tr("曲库显示", "Library Display"))
        .toolbar {
            ToolbarItem(placement: .confirmationAction) {
                Button(Tr("保存", "Save")) {
                    save()
                    dismiss()
                }
            }
        }
        .onAppear {
            let rules = store.settings.libraryRules
            split = !rules.artistSeparators.isEmpty
            separators = (split ? rules.artistSeparators : LibraryRules.usualSeparators).map { $0.trimmingCharacters(in: .whitespaces) }.joined(separator: "  ")
            exceptions = rules.artistExceptions.joined(separator: "\n")
            genres = rules.splitGenres
            folders = rules.excludedFolders
            shortest = rules.shortestSeconds
        }
    }

    private func save() {
        // A slash only separates with room around it: "AC/DC" is one name.
        let marks = separators.split(whereSeparator: { $0.isWhitespace }).map { $0 == "/" ? " / " : String($0) }
        let whole = exceptions.split(whereSeparator: { $0.isNewline }).map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        store.shelf.use(LibraryRules(artistSeparators: split ? marks : [], artistExceptions: whole, splitGenres: genres, excludedFolders: folders, shortestSeconds: shortest))
    }
}

/// Shows what `LibraryShelf.prompt` asks for, above any skin.
struct LibraryPrompts: ViewModifier {
    @ObservedObject var shelf: LibraryShelf
    @State private var text = ""

    func body(content: Content) -> some View {
        content
            .onChange(of: shelf.prompt?.id) { _, _ in text = shelf.prompt?.text ?? "" }
            .alert(
                shelf.prompt?.title ?? "",
                isPresented: Binding(get: { shelf.prompt != nil }, set: { if !$0 { shelf.prompt = nil } }),
                presenting: shelf.prompt
            ) { p in
                TextField(p.title, text: $text)
                Button(Tr("取消", "Cancel"), role: .cancel) {}
                Button(Tr("完成", "Done")) {
                    let answer = text.trimmingCharacters(in: .whitespacesAndNewlines)
                    if !answer.isEmpty { p.done(answer) }
                }
            } message: { p in
                if let note = p.note { Text(note) }
            }
    }
}
