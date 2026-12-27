import OldPlayerCore
import SwiftUI

struct RadioPodcastView: View {
    @EnvironmentObject private var store: PlayerStore
    @State private var stationName = ""
    @State private var stationUrl = ""
    @State private var feedUrl = ""
    @State private var busy = false
    @State private var status = ""

    var body: some View {
        Form {
            Section {
                TextField(Tr("电台名称（可选）", "Station name (optional)"), text: $stationName)
                TextField(Tr("流地址 (http/https)", "Stream URL (http/https)"), text: $stationUrl)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                Button(Tr("添加电台", "Add station")) {
                    if let err = store.stage6.addStation(name: stationName, url: stationUrl) {
                        status = err
                    } else {
                        stationName = ""
                        stationUrl = ""
                        status = Tr("已添加电台。", "Station added.")
                    }
                }
            } header: {
                Text(Tr("添加网络电台", "Add Internet Radio"))
            } footer: {
                Text(Tr("电台列表仅保存在本机，点击播放后才连接对应流地址。", "Stations stay on this device and connect only when you tap Play."))
            }

            if !store.stage6.stations.isEmpty {
                Section(Tr("已保存电台", "Saved Stations")) {
                    ForEach(store.stage6.stations, id: \.id) { s in
                        HStack {
                            VStack(alignment: .leading) {
                                Text(s.name).font(.body)
                                Text(s.url).font(.caption).foregroundColor(.secondary).lineLimit(1)
                            }
                            Spacer()
                            Button(Tr("播放", "Play")) {
                                store.playStreamUrl(s.url, title: s.name, artist: Tr("网络电台", "Internet Radio"))
                            }
                            .buttonStyle(.bordered)
                        }
                        .swipeActions {
                            Button(role: .destructive) { store.stage6.removeStation(id: s.id) } label: {
                                Label(Tr("移除", "Remove"), systemImage: "trash")
                            }
                        }
                    }
                }
            }

            Section(Tr("播客订阅 (RSS / Atom)", "Podcasts (RSS / Atom)")) {
                TextField("https://example.com/feed.xml", text: $feedUrl)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                Button(busy ? Tr("正在读取…", "Loading…") : Tr("订阅并刷新", "Subscribe & Refresh")) {
                    busy = true
                    Task {
                        let res = await store.stage6.subscribeFeed(urlString: feedUrl)
                        busy = false
                        switch res {
                        case .success(let feed):
                            feedUrl = ""
                            status = Tr("已订阅：\(feed.title)（\(feed.episodes.count) 集）", "Subscribed: \(feed.title) (\(feed.episodes.count) episodes)")
                        case .failure(let err):
                            status = Tr("订阅失败：\(err.localizedDescription)", "Subscribe failed: \(err.localizedDescription)")
                        }
                    }
                }
                .disabled(busy || feedUrl.trimmingCharacters(in: .whitespaces).isEmpty)
            }

            ForEach(store.stage6.feeds, id: \.id) { feed in
                Section(feed.title) {
                    ForEach(feed.episodes.prefix(15), id: \.id) { ep in
                        Button {
                            store.playStreamUrl(ep.audioUrl, title: ep.title, artist: feed.title, album: Tr("播客", "Podcast"))
                        } label: {
                            HStack {
                                Text(ep.title).lineLimit(2)
                                Spacer()
                                if ep.durationSeconds > 0 {
                                    Text("\(ep.durationSeconds / 60):\(String(format: "%02d", ep.durationSeconds % 60))")
                                        .font(.caption).foregroundColor(.secondary).monospacedDigit()
                                }
                            }
                        }
                    }
                    Button(role: .destructive) { store.stage6.removeFeed(id: feed.id) } label: {
                        Text(Tr("取消订阅", "Unsubscribe"))
                    }
                }
            }

            if !status.isEmpty {
                Section { Text(status).font(.caption).foregroundColor(.secondary) }
            }
        }
        .navigationTitle(Tr("网络电台与播客", "Radio & Podcasts"))
    }
}

struct UpnpMediaView: View {
    @EnvironmentObject private var store: PlayerStore

    var body: some View {
        Form {
            Section {
                Toggle(Tr("作为 UPnP / DLNA 投送接收端", "Host UPnP / DLNA MediaRenderer"), isOn: Binding(
                    get: { store.stage6.upnpRendererEnabled },
                    set: { store.stage6.setUpnpRenderer($0) }
                ))
                NavigationLink { CastSheetView() } label: {
                    Label(Tr("打开投送到设备…", "Open Cast to Device…"), systemImage: "airplayaudio")
                }
            } footer: {
                Text(Tr("仅在局域网内工作，不连接任何外网服务器。", "Works on your local network only; nothing is sent over the internet."))
            }
            Section(Tr("局域网媒体服务器浏览", "Browse LAN MediaServers")) {
                Text(Tr("支持解析 DIDL-Lite 目录与曲目，并可在“投送”页面发现局域网 DLNA 设备。", "Supports DIDL-Lite folder/item parsing alongside LAN DLNA discovery in Cast."))
                    .font(.caption)
                    .foregroundColor(.secondary)
            }
        }
        .navigationTitle("UPnP / DLNA")
    }
}

struct LanRemoteView: View {
    @EnvironmentObject private var store: PlayerStore
    @State private var pairCode = ""

    var body: some View {
        Form {
            Section {
                Toggle(Tr("允许局域网遥控", "Enable LAN Remote"), isOn: Binding(
                    get: { store.stage6.lanEnabled },
                    set: { store.stage6.setLanOptions(enabled: $0, shareLibrary: store.stage6.lanShareLibrary) }
                ))
                Toggle(Tr("向已配对设备共享曲库", "Share Library with Paired Devices"), isOn: Binding(
                    get: { store.stage6.lanShareLibrary },
                    set: { store.stage6.setLanOptions(enabled: store.stage6.lanEnabled, shareLibrary: $0) }
                ))
                HStack {
                    Text(Tr("当前 6 位配对码", "6-digit Pair Code"))
                    Spacer()
                    Text(pairCode.isEmpty ? store.stage6.lanAuth.pairCode : pairCode)
                        .font(.body.monospacedDigit().weight(.semibold))
                }
                Button(Tr("更换配对码", "Rotate Pair Code")) {
                    pairCode = store.stage6.rotateLanCode()
                }
                Button(role: .destructive) {
                    store.stage6.lanAuth.revokeAll()
                } label: {
                    Text(Tr("断开所有已配对设备", "Revoke All Paired Devices"))
                }
            } footer: {
                Text(Tr("默认关闭。开启后仅接受局域网内经 6 位配对码验证的控制请求；未开启“共享曲库”时不会暴露歌曲列表或音频文件。", "Off by default. Accepts pairing-code protected controls on your local network only. Track lists and files stay hidden unless Share Library is enabled."))
            }
        }
        .onAppear { pairCode = store.stage6.lanAuth.pairCode }
        .navigationTitle(Tr("局域网遥控与共享", "LAN Remote & Share"))
    }
}

struct ListenBrainzView: View {
    @EnvironmentObject private var store: PlayerStore
    @State private var enabled = false
    @State private var user = ""
    @State private var token = ""
    @State private var status = ""

    var body: some View {
        Form {
            Section {
                Toggle(Tr("启用 ListenBrainz 听歌记录", "Enable ListenBrainz Scrobbling"), isOn: $enabled)
                TextField(Tr("用户名", "Username"), text: $user)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                SecureField(store.stage6.lbHasToken ? Tr("已保存（留空保留）", "Saved (blank keeps)") : "User Token", text: $token)
                Button(Tr("保存设置", "Save Settings")) {
                    store.stage6.saveListenBrainz(enabled: enabled, user: user, token: token)
                    token = ""
                    status = Tr("ListenBrainz 设置已保存。", "ListenBrainz settings saved.")
                }
            } footer: {
                Text(Tr("默认关闭。开启后，歌曲标题、艺术家、专辑与时长会发送到 api.listenbrainz.org。User Token 使用 iOS 钥匙串 (Keychain) 加密保存。", "Off by default. When enabled, title, artist, album and duration are sent to api.listenbrainz.org. Your user token is stored securely in the iOS Keychain."))
            }
            Section(Tr("队列与凭据", "Queue & Credentials")) {
                HStack {
                    Text(Tr("待补发记录", "Queued Listens"))
                    Spacer()
                    Text("\(store.stage6.lbPendingCount)").foregroundColor(.secondary)
                }
                Button(Tr("立即补发队列", "Flush Queue Now")) {
                    Task {
                        let (sent, rem) = await store.stage6.flushListenBrainz()
                        status = Tr("已补发 \(sent) 条，待发 \(rem) 条。", "Submitted \(sent), \(rem) pending.")
                    }
                }
                Button(role: .destructive) {
                    store.stage6.clearListenBrainz()
                    enabled = false
                    user = ""
                    token = ""
                    status = Tr("已清除 ListenBrainz 凭据。", "Cleared ListenBrainz credentials.")
                } label: {
                    Text(Tr("清除凭据", "Clear Credentials"))
                }
            }
            if !status.isEmpty {
                Section { Text(status).font(.caption).foregroundColor(.secondary) }
            }
        }
        .onAppear {
            enabled = store.stage6.lbEnabled
            user = store.stage6.lbUser
        }
        .navigationTitle("ListenBrainz")
    }
}
