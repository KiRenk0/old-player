import OldPlayerCore
import SwiftUI
import UniformTypeIdentifiers

struct ToolStatus: View {
    @ObservedObject var desk: FileDesk
    var body: some View {
        if !desk.message.isEmpty {
            HStack {
                if desk.busy { ProgressView() }
                Text(desk.message).font(.footnote).textSelection(.enabled)
                if desk.busy { Button(Tr("停止", "Stop")) { desk.cancel() } }
            }.padding(.horizontal)
        }
    }
}

struct FileToolList: View {
    let songs: [Track]
    @ObservedObject var desk: FileDesk
    @Environment(\.dismiss) private var dismiss
    var body: some View {
        let local = songs.filter { $0.uri.hasPrefix("file://") }
        let editable = local.filter { !$0.isCue }
        List {
            ToolStatus(desk: desk)
            Section {
                NavigationLink(Tr("转换格式", "Convert")) { BatchView(songs: local, desk: desk, converting: true) }
                NavigationLink(Tr("检查完整性", "Check Integrity")) { AudioCheckView(songs: local, desk: desk) }
                if local.count == 2 {
                    NavigationLink(Tr("逐位比较与 ABX 盲听", "Bit Comparison and ABX")) { ListeningView(songs: local, desk: desk) }
                }
            } header: { Text(Tr("本地音轨 · \(local.count)", "Local tracks · \(local.count)")) } footer: { Text(Tr("仅处理应用和授权文件夹里的歌曲。选两首可比较。", "Only songs in the app or authorised folders. Select two to compare.")) }
            .disabled(local.isEmpty || desk.busy)
            Section(Tr("独立文件 · \(editable.count)", "Individual files · \(editable.count)")) {
                NavigationLink(Tr("编辑标签与批量脚本", "Tags and Batch Scripts")) { TagStepsView(songs: editable, desk: desk) }
                NavigationLink(Tr("移动、复制或删除", "Move, Copy or Delete")) { BatchView(songs: editable, desk: desk, converting: false) }
                NavigationLink(Tr("联网查标签", "Look Up Tags")) { TagSearchView(songs: editable, desk: desk) }
                let gains = editable.filter { $0.trackGain != nil || $0.albumGain != nil }
                Button(Tr("写入已测量的响度 · \(gains.count)", "Write ReplayGain · \(gains.count)")) {
                    desk.write(gains.map { ($0, TagFields.gainTags($0)) })
                }.disabled(gains.isEmpty)
            }.disabled(editable.isEmpty || desk.busy)
            if let last = desk.history.last {
                Button(Tr("撤销", "Undo") + " · " + last.step.to.lastPathComponent) { desk.undo() }.disabled(desk.busy)
            }
        }
        .navigationTitle(Tr("文件工具", "File Tools"))
        .toolbar { Button(Tr("完成", "Done")) { dismiss() } }
    }
}

struct BatchView: View {
    let songs: [Track]
    @ObservedObject var desk: FileDesk
    let converting: Bool
    @AppStorage("convertPresets") private var saved = "[]"
    @State private var preset = ConvertPreset(name: "FLAC")
    @State private var name = ""
    @State private var operation = FileBatch.Operation.copy
    @State private var pattern = "%album artist%/[%album%/][%tracknumber% ]%title%"
    @State private var root = LibraryScanner.documentsDirectory().appendingPathComponent("Exports", isDirectory: true)
    @State private var plan = [FileBatch.Step]()
    @State private var choosing = false
    @State private var confirming = false
    @State private var error = ""
    private var mode: FileBatch.Operation { converting ? .convert : operation }
    private var ready: [FileBatch.Step] { plan.filter { $0.problem == nil } }
    private var own: [ConvertPreset] { ConvertPreset.read(saved) }
    private var presets: [ConvertPreset] { own + ConvertPreset.usual.filter { p in !own.contains { $0.name == p.name } } }

    var body: some View {
        Form {
            ToolStatus(desk: desk)
            Group {
                if converting { conversion } else {
                    Picker(Tr("操作", "Action"), selection: $operation) {
                        Text(Tr("复制", "Copy")).tag(FileBatch.Operation.copy)
                        Text(Tr("移动", "Move")).tag(FileBatch.Operation.move)
                        Text(Tr("删除", "Delete")).tag(FileBatch.Operation.remove)
                    }.pickerStyle(.segmented)
                }
                if mode != .remove {
                    Section {
                        Button { choosing = true } label: { Label(root.lastPathComponent, systemImage: "folder") }
                        TextField(Tr("命名格式", "Name pattern"), text: converting ? $preset.pattern : $pattern).textInputAutocapitalization(.never).autocorrectionDisabled()
                        if converting { Toggle(Tr("同名时加编号", "Number duplicate names"), isOn: Binding(get: { preset.exists == .number }, set: { preset.exists = $0 ? .number : .skip })) }
                    } footer: { Text(Tr("用 / 分隔文件夹。已有文件不会被替换。", "Separate folders with /. Existing files are kept.")) }
                }
                Button(Tr("生成预览", "Preview")) { preview() }
                if !error.isEmpty { Text(error).foregroundStyle(.red) }
                if !plan.isEmpty {
                    Section(Tr("预览", "Preview")) {
                        ForEach(plan.indices, id: \.self) { i in
                            let row = plan[i]
                            VStack(alignment: .leading) {
                                Text(row.from.path).font(.caption).foregroundStyle(.secondary)
                                if mode != .remove { Text(row.to.path) }
                                if let warning = row.problem { Text(warning).foregroundStyle(.red) }
                            }
                        }
                        Button(Tr("执行 · \(ready.count)", "Apply · \(ready.count)"), role: mode == .remove ? .destructive : nil) {
                            if mode == .remove { confirming = true } else { execute() }
                        }.disabled(ready.isEmpty)
                    }
                }
            }.disabled(desk.busy)
        }
        .navigationTitle(converting ? Tr("转换格式", "Convert") : Tr("整理文件", "Organise Files"))
        .navigationBarTitleDisplayMode(.inline)
        .onChange(of: preset) { _, _ in plan = [] }
        .onChange(of: pattern) { _, _ in plan = [] }
        .onChange(of: operation) { _, _ in plan = [] }
        .fileImporter(isPresented: $choosing, allowedContentTypes: [.folder]) { result in
            if case .success(let selected) = result { root = selected; plan = [] }
        }
        .confirmationDialog(Tr("永久删除预览中的 \(ready.count) 个文件？", "Permanently delete \(ready.count) previewed files?"), isPresented: $confirming, titleVisibility: .visible) {
            Button(Tr("永久删除", "Delete Permanently"), role: .destructive) { execute() }
        }
    }

    private var conversion: some View {
        Group {
            Section {
                Menu(Tr("预设", "Preset") + " · " + preset.name) {
                    ForEach(presets, id: \.name) { value in Button(value.name) { preset = value } }
                }
                Picker(Tr("格式", "Format"), selection: Binding(get: { preset.format }, set: { value in preset.format = value; preset.bits = 0; preset.rate = 0; preset.quality = value.qualities[0] })) {
                    ForEach(FileFormat.allCases, id: \.self) { Text($0.shown).tag($0) }
                }
                if preset.format.qualities.count > 1 {
                    Picker(Tr("质量", "Quality"), selection: Binding(get: { preset.format.quality(preset.quality) }, set: { preset.quality = $0 })) {
                        ForEach(preset.format.qualities, id: \.self) { Text($0).tag($0) }
                    }
                }
                if preset.format.isLossless {
                    Picker(Tr("位深", "Bit depth"), selection: $preset.bits) {
                        Text(Tr("原始", "Source")).tag(0)
                        ForEach(preset.format.bits, id: \.self) { Text("\($0) bit").tag($0) }
                    }
                }
                Picker(Tr("采样率", "Sample rate"), selection: $preset.rate) {
                    Text(Tr("自动", "Automatic")).tag(0)
                    ForEach([44100, 48000, 88200, 96000, 176400, 192000].filter { preset.format.fitRate($0) == $0 }, id: \.self) { Text("\($0) Hz").tag($0) }
                }
                Picker(Tr("声道", "Channels"), selection: $preset.channels) {
                    Text(Tr("原始", "Source")).tag(0)
                    Text(Tr("单声道", "Mono")).tag(1)
                    Text(Tr("立体声", "Stereo")).tag(2)
                }
            }
            Section {
                Toggle(Tr("保留标签与歌词", "Keep tags and lyrics"), isOn: $preset.tags)
                Toggle(Tr("保留封面", "Keep artwork"), isOn: $preset.cover)
                Toggle(Tr("使用当前效果链", "Apply current effects"), isOn: $preset.effects)
                Picker("ReplayGain", selection: $preset.gain) {
                    ForEach([ReplayGainMode.off, .track, .album]) { Text($0.title).tag($0) }
                }
                Toggle(Tr("合并并生成 CUE", "Merge and create CUE"), isOn: $preset.merge)
            }
            DisclosureGroup(Tr("管理预设", "Manage Presets")) {
                TextField(Tr("预设名称", "Preset name"), text: $name)
                Button(Tr("保存预设", "Save Preset")) {
                    preset.name = name.trimmingCharacters(in: .whitespacesAndNewlines)
                    saved = ConvertPreset.write(own.filter { $0.name != preset.name } + [preset])
                }.disabled(name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                if own.contains(where: { $0.name == preset.name }) {
                    Button(Tr("删除预设", "Delete Preset"), role: .destructive) { saved = ConvertPreset.write(own.filter { $0.name != preset.name }) }
                }
            }
        }
    }

    private func preview() {
        plan = []; error = ""
        do {
            plan = try desk.access.use(songs, extra: [root]) {
                try FileBatch.plan(songs, operation: mode, root: root, pattern: converting ? preset.pattern : pattern, preset: preset)
            }
        } catch let failure { error = failure.localizedDescription }
    }
    private func execute() { desk.apply(ready, preset: preset); plan = [] }
}

struct TagStepsView: View {
    let songs: [Track]
    @ObservedObject var desk: FileDesk
    @State private var steps = [TagStep(.set, field: "TITLE", text: "%title%")]
    @State private var name = ""
    @State private var error = ""
    @State private var changes = [TagChange]()
    @State private var scripts = UserDefaults.standard.dictionary(forKey: "tagScripts") as? [String: String] ?? [:]

    /// A text field may still ask for its step for a moment after that step was removed.
    private func step(_ i: Int) -> Binding<TagStep> {
        Binding(get: { steps.indices.contains(i) ? steps[i] : TagStep(.trim, field: "*") }, set: { if steps.indices.contains(i) { steps[i] = $0 } })
    }

    var body: some View {
        Form {
            ToolStatus(desk: desk)
            Section {
                Menu(Tr("加载脚本", "Load Script")) {
                    ForEach(scripts.keys.sorted(), id: \.self) { key in
                        Button(key) { name = key; steps = TagScript.read(scripts[key] ?? "[]") }
                    }
                }.disabled(scripts.isEmpty)
                TextField(Tr("脚本名称", "Script name"), text: $name)
                Button(Tr("保存脚本", "Save Script")) { scripts[name] = TagScript.write(steps) }.disabled(name.isEmpty)
                if scripts[name] != nil { Button(Tr("删除脚本", "Delete Script"), role: .destructive) { scripts[name] = nil } }
            }
            ForEach(steps.indices, id: \.self) { i in
                TagStepEditor(step: step(i), index: i, remove: { steps.remove(at: i) }, up: { if i > 0 { steps.swapAt(i - 1, i) } })
            }
            Button(Tr("添加步骤", "Add Step")) { steps.append(TagStep(.trim, field: "*")) }
            Button(Tr("预览改动", "Preview Changes")) {
                do { changes = try TagScript.run(songs, steps); error = changes.isEmpty ? Tr("没有改动", "No changes") : "" }
                catch let e { changes = []; error = e.localizedDescription }
            }
            if !error.isEmpty { Text(error) }
            ForEach(changes.indices, id: \.self) { i in
                let c = changes[i]
                VStack(alignment: .leading) {
                    Text(c.track.displayTitle + " · " + c.field).font(.caption)
                    Text(c.old + " → " + (c.new.isEmpty ? Tr("删除", "Remove") : c.new))
                }
            }
            if !changes.isEmpty {
                Button(Tr("写入文件", "Write to Files")) {
                    let groups = Dictionary(grouping: changes, by: { $0.track.uri })
                    desk.write(groups.values.map { group in (group[0].track, Dictionary(group.map { ($0.field, $0.new) }, uniquingKeysWith: { _, b in b })) })
                    changes = []
                }.disabled(desk.busy)
            }
        }
        .onChange(of: steps) { _, _ in changes = []; error = "" }
        .onChange(of: scripts) { _, value in UserDefaults.standard.set(value, forKey: "tagScripts") }
        .navigationTitle(Tr("标签脚本", "Tag Scripts"))
    }
}

private struct TagStepEditor: View {
    @Binding var step: TagStep
    let index: Int
    let remove: () -> Void, up: () -> Void
    private func title(_ a: TagAction) -> String {
        switch a {
        case .set: return Tr("设为", "Set")
        case .remove: return Tr("移除", "Remove")
        case .keep: return Tr("只保留", "Keep only")
        case .replace: return Tr("替换", "Replace")
        case .guess: return Tr("从文件名读取", "From file name")
        case .number: return Tr("自动编号", "Auto number")
        case .caseText: return Tr("大小写", "Change case")
        case .trim: return Tr("整理空格", "Tidy spaces")
        }
    }
    /// What a step starts with. Only the picker asks for it: a script that is loaded, or a step that moves up, keeps its contents.
    private static func fresh(_ a: TagAction) -> TagStep {
        switch a {
        case .set: return TagStep(a, field: "TITLE", text: "%title%")
        case .guess: return TagStep(a, text: "%artist% - %title%")
        case .number: return TagStep(a, field: "TRACKNUMBER", text: "1", with: "album")
        case .caseText: return TagStep(a, field: "TITLE", with: "title")
        case .keep: return TagStep(a, text: "TITLE; ARTIST; ALBUM; ALBUMARTIST; TRACKNUMBER; DISCNUMBER; DATE; GENRE")
        case .trim, .replace: return TagStep(a, field: "*")
        case .remove: return TagStep(a, field: "COMMENT")
        }
    }
    private var action: Binding<TagAction> {
        Binding(get: { step.action }, set: { new in if new != step.action { step = Self.fresh(new) } })
    }
    private var hasField: Bool { step.action != .guess && step.action != .keep }
    private var hasText: Bool {
        switch step.action {
        case .set, .replace, .guess, .number, .keep: return true
        case .remove, .caseText, .trim: return false
        }
    }

    // In pieces, because the compiler gives up on all of it at once.
    var body: some View {
        Section(Tr("步骤 \(index + 1)", "Step \(index + 1)")) {
            Picker(Tr("操作", "Action"), selection: action) {
                ForEach(TagAction.allCases, id: \.self) { (a: TagAction) in Text(title(a)).tag(a) }
            }
            if hasField { field }
            if hasText {
                TextField(Tr("值、格式或起始编号", "Value, pattern or starting number"), text: $step.text, axis: .vertical)
                    .autocorrectionDisabled()
                    .textInputAutocapitalization(.never)
            }
            if step.action == .replace { TextField(Tr("替换为", "Replace with"), text: $step.with) }
            if step.action == .number { restart }
            if step.action == .caseText { letters }
            if index > 0 { Button(Tr("上移", "Move Up"), action: up) }
            Button(Tr("删除这一步", "Remove Step"), role: .destructive, action: remove)
        }
    }

    @ViewBuilder private var field: some View {
        TextField(Tr("字段名（可自定义）", "Field or custom name"), text: $step.field).autocorrectionDisabled()
        Menu(Tr("常用字段", "Common Fields")) {
            ForEach(TagFields.known, id: \.self) { (name: String) in Button(name) { step.field = name } }
        }
    }
    private var restart: some View {
        Picker(Tr("重新编号", "Start over"), selection: $step.with) {
            Text(Tr("连续", "Never")).tag("")
            Text(Tr("专辑", "Album")).tag("album")
            Text(Tr("碟", "Disc")).tag("disc")
        }
    }
    private var letters: some View {
        Picker(Tr("大小写", "Case"), selection: $step.with) {
            Text(Tr("每词首字母大写", "Title Case")).tag("title")
            Text(Tr("句首大写", "Sentence case")).tag("first")
            Text("ABC").tag("upper")
            Text("abc").tag("lower")
        }
    }
}
