import OldPlayerCore
import SwiftUI

struct AuV3PluginsView: View {
    @EnvironmentObject private var store: PlayerStore

    var body: some View {
        Form {
            Section {
                Button(Tr("扫描已安装的 AUv3 效果插件", "Scan Installed AUv3 Effects")) {
                    store.auv3Host.scan()
                }
                if !store.auv3Host.lastStatus.isEmpty {
                    Text(store.auv3Host.lastStatus)
                        .font(.caption)
                        .foregroundColor(.secondary)
                }
            } footer: {
                Text(Tr("AUv3 插件仅在本机音频线程内运行；加载失败的插件会自动安全直通。", "AUv3 plugins run locally; any plugin that fails to instantiate is safely bypassed."))
            }

            if !store.auv3Host.chain.isEmpty {
                Section(Tr("当前效果链", "Active Chain")) {
                    ForEach(store.auv3Host.chain) { entry in
                        Toggle(isOn: Binding(
                            get: { entry.enabled },
                            set: { store.auv3Host.toggle(id: entry.id, enabled: $0) }
                        )) {
                            VStack(alignment: .leading) {
                                Text(entry.name)
                                Text(entry.manufacturerName)
                                    .font(.caption)
                                    .foregroundColor(.secondary)
                            }
                        }
                        .swipeActions {
                            Button(role: .destructive) {
                                store.auv3Host.remove(id: entry.id)
                            } label: {
                                Label(Tr("移除", "Remove"), systemImage: "trash")
                            }
                        }
                    }
                    .onMove { store.auv3Host.move(from: $0, to: $1) }
                }
            }

            Section(Tr("可用 AUv3 插件", "Available AUv3 Plugins")) {
                if store.auv3Host.available.isEmpty {
                    Text(Tr("点击上方按钮扫描系统中的 AUv3 效果插件。", "Tap Scan above to discover installed AUv3 effects."))
                        .font(.caption)
                        .foregroundColor(.secondary)
                } else {
                    ForEach(store.auv3Host.available) { plugin in
                        HStack {
                            VStack(alignment: .leading) {
                                Text(plugin.name)
                                Text(plugin.manufacturerName)
                                    .font(.caption)
                                    .foregroundColor(.secondary)
                            }
                            Spacer()
                            Button(Tr("添加", "Add")) {
                                store.auv3Host.add(plugin)
                            }
                            .buttonStyle(.bordered)
                        }
                    }
                }
            }
        }
        .navigationTitle(Tr("AUv3 音效插件", "AUv3 Plugins"))
        .onAppear {
            if store.auv3Host.available.isEmpty { store.auv3Host.scan() }
        }
    }
}
