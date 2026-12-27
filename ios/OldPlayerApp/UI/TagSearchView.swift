import OldPlayerCore
import SwiftUI

struct TagSearchView: View {
    let songs: [Track]
    @ObservedObject var desk: FileDesk
    @AppStorage("allowTagLookup") private var enabled = false
    @State private var key = KeychainStore.load(key: "acoustid") ?? ""
    @State private var album = ""
    @State private var artist = ""
    @State private var hits = [ReleaseHit]()
    @State private var release: TagRelease?
    @State private var match = [Int]()
    @State private var onlyMissing = true
    @State private var artwork = false
    @State private var picture: Data?
    private func clear() { release = nil; picture = nil; match = [] }
    private func search(fingerprint: Bool) {
        clear(); hits = []
        let client = TagLookup(enabled: enabled), access = desk.access
        guard let first = songs.first else { return }
        desk.run {
            if fingerprint {
                let print = try await FileDesk.background {
                    try access.use([first]) { try SongReader(first).decoder.fingerprint() }
                }
                let records = try await client.bySound(key: key, fingerprint: print, seconds: Int(first.durationMs / 1000))
                if let best = records.first {
                    for id in best.releaseIds.prefix(5) {
                        if let r = try await client.release(id: id) {
                            hits.append(ReleaseHit(id: r.id, title: r.title, artist: r.artist, date: r.date, country: r.country, format: "", tracks: r.tracks.count, score: 0))
                        }
                    }
                    if hits.isEmpty { hits = try await client.searchSong(artist: best.artist, title: best.title) }
                }
            } else if album.isEmpty { hits = try await client.searchSong(artist: artist, title: first.displayTitle) }
            else { hits = try await client.search(artist: artist, album: album, tracks: songs.count) }
            return hits.isEmpty ? Tr("未找到匹配项", "No matches") : Tr("请选择版本", "Choose a release")
        }
    }
    private func select(_ id: String) {
        clear()
        let client = TagLookup(enabled: enabled)
        desk.run {
            guard let r = try await client.release(id: id) else { throw URLError(.cannotParseResponse) }
            match = TagLookup.match(songs, r)
            release = r
            if artwork { picture = try await client.cover(releaseId: id) }
            return Tr("请检查匹配结果后再写入", "Review the matches before writing")
        }
    }
    private func changes(_ i: Int) -> [String: String] {
        guard let release, match.indices.contains(i), release.tracks.indices.contains(match[i]) else { return [:] }
        let old = TagFields.of(songs[i])
        return TagLookup.tagsOf(release, release.tracks[match[i]]).filter { key, value in old[key] != value && (!onlyMissing || old[key] == nil) }
    }
    var body: some View {
        Form {
            ToolStatus(desk: desk)
            Section {
                Toggle(Tr("允许联网查标签", "Enable Online Tag Lookup"), isOn: $enabled).disabled(desk.busy)
            } footer: {
                Text(Tr("按名称查询会把歌名、专辑和艺术家发给 MusicBrainz。按声纹查询会把首曲的声纹、时长和应用密钥发给 AcoustID，不上传音频。封面来自 Cover Art Archive。", "Name searches send title, album and artist to MusicBrainz. Sound searches send the first track’s fingerprint, duration and application key to AcoustID. Audio stays on this device. Covers come from Cover Art Archive."))
            }
            if enabled {
                Group {
                    Section("MusicBrainz") {
                        TextField(Tr("艺术家", "Artist"), text: $artist)
                        TextField(Tr("专辑（留空按歌名查询）", "Album (blank for song search)"), text: $album)
                        Button(Tr("查找", "Search")) { search(fingerprint: false) }
                    }
                    Section("AcoustID") {
                        SecureField(Tr("应用密钥", "Application key"), text: $key).textInputAutocapitalization(.never).autocorrectionDisabled()
                        Link(Tr("注册应用密钥", "Register an application key"), destination: URL(string: "https://acoustid.org/new-application")!)
                        Button(Tr("按首曲声纹识别", "Identify First Track")) { KeychainStore.save(key: "acoustid", value: key); search(fingerprint: true) }.disabled(key.isEmpty || songs.first?.isCue == true)
                        Button(Tr("清除密钥", "Clear Key")) { key = ""; KeychainStore.delete(key: "acoustid") }
                    }
                    Toggle(Tr("仅补齐空字段", "Only fill missing fields"), isOn: $onlyMissing)
                    Toggle(Tr("下载并替换封面", "Download and replace artwork"), isOn: $artwork).onChange(of: artwork) { _, _ in clear() }
                    ForEach(hits) { hit in
                        Button([hit.title, hit.artist, hit.date, hit.country, hit.format].filter { !$0.isEmpty }.joined(separator: " · ")) { select(hit.id) }
                    }
                    if let release {
                        Section(release.title) {
                            if let picture, let image = UIImage(data: picture) { Image(uiImage: image).resizable().scaledToFit().frame(height: 96) }
                            ForEach(match.indices, id: \.self) { i in
                                VStack(alignment: .leading) {
                                    Text(songs[i].displayTitle)
                                    if match[i] < 0 { Text(Tr("未匹配，跳过", "Unmatched, skipped")) }
                                    else {
                                        let fields = changes(i)
                                        ForEach(fields.keys.sorted(), id: \.self) { key in Text(key + " → " + (fields[key] ?? "")).font(.caption) }
                                    }
                                }
                            }
                            Button(Tr("写入匹配项", "Write Matches")) {
                                desk.write(match.indices.filter { match[$0] >= 0 }.map { (songs[$0], changes($0)) }, cover: picture)
                                clear()
                            }.disabled(!match.contains { $0 >= 0 })
                        }
                    }
                }.disabled(desk.busy)
            }
        }.navigationTitle(Tr("联网查标签", "Look Up Tags"))
        .onAppear { artist = songs.first?.artist ?? ""; album = songs.first?.album ?? "" }
    }
}
