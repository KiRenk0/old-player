import OldPlayerCore
import SwiftUI

/// Explains how downloads of QQ Music, NetEase and others get into the library. iOS keeps apps apart, so the files have
/// to come through the Files app or from a computer.
struct StreamingDownloadsView: View {
    @EnvironmentObject private var store: PlayerStore

    var body: some View {
        let counts = Dictionary(grouping: store.tracks.compactMap { track -> String? in
            guard let url = URL(string: track.uri), url.isFileURL else { return nil }
            return StreamingDownloads.placeOf(url.path)?.id
        }, by: { $0 }).mapValues(\.count)

        List {
            Section {
                Button {
                    store.showSettingsSheet = false
                    store.showFolderImporter = true
                } label: {
                    Label(Tr("选择下载文件夹", "Choose a Download Folder"), systemImage: "folder.badge.plus")
                }
                Button {
                    store.showSettingsSheet = false
                    store.showFileImporter = true
                } label: {
                    Label(Tr("选择歌曲文件", "Choose Song Files"), systemImage: "doc.badge.plus")
                }
            } header: {
                Text(Tr("从“文件”导入", "Import from Files"))
            } footer: {
                Text(Tr("iOS 不允许应用读取其他应用内部的下载。先在电脑或安卓手机上下载，再用数据线、iCloud 云盘或“文件”把文件夹传到 iPhone；也可以在电脑上把它直接放进 Old Player 的文件夹。", "iOS does not let an app read downloads inside another app. Download on a computer or Android phone, then bring the folder over by cable, iCloud Drive or the Files app. You can also copy it straight into Old Player's folder from a computer."))
            }

            if !counts.isEmpty {
                Section(Tr("曲库里已有", "Already in the Library")) {
                    ForEach(StreamingDownloads.apps.filter { counts[$0.id] != nil }) { app in
                        HStack {
                            Text(app.name)
                            Spacer()
                            Text(store.songCount(counts[app.id] ?? 0)).foregroundColor(.secondary)
                        }
                    }
                }
            }

            Section {
                if !store.lockedDownloads.isEmpty {
                    Text(Tr("上次扫描遇到的加密文件：", "Protected files met by the last scan: ") + StreamingDownloads.describe(store.lockedDownloads))
                }
                Text(Tr("可以播放：MP3、FLAC、M4A、OGG 等普通音频。", "Playable: ordinary audio such as MP3, FLAC, M4A and OGG."))
                Text(Tr("只能在原来的软件里播放：.ncm、.mflac、.mgg、.kgm、.kwm 等加密格式。Old Player 不解密。", "Only in their own app: protected formats such as .ncm, .mflac, .mgg, .kgm and .kwm. Old Player does not decrypt them."))
                Text(Tr("YouTube Music 的离线内容其他软件读不到；你上传或购买并已导出的歌曲可以导入。", "Offline songs of YouTube Music are out of reach; songs you uploaded or bought and have exported can be imported."))
            } header: {
                Text(Tr("哪些能播放", "What Can Be Played"))
            }
        }
        .navigationTitle(Tr("流媒体下载", "Streaming Downloads"))
        .navigationBarTitleDisplayMode(.inline)
    }
}
