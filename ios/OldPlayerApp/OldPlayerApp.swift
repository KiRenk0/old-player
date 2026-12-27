import OldPlayerCore
import SwiftUI
import UniformTypeIdentifiers

@main
struct OldPlayerApp: App {
    @ObservedObject private var store = PlayerStore.shared

    var body: some Scene {
        WindowGroup {
            RootSkinHost(store: store, settings: store.settings)
                .environmentObject(store)
                .task { await SelfieTest.begin(store) }
        }
    }
}

private struct RootSkinHost: View {
    @ObservedObject var store: PlayerStore
    @ObservedObject var settings: AppSettings
    @Environment(\.openURL) private var openURL

    var body: some View {
        ZStack(alignment: .bottom) {
            if SelfieTest.lyricsOnly {
                LyricsView().background(Color.black.ignoresSafeArea())
            } else if store.stage5.look.immersiveMode {
                ImmersivePlayerView()
            } else if store.isCarModeActive {
                CarModeView()
                    .id("car-\(settings.skin.rawValue)-\(settings.isEnglish)")
            } else {
                skinView
                    .id("\(settings.skin.rawValue)-\(settings.isEnglish)")
            }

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
        .alert(
            Tr("发现新版本", "Update Available"),
            isPresented: Binding(
                get: { store.promptedUpdateRelease != nil },
                set: { if !$0 { store.promptedUpdateRelease = nil } }
            ),
            presenting: store.promptedUpdateRelease
        ) { rel in
            Button(Tr("前往下载", "Download")) {
                if let url = URL(string: rel.page) { openURL(url) }
            }
            Button(Tr("忽略此版本", "Ignore This Version")) {
                store.ignoreUpdate(version: rel.version)
            }
            Button(Tr("稍后提醒", "Later"), role: .cancel) {
                store.promptedUpdateRelease = nil
            }
        } message: { rel in
            let curVer = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "1.13.0"
            Text(Tr("有新版本 v\(rel.version) 可用（当前 v\(curVer)）。可前往 GitHub Release 页面下载新版安装包。", "Version v\(rel.version) is available (current v\(curVer)). Visit the GitHub Release page to download the update."))
        }
        .fullScreenCover(isPresented: $store.showSelfieSing) {
            SelfieSingView()
                .environmentObject(store)
        }
        .sheet(isPresented: $store.showSettingsSheet) {
            SettingsSheet()
                .environmentObject(store)
        }
        .sheet(item: $store.toolSelection) { selection in
            NavigationStack { FileToolList(songs: selection.songs, desk: store.fileDesk) }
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
        .modifier(LibraryPrompts(shelf: store.shelf))
        .modifier(LyricSheets(desk: store.desk))
        .modifier(TestPages())
    }

    @ViewBuilder
    private var skinView: some View {
        switch settings.skin {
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
