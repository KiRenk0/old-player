import OldPlayerCore
import SwiftUI

// MARK: - Smart Playlists

struct SmartPlaylistsView: View {
    @EnvironmentObject private var store: PlayerStore
    @State private var showEditor = false
    @State private var editing: SmartPlaylist?

    var body: some View {
        List {
            Section(Tr("快速预设", "Quick Presets")) {
                ForEach(SmartPlaylistPresets.all) { p in
                    Button {
                        store.saveSmartPlaylist(name: p.title, spec: p.spec)
                        store.toast(Tr("已添加：\(p.title)", "Added: \(p.title)"))
                    } label: {
                        HStack {
                            Image(systemName: "sparkles")
                                .foregroundColor(.accentColor)
                            Text(p.title)
                            Spacer()
                            Text("\(SmartPlaylistEngine.evaluate(tracks: store.tracks, spec: p.spec).count)")
                                .foregroundColor(.secondary)
                        }
                    }
                }
            }

            Section(Tr("我的智能播放列表", "My Smart Playlists")) {
                if store.smartPlaylists.isEmpty {
                    Text(Tr("暂无智能播放列表", "No smart playlists yet"))
                        .foregroundColor(.secondary)
                } else {
                    ForEach(store.smartPlaylists) { sp in
                        let matched = store.evaluateSmartPlaylist(sp)
                        HStack {
                            VStack(alignment: .leading, spacing: 2) {
                                Text(sp.name).fontWeight(.semibold)
                                Text(store.songCount(matched.count))
                                    .font(.caption)
                                    .foregroundColor(.secondary)
                            }
                            Spacer()
                            Button(Tr("播放", "Play")) {
                                store.play(tracks: matched, startIndex: 0)
                            }
                            .buttonStyle(.bordered)
                            .disabled(matched.isEmpty)
                        }
                        .swipeActions {
                            Button(role: .destructive) { store.deleteSmartPlaylist(sp) } label: {
                                Label(Tr("删除", "Delete"), systemImage: "trash")
                            }
                            Button {
                                editing = sp
                                showEditor = true
                            } label: {
                                Label(Tr("编辑", "Edit"), systemImage: "pencil")
                            }
                            .tint(.blue)
                        }
                    }
                }
            }
        }
        .navigationTitle(Tr("智能播放列表", "Smart Playlists"))
        .toolbar {
            ToolbarItem(placement: .primaryAction) {
                Button {
                    editing = nil
                    showEditor = true
                } label: {
                    Image(systemName: "plus")
                }
            }
        }
        .sheet(isPresented: $showEditor) {
            SmartPlaylistEditorSheet(existing: editing)
                .environmentObject(store)
        }
    }
}

private struct SmartPlaylistEditorSheet: View {
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.dismiss) private var dismiss
    let existing: SmartPlaylist?

    @State private var name = ""
    @State private var matchAll = true
    @State private var rules: [SmartRule] = [SmartRule(field: "rating", op: ">=", value: "4")]
    @State private var query = ""
    @State private var sortBy = "rating"
    @State private var sortDesc = true
    @State private var limit = 0

    /// What is wrong with the search; nil when it is fine.
    private var problem: String? {
        if case .failed(let message) = TrackQuery.parse(query, tagNames: TrackQuery.names(in: store.tracks)) { return message }
        return nil
    }

    var body: some View {
        NavigationStack {
            Form {
                Section(Tr("基本信息", "Details")) {
                    TextField(Tr("列表名称", "Playlist name"), text: $name)
                    Toggle(Tr("匹配全部规则", "Match all rules"), isOn: $matchAll)
                }

                Section {
                    TextField(Tr("查询", "Search"), text: $query)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                } header: {
                    Text(Tr("查询", "Search"))
                } footer: {
                    Text(problem.map { "⚠ " + $0 } ?? Tr("可以留空。歌曲要同时符合查询和下面的条件，例如：genre HAS rock AND play_count GREATER 5 SORT BY %year%", "May be empty. Songs must match this and the rules below, for example: genre HAS rock AND play_count GREATER 5 SORT BY %year%"))
                }

                Section(Tr("规则", "Rules")) {
                    ForEach(rules.indices, id: \.self) { idx in
                        let numeric = SmartPlaylistEngine.isNumeric(rules[idx].field)
                        VStack(spacing: 6) {
                            HStack {
                                Picker(Tr("字段", "Field"), selection: $rules[idx].field) {
                                    ForEach(SmartPlaylistEngine.fields) { f in
                                        Text(f.title).tag(f.field)
                                    }
                                }
                                .labelsHidden()
                                Picker(Tr("条件", "Op"), selection: $rules[idx].op) {
                                    let ops = numeric ? SmartPlaylistEngine.numericOps : SmartPlaylistEngine.textOps
                                    ForEach(ops, id: \.op) { pair in
                                        Text(pair.label).tag(pair.op)
                                    }
                                }
                                .labelsHidden()
                            }
                            TextField(Tr("值", "Value"), text: $rules[idx].value)
                                .textInputAutocapitalization(.never)
                        }
                    }
                    .onDelete { offsets in rules.remove(atOffsets: offsets) }

                    Button {
                        rules.append(SmartRule(field: "genre", op: "contains", value: ""))
                    } label: {
                        Label(Tr("添加规则", "Add rule"), systemImage: "plus.circle")
                    }
                }

                Section(Tr("排序与数量", "Order & Limit")) {
                    Picker(Tr("排序", "Sort by"), selection: $sortBy) {
                        Text(Tr("默认", "Default")).tag("")
                        Text(Tr("标题", "Title")).tag("title")
                        Text(Tr("艺术家", "Artist")).tag("artist")
                        Text(Tr("年份", "Year")).tag("year")
                        Text(Tr("添加时间", "Added")).tag("added")
                        Text(Tr("播放次数", "Plays")).tag("plays")
                        Text(Tr("星级", "Rating")).tag("rating")
                    }
                    Toggle(Tr("降序", "Descending"), isOn: $sortDesc)
                    Stepper(Tr("数量上限：\(limit == 0 ? "不限" : "\(limit)")", "Limit: \(limit == 0 ? "All" : "\(limit)")"), value: $limit, in: 0...500, step: 10)
                }
            }
            .navigationTitle(existing == nil ? Tr("新建智能列表", "New Smart Playlist") : Tr("编辑智能列表", "Edit Smart Playlist"))
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button(Tr("取消", "Cancel")) { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button(Tr("保存", "Save")) {
                        let spec = SmartSpec(matchAll: matchAll, rules: rules, sortBy: sortBy, sortDesc: sortDesc, limit: limit, query: query.trimmingCharacters(in: .whitespacesAndNewlines))
                        store.saveSmartPlaylist(id: existing?.id, name: name.isEmpty ? Tr("智能列表", "Smart Playlist") : name, spec: spec)
                        dismiss()
                    }
                    .disabled(problem != nil)
                }
            }
            .onAppear {
                if let existing {
                    name = existing.name
                    let spec = SmartSpec.parse(existing.rulesJson)
                    matchAll = spec.matchAll
                    query = spec.query
                    rules = spec.rules.isEmpty && spec.query.isEmpty ? [SmartRule(field: "rating", op: ">=", value: "4")] : spec.rules
                    sortBy = spec.sortBy
                    sortDesc = spec.sortDesc
                    limit = spec.limit
                }
            }
        }
    }
}

// MARK: - Network Sources (WebDAV / Subsonic)

struct NetworkSourcesView: View {
    @EnvironmentObject private var store: PlayerStore
    @State private var showAdd = false
    @State private var cacheSizeMb = "0.0 MB"
    @State private var statusMessage: String?

    var body: some View {
        List {
            Section(Tr("已添加服务器", "Configured Servers")) {
                if store.settings.networkSources.isEmpty {
                    Text(Tr("默认离线。可添加 WebDAV 或 Subsonic / Navidrome 音乐服务器。", "Offline by default. Add a WebDAV or Subsonic / Navidrome server."))
                        .font(.caption)
                        .foregroundColor(.secondary)
                }
                ForEach(store.settings.networkSources) { src in
                    VStack(alignment: .leading, spacing: 4) {
                        HStack {
                            Text(src.name).fontWeight(.semibold)
                            Spacer()
                            Text(src.kind.title).font(.caption).foregroundColor(.secondary)
                        }
                        Text(src.address).font(.caption).foregroundColor(.secondary).lineLimit(1)
                        HStack(spacing: 10) {
                            Button(Tr("扫描", "Scan")) {
                                Task {
                                    statusMessage = Tr("正在扫描 \(src.name)…", "Scanning \(src.name)…")
                                    do {
                                        let count = try await store.scanNetworkSource(src)
                                        statusMessage = Tr("已扫描 \(count) 首", "Scanned \(count) tracks")
                                    } catch {
                                        statusMessage = error.localizedDescription
                                    }
                                }
                            }
                            .buttonStyle(.bordered)
                            .font(.caption)

                            Button(Tr("删除", "Remove"), role: .destructive) {
                                store.removeNetworkSource(src)
                            }
                            .font(.caption)
                        }
                    }
                    .padding(.vertical, 3)
                }
            }

            if let statusMessage {
                Section(Tr("状态", "Status")) {
                    Text(statusMessage).font(.caption)
                }
            }

            Section(Tr("缓存与 SMB", "Cache & SMB")) {
                HStack {
                    Text(Tr("音频缓存", "Audio Cache"))
                    Spacer()
                    Text(cacheSizeMb).foregroundColor(.secondary)
                }
                Button(Tr("清空网络缓存", "Clear Network Cache"), role: .destructive) {
                    Task {
                        await store.remoteCache.clearCache()
                        cacheSizeMb = "0.0 MB"
                    }
                }
                Text(Tr("SMB 共享可直接通过 iOS「文件」App（连接服务器）挂载，然后在「曲库 → 导入音乐文件夹」中选择。", "SMB shares can be mounted in the iOS Files app (Connect to Server), then imported via Import Music Folder."))
                    .font(.caption)
                    .foregroundColor(.secondary)
            }
        }
        .navigationTitle(Tr("网络曲库", "Network Library"))
        .toolbar {
            ToolbarItem(placement: .primaryAction) {
                Button { showAdd = true } label: { Image(systemName: "plus") }
            }
        }
        .task {
            let bytes = await store.remoteCache.cacheSizeBytes()
            cacheSizeMb = String(format: "%.1f MB", Double(bytes) / (1024 * 1024))
        }
        .sheet(isPresented: $showAdd) {
            AddNetworkSourceSheet().environmentObject(store)
        }
    }
}

private struct AddNetworkSourceSheet: View {
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.dismiss) private var dismiss
    @State private var kind: SourceKind = .webDav
    @State private var name = ""
    @State private var address = "https://"
    @State private var user = ""
    @State private var password = ""
    @State private var testStatus: String?

    var body: some View {
        NavigationStack {
            Form {
                Picker(Tr("类型", "Kind"), selection: $kind) {
                    ForEach(SourceKind.allCases) { k in Text(k.title).tag(k) }
                }
                TextField(Tr("名称", "Name"), text: $name)
                TextField(Tr("地址 (https://...)", "Address (https://...)"), text: $address)
                    .keyboardType(.URL)
                    .textInputAutocapitalization(.never)
                TextField(Tr("用户名", "Username"), text: $user)
                    .textInputAutocapitalization(.never)
                SecureField(Tr("密码（存入钥匙串）", "Password (stored in Keychain)"), text: $password)

                Button(Tr("测试连接", "Test Connection")) {
                    let cfg = SourceConfig(kind: kind, name: name.isEmpty ? kind.title : name, address: address, user: user)
                    Task {
                        do {
                            try await store.testNetworkSource(cfg, password: password)
                            testStatus = Tr("连接成功", "Connection succeeded")
                        } catch {
                            testStatus = error.localizedDescription
                        }
                    }
                }
                if let testStatus {
                    Text(testStatus).font(.caption).foregroundColor(.secondary)
                }
            }
            .navigationTitle(Tr("添加服务器", "Add Server"))
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button(Tr("取消", "Cancel")) { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button(Tr("保存", "Save")) {
                        let cfg = SourceConfig(kind: kind, name: name.isEmpty ? kind.title : name, address: address, user: user)
                        store.addNetworkSource(cfg, password: password)
                        dismiss()
                    }
                }
            }
        }
    }
}

// MARK: - WebDAV Sync

struct WebDavSyncView: View {
    @EnvironmentObject private var store: PlayerStore
    @State private var password = KeychainStore.load(key: "webdav.sync.password") ?? ""
    @State private var statusText: String?
    @State private var syncing = false

    var body: some View {
        Form {
            Section {
                Text(Tr("仅在你点击“立即同步”时连接你自己的 WebDAV 目录，合并播放列表、智能列表、评分、播放次数与历史记录（oldplayer-sync.json）。", "Connects only when you tap Sync Now to merge playlists, smart playlists, ratings, play counts, and history via your own WebDAV folder (oldplayer-sync.json)."))
                    .font(.caption)
                    .foregroundColor(.secondary)
            }
            Section(Tr("WebDAV 同步设置", "Sync Settings")) {
                TextField(Tr("目录地址 (https://...)", "Folder URL (https://...)"), text: Binding(
                    get: { store.settings.webDavSyncUrl },
                    set: { store.settings.webDavSyncUrl = $0 }
                ))
                .keyboardType(.URL)
                .textInputAutocapitalization(.never)
                TextField(Tr("用户名", "Username"), text: Binding(
                    get: { store.settings.webDavSyncUser },
                    set: { store.settings.webDavSyncUser = $0 }
                ))
                .textInputAutocapitalization(.never)
                SecureField(Tr("密码（存入钥匙串）", "Password (Keychain)"), text: $password)
            }
            Section {
                Button {
                    syncing = true
                    Task {
                        do {
                            let s = try await store.syncWebDav(password: password)
                            statusText = Tr("同步完成：匹配 \(s.tracksMerged) 首，列表 \(s.playlistsMerged)，历史 +\(s.historyAdded)", "Synced: \(s.tracksMerged) tracks, \(s.playlistsMerged) playlists, +\(s.historyAdded) history")
                        } catch {
                            statusText = error.localizedDescription
                        }
                        syncing = false
                    }
                } label: {
                    HStack {
                        if syncing { ProgressView().padding(.trailing, 4) }
                        Text(Tr("立即同步", "Sync Now"))
                    }
                }
                .disabled(syncing || store.settings.webDavSyncUrl.isEmpty)

                if let statusText {
                    Text(statusText).font(.caption).foregroundColor(.secondary)
                }
            }
        }
        .navigationTitle(Tr("WebDAV 同步", "WebDAV Sync"))
    }
}

// MARK: - Last.fm

struct LastFmView: View {
    @EnvironmentObject private var store: PlayerStore
    @State private var apiKey = ""
    @State private var apiSecret = ""
    @State private var username = ""
    @State private var password = ""
    @State private var period = "1month"
    @State private var statusText: String?

    var body: some View {
        Form {
            Section {
                Toggle(Tr("启用 Last.fm 听歌记录", "Enable Last.fm Scrobbling"), isOn: Binding(
                    get: { store.settings.lastFmEnabled },
                    set: { store.settings.lastFmEnabled = $0 }
                ))
                Toggle(Tr("发送“正在播放”", "Send Now Playing"), isOn: Binding(
                    get: { store.settings.lastFmNowPlaying },
                    set: { store.settings.lastFmNowPlaying = $0 }
                ))
                Text(Tr("默认关闭。开启后，仅在达到播放阈值时向 ws.audioscrobbler.com 发送歌曲元数据，离线时先排队等待补发。Secret 与 Session Key 加密存储在钥匙串中。", "Off by default. When enabled, scrobbles track metadata to ws.audioscrobbler.com with an offline retry queue. Secrets and session key are stored in iOS Keychain."))
                    .font(.caption)
                    .foregroundColor(.secondary)
            }

            Section(Tr("账号登录", "Account Sign-In")) {
                TextField("API Key", text: $apiKey).textInputAutocapitalization(.never)
                SecureField("API Secret", text: $apiSecret)
                TextField(Tr("用户名", "Username"), text: $username).textInputAutocapitalization(.never)
                SecureField(Tr("密码", "Password"), text: $password)
                Button(Tr("登录 Last.fm", "Sign In to Last.fm")) {
                    Task {
                        do {
                            try await store.loginLastFm(apiKey: apiKey, apiSecret: apiSecret, username: username, password: password)
                            statusText = Tr("登录成功", "Signed in")
                            password = ""
                        } catch {
                            statusText = error.localizedDescription
                        }
                    }
                }
                .disabled(apiKey.isEmpty || apiSecret.isEmpty || username.isEmpty || password.isEmpty)
            }

            Section(Tr("离线队列", "Offline Queue")) {
                HStack {
                    Text(Tr("待补发", "Pending"))
                    Spacer()
                    Text("\(store.lastFmPendingCount)").foregroundColor(.secondary)
                }
                Button(Tr("立即补发队列", "Flush Pending Queue")) {
                    Task { await store.flushLastFmQueue() }
                }
            }

            Section(Tr("Last.fm 统计", "Last.fm Statistics")) {
                Picker(Tr("范围", "Period"), selection: $period) {
                    Text(Tr("7 天", "7d")).tag("7day")
                    Text(Tr("1 月", "1m")).tag("1month")
                    Text(Tr("3 月", "3m")).tag("3month")
                    Text(Tr("12 月", "12m")).tag("12month")
                    Text(Tr("总计", "All")).tag("overall")
                }
                .pickerStyle(.segmented)
                Button(Tr("刷新统计", "Refresh Stats")) {
                    Task {
                        do {
                            try await store.refreshLastFmStats(period: period)
                        } catch {
                            statusText = error.localizedDescription
                        }
                    }
                }
                if let st = store.lastFmStats {
                    HStack {
                        Text(st.user).fontWeight(.semibold)
                        Spacer()
                        Text("\(st.totalScrobbles) scrobbles").foregroundColor(.secondary)
                    }
                    ForEach(st.topArtists.prefix(5)) { a in
                        HStack {
                            Text(a.name).lineLimit(1)
                            Spacer()
                            Text("\(a.plays)").foregroundColor(.secondary)
                        }
                        .font(.caption)
                    }
                }
            }

            if let statusText {
                Section { Text(statusText).font(.caption).foregroundColor(.secondary) }
            }
        }
        .navigationTitle("Last.fm")
        .onAppear {
            apiKey = store.settings.lastFmApiKey
            username = store.settings.lastFmUsername
            apiSecret = KeychainStore.load(key: "lastfm.apiSecret") ?? ""
        }
    }
}

// MARK: - JavaScriptCore Plugins

struct PluginsView: View {
    @EnvironmentObject private var store: PlayerStore
    @State private var showLogs = false
    @State private var loadingCatalog = false

    var body: some View {
        let pm = store.pluginManager
        let installedManifests = pm.plugins.map(\.manifest)
        List {
            Section {
                Button {
                    store.showPluginImporter = true
                } label: {
                    Label(Tr("从文件安装插件 (.zip)", "Install Plugin (.zip)"), systemImage: "plus.app")
                }
                Button {
                    loadingCatalog = true
                    Task {
                        await store.fetchPluginCatalog()
                        loadingCatalog = false
                    }
                } label: {
                    HStack {
                        Label(Tr("浏览官方插件目录", "Browse Official Catalog"), systemImage: "globe")
                        Spacer()
                        if loadingCatalog { ProgressView() }
                    }
                }
                Button { showLogs.toggle() } label: {
                    Label(Tr("查看插件日志 (\(pm.logs.count))", "View Plugin Logs (\(pm.logs.count))"), systemImage: "doc.text.magnifyingglass")
                }
            }

            if !store.catalogEntries.isEmpty {
                Section(Tr("官方插件目录", "Official Plugin Catalog")) {
                    ForEach(store.catalogEntries) { entry in
                        let status = PluginCatalog.statusOf(entry: entry, installed: installedManifests)
                        VStack(alignment: .leading, spacing: 5) {
                            HStack {
                                VStack(alignment: .leading, spacing: 2) {
                                    Text("\(entry.displayName) v\(entry.version)")
                                        .fontWeight(.semibold)
                                    Text(entry.displayAbout)
                                        .font(.caption)
                                        .foregroundColor(.secondary)
                                }
                                Spacer()
                                switch status {
                                case .installed:
                                    Text(Tr("已安装", "Installed"))
                                        .font(.caption)
                                        .foregroundColor(.green)
                                case .updateAvailable:
                                    Button(Tr("更新", "Update")) {
                                        Task { await store.installCatalogPlugin(entry) }
                                    }
                                    .buttonStyle(.borderedProminent)
                                    .font(.caption)
                                case .notInstalled:
                                    Button(Tr("安装", "Install")) {
                                        Task { await store.installCatalogPlugin(entry) }
                                    }
                                    .buttonStyle(.bordered)
                                    .font(.caption)
                                }
                            }
                            if !entry.author.isEmpty {
                                Text(entry.author)
                                    .font(.caption2)
                                    .foregroundColor(.secondary)
                            }
                        }
                        .padding(.vertical, 2)
                    }
                }
            }

            Section(Tr("已安装插件", "Installed Plugins")) {
                if pm.plugins.isEmpty {
                    Text(Tr("尚未安装插件（api: 1，支持 JS 脚本、可视化效果、EQ 预设与歌词/封面来源）。", "No plugins installed (api: 1, supports JS scripts, visuals, EQ presets, and lyric/cover sources)."))
                        .font(.caption)
                        .foregroundColor(.secondary)
                }
                ForEach(pm.plugins) { plugin in
                    VStack(alignment: .leading, spacing: 6) {
                        HStack {
                            VStack(alignment: .leading, spacing: 2) {
                                Text("\(plugin.manifest.displayName) v\(plugin.manifest.version)")
                                    .fontWeight(.semibold)
                                Text(plugin.manifest.displayAbout)
                                    .font(.caption)
                                    .foregroundColor(.secondary)
                            }
                            Spacer()
                            Toggle("", isOn: Binding(
                                get: { plugin.enabled },
                                set: { pm.setEnabled(plugin.id, $0) }
                            ))
                            .labelsHidden()
                        }
                        if !plugin.manifest.settings.isEmpty {
                            ForEach(plugin.manifest.settings) { def in
                                PluginSettingRow(pluginId: plugin.id, def: def, manager: pm)
                            }
                        }
                        Button(Tr("卸载", "Uninstall"), role: .destructive) {
                            pm.uninstall(plugin.id)
                        }
                        .font(.caption)
                    }
                    .padding(.vertical, 3)
                }
            }

            if showLogs {
                Section(Tr("日志", "Logs")) {
                    if pm.logs.isEmpty {
                        Text(Tr("暂无日志", "No logs")).font(.caption).foregroundColor(.secondary)
                    } else {
                        Button(Tr("清空日志", "Clear Logs")) { pm.clearLogs() }
                            .font(.caption)
                        ForEach(pm.logs.prefix(30)) { entry in
                            Text("[\(entry.pluginId)][\(entry.level)] \(entry.text)")
                                .font(.system(size: 11, design: .monospaced))
                        }
                    }
                }
            }
        }
        .navigationTitle(Tr("插件", "Plugins"))
        .alert(
            Tr("确认曲库读取权限", "Confirm Library Permission"),
            isPresented: Binding(
                get: { pm.pendingInstallManifest != nil },
                set: { if !$0 { pm.cancelPendingInstall() } }
            )
        ) {
            Button(Tr("取消", "Cancel"), role: .cancel) { pm.cancelPendingInstall() }
            Button(Tr("允许并安装", "Allow & Install")) { pm.confirmPendingInstall() }
        } message: {
            Text(Tr("此插件请求读取曲库并创建播放列表，是否允许安装？", "This plugin requests permission to query your library and create playlists. Install anyway?"))
        }
    }
}

private struct PluginSettingRow: View {
    let pluginId: String
    let def: PluginSettingDef
    let manager: PluginManager
    @State private var value = ""

    var body: some View {
        Group {
            if def.kind == "switch" {
                Toggle(def.displayName, isOn: Binding(
                    get: { value == "true" },
                    set: {
                        value = $0 ? "true" : "false"
                        manager.setSettingValue(pluginId: pluginId, def: def, value: value)
                    }
                ))
                .font(.caption)
            } else if def.kind == "secret" {
                SecureField(def.displayName, text: $value)
                    .font(.caption)
                    .onSubmit { manager.setSettingValue(pluginId: pluginId, def: def, value: value) }
                    .onChange(of: value) { _, newVal in manager.setSettingValue(pluginId: pluginId, def: def, value: newVal) }
            } else {
                TextField(def.displayName, text: $value)
                    .font(.caption)
                    .textInputAutocapitalization(.never)
                    .onChange(of: value) { _, newVal in manager.setSettingValue(pluginId: pluginId, def: def, value: newVal) }
            }
        }
        .onAppear { value = manager.settingValue(pluginId: pluginId, def: def) }
    }
}

// MARK: - Backup, M3U, Duplicates, AutoEq & Error Log

struct BackupAndToolsView: View {
    @EnvironmentObject private var store: PlayerStore
    @State private var duplicateGroups: [DuplicateGroup] = []
    @State private var searchedDupes = false
    @State private var autoEqDraft = ""
    @State private var errorLogText = ""

    var body: some View {
        Form {
            Section(Tr("备份与恢复", "Backup & Restore")) {
                ShareLink(
                    item: store.exportBackupJson(),
                    subject: Text("Old Player Backup"),
                    preview: SharePreview("oldplayer-backup.json")
                ) {
                    Label(Tr("导出备份 (JSON)", "Export Backup (JSON)"), systemImage: "square.and.arrow.up")
                }
                Button {
                    store.showBackupImporter = true
                } label: {
                    Label(Tr("从备份文件恢复", "Restore from Backup"), systemImage: "square.and.arrow.down")
                }
            }

            Section(Tr("M3U 播放列表", "M3U Playlists")) {
                Button {
                    store.showM3uImporter = true
                } label: {
                    Label(Tr("导入 M3U / M3U8", "Import M3U / M3U8"), systemImage: "doc.badge.plus")
                }
                if !store.tracks.isEmpty {
                    ShareLink(
                        item: store.exportM3uText(for: store.queueItems.isEmpty ? store.tracks : store.queueItems.map(\.track)),
                        preview: SharePreview("playlist.m3u")
                    ) {
                        Label(Tr("导出当前队列/曲库为 M3U", "Export Queue/Library as M3U"), systemImage: "square.and.arrow.up")
                    }
                }
            }

            Section(Tr("参数均衡器 (AutoEq)", "Parametric EQ (AutoEq)")) {
                Toggle(Tr("启用参数均衡器", "Enable Parametric EQ"), isOn: Binding(
                    get: { store.settings.parametricEqEnabled },
                    set: { store.applyAutoEq(text: store.settings.parametricEqText, enabled: $0) }
                ))
                Button {
                    store.showAutoEqImporter = true
                } label: {
                    Label(Tr("导入 AutoEq .txt 文件", "Import AutoEq .txt"), systemImage: "slider.horizontal.3")
                }
                TextEditor(text: $autoEqDraft)
                    .font(.system(size: 11, design: .monospaced))
                    .frame(minHeight: 84)
                Button(Tr("应用参数", "Apply Profile")) {
                    store.applyAutoEq(text: autoEqDraft, enabled: true)
                    let n = AutoEqParser.parse(autoEqDraft).bands.count
                    store.toast(Tr("已应用 \(n) 个滤波器", "Applied \(n) filter(s)"))
                }
            }

            Section(Tr("重复歌曲查找", "Duplicate Finder")) {
                Button(Tr("扫描重复歌曲", "Find Duplicates")) {
                    duplicateGroups = store.findDuplicates()
                    searchedDupes = true
                }
                if searchedDupes && duplicateGroups.isEmpty {
                    Text(Tr("未发现重复歌曲", "No duplicates found"))
                        .font(.caption)
                        .foregroundColor(.secondary)
                }
                ForEach(duplicateGroups) { g in
                    VStack(alignment: .leading, spacing: 3) {
                        Text("\(g.reason) (\(g.tracks.count))").font(.caption).fontWeight(.semibold)
                        ForEach(g.tracks) { t in
                            HStack {
                                Text(t.displayTitle).lineLimit(1)
                                Spacer()
                                Text(t.id == g.recommended.id ? Tr("推荐保留", "Keep") : t.codec)
                                    .font(.caption2)
                                    .foregroundColor(t.id == g.recommended.id ? .green : .secondary)
                            }
                            .font(.caption2)
                        }
                    }
                }
            }

            Section(Tr("本地错误日志", "Local Error Log")) {
                Button(Tr("刷新日志", "Refresh Log")) { errorLogText = ErrorLog.shared.readAll() }
                Button(Tr("清空日志", "Clear Log"), role: .destructive) {
                    ErrorLog.shared.clear()
                    errorLogText = ""
                }
                if !errorLogText.isEmpty {
                    ScrollView {
                        Text(errorLogText)
                            .font(.system(size: 10, design: .monospaced))
                            .frame(maxWidth: .infinity, alignment: .leading)
                    }
                    .frame(maxHeight: 140)
                }
            }
        }
        .navigationTitle(Tr("工具与备份", "Tools & Backup"))
        .onAppear {
            autoEqDraft = store.settings.parametricEqText
            errorLogText = ErrorLog.shared.readAll()
        }
    }
}

// MARK: - Cast (AirPlay 2 / DLNA)

struct CastSheetView: View {
    @EnvironmentObject private var store: PlayerStore

    var body: some View {
        List {
            Section(Tr("AirPlay 2", "AirPlay 2")) {
                HStack {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(Tr("选择 AirPlay 扬声器 / 电视", "Select AirPlay Speaker / TV"))
                            .font(.subheadline.weight(.semibold))
                        Text(Tr("使用系统原生 AirPlay 2 无线音频输出", "Uses native system AirPlay 2 audio routing"))
                            .font(.caption)
                            .foregroundColor(.secondary)
                    }
                    Spacer()
                    AirPlayRoutePicker(tintColor: .label, activeTintColor: .systemBlue)
                        .frame(width: 34, height: 34)
                }
            }

            Section(Tr("DLNA / UPnP 局域网投送", "DLNA / UPnP LAN Casting")) {
                Button {
                    Task { await store.discoverDlnaDevices() }
                } label: {
                    HStack {
                        Label(Tr("扫描局域网设备", "Discover LAN Devices"), systemImage: "dot.radiowaves.left.and.right")
                        Spacer()
                        if store.isDiscoveringCast {
                            ProgressView()
                        }
                    }
                }
                .disabled(store.isDiscoveringCast)

                if store.castDevices.isEmpty {
                    Text(Tr("点击上方按钮扫描同一 Wi-Fi 下的 DLNA 播放器。需要本地网络权限。", "Tap above to scan for DLNA renderers on the same Wi-Fi. Requires Local Network permission."))
                        .font(.caption)
                        .foregroundColor(.secondary)
                } else {
                    ForEach(store.castDevices) { dev in
                        HStack {
                            VStack(alignment: .leading, spacing: 2) {
                                Text(dev.name).fontWeight(.semibold)
                                Text(dev.address).font(.caption).foregroundColor(.secondary)
                            }
                            Spacer()
                            if store.activeCastDevice?.id == dev.id {
                                Text(Tr("投送中", "Active"))
                                    .font(.caption)
                                    .foregroundColor(.green)
                            } else {
                                Button(Tr("投送", "Cast")) {
                                    Task { await store.castCurrentToDlna(dev) }
                                }
                                .buttonStyle(.bordered)
                                .font(.caption)
                                .disabled(store.currentTrack == nil)
                            }
                        }
                    }
                }
            }

            if let active = store.activeCastDevice {
                Section(Tr("当前投送：\(active.name)", "Active Cast: \(active.name)")) {
                    HStack(spacing: 12) {
                        Button(Tr("暂停", "Pause")) { Task { await store.dlnaPause() } }
                            .buttonStyle(.bordered)
                        Button(Tr("继续", "Resume")) { Task { await store.dlnaResume() } }
                            .buttonStyle(.bordered)
                        Button(Tr("停止", "Stop"), role: .destructive) { Task { await store.dlnaStop() } }
                            .buttonStyle(.bordered)
                    }
                }
            }
        }
        .navigationTitle(Tr("投送 (AirPlay / DLNA)", "Cast (AirPlay / DLNA)"))
    }
}
