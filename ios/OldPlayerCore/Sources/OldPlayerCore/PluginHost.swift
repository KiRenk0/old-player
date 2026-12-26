import Foundation
import JavaScriptCore

public struct PluginSettingDef: Identifiable, Sendable {
    public let id: String
    public let name: String
    public let nameEn: String
    public let kind: String // "text", "secret", "switch"
    public let defaultValue: String

    public var displayName: String { Tr(name, nameEn) }
}

public struct PluginSkinTheme: Identifiable, Sendable {
    public let id: String
    public let name: String
    public let nameEn: String
    public let base: String
    public let frame: String
    public let barBack: String
    public let paneBack: String
    public let paneText: String
    public let paneDim: String
    public let accent: String

    public var displayName: String { Tr(name, nameEn) }
}

public struct PluginManifest: Identifiable, Sendable {
    public let api: Int
    public let id: String
    public let name: String
    public let nameEn: String
    public let version: String
    public let author: String
    public let about: String
    public let aboutEn: String
    public let hosts: [String]
    public let permissions: [String]
    public let settings: [PluginSettingDef]
    public let effects: [VizPreset]
    public let eqPresets: [EqPreset]
    public let themes: [PluginSkinTheme]

    public init(
        api: Int, id: String, name: String, nameEn: String, version: String, author: String,
        about: String, aboutEn: String, hosts: [String], permissions: [String],
        settings: [PluginSettingDef], effects: [VizPreset], eqPresets: [EqPreset], themes: [PluginSkinTheme]
    ) {
        self.api = api
        self.id = id
        self.name = name
        self.nameEn = nameEn
        self.version = version
        self.author = author
        self.about = about
        self.aboutEn = aboutEn
        self.hosts = hosts
        self.permissions = permissions
        self.settings = settings
        self.effects = effects
        self.eqPresets = eqPresets
        self.themes = themes
    }

    public var displayName: String { Tr(name, nameEn) }
    public var displayAbout: String { Tr(about, aboutEn) }
    public var needsLibraryPermission: Bool { permissions.contains("library") }

    public static func parse(json: String) throws -> PluginManifest {
        guard let data = json.data(using: .utf8),
              let o = try JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            throw NSError(domain: "PluginManifest", code: 1, userInfo: [NSLocalizedDescriptionKey: "Invalid plugin.json"])
        }
        let api = (o["api"] as? NSNumber)?.intValue ?? 0
        guard api == 1 else {
            throw NSError(domain: "PluginManifest", code: 2, userInfo: [NSLocalizedDescriptionKey: "Unsupported plugin api version: \(api)"])
        }
        guard let id = o["id"] as? String, !id.isEmpty else {
            throw NSError(domain: "PluginManifest", code: 3, userInfo: [NSLocalizedDescriptionKey: "Plugin manifest missing id"])
        }
        let name = (o["name"] as? String) ?? id
        let nameEn = (o["nameEn"] as? String) ?? name
        let settings = ((o["settings"] as? [[String: Any]]) ?? []).compactMap { s -> PluginSettingDef? in
            guard let sid = s["id"] as? String else { return nil }
            let sn = (s["name"] as? String) ?? sid
            let sen = (s["nameEn"] as? String) ?? sn
            let kind = (s["kind"] as? String) ?? "text"
            let defRaw = s["default"]
            let defStr: String
            if let b = defRaw as? Bool { defStr = b ? "true" : "false" }
            else if let str = defRaw as? String { defStr = str }
            else if let n = defRaw as? NSNumber { defStr = n.stringValue }
            else { defStr = "" }
            return PluginSettingDef(id: sid, name: sn, nameEn: sen, kind: kind, defaultValue: defStr)
        }
        let effects = ((o["effects"] as? [[String: Any]]) ?? []).map { raw in
            var copy = raw
            if copy["group"] == nil { copy["group"] = name }
            if copy["groupEn"] == nil { copy["groupEn"] = nameEn }
            if let eid = copy["id"] as? String, !eid.contains(":") {
                copy["id"] = "plugin:\(id):\(eid)"
            }
            return VizBook.parsePreset(copy)
        }
        let eqPresets = ((o["eqPresets"] as? [[String: Any]]) ?? []).compactMap { e -> EqPreset? in
            guard let eid = e["id"] as? String,
                  let gains = (e["gains"] as? [NSNumber])?.map(\.doubleValue), gains.count == Equalizer.bands else { return nil }
            let en = (e["name"] as? String) ?? eid
            return EqPreset(id: "plugin:\(id):\(eid)", zh: en, en: (e["nameEn"] as? String) ?? en, gains: gains)
        }
        let themes = ((o["themes"] as? [[String: Any]]) ?? []).compactMap { t -> PluginSkinTheme? in
            guard let tid = t["id"] as? String else { return nil }
            let tn = (t["name"] as? String) ?? tid
            return PluginSkinTheme(
                id: "plugin:\(id):\(tid)",
                name: tn,
                nameEn: (t["nameEn"] as? String) ?? tn,
                base: (t["base"] as? String) ?? "wmp11",
                frame: (t["frame"] as? String) ?? "#0B0C0E",
                barBack: (t["barBack"] as? String) ?? "#191B1F",
                paneBack: (t["paneBack"] as? String) ?? "#FFFFFF",
                paneText: (t["paneText"] as? String) ?? "#1C2126",
                paneDim: (t["paneDim"] as? String) ?? "#6C757D",
                accent: (t["accent"] as? String) ?? "#1583A8"
            )
        }
        return PluginManifest(
            api: api,
            id: id,
            name: name,
            nameEn: nameEn,
            version: (o["version"] as? String) ?? "1.0",
            author: (o["author"] as? String) ?? "",
            about: (o["about"] as? String) ?? "",
            aboutEn: (o["aboutEn"] as? String) ?? ((o["about"] as? String) ?? ""),
            hosts: (o["hosts"] as? [String]) ?? [],
            permissions: (o["permissions"] as? [String]) ?? [],
            settings: settings,
            effects: effects,
            eqPresets: eqPresets,
            themes: themes
        )
    }
}

public struct PluginCommandInfo: Identifiable, Sendable {
    public let index: Int
    public let name: String
    public let nameEn: String
    public var id: Int { index }
    public var displayName: String { Tr(name, nameEn) }
}

public struct PluginDescription: Sendable {
    public let lyrics: Bool
    public let covers: Bool
    public let events: [String]
    public let commands: [PluginCommandInfo]
    public let timers: [Int]
}

public struct PluginHttpResponse: Sendable {
    public let status: Int
    public let text: String
    public init(status: Int, text: String) {
        self.status = status
        self.text = text
    }
}

public protocol PluginRuntimeHost: AnyObject {
    func log(level: String, text: String)
    func currentState() -> (track: Track?, playing: Bool, positionMs: Int64)
    func control(action: String, ms: Int64)
    func message(_ text: String)
    func openUrl(_ url: String)
    func settingsDictionary() -> [String: Any]
    func languageCode() -> String
    func appVersion() -> String
    func loadStorage(key: String) -> String?
    func saveStorage(key: String, value: String?)
    func httpRequest(method: String, url: String, headers: [String: String], body: String?) -> PluginHttpResponse
    func findLibraryTracks(filter: [String: Any]) -> [Track]
    func createLibraryPlaylist(name: String, trackIds: [Int64]) -> Int64
}

/// JavaScriptCore sandbox running `shared/plugin-api.js` + plugin `main.js`.
/// Mirrors Windows `Jint` and Android `QuickJS` plugin hosts with host-whitelist & library-permission checks.
public final class PluginSandbox {
    public let manifest: PluginManifest
    public private(set) var description: PluginDescription
    private let context: JSContext
    private let host: PluginRuntimeHost
    private let lock = NSRecursiveLock()

    public init(manifest: PluginManifest, apiScript: String, mainScript: String, host: PluginRuntimeHost) throws {
        self.manifest = manifest
        self.description = PluginDescription(lyrics: false, covers: false, events: [], commands: [], timers: [])
        self.host = host
        guard let ctx = JSContext() else {
            throw NSError(domain: "PluginSandbox", code: 1, userInfo: [NSLocalizedDescriptionKey: "Failed to create JSContext"])
        }
        self.context = ctx

        var jsError: String?
        ctx.exceptionHandler = { _, exc in
            let msg = exc?.toString() ?? "JS exception"
            jsError = msg
            host.log(level: "error", text: msg)
        }

        let hostBlock: @convention(block) (String, String) -> String = { [weak self] name, json in
            guard let self else { return "{\"error\":\"sandbox disposed\"}" }
            return self.handleHostCall(name: name, rawJson: json)
        }
        ctx.setObject(hostBlock, forKeyedSubscript: "__host" as NSString)

        ctx.evaluateScript(apiScript)
        if let err = jsError {
            throw NSError(domain: "PluginSandbox", code: 2, userInfo: [NSLocalizedDescriptionKey: "plugin-api.js error: \(err)"])
        }
        ctx.evaluateScript(mainScript)
        if let err = jsError {
            throw NSError(domain: "PluginSandbox", code: 3, userInfo: [NSLocalizedDescriptionKey: "main.js error: \(err)"])
        }

        // Describe registered capabilities.
        let descJson = Self.dispatchSync(context: ctx, name: "describe", data: NSNull())
        self.description = Self.parseDescription(descJson)
    }

    public func emitEvent(name: String, data: [String: Any]) {
        lock.lock()
        defer { lock.unlock() }
        _ = Self.dispatchSync(context: context, name: "event", data: ["name": name, "data": data])
    }

    public func findLyrics(track: Track) -> String? {
        lock.lock()
        defer { lock.unlock() }
        let json = Self.dispatchSync(context: context, name: "lyrics", data: Self.trackDict(track))
        return Self.decodeOptionalString(json)
    }

    public func findCover(track: Track) -> String? {
        lock.lock()
        defer { lock.unlock() }
        let json = Self.dispatchSync(context: context, name: "cover", data: Self.trackDict(track))
        return Self.decodeOptionalString(json)
    }

    public func runCommand(index: Int, tracks: [Track]) -> String? {
        lock.lock()
        defer { lock.unlock() }
        let json = Self.dispatchSync(context: context, name: "command", data: ["index": index, "tracks": tracks.map(Self.trackDict)])
        return Self.decodeError(json)
    }

    public func runTimer(index: Int) {
        lock.lock()
        defer { lock.unlock() }
        _ = Self.dispatchSync(context: context, name: "timer", data: ["index": index])
    }

    public static func trackDict(_ t: Track) -> [String: Any] {
        [
            "id": t.id,
            "uri": t.uri,
            "title": t.displayTitle,
            "artist": t.artist,
            "album": t.album,
            "genre": t.genre,
            "year": t.year,
            "trackNo": t.trackNo,
            "durationMs": t.durationMs,
            "rating": t.rating,
            "playCount": t.playCount
        ]
    }

    private func handleHostCall(name: String, rawJson: String) -> String {
        let arg: Any? = rawJson.data(using: .utf8).flatMap { try? JSONSerialization.jsonObject(with: $0, options: [.fragmentsAllowed]) }
        let dict = arg as? [String: Any]

        switch name {
        case "log":
            host.log(level: (dict?["level"] as? String) ?? "info", text: (dict?["text"] as? String) ?? "")
            return Self.okJson(NSNull())
        case "state":
            let st = host.currentState()
            let tObj: Any = st.track.map(Self.trackDict) ?? NSNull()
            return Self.okJson(["track": tObj, "playing": st.playing, "positionMs": st.positionMs])
        case "control":
            let action = (dict?["action"] as? String) ?? ""
            let ms = (dict?["ms"] as? NSNumber)?.int64Value ?? 0
            host.control(action: action, ms: ms)
            return Self.okJson(NSNull())
        case "message":
            host.message((arg as? String) ?? "")
            return Self.okJson(NSNull())
        case "open":
            if let u = arg as? String, let parsed = URL(string: u),
               let scheme = parsed.scheme?.lowercased(), scheme == "https" || scheme == "http" {
                host.openUrl(u)
            }
            return Self.okJson(NSNull())
        case "settings":
            return Self.okJson(host.settingsDictionary())
        case "about":
            return Self.okJson(["language": host.languageCode(), "platform": "ios", "version": host.appVersion()])
        case "load":
            guard let k = arg as? String else { return Self.okJson(NSNull()) }
            return Self.okJson(host.loadStorage(key: k) ?? NSNull())
        case "save":
            if let k = dict?["key"] as? String {
                let v = dict?["value"] as? String
                host.saveStorage(key: k, value: v)
            }
            return Self.okJson(NSNull())
        case "http":
            guard let urlStr = dict?["url"] as? String, let url = URL(string: urlStr),
                  let scheme = url.scheme?.lowercased(), scheme == "https" || scheme == "http" else {
                return Self.errJson("Only http:// and https:// URLs are allowed")
            }
            let reqHost = (url.host ?? "").lowercased()
            let allowed = manifest.hosts.contains("*") || manifest.hosts.contains { h in
                let pattern = h.lowercased()
                return reqHost == pattern || (pattern.hasPrefix("*.") && reqHost.hasSuffix(String(pattern.dropFirst())))
            }
            guard allowed else {
                return Self.errJson("Host not permitted by plugin manifest: \(reqHost)")
            }
            let method = (dict?["method"] as? String) ?? "GET"
            let headers = (dict?["headers"] as? [String: String]) ?? [:]
            let body = dict?["body"] as? String
            let resp = host.httpRequest(method: method, url: urlStr, headers: headers, body: body)
            return Self.okJson(["status": resp.status, "text": resp.text])
        case "library.find":
            guard manifest.needsLibraryPermission else {
                return Self.errJson("Plugin lacks library permission")
            }
            let found = host.findLibraryTracks(filter: dict ?? [:])
            return Self.okJson(found.map(Self.trackDict))
        case "library.createPlaylist":
            guard manifest.needsLibraryPermission else {
                return Self.errJson("Plugin lacks library permission")
            }
            let plName = (dict?["name"] as? String) ?? ""
            let ids = ((dict?["trackIds"] as? [NSNumber]) ?? []).map(\.int64Value)
            let pid = host.createLibraryPlaylist(name: plName, trackIds: ids)
            return Self.okJson(pid)
        default:
            return Self.errJson("Unknown host call: \(name)")
        }
    }

    private static func dispatchSync(context: JSContext, name: String, data: Any) -> String {
        guard let dispatch = context.objectForKeyedSubscript("__dispatch"),
              let answer = context.objectForKeyedSubscript("__answer") else {
            return errJson("Plugin runtime missing __dispatch/__answer")
        }
        _ = dispatch.call(withArguments: [name, data])
        // Flush JSCore microtask queue briefly by evaluating a no-op script.
        _ = context.evaluateScript("void 0;")
        return answer.call(withArguments: [])?.toString() ?? errJson("No answer from plugin")
    }

    private static func okJson(_ value: Any) -> String {
        let obj: [String: Any] = ["value": value]
        guard JSONSerialization.isValidJSONObject(obj),
              let data = try? JSONSerialization.data(withJSONObject: obj, options: []) else {
            return "{\"value\":null}"
        }
        return String(decoding: data, as: UTF8.self)
    }

    private static func errJson(_ message: String) -> String {
        let obj: [String: Any] = ["error": message]
        guard let data = try? JSONSerialization.data(withJSONObject: obj, options: []) else {
            return "{\"error\":\"error\"}"
        }
        return String(decoding: data, as: UTF8.self)
    }

    private static func parseDescription(_ json: String) -> PluginDescription {
        guard let data = json.data(using: .utf8),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let v = root["value"] as? [String: Any] else {
            return PluginDescription(lyrics: false, covers: false, events: [], commands: [], timers: [])
        }
        let cmds = ((v["commands"] as? [[String: Any]]) ?? []).enumerated().map { idx, c in
            let n = (c["name"] as? String) ?? ""
            return PluginCommandInfo(index: idx, name: n, nameEn: (c["nameEn"] as? String) ?? n)
        }
        let timers = ((v["timers"] as? [NSNumber]) ?? []).map(\.intValue)
        return PluginDescription(
            lyrics: (v["lyrics"] as? Bool) ?? false,
            covers: (v["covers"] as? Bool) ?? false,
            events: (v["events"] as? [String]) ?? [],
            commands: cmds,
            timers: timers
        )
    }

    private static func decodeOptionalString(_ json: String) -> String? {
        guard let data = json.data(using: .utf8),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
        return root["value"] as? String
    }

    private static func decodeError(_ json: String) -> String? {
        guard let data = json.data(using: .utf8),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
        return root["error"] as? String
    }
}
