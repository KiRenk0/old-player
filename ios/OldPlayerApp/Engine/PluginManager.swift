import Foundation
import OldPlayerCore
import UIKit

struct InstalledPlugin: Identifiable {
    let manifest: PluginManifest
    let directory: URL
    var enabled: Bool
    var description: PluginDescription?
    var id: String { manifest.id }
}

struct PluginLogEntry: Identifiable {
    let id = UUID()
    let timestamp: Date
    let pluginId: String
    let level: String
    let text: String
}

/// Manages installed JavaScriptCore plugins under `Documents/Plugins/<id>/`.
/// Enforces explicit consent for `library` permission and stores secret settings in Keychain.
@MainActor
final class PluginManager: ObservableObject {
    @Published private(set) var plugins: [InstalledPlugin] = []
    @Published private(set) var logs: [PluginLogEntry] = []
    @Published var pendingInstallUrl: URL?
    @Published var pendingInstallManifest: PluginManifest?

    private var sandboxes: [String: PluginSandbox] = [:]
    private var timers: [Timer] = []
    private let pluginsDir: URL
    private let defaults = UserDefaults.standard
    private weak var store: PlayerStore?

    init() {
        self.pluginsDir = LibraryScanner.documentsDirectory().appendingPathComponent("Plugins", isDirectory: true)
        try? FileManager.default.createDirectory(at: pluginsDir, withIntermediateDirectories: true)
    }

    func attach(store: PlayerStore) {
        self.store = store
        reloadAll()
    }

    private var apiScript: String {
        if let url = Bundle.main.url(forResource: "plugin-api", withExtension: "js"),
           let text = try? String(contentsOf: url, encoding: .utf8) {
            return text
        }
        return ""
    }

    var allEffects: [VizPreset] {
        plugins.filter(\.enabled).flatMap(\.manifest.effects)
    }

    var allEqPresets: [EqPreset] {
        plugins.filter(\.enabled).flatMap(\.manifest.eqPresets)
    }

    var allThemes: [PluginSkinTheme] {
        plugins.filter(\.enabled).flatMap(\.manifest.themes)
    }

    var allCommands: [(pluginId: String, command: PluginCommandInfo)] {
        plugins.filter(\.enabled).flatMap { p in
            (p.description?.commands ?? []).map { (p.id, $0) }
        }
    }

    func reloadAll() {
        stopTimers()
        sandboxes.removeAll()
        var loaded: [InstalledPlugin] = []

        let fm = FileManager.default
        let dirs = (try? fm.contentsOfDirectory(at: pluginsDir, includingPropertiesForKeys: [.isDirectoryKey])) ?? []
        let api = apiScript

        for dir in dirs.sorted(by: { $0.lastPathComponent < $1.lastPathComponent }) {
            let manifestUrl = dir.appendingPathComponent("plugin.json")
            guard let json = try? String(contentsOf: manifestUrl, encoding: .utf8),
                  let manifest = try? PluginManifest.parse(json: json) else { continue }
            let enabledKey = "op.plugin.enabled.\(manifest.id)"
            let enabled = defaults.object(forKey: enabledKey) as? Bool ?? true
            var desc: PluginDescription?

            if enabled {
                let mainUrl = dir.appendingPathComponent("main.js")
                if let mainJs = try? String(contentsOf: mainUrl, encoding: .utf8), !api.isEmpty {
                    let adapter = HostAdapter(pluginId: manifest.id, manager: self)
                    do {
                        let sb = try PluginSandbox(manifest: manifest, apiScript: api, mainScript: mainJs, host: adapter)
                        sandboxes[manifest.id] = sb
                        desc = sb.description
                        scheduleTimers(pluginId: manifest.id, minutes: sb.description.timers)
                    } catch {
                        appendLog(pluginId: manifest.id, level: "error", text: error.localizedDescription)
                        ErrorLog.shared.record("Plugin:\(manifest.id)", error.localizedDescription)
                    }
                }
            }
            loaded.append(InstalledPlugin(manifest: manifest, directory: dir, enabled: enabled, description: desc))
        }
        plugins = loaded
    }

    func beginInstall(zipUrl: URL) {
        let scoped = zipUrl.startAccessingSecurityScopedResource()
        defer { if scoped { zipUrl.stopAccessingSecurityScopedResource() } }
        guard let data = try? Data(contentsOf: zipUrl) else {
            store?.toast(Tr("无法读取插件包", "Could not read plugin archive"))
            return
        }
        do {
            let entries = try ZipReader.readEntries(from: data)
            guard let manifestEntry = entries.first(where: { ($0.name as NSString).lastPathComponent == "plugin.json" }),
                  let json = String(data: manifestEntry.data, encoding: .utf8) else {
                store?.toast(Tr("插件包缺少 plugin.json", "Plugin archive missing plugin.json"))
                return
            }
            let manifest = try PluginManifest.parse(json: json)
            if manifest.needsLibraryPermission {
                // Copy archive to temporary staging path so consent sheet can finish install later.
                let stage = FileManager.default.temporaryDirectory.appendingPathComponent("op-plugin-\(UUID().uuidString).zip")
                try data.write(to: stage)
                pendingInstallUrl = stage
                pendingInstallManifest = manifest
            } else {
                try finishInstall(zipData: data, manifest: manifest)
            }
        } catch {
            store?.toast(Tr("安装失败：\(error.localizedDescription)", "Install failed: \(error.localizedDescription)"))
            ErrorLog.shared.record("PluginInstall", error.localizedDescription)
        }
    }

    func confirmPendingInstall() {
        guard let url = pendingInstallUrl, let manifest = pendingInstallManifest else { return }
        defer {
            try? FileManager.default.removeItem(at: url)
            pendingInstallUrl = nil
            pendingInstallManifest = nil
        }
        if let data = try? Data(contentsOf: url) {
            try? finishInstall(zipData: data, manifest: manifest)
        }
    }

    func cancelPendingInstall() {
        if let url = pendingInstallUrl { try? FileManager.default.removeItem(at: url) }
        pendingInstallUrl = nil
        pendingInstallManifest = nil
    }

    private func finishInstall(zipData: Data, manifest: PluginManifest) throws {
        let target = pluginsDir.appendingPathComponent(manifest.id, isDirectory: true)
        let fm = FileManager.default
        try? fm.removeItem(at: target)
        try ZipReader.extract(zipData: zipData, to: target)

        // Flatten single nested root directory if plugin zip wrapped files in a folder.
        let contents = (try? fm.contentsOfDirectory(at: target, includingPropertiesForKeys: nil)) ?? []
        if contents.count == 1 && !fm.fileExists(atPath: target.appendingPathComponent("plugin.json").path) {
            let sub = contents[0]
            if fm.fileExists(atPath: sub.appendingPathComponent("plugin.json").path) {
                for item in (try? fm.contentsOfDirectory(at: sub, includingPropertiesForKeys: nil)) ?? [] {
                    let dst = target.appendingPathComponent(item.lastPathComponent)
                    try? fm.moveItem(at: item, to: dst)
                }
                try? fm.removeItem(at: sub)
            }
        }

        defaults.set(true, forKey: "op.plugin.enabled.\(manifest.id)")
        reloadAll()
        store?.toast(Tr("已安装插件：\(manifest.displayName)", "Installed plugin: \(manifest.displayName)"))
    }

    func setEnabled(_ pluginId: String, _ enabled: Bool) {
        defaults.set(enabled, forKey: "op.plugin.enabled.\(pluginId)")
        reloadAll()
    }

    func uninstall(_ pluginId: String) {
        let target = pluginsDir.appendingPathComponent(pluginId, isDirectory: true)
        try? FileManager.default.removeItem(at: target)
        defaults.removeObject(forKey: "op.plugin.enabled.\(pluginId)")
        reloadAll()
        store?.toast(Tr("已卸载插件", "Plugin removed"))
    }

    func settingValue(pluginId: String, def: PluginSettingDef) -> String {
        if def.kind == "secret" {
            return KeychainStore.load(key: "plugin.\(pluginId).\(def.id)") ?? def.defaultValue
        }
        return defaults.string(forKey: "op.plugin.cfg.\(pluginId).\(def.id)") ?? def.defaultValue
    }

    func setSettingValue(pluginId: String, def: PluginSettingDef, value: String) {
        if def.kind == "secret" {
            KeychainStore.save(key: "plugin.\(pluginId).\(def.id)", value: value)
        } else {
            defaults.set(value, forKey: "op.plugin.cfg.\(pluginId).\(def.id)")
        }
    }

    func settingsDict(for pluginId: String) -> [String: Any] {
        guard let manifest = plugins.first(where: { $0.id == pluginId })?.manifest else { return [:] }
        var out: [String: Any] = [:]
        for def in manifest.settings {
            let v = settingValue(pluginId: pluginId, def: def)
            if def.kind == "switch" {
                out[def.id] = (v == "true")
            } else {
                out[def.id] = v
            }
        }
        return out
    }

    func emitEvent(name: String, data: [String: Any]) {
        for (pid, sb) in sandboxes where sb.description.events.contains(name) {
            DispatchQueue.global(qos: .utility).async {
                sb.emitEvent(name: name, data: data)
                _ = pid
            }
        }
    }

    func runCommand(pluginId: String, index: Int, tracks: [Track]) {
        guard let sb = sandboxes[pluginId] else { return }
        DispatchQueue.global(qos: .userInitiated).async {
            if let err = sb.runCommand(index: index, tracks: tracks) {
                Task { @MainActor in
                    self.appendLog(pluginId: pluginId, level: "error", text: err)
                    self.store?.toast(Tr("插件命令失败", "Plugin command failed"))
                }
            }
        }
    }

    func findLyrics(track: Track) async -> String? {
        let active = sandboxes.values.filter(\.description.lyrics)
        guard !active.isEmpty else { return nil }
        return await withCheckedContinuation { cont in
            DispatchQueue.global(qos: .utility).async {
                for sb in active {
                    if let l = sb.findLyrics(track: track), !l.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                        cont.resume(returning: l)
                        return
                    }
                }
                cont.resume(returning: nil)
            }
        }
    }

    func findCoverUrl(track: Track) async -> String? {
        let active = sandboxes.values.filter(\.description.covers)
        guard !active.isEmpty else { return nil }
        return await withCheckedContinuation { cont in
            DispatchQueue.global(qos: .utility).async {
                for sb in active {
                    if let u = sb.findCover(track: track), !u.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                        cont.resume(returning: u)
                        return
                    }
                }
                cont.resume(returning: nil)
            }
        }
    }

    func clearLogs() {
        logs.removeAll()
    }

    fileprivate func appendLog(pluginId: String, level: String, text: String) {
        logs.insert(PluginLogEntry(timestamp: Date(), pluginId: pluginId, level: level, text: text), at: 0)
        if logs.count > 200 { logs.removeLast(logs.count - 200) }
    }

    private func scheduleTimers(pluginId: String, minutes: [Int]) {
        for (idx, min) in minutes.enumerated() {
            let interval = TimeInterval(max(1, min) * 60)
            let t = Timer.scheduledTimer(withTimeInterval: interval, repeats: true) { [weak self] _ in
                guard let self, let sb = self.sandboxes[pluginId] else { return }
                DispatchQueue.global(qos: .utility).async { sb.runTimer(index: idx) }
            }
            timers.append(t)
        }
    }

    private func stopTimers() {
        for t in timers { t.invalidate() }
        timers.removeAll()
    }

    private final class HostAdapter: PluginRuntimeHost {
        let pluginId: String
        weak var manager: PluginManager?

        init(pluginId: String, manager: PluginManager) {
            self.pluginId = pluginId
            self.manager = manager
        }

        func log(level: String, text: String) {
            Task { @MainActor in self.manager?.appendLog(pluginId: self.pluginId, level: level, text: text) }
        }

        func currentState() -> (track: Track?, playing: Bool, positionMs: Int64) {
            var res: (Track?, Bool, Int64) = (nil, false, 0)
            let sem = DispatchSemaphore(value: 0)
            Task { @MainActor in
                if let st = self.manager?.store {
                    res = (st.currentTrack, st.playbackState == .playing, st.positionMs)
                }
                sem.signal()
            }
            sem.wait()
            return res
        }

        func control(action: String, ms: Int64) {
            Task { @MainActor in
                guard let st = self.manager?.store else { return }
                switch action {
                case "play": if st.playbackState != .playing { st.togglePlayPause() }
                case "pause": if st.playbackState == .playing { st.togglePlayPause() }
                case "toggle": st.togglePlayPause()
                case "stop": st.audio.stop()
                case "next": st.nextTrack()
                case "previous": st.previousTrack()
                case "seek": st.seek(toMs: ms)
                default: break
                }
            }
        }

        func message(_ text: String) {
            Task { @MainActor in self.manager?.store?.toast(text) }
        }

        func openUrl(_ url: String) {
            Task { @MainActor in
                if let u = URL(string: url) { await UIApplication.shared.open(u) }
            }
        }

        func settingsDictionary() -> [String: Any] {
            var out: [String: Any] = [:]
            let sem = DispatchSemaphore(value: 0)
            Task { @MainActor in
                out = self.manager?.settingsDict(for: self.pluginId) ?? [:]
                sem.signal()
            }
            sem.wait()
            return out
        }

        func languageCode() -> String { AppLang.isEnglish ? "en" : "zh" }
        func appVersion() -> String { Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "1.8" }

        func loadStorage(key: String) -> String? {
            UserDefaults.standard.string(forKey: "op.plugin.kv.\(pluginId).\(key)")
        }

        func saveStorage(key: String, value: String?) {
            let k = "op.plugin.kv.\(pluginId).\(key)"
            if let value { UserDefaults.standard.set(value, forKey: k) } else { UserDefaults.standard.removeObject(forKey: k) }
        }

        func httpRequest(method: String, url: String, headers: [String: String], body: String?) -> PluginHttpResponse {
            guard let u = URL(string: url) else { return PluginHttpResponse(status: 0, text: "Invalid URL") }
            var req = URLRequest(url: u)
            req.httpMethod = method
            req.timeoutInterval = 15
            for (k, v) in headers { req.setValue(v, forHTTPHeaderField: k) }
            if let body { req.httpBody = body.data(using: .utf8) }

            var out = PluginHttpResponse(status: 0, text: "")
            let sem = DispatchSemaphore(value: 0)
            URLSession.shared.dataTask(with: req) { data, resp, err in
                if let err {
                    out = PluginHttpResponse(status: 0, text: err.localizedDescription)
                } else {
                    let code = (resp as? HTTPURLResponse)?.statusCode ?? 0
                    let text = data.map { String(decoding: $0, as: UTF8.self) } ?? ""
                    out = PluginHttpResponse(status: code, text: text)
                }
                sem.signal()
            }.resume()
            _ = sem.wait(timeout: .now() + 16)
            return out
        }

        func findLibraryTracks(filter: [String: Any]) -> [Track] {
            var out: [Track] = []
            let sem = DispatchSemaphore(value: 0)
            Task { @MainActor in
                if let st = self.manager?.store {
                    let q = ((filter["query"] as? String) ?? "").lowercased()
                    let minRating = (filter["minRating"] as? NSNumber)?.intValue ?? 0
                    out = st.tracks.filter { t in
                        let qOk = q.isEmpty || t.displayTitle.lowercased().contains(q) || t.displayArtist.lowercased().contains(q)
                        return qOk && t.rating >= minRating
                    }
                }
                sem.signal()
            }
            sem.wait()
            return out
        }

        func createLibraryPlaylist(name: String, trackIds: [Int64]) -> Int64 {
            var pid: Int64 = 0
            let sem = DispatchSemaphore(value: 0)
            Task { @MainActor in
                if let st = self.manager?.store {
                    pid = st.createPlaylistReturningId(name: name, trackIds: trackIds)
                }
                sem.signal()
            }
            sem.wait()
            return pid
        }
    }
}
