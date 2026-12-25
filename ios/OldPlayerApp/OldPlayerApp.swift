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
            .fileImporter(
                isPresented: $store.showFolderImporter,
                allowedContentTypes: [.folder],
                allowsMultipleSelection: true
            ) { result in
                if case .success(let urls) = result {
                    store.handleImportedUrls(urls)
                }
            }
            .fileImporter(
                isPresented: $store.showFileImporter,
                allowedContentTypes: [.audio],
                allowsMultipleSelection: true
            ) { result in
                if case .success(let urls) = result {
                    store.handleImportedUrls(urls)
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
        case .wmp11:
            WmpSkin(style: .eleven)
        case .wmp9:
            WmpSkin(style: .nine)
        }
    }
}
