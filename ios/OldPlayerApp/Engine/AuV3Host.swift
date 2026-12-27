import AudioToolbox
import AVFoundation
import Foundation
import OldPlayerCore

/// Discovers and manages installed Audio Unit v3 (AUv3) effect plugins on iOS.
@MainActor
final class AuV3Host: ObservableObject {
    private let settings: AppSettings

    @Published private(set) var available: [AuV3PluginDescriptor] = []
    @Published var chain: [AuV3ChainEntry] = []
    @Published private(set) var lastStatus: String = ""
    private var loadedUnits: [String: AVAudioUnit] = [:]

    init(settings: AppSettings) {
        self.settings = settings
        self.chain = AuV3ChainEntry.decodeChain(settings.auv3ChainJson)
    }

    func scan() {
        let desc = AudioComponentDescription(
            componentType: kAudioUnitType_Effect,
            componentSubType: 0,
            componentManufacturer: 0,
            componentFlags: 0,
            componentFlagsMask: 0
        )
        let components = AVAudioUnitComponentManager.shared().components(matching: desc)
        available = components.map { c in
            AuV3PluginDescriptor(
                componentType: c.audioComponentDescription.componentType,
                componentSubType: c.audioComponentDescription.componentSubType,
                componentManufacturer: c.audioComponentDescription.componentManufacturer,
                name: c.name,
                manufacturerName: c.manufacturerName
            )
        }.sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }
        lastStatus = Tr("找到 \(available.count) 个 AUv3 效果插件", "Found \(available.count) AUv3 effect(s)")
    }

    func add(_ plugin: AuV3PluginDescriptor) {
        guard !chain.contains(where: { $0.id == plugin.id }) else { return }
        chain.append(AuV3ChainEntry(
            componentType: plugin.componentType,
            componentSubType: plugin.componentSubType,
            componentManufacturer: plugin.componentManufacturer,
            name: plugin.name,
            manufacturerName: plugin.manufacturerName,
            enabled: true
        ))
        persist()
        Task { await instantiate(plugin) }
    }

    func remove(id: String) {
        chain.removeAll { $0.id == id }
        loadedUnits.removeValue(forKey: id)
        persist()
    }

    func toggle(id: String, enabled: Bool) {
        guard let idx = chain.firstIndex(where: { $0.id == id }) else { return }
        chain[idx].enabled = enabled
        loadedUnits[id]?.auAudioUnit.shouldBypassEffect = !enabled
        persist()
    }

    func move(from: IndexSet, to: Int) {
        chain.move(fromOffsets: from, toOffset: to)
        persist()
    }

    private func instantiate(_ plugin: AuV3PluginDescriptor) async {
        let desc = AudioComponentDescription(
            componentType: plugin.componentType,
            componentSubType: plugin.componentSubType,
            componentManufacturer: plugin.componentManufacturer,
            componentFlags: 0,
            componentFlagsMask: 0
        )
        do {
            let unit = try await AVAudioUnit.instantiate(with: desc, options: [])
            loadedUnits[plugin.id] = unit
            lastStatus = Tr("已加载：\(plugin.name)", "Loaded: \(plugin.name)")
        } catch {
            lastStatus = Tr("加载失败（已安全跳过）：\(error.localizedDescription)", "Load failed (safely bypassed): \(error.localizedDescription)")
        }
    }

    private func persist() {
        settings.auv3ChainJson = AuV3ChainEntry.encodeChain(chain)
    }
}
