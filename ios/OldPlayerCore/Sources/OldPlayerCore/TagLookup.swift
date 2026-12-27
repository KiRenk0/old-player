import Foundation

public struct ReleaseHit: Hashable, Identifiable, Sendable {
    public let id, title, artist, date, country, format: String
    public let tracks, score: Int
    public init(id: String, title: String, artist: String, date: String, country: String, format: String, tracks: Int, score: Int) {
        self.id = id; self.title = title; self.artist = artist; self.date = date; self.country = country
        self.format = format; self.tracks = tracks; self.score = score
    }
}

public struct ReleaseTrack: Hashable, Sendable {
    public let disc, no: Int
    public let title, artist: String
    public let lengthMs: Int64
    public let recordingId, trackId: String
}

public struct TagRelease: Hashable, Identifiable, Sendable {
    public let id, groupId, title, artist, artistId, date, country, label, catalogNumber, barcode, genre: String
    public let tracks: [ReleaseTrack]
}

public struct SoundHit: Hashable, Identifiable, Sendable {
    public let id: String
    public let score: Double
    public let recordingId, title, artist: String
    public let releaseIds: [String]
}

/// MusicBrainz receives names or release IDs, AcoustID receives the application's key, fingerprint and duration.
/// All remote entry points share the same opt-in check. Parsing and matching work offline.
public struct TagLookup: Sendable {
    private let enabled: Bool
    public init(enabled: Bool = false) { self.enabled = enabled }

    private func request(_ url: URL?, form: Data? = nil, cover: Bool = false) async throws -> Data {
        guard enabled else { throw PatternError(Tr("请先允许联网查找标签", "Enable online tag lookup first")) }
        guard let url else { throw URLError(.badURL) }
        var req = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 20)
        req.setValue("LocalAudioClient/1.0", forHTTPHeaderField: "User-Agent")
        if let form {
            req.httpMethod = "POST"
            req.setValue("application/x-www-form-urlencoded", forHTTPHeaderField: "Content-Type")
            req.httpBody = form
        }
        if url.host == "musicbrainz.org" { await OnlineCovers.shared.waitForRateLimit() }
        try Task.checkCancellation()
        let (bytes, response) = try await URLSession.shared.bytes(for: req)
        guard let http = response as? HTTPURLResponse else { throw URLError(.badServerResponse) }
        if cover && http.statusCode == 404 { return Data() }
        guard (200...299).contains(http.statusCode) else {
            throw PatternError(Tr("查询失败（HTTP \(http.statusCode)）", "Lookup failed (HTTP \(http.statusCode))"))
        }
        let limit = 5 * 1024 * 1024
        guard response.expectedContentLength <= Int64(limit) else { throw URLError(.dataLengthExceedsMaximum) }
        var data = Data()
        for try await byte in bytes {
            guard data.count < limit else { throw URLError(.dataLengthExceedsMaximum) }
            data.append(byte)
        }
        return data
    }

    private func musicBrainz(_ path: String, _ params: [URLQueryItem]) async throws -> String {
        var parts = URLComponents(string: "https://musicbrainz.org/ws/2/" + path)
        parts?.queryItems = params + [URLQueryItem(name: "fmt", value: "json")]
        let query = parts?.percentEncodedQuery?.replacingOccurrences(of: "+", with: "%2B")
        parts?.percentEncodedQuery = query
        return String(decoding: try await request(parts?.url), as: UTF8.self)
    }
    public func search(artist: String, album: String, tracks: Int) async throws -> [ReleaseHit] {
        let q = Self.queryFor(artist, album, tracks)
        return Self.hits(try await musicBrainz("release/", [.init(name: "query", value: q), .init(name: "limit", value: "15")]))
    }
    public func searchSong(artist: String, title: String) async throws -> [ReleaseHit] {
        let q = Self.songQueryFor(artist, title)
        return Self.songHits(try await musicBrainz("recording/", [.init(name: "query", value: q), .init(name: "limit", value: "15")]))
    }
    public func release(id: String) async throws -> TagRelease? {
        guard UUID(uuidString: id) != nil else { throw URLError(.badURL) }
        return Self.readRelease(try await musicBrainz("release/" + id, [.init(name: "inc", value: "recordings artist-credits labels release-groups genres")]))
    }
    public func cover(releaseId: String) async throws -> Data? {
        guard UUID(uuidString: releaseId) != nil else { throw URLError(.badURL) }
        let data = try await request(URL(string: "https://coverartarchive.org/release/\(releaseId)/front-500"), cover: true)
        return data.isEmpty ? nil : data
    }
    public func bySound(key: String, fingerprint: String, seconds: Int) async throws -> [SoundHit] {
        guard !key.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { throw PatternError(Tr("请填写 AcoustID 应用密钥", "Enter an AcoustID application key")) }
        guard !fingerprint.isEmpty && seconds > 0 else { throw PatternError(Tr("声纹或时长无效", "Invalid fingerprint or duration")) }
        let fields = ["client": key, "duration": String(seconds), "format": "json", "fingerprint": fingerprint, "meta": "recordings releaseids compress"]
        let body = fields.map { name, value in name + "=" + (value.addingPercentEncoding(withAllowedCharacters: .alphanumerics) ?? "") }.joined(separator: "&")
        let data = try await request(URL(string: "https://api.acoustid.org/v2/lookup"), form: Data(body.utf8))
        return try Self.readSound(String(decoding: data, as: UTF8.self))
    }

    static func queryFor(_ artist: String, _ album: String, _ tracks: Int) -> String {
        let a = artist.trimmingCharacters(in: .whitespacesAndNewlines), b = album.trimmingCharacters(in: .whitespacesAndNewlines)
        var terms: [String] = []
        if !b.isEmpty { terms.append("release:\"\(OnlineCovers.escapeQuery(b))\"") }
        if !a.isEmpty { terms.append("artist:\"\(OnlineCovers.escapeQuery(a))\"") }
        let base = terms.joined(separator: " AND ")
        return base + (tracks > 0 && !terms.isEmpty ? " OR (\(base) AND tracks:\(tracks))" : "")
    }
    static func songQueryFor(_ artist: String, _ title: String) -> String {
        let a = artist.trimmingCharacters(in: .whitespacesAndNewlines), b = title.trimmingCharacters(in: .whitespacesAndNewlines)
        return "recording:\"\(OnlineCovers.escapeQuery(b))\"" + (a.isEmpty ? "" : " AND artist:\"\(OnlineCovers.escapeQuery(a))\"")
    }

    // ---- replies -----------------------------------------------------------------------------

    private typealias Object = [String: Any]
    private static func parse(_ json: String) -> Object { (try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? Object) ?? [:] }
    private static func text(_ o: Object, _ key: String) -> String { o[key] as? String ?? "" }
    private static func number(_ o: Object, _ key: String) -> Int { (o[key] as? NSNumber)?.intValue ?? 0 }
    private static func inner(_ o: Object, _ key: String) -> Object { o[key] as? Object ?? [:] }
    private static func list(_ o: Object, _ key: String) -> [Object] { (o[key] as? [Any] ?? []).compactMap { $0 as? Object } }
    private static func credit(_ o: Object) -> String {
        list(o, "artist-credit").map { c in
            let name = text(c, "name")
            return (name.isEmpty ? text(inner(c, "artist"), "name") : name) + text(c, "joinphrase")
        }.joined()
    }
    private static func hit(_ r: Object, score: Int, fallback: String = "") -> ReleaseHit? {
        let id = text(r, "id"), artist = credit(r)
        guard !id.isEmpty else { return nil }
        let media = list(r, "media"), count = number(r, "track-count")
        let format = media.map { text($0, "format") }.filter { !$0.isEmpty }.joined(separator: " + ")
        let tracks = count > 0 ? count : media.reduce(0) { $0 + number($1, "track-count") }
        return ReleaseHit(id: id, title: text(r, "title"), artist: artist.isEmpty ? fallback : artist, date: text(r, "date"), country: text(r, "country"), format: format, tracks: tracks, score: score)
    }
    static func hits(_ json: String) -> [ReleaseHit] {
        list(parse(json), "releases").compactMap { hit($0, score: number($0, "score")) }
    }
    static func songHits(_ json: String) -> [ReleaseHit] {
        var seen = Set<String>(), hits: [ReleaseHit] = []
        for song in list(parse(json), "recordings") {
            for r in list(song, "releases") {
                if let h = hit(r, score: number(song, "score"), fallback: credit(song)), seen.insert(h.id).inserted { hits.append(h) }
            }
        }
        return hits
    }
    static func readRelease(_ json: String) -> TagRelease? {
        let r = parse(json), id = text(r, "id")
        guard !id.isEmpty else { return nil }
        var tracks: [ReleaseTrack] = []
        for (i, disc) in list(r, "media").enumerated() {
            let position = number(disc, "position")
            for track in list(disc, "tracks") {
                let recording = inner(track, "recording")
                let title = text(track, "title"), length = number(track, "length")
                let by = [credit(track), credit(recording), credit(r)].first { !$0.isEmpty } ?? ""
                tracks.append(ReleaseTrack(disc: position > 0 ? position : i + 1, no: number(track, "position"),
                    title: title.isEmpty ? text(recording, "title") : title, artist: by, lengthMs: Int64(length > 0 ? length : number(recording, "length")),
                    recordingId: text(recording, "id"), trackId: text(track, "id")))
            }
        }
        let label = list(r, "label-info").first ?? [:], group = inner(r, "release-group")
        let artist = inner(list(r, "artist-credit").first ?? [:], "artist")
        func genre(_ o: Object) -> String {
            let best = list(o, "genres").max { number($0, "count") < number($1, "count") }
            return text(best ?? [:], "name")
        }
        let g = genre(r)
        return TagRelease(id: id, groupId: text(group, "id"), title: text(r, "title"), artist: credit(r), artistId: text(artist, "id"), date: text(r, "date"), country: text(r, "country"),
            label: text(inner(label, "label"), "name"), catalogNumber: text(label, "catalog-number"), barcode: text(r, "barcode"), genre: TitleFormat.caps(g.isEmpty ? genre(group) : g, lowerRest: true), tracks: tracks)
    }
    static func readSound(_ json: String) throws -> [SoundHit] {
        let root = parse(json)
        guard text(root, "status") == "ok" else {
            let reason = text(inner(root, "error"), "message")
            throw PatternError(reason.isEmpty ? Tr("无法识别 AcoustID 的回复", "Invalid response from AcoustID") : "AcoustID: \(reason)")
        }
        var hits: [SoundHit] = []
        for r in list(root, "results") {
            let score = (r["score"] as? NSNumber)?.doubleValue ?? 0
            for song in list(r, "recordings") where !text(song, "title").isEmpty {
                let artist = list(song, "artists").map { text($0, "name") + text($0, "joinphrase") }.joined()
                let releases = list(song, "releases").map { text($0, "id") }.filter { !$0.isEmpty }
                hits.append(SoundHit(id: text(r, "id"), score: score, recordingId: text(song, "id"), title: text(song, "title"), artist: artist, releaseIds: releases))
            }
        }
        return hits.sorted { $0.score > $1.score }
    }

    // ---- assigning tracks ---------------------------------------------------------------------

    /// Match each release track only once, giving the closest pairs priority. -1 means unmatched.
    public static func match(_ songs: [Track], _ release: TagRelease) -> [Int] {
        var pairs: [(score: Double, song: Int, track: Int)] = []
        for s in songs.indices {
            for i in release.tracks.indices {
                let score = likeness(songs[s], release.tracks[i])
                if score >= 0.4 { pairs.append((score, s, i)) }
            }
        }
        var result = Array(repeating: -1, count: songs.count), used = Set<Int>()
        for pair in pairs.sorted(by: { $0.score > $1.score }) where result[pair.song] < 0 && used.insert(pair.track).inserted {
            result[pair.song] = pair.track
        }
        return result
    }
    static func likeness(_ song: Track, _ track: ReleaseTrack) -> Double {
        let name = song.title.isEmpty ? TitleFields.bare(TitleFields.nameOf(TitleFields.plainPath(song.uri))) : song.title
        let title = similar(name, track.title)
        let length = song.durationMs <= 0 || track.lengthMs <= 0 ? 0.5 : max(0, 1 - Double(abs(song.durationMs - track.lengthMs)) / 15000)
        let number = song.trackNo == track.no ? (song.discNo == 0 || song.discNo == track.disc ? 1.0 : 0.5) : 0.0
        return ((0.5 * title + 0.3 * length + 0.2 * number) * 1e6).rounded(.toNearestOrEven) / 1e6
    }
    private static func similar(_ a: String, _ b: String) -> Double {
        func plain(_ s: String) -> [Unicode.Scalar] {
            Array(s.lowercased().unicodeScalars.lazy.filter { CharacterSet.letters.contains($0) || CharacterSet.decimalDigits.contains($0) }.prefix(200))
        }
        let x = plain(a), y = plain(b)
        guard !x.isEmpty, !y.isEmpty else { return 0 }
        var row = Array(0...y.count)
        for i in 1...x.count {
            var corner = row[0]
            row[0] = i
            for j in 1...y.count {
                let above = row[j]
                row[j] = min(min(above, row[j - 1]) + 1, corner + (x[i-1] == y[j-1] ? 0 : 1))
                corner = above
            }
        }
        return 1 - Double(row[y.count]) / Double(max(x.count, y.count))
    }
    public static func tagsOf(_ r: TagRelease, _ t: ReleaseTrack) -> [String: String] {
        let tags = ["TITLE": t.title, "ARTIST": t.artist, "ALBUM": r.title, "ALBUMARTIST": r.artist, "DATE": r.date, "GENRE": r.genre,
                    "TRACKNUMBER": t.no > 0 ? String(t.no) : "", "TOTALTRACKS": String(r.tracks.filter { $0.disc == t.disc }.count), "DISCNUMBER": String(t.disc),
                    "TOTALDISCS": String(r.tracks.map(\.disc).max() ?? t.disc), "LABEL": r.label, "CATALOGNUMBER": r.catalogNumber, "BARCODE": r.barcode,
                    "MUSICBRAINZ_ALBUMID": r.id, "MUSICBRAINZ_ALBUMARTISTID": r.artistId, "MUSICBRAINZ_RELEASEGROUPID": r.groupId,
                    "MUSICBRAINZ_TRACKID": t.recordingId, "MUSICBRAINZ_RELEASETRACKID": t.trackId]
        return tags.filter { !$0.value.isEmpty }
    }
}
