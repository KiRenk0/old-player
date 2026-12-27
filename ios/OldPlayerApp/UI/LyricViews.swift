import OldPlayerCore
import SwiftUI
import UIKit

/// The entries about lyrics, for menus.
struct LyricMenuItems: View {
    @EnvironmentObject private var store: PlayerStore
    @ObservedObject var desk: LyricDesk

    var body: some View {
        Button { desk.edit() } label: { Label(Tr("编辑和打轴", "Edit and Time"), systemImage: "pencil.line") }
        if !store.lyrics.lines.isEmpty {
            Button { desk.card() } label: { Label(Tr("歌词分享图", "Lyrics as a Picture"), systemImage: "photo") }
        }
        Button { change { $0.translation.toggle() } } label: { Label(desk.look.translation ? Tr("隐藏翻译", "Hide Translations") : Tr("显示翻译", "Show Translations"), systemImage: "character.bubble") }
        Button { change { $0.roman.toggle() } } label: { Label(desk.look.roman ? Tr("隐藏读音", "Hide Pronunciation") : Tr("显示读音", "Show Pronunciation"), systemImage: "textformat") }
        Button { desk.sheet = .look } label: { Label(Tr("歌词外观", "Lyric Look"), systemImage: "textformat.size") }
    }

    private func change(_ act: (inout LyricLook) -> Void) {
        var look = desk.look
        act(&look)
        desk.setLook(look)
    }
}

struct LyricSheets: ViewModifier {
    @ObservedObject var desk: LyricDesk

    func body(content: Content) -> some View {
        content.sheet(item: $desk.sheet) { sheet in
            NavigationStack {
                switch sheet {
                case .edit(let t, let d): LyricEditView(desk: desk, song: t, start: d)
                case .card(let t, let d, let first): LyricCardView(desk: desk, song: t, lyrics: d, first: first)
                case .look: LyricLookView(desk: desk).toolbar { ToolbarItem(placement: .confirmationAction) { Button(Tr("完成", "Done")) { desk.sheet = nil } } }
                }
            }
        }
    }
}

/// How lyrics look, and where else they are shown.
struct LyricLookView: View {
    @EnvironmentObject private var store: PlayerStore
    @ObservedObject var desk: LyricDesk

    private func bind<T>(_ path: WritableKeyPath<LyricLook, T>) -> Binding<T> {
        Binding(get: { desk.look[keyPath: path] }, set: { value in
            var look = desk.look
            look[keyPath: path] = value
            desk.setLook(look)
        })
    }

    private func percents(_ values: [Double]) -> some View {
        ForEach(values, id: \.self) { v in Text(v == 1 ? Tr("原来的", "Usual") : "\(Int((v * 100).rounded()))%").tag(v) }
    }

    var body: some View {
        Form {
            Section {
                Picker(Tr("字号", "Size"), selection: bind(\.scale)) { percents([0.7, 0.8, 0.9, 1, 1.15, 1.3, 1.5, 1.75]) }
                Picker(Tr("字体", "Font"), selection: bind(\.font)) {
                    Text(Tr("原来的", "Usual")).tag("")
                    ForEach(UIFont.familyNames.sorted(), id: \.self) { Text($0).tag($0) }
                }
                .pickerStyle(.navigationLink)
                Picker(Tr("行距", "Spacing"), selection: bind(\.spacing)) { percents([0.5, 0.75, 1, 1.5, 2, 2.5]) }
                Picker(Tr("对齐", "Alignment"), selection: bind(\.centered)) {
                    Text(Tr("靠左", "Left")).tag(false)
                    Text(Tr("居中", "Centred")).tag(true)
                }
                Toggle(Tr("显示翻译", "Show translations"), isOn: bind(\.translation))
                Toggle(Tr("显示读音", "Show pronunciation"), isOn: bind(\.roman))
                Toggle(Tr("其他行模糊", "Blur the other lines"), isOn: bind(\.blur))
                Toggle(Tr("长音发光", "Glow on held notes"), isOn: bind(\.glow))
            } header: {
                Text(Tr("外观", "Look"))
            } footer: {
                Text(Tr("读音优先用歌词文件里自带的音译，没有时在本机生成。", "Pronunciation comes from the lyrics where they have it, and is made on this device otherwise."))
            }
            Section {
                Picker(Tr("正在唱的一行", "The line being sung"), selection: Binding(get: { store.settings.sessionWords }, set: { store.settings.sessionWords = $0; desk.tell() })) {
                    Text(Tr("不发送", "Not sent")).tag(SessionWords.off)
                    Text(Tr("代替标题", "In place of the title")).tag(SessionWords.title)
                    Text(Tr("代替艺术家", "In place of the artist")).tag(SessionWords.artist)
                }
            } header: {
                Text(Tr("锁屏、蓝牙和车机", "Lock Screen, Bluetooth and Cars"))
            } footer: {
                Text(Tr("这些地方只认标题和艺术家，所以歌词要占用其中一项。", "These only know a title and an artist, so the lyrics take the place of one."))
            }
            Section {
                Toggle(Tr("实时活动歌词", "Lyrics as a Live Activity"), isOn: Binding(get: { store.settings.liveLyrics }, set: { store.settings.liveLyrics = $0; desk.tell() }))
            } footer: {
                Text(Tr("显示在锁屏和灵动岛上。自己签名安装时，扩展也要一起签名才会出现。", "On the lock screen and in the Dynamic Island. When you sign the app yourself, its extension has to be signed as well."))
            }
        }
        .navigationTitle(Tr("歌词外观", "Lyric Look"))
        .navigationBarTitleDisplayMode(.inline)
    }
}

/// Changes lyrics and times them along with the song.
struct LyricEditView: View {
    @EnvironmentObject private var store: PlayerStore
    @ObservedObject var desk: LyricDesk
    let song: Track
    @State private var editor: LyricEditor
    @State private var dirty = false
    @State private var asking = false
    @State private var pasting = false
    @State private var pasted = ""
    @State private var chosen: Chosen?

    private struct Chosen: Identifiable { let id: Int }

    init(desk: LyricDesk, song: Track, start: LyricDocument) {
        self.desk = desk
        self.song = song
        _editor = State(initialValue: LyricEditor(start))
    }

    private var here: Bool { store.currentTrack?.id == song.id && store.currentTrack?.uri == song.uri }
    private var nowMs: Int { Int(store.audio.currentPrecisePositionMs()) }

    private func change(_ act: (inout LyricEditor) -> Void) {
        act(&editor)
        dirty = true
    }

    var body: some View {
        VStack(spacing: 0) {
            controls.padding()
            ToolStatus(desk: store.fileDesk)
            Divider()
            ScrollViewReader { scroll in
                List {
                    ForEach(Array(editor.lines.enumerated()), id: \.offset) { i, l in
                        Button { chosen = Chosen(id: i) } label: { row(i, l) }
                            .id(i)
                            .swipeActions {
                                Button(Tr("删除", "Delete"), role: .destructive) { change { $0.remove(i) } }
                                Button(Tr("从这里打轴", "Time from here")) { change { $0.select(i) } }
                            }
                    }
                }
                .listStyle(.plain)
                .onChange(of: editor.line) { _, line in withAnimation { scroll.scrollTo(min(line, editor.lines.count - 1), anchor: .center) } }
            }
        }
        .navigationTitle(Tr("编辑歌词", "Edit Lyrics"))
        .navigationBarTitleDisplayMode(.inline)
        .interactiveDismissDisabled(dirty)
        .toolbar {
            ToolbarItem(placement: .cancellationAction) { Button(Tr("取消", "Cancel")) { if dirty { asking = true } else { desk.sheet = nil } } }
            ToolbarItem(placement: .confirmationAction) { Button(Tr("保存", "Save")) { save() }.disabled(!editor.canSave || song.id <= 0) }
            ToolbarItem(placement: .bottomBar) { more }
        }
        .confirmationDialog(Tr("歌词还没有保存", "The lyrics are not saved"), isPresented: $asking, titleVisibility: .visible) {
            Button(Tr("放弃修改", "Discard the changes"), role: .destructive) { desk.sheet = nil }
        }
        .sheet(isPresented: $pasting) { paste }
        .sheet(item: $chosen) { c in
            if editor.lines.indices.contains(c.id) { LyricLineView(line: editor.lines[c.id], play: { play(from: $0) }) { edit in change { edit(&$0, c.id) } }.presentationDetents([.medium, .large]) }
        }
    }

    private func save() {
        desk.keep(editor.document(), for: song)
        desk.sheet = nil
    }

    private func play(from ms: Int) {
        let at = Int64(max(0, ms - 300))
        if here, store.playbackState != .stopped { store.seek(toMs: at) } else { store.play(tracks: [song], startMs: at) }
    }

    private var controls: some View {
        VStack(alignment: .leading, spacing: 10) {
            nextWords.font(.title3.bold()).frame(maxWidth: .infinity, minHeight: 30, alignment: .leading)
            HStack(spacing: 18) {
                Button { if here { store.seek(toMs: Int64(max(0, nowMs - 3000))) } } label: { Image(systemName: "gobackward") }.accessibilityLabel(Tr("退 3 秒", "Back 3 seconds"))
                Button { if here { store.togglePlayPause() } else { store.play(tracks: [song]) } } label: { Image(systemName: here && store.playbackState == .playing ? "pause.fill" : "play.fill") }
                    .accessibilityLabel(Tr("播放或暂停", "Play or pause"))
                Button { if here { store.seek(toMs: Int64(nowMs + 3000)) } } label: { Image(systemName: "goforward") }.accessibilityLabel(Tr("进 3 秒", "On 3 seconds"))
                TimelineView(.periodic(from: .now, by: 0.05)) { _ in Text(here ? Self.time(nowMs) : "–").monospacedDigit().foregroundColor(.secondary) }
                Spacer()
                Button(Tr("撤销", "Undo")) { if editor.undo() { dirty = true } }.disabled(!editor.canUndo)
            }
            .buttonStyle(.borderless)
            HStack {
                Button { change { $0.tap(nowMs) } } label: { Text(Tr("打点", "Tap")).frame(maxWidth: .infinity) }
                    .buttonStyle(.borderedProminent).disabled(!here || store.playbackState != .playing || editor.line >= editor.lines.count)
                Button { change { $0.stop(nowMs) } } label: { Text(Tr("唱完", "End")).frame(maxWidth: 80) }
                    .buttonStyle(.bordered).disabled(!here || store.playbackState != .playing)
            }
            .controlSize(.large)
            Picker(Tr("打轴方式", "How to time"), selection: Binding(get: { editor.byWord }, set: { on in change { $0.setByWord(on) } })) {
                Text(Tr("逐行", "By line")).tag(false)
                Text(Tr("逐字", "By word")).tag(true)
            }
            .pickerStyle(.segmented)
            Text(hint).font(.caption).foregroundColor(.secondary)
        }
    }

    private var hint: String {
        if !here { return Tr("现在放的是别的歌，按播放回到这首。", "Another song is playing. Press play to come back to this one.") }
        if editor.missing > 0, editor.missing < editor.lines.count { return Tr("还有 \(editor.missing) 行没有时间，标完才能保存。", "\(editor.missing) lines have no time yet. Time them all before saving.") }
        return Tr("唱到这一行时按“打点”，后面有间奏时按“唱完”。", "Press Tap when the line is sung, and End when a rest follows.")
    }

    private var nextWords: Text {
        guard !editor.lines.isEmpty else { return Text(Tr("还没有歌词，先粘贴一份", "No lyrics yet. Paste some first")) }
        guard editor.lines.indices.contains(editor.line) else { return Text(Tr("全部标完了", "All lines are timed")) }
        let l = editor.lines[editor.line]
        guard editor.byWord else { return Text(l.text) }
        let words = editor.word > 0 ? l.words.map(\.text) : LyricLine(startMs: 0, endMs: 0, text: l.text, words: [], translation: nil).karaokeWords().map(\.text)
        return words.enumerated().reduce(Text("")) { sum, w in
            sum + Text(w.element).foregroundColor(w.offset < editor.word ? .secondary : w.offset == editor.word ? .accentColor : .primary)
        }
    }

    private func row(_ i: Int, _ l: EditLine) -> some View {
        HStack(spacing: 8) {
            Image(systemName: "play.fill").font(.caption2).foregroundColor(.accentColor).opacity(i == editor.line ? 1 : 0)
            Text(l.start.map(Self.time) ?? "–").font(.caption.monospacedDigit()).foregroundColor(.secondary).frame(width: 62, alignment: .leading)
            VStack(alignment: l.right ? .trailing : .leading, spacing: 1) {
                Text(l.text).foregroundColor(.primary)
                let under = [l.roman, l.translation].filter { !$0.isEmpty }.joined(separator: " / ")
                if !under.isEmpty { Text(under).font(.caption).foregroundColor(.secondary) }
            }
            .multilineTextAlignment(l.right ? .trailing : .leading)
            .frame(maxWidth: .infinity, alignment: l.right ? .trailing : .leading)
            if l.words.count > 1 { Text(Tr("逐字", "words")).font(.caption2).foregroundColor(.secondary) }
        }
    }

    private var more: some View {
        Menu {
            Button { pasted = ""; pasting = true } label: { Label(Tr("粘贴歌词…", "Paste Lyrics…"), systemImage: "doc.on.clipboard") }
            ForEach([-500, -100, 100, 500], id: \.self) { by in
                Button(by < 0 ? Tr("全部提前 \(-by) 毫秒", "All \(-by) ms Earlier") : Tr("全部推后 \(by) 毫秒", "All \(by) ms Later")) { change { $0.moveAll(by: by) } }
            }
            if editor.canSave, song.uri.hasPrefix("file://"), !song.isCue {
                Button(Tr("写入歌曲标签", "Write to Song Tags")) {
                    let text = LyricDesk.lrc(editor.document(), of: song)
                    store.fileDesk.write([(song, ["LYRICS": text])], savedLyrics: text)
                }.disabled(store.fileDesk.busy)
            }
            if editor.canSave, let url = LyricDesk.file(editor.document(), of: song) {
                ShareLink(item: url) { Label(Tr("导出 .lrc…", "Export .lrc…"), systemImage: "square.and.arrow.up") }
            }
            Button(role: .destructive) { change { $0.clear() } } label: { Label(Tr("清除全部时间", "Clear All Times"), systemImage: "clock.badge.xmark") }
            if desk.hasOwn(song) {
                Button(role: .destructive) { desk.keep(nil, for: song); desk.sheet = nil } label: { Label(Tr("恢复原来的歌词", "Back to the Original Lyrics"), systemImage: "arrow.uturn.backward") }
            }
        } label: {
            Label(Tr("更多", "More"), systemImage: "ellipsis.circle")
        }
    }

    private var paste: some View {
        NavigationStack {
            TextEditor(text: $pasted)
                .padding(8)
                .navigationTitle(Tr("粘贴歌词，每行一句", "Paste Lyrics, One Line Each"))
                .navigationBarTitleDisplayMode(.inline)
                .toolbar {
                    ToolbarItem(placement: .cancellationAction) { Button(Tr("取消", "Cancel")) { pasting = false } }
                    ToolbarItem(placement: .confirmationAction) {
                        Button(Tr("使用", "Use")) {
                            change { $0.replace(pasted) }
                            pasting = false
                        }
                        .disabled(pasted.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                    }
                }
        }
    }

    static func time(_ ms: Int) -> String { String(format: "%d:%02d.%02d", ms / 60000, ms / 1000 % 60, ms / 10 % 100) }
}

/// The texts and the time of one line.
private struct LyricLineView: View {
    typealias Edit = (inout LyricEditor, Int) -> Void
    @Environment(\.dismiss) private var dismiss
    let line: EditLine
    let play: (Int) -> Void
    let change: (@escaping Edit) -> Void
    @State private var text: String
    @State private var roman: String
    @State private var translation: String
    @State private var right: Bool
    @State private var added = ""

    init(line: EditLine, play: @escaping (Int) -> Void, change: @escaping (@escaping Edit) -> Void) {
        self.line = line
        self.play = play
        self.change = change
        _text = State(initialValue: line.text)
        _roman = State(initialValue: line.roman)
        _translation = State(initialValue: line.translation)
        _right = State(initialValue: line.right)
    }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    TextField(Tr("歌词", "Words"), text: $text)
                    TextField(Tr("音译", "Transliteration"), text: $roman)
                    TextField(Tr("翻译", "Translation"), text: $translation, axis: .vertical)
                    Toggle(Tr("第二位歌手（靠右）", "Second singer (at the right)"), isOn: $right)
                } footer: {
                    Text(Tr("改了歌词以后，逐字的时间要重新标。", "After the words have changed, the times of the words have to be set again."))
                }
                if let start = line.start {
                    Section {
                        Button(Tr("从这里播放", "Play from here")) { play(start) }
                        Button(Tr("提前 100 毫秒", "100 ms earlier")) { change { $0.move($1, by: -100) } }
                        Button(Tr("推后 100 毫秒", "100 ms later")) { change { $0.move($1, by: 100) } }
                    }
                }
                Section {
                    TextField(Tr("在下面加一行", "Add a line below"), text: $added)
                    Button(Tr("加上", "Add")) {
                        let text = added
                        change { $0.insert(at: $1 + 1, text) }
                        dismiss()
                    }
                    .disabled(added.trimmingCharacters(in: .whitespaces).isEmpty)
                }
            }
            .navigationTitle(Tr("这一行", "This Line"))
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button(Tr("完成", "Done")) {
                        let (text, roman, translation, right) = (text, roman, translation, right)
                        if text != line.text || roman != line.roman || translation != line.translation || right != line.right {
                            change { e, i in
                                e.setText(i, text)
                                e.setExtras(i, translation: translation, roman: roman, right: right)
                            }
                        }
                        dismiss()
                    }
                }
            }
        }
    }
}

/// Some lines of a song with its cover, as a picture to share.
struct LyricCardView: View {
    enum Style: CaseIterable { case cover, dark, light }
    private static let most = 12

    @EnvironmentObject private var store: PlayerStore
    @ObservedObject var desk: LyricDesk
    let song: Track
    let lyrics: LyricDocument
    @State private var chosen: Set<Int>
    @State private var style = Style.cover
    @State private var extras = true
    @State private var cover: UIImage?
    @State private var picture: UIImage?

    init(desk: LyricDesk, song: Track, lyrics: LyricDocument, first: Int) {
        self.desk = desk
        self.song = song
        self.lyrics = lyrics
        _chosen = State(initialValue: Set(first..<max(first, min(first + 4, lyrics.lines.count))))
    }

    var body: some View {
        List {
            Section {
                if let picture {
                    Image(uiImage: picture).resizable().scaledToFit().frame(maxHeight: 380).frame(maxWidth: .infinity)
                    ShareLink(item: Image(uiImage: picture), preview: SharePreview(song.displayTitle, image: Image(uiImage: picture))) { Label(Tr("分享或保存…", "Share or Save…"), systemImage: "square.and.arrow.up") }
                }
                Picker(Tr("样式", "Style"), selection: $style) {
                    Text(Tr("封面", "Cover")).tag(Style.cover)
                    Text(Tr("深色", "Dark")).tag(Style.dark)
                    Text(Tr("浅色", "Light")).tag(Style.light)
                }
                .pickerStyle(.segmented)
                Toggle(Tr("带翻译和音译", "With translation and transliteration"), isOn: $extras)
            }
            Section(Tr("点选歌词，最多 \(Self.most) 行", "Choose lines, \(Self.most) at the most")) {
                ForEach(Array(lyrics.lines.enumerated()), id: \.offset) { i, l in
                    Button {
                        if chosen.contains(i) { chosen.remove(i) } else if chosen.count < Self.most { chosen.insert(i) }
                    } label: {
                        HStack {
                            Text(l.text).foregroundColor(.primary)
                            Spacer()
                            if chosen.contains(i) { Image(systemName: "checkmark").foregroundColor(.accentColor) }
                        }
                    }
                    .accessibilityAddTraits(chosen.contains(i) ? .isSelected : [])
                }
            }
        }
        .navigationTitle(Tr("歌词分享图", "Lyrics as a Picture"))
        .navigationBarTitleDisplayMode(.inline)
        .toolbar { ToolbarItem(placement: .confirmationAction) { Button(Tr("完成", "Done")) { desk.sheet = nil } } }
        .task {
            cover = await store.loadArtwork(for: song)
            draw()
        }
        .onChange(of: chosen) { _, _ in draw() }
        .onChange(of: style) { _, _ in draw() }
        .onChange(of: extras) { _, _ in draw() }
    }

    private func draw() {
        let lines = chosen.sorted().map { lyrics.lines[$0] }
        guard !lines.isEmpty else { picture = nil; return }
        var look = desk.look
        look.translation = extras
        look.roman = extras
        let renderer = ImageRenderer(content: LyricCard(song: song, lines: lines, cover: cover, style: style, look: look))
        renderer.scale = 3
        picture = renderer.uiImage
    }
}

/// Laid out at a third of the size it is drawn at: 1080 points wide in the end.
struct LyricCard: View {
    let song: Track
    let lines: [LyricLine]
    let cover: UIImage?
    let style: LyricCardView.Style
    let look: LyricLook

    var body: some View {
        let ink: Color = style == .light ? Color(red: 0.11, green: 0.12, blue: 0.15) : .white
        let size: CGFloat = lines.count > 8 ? 15.5 : lines.map(\.text.count).reduce(0, +) > 160 ? 17 : 19.5
        let side: Alignment = look.centered ? .center : .leading
        func font(_ size: CGFloat, _ weight: Font.Weight) -> Font { look.font.isEmpty ? .system(size: size, weight: weight) : .custom(look.font, fixedSize: size).weight(weight) }
        return VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 12) {
                ZStack {
                    ink.opacity(0.12)
                    if let cover { Image(uiImage: cover).resizable().scaledToFill() }
                }
                .frame(width: 56, height: 56).clipShape(RoundedRectangle(cornerRadius: 5))
                VStack(alignment: .leading, spacing: 1) {
                    Text(song.displayTitle).font(font(14, .bold)).lineLimit(1)
                    Text(song.displayArtist).font(font(10.5, .semibold)).lineLimit(1).opacity(0.75)
                }
            }
            .padding(.bottom, 24)
            Spacer(minLength: 0)
            ForEach(Array(lines.enumerated()), id: \.offset) { i, l in
                VStack(alignment: look.centered ? .center : .leading, spacing: 2) {
                    Text(l.text).font(font(size, .bold))
                    if look.roman, let roman = l.reading?.text ?? l.roman { Text(roman).font(font(size * 0.52, .semibold)).opacity(0.7) }
                    if look.translation, let translation = l.translation { Text(translation).font(font(size * 0.6, .semibold)).opacity(0.72) }
                }
                .multilineTextAlignment(look.centered ? .center : .leading)
                .fixedSize(horizontal: false, vertical: true)
                .frame(maxWidth: .infinity, alignment: side)
                .padding(.top, i == 0 ? 0 : size * 0.5)
            }
            Spacer(minLength: 24)
            Text("Old Player").font(font(8.7, .semibold)).opacity(0.5)
        }
        .foregroundColor(ink)
        .padding(28)
        .frame(width: 360)
        .frame(minHeight: 360)
        .background { back }
        .clipped()
    }

    @ViewBuilder
    private var back: some View {
        switch style {
        case .light: LinearGradient(colors: [Color(red: 0.98, green: 0.99, blue: 0.99), Color(red: 0.89, green: 0.91, blue: 0.93)], startPoint: .top, endPoint: .bottom)
        default:
            ZStack {
                LinearGradient(colors: [Color(red: 0.14, green: 0.15, blue: 0.2), Color(red: 0.05, green: 0.06, blue: 0.08)], startPoint: .top, endPoint: .bottom)
                if style == .cover, let soft = cover.flatMap(Self.soften) {
                    Image(uiImage: soft).resizable().interpolation(.high).scaledToFill()
                    Color.black.opacity(0.47) // light covers too must leave white letters readable
                }
            }
        }
    }

    /// A few points are enough: made large again they are a blur.
    private static func soften(_ image: UIImage) -> UIImage? {
        func shrink(_ image: UIImage, _ side: CGFloat) -> UIImage {
            let format = UIGraphicsImageRendererFormat()
            format.scale = 1
            return UIGraphicsImageRenderer(size: CGSize(width: side, height: side), format: format).image { _ in image.draw(in: CGRect(x: 0, y: 0, width: side, height: side)) }
        }
        return shrink(shrink(image, 48), 6)
    }
}
