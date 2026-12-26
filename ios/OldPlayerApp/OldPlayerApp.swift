import OldPlayerCore
import SwiftUI
import UniformTypeIdentifiers

@main
struct OldPlayerApp: App {
    @StateObject private var store = PlayerStore()

    var body: some Scene {
        WindowGroup {
            ZStack(alignment: .bottom) {
                skinView
                    .id(store.settings.isEnglish)

                if let msg = store.toastMessage {
                    Text(msg)
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundColor(.white)
                        .padding(.horizontal, 14)
                        .padding(.vertical, 8)
                        .background(Color.black.opacity(0.78), in: Capsule())
                        .padding(.bottom, 92)
                        .transition(.opacity.combined(with: .move(edge: .bottom)))
                        .allowsHitTesting(false)
                }
            }
            .animation(.easeInOut(duration: 0.2), value: store.toastMessage)
            .environmentObject(store)
            .sheet(isPresented: $store.showSettingsSheet) {
                SettingsSheet()
                    .environmentObject(store)
            }
            .sheet(item: $store.infoTrack) { track in
                TrackInfoSheet(track: track)
                    .environmentObject(store)
            }
            .background {
                ZStack {
                    Color.clear.fileImporter(
                        isPresented: $store.showFolderImporter,
                        allowedContentTypes: [.folder],
                        allowsMultipleSelection: true
                    ) { result in
                        if case .success(let urls) = result { store.handleImportedUrls(urls) }
                    }
                    Color.clear.fileImporter(
                        isPresented: $store.showFileImporter,
                        allowedContentTypes: [.audio],
                        allowsMultipleSelection: true
                    ) { result in
                        if case .success(let urls) = result { store.handleImportedUrls(urls) }
                    }
                    Color.clear.fileImporter(
                        isPresented: $store.showPluginImporter,
                        allowedContentTypes: [.zip],
                        allowsMultipleSelection: false
                    ) { result in
                        if case .success(let urls) = result, let first = urls.first {
                            store.pluginManager.beginInstall(zipUrl: first)
                        }
                    }
                    Color.clear.fileImporter(
                        isPresented: $store.showBackupImporter,
                        allowedContentTypes: [.json],
                        allowsMultipleSelection: false
                    ) { result in
                        if case .success(let urls) = result, let first = urls.first {
                            store.importBackup(from: first)
                        }
                    }
                    Color.clear.fileImporter(
                        isPresented: $store.showM3uImporter,
                        allowedContentTypes: [.item],
                        allowsMultipleSelection: false
                    ) { result in
                        if case .success(let urls) = result, let first = urls.first {
                            store.importM3u(from: first)
                        }
                    }
                    Color.clear.fileImporter(
                        isPresented: $store.showAutoEqImporter,
                        allowedContentTypes: [.plainText],
                        allowsMultipleSelection: false
                    ) { result in
                        if case .success(let urls) = result, let first = urls.first {
                            store.importAutoEq(from: first)
                        }
                    }
                }
            }
            .onOpenURL { url in
                store.openExternalFile(url)
            }
        }
    }

    @ViewBuilder
    private var skinView: some View {
        switch store.settings.skin {
        case .iphone:
            IphoneSkin()
        case .ipod:
            IpodSkin()
        case .wmp9:
            WmpSkin(style: .nine, pluginTheme: store.activePluginTheme)
        case .wmp10:
            WmpSkin(style: .ten, pluginTheme: store.activePluginTheme)
        case .wmp11:
            WmpSkin(style: .eleven, pluginTheme: store.activePluginTheme)
        case .wmp12:
            WmpSkin(style: .twelve, pluginTheme: store.activePluginTheme)
        case .winamp:
            WmpSkin(style: .winamp, pluginTheme: store.activePluginTheme)
        case .zune:
            WmpSkin(style: .zune, pluginTheme: store.activePluginTheme)
        }
    }
}
