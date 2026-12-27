import Foundation

public struct RadioStation: Identifiable, Codable, Equatable, Sendable {
    public var id: String
    public var name: String
    public var url: String
    public var group: String
    public init(id: String = UUID().uuidString, name: String, url: String, group: String = "") {
        self.id = id; self.name = name; self.url = url; self.group = group
    }
}

public struct IcyMeta: Equatable, Sendable {
    public let artist: String
    public let title: String
}

public struct PodcastEpisode: Identifiable, Codable, Equatable, Sendable {
    public var id: String
    public var title: String
    public var audioUrl: String
    public var publishedAtMs: Int64
    public var durationSeconds: Int
    public var sizeBytes: Int64
}

public struct PodcastFeed: Identifiable, Codable, Equatable, Sendable {
    public var id: String
    public var title: String
    public var feedUrl: String
    public var imageUrl: String
    public var episodes: [PodcastEpisode]
}

public enum RadioPlaylistParser {
    public static func parsePls(_ text: String) -> [RadioStation] {
        var files: [Int: String] = [:]
        var titles: [Int: String] = [:]
        for raw in text.split(separator: "\n", omittingEmptySubsequences: false) {
            let line = raw.trimmingCharacters(in: .whitespacesAndNewlines)
            guard let eq = line.firstIndex(of: "=") else { continue }
            let k = line[..<eq].lowercased()
            let v = String(line[line.index(after: eq)...]).trimmingCharacters(in: .whitespaces)
            if k.hasPrefix("file"), let idx = Int(k.dropFirst(4)) { files[idx] = v }
            else if k.hasPrefix("title"), let idx = Int(k.dropFirst(5)) { titles[idx] = v }
        }
        return files.keys.sorted().compactMap { idx in
            guard let url = files[idx], isStreamUrl(url) else { return nil }
            let name = (titles[idx]?.isEmpty == false) ? titles[idx]! : nameFromUrl(url)
            return RadioStation(id: "pls-\(idx)", name: name, url: url)
        }
    }

    public static func parseM3u(_ text: String) -> [RadioStation] {
        var out: [RadioStation] = []
        var pending: String?
        var idx = 1
        for raw in text.split(separator: "\n") {
            let line = raw.trimmingCharacters(in: .whitespacesAndNewlines)
            if line.isEmpty { continue }
            if line.lowercased().hasPrefix("#extinf:") {
                if let c = line.firstIndex(of: ",") { pending = String(line[line.index(after: c)...]).trimmingCharacters(in: .whitespaces) }
                continue
            }
            if line.hasPrefix("#") { continue }
            if !isStreamUrl(line) { pending = nil; continue }
            out.append(RadioStation(id: "m3u-\(idx)", name: (pending?.isEmpty == false) ? pending! : nameFromUrl(line), url: line))
            idx += 1; pending = nil
        }
        return out
    }

    public static func parseIcy(_ raw: String?) -> IcyMeta? {
        guard let raw, let r = raw.range(of: "StreamTitle='") else { return nil }
        let rest = raw[r.upperBound...]
        guard let end = rest.firstIndex(of: "'") else { return nil }
        let full = String(rest[..<end]).trimmingCharacters(in: .whitespaces)
        guard !full.isEmpty else { return nil }
        if let sep = full.range(of: " - ") {
            return IcyMeta(artist: String(full[..<sep.lowerBound]).trimmingCharacters(in: .whitespaces),
                           title: String(full[sep.upperBound...]).trimmingCharacters(in: .whitespaces))
        }
        return IcyMeta(artist: "", title: full)
    }

    public static func isStreamUrl(_ url: String) -> Bool {
        let low = url.lowercased()
        return low.hasPrefix("http://") || low.hasPrefix("https://")
    }

    private static func nameFromUrl(_ url: String) -> String {
        URL(string: url)?.lastPathComponent.nilIfEmpty ?? url
    }
}

public enum PodcastParser {
    public static func parseDurationSeconds(_ text: String?) -> Int {
        guard let text else { return 0 }
        let parts = text.trimmingCharacters(in: .whitespacesAndNewlines).split(separator: ":").compactMap { Int($0) }
        switch parts.count {
        case 1: return max(0, parts[0])
        case 2: return max(0, parts[0] * 60 + parts[1])
        case 3: return max(0, parts[0] * 3600 + parts[1] * 60 + parts[2])
        default: return 0
        }
    }

    public static func parse(xml: String, feedUrl: String, id: String? = nil) throws -> PodcastFeed {
        let parser = RssParser(feedUrl: feedUrl, id: id ?? UUID().uuidString)
        let xmlParser = XMLParser(data: Data(xml.utf8))
        xmlParser.delegate = parser
        xmlParser.parse()
        return parser.feed
    }

    private final class RssParser: NSObject, XMLParserDelegate {
        var feed: PodcastFeed
        private var inItem = false
        private var currentElement = ""
        private var textBuf = ""
        private var epTitle = "", epUrl = "", epDur = "", epGuid = ""
        private var epSize: Int64 = 0
        private var idx = 0

        init(feedUrl: String, id: String) {
            self.feed = PodcastFeed(id: id, title: feedUrl, feedUrl: feedUrl, imageUrl: "", episodes: [])
        }

        func parser(_ parser: XMLParser, didStartElement name: String, namespaceURI: String?, qualifiedName qName: String?, attributes attr: [String: String] = [:]) {
            currentElement = name.lowercased()
            textBuf = ""
            if currentElement == "item" {
                inItem = true; epTitle = ""; epUrl = ""; epDur = ""; epGuid = ""; epSize = 0
            } else if currentElement == "enclosure", inItem {
                epUrl = attr["url"] ?? ""
                epSize = Int64(attr["length"] ?? "0") ?? 0
            } else if currentElement == "itunes:image", !inItem, let href = attr["href"], !href.isEmpty {
                feed.imageUrl = href
            }
        }

        func parser(_ parser: XMLParser, foundCharacters string: String) { textBuf += string }

        func parser(_ parser: XMLParser, didEndElement name: String, namespaceURI: String?, qualifiedName qName: String?) {
            let tag = name.lowercased()
            let val = textBuf.trimmingCharacters(in: .whitespacesAndNewlines)
            if inItem {
                if tag == "title" { epTitle = val }
                else if tag == "itunes:duration" || tag == "duration" { epDur = val }
                else if tag == "guid" { epGuid = val }
                else if tag == "item" {
                    if !epUrl.isEmpty {
                        feed.episodes.append(PodcastEpisode(id: epGuid.isEmpty ? "\(feed.feedUrl)#\(idx)" : epGuid, title: epTitle.isEmpty ? epUrl : epTitle, audioUrl: epUrl, publishedAtMs: 0, durationSeconds: PodcastParser.parseDurationSeconds(epDur), sizeBytes: epSize))
                        idx += 1
                    }
                    inItem = false
                }
            } else if tag == "title", !val.isEmpty {
                feed.title = val
            }
        }
    }
}

public enum RadioPodcastStore {
    public static func readStations(_ json: String) -> [RadioStation] {
        guard !json.isEmpty, let data = json.data(using: .utf8) else { return [] }
        return (try? JSONDecoder().decode([RadioStation].self, from: data)) ?? []
    }

    public static func writeStations(_ stations: [RadioStation]) -> String {
        guard let data = try? JSONEncoder().encode(stations), let s = String(data: data, encoding: .utf8) else { return "[]" }
        return s
    }

    public static func readFeeds(_ json: String) -> [PodcastFeed] {
        guard !json.isEmpty, let data = json.data(using: .utf8) else { return [] }
        return (try? JSONDecoder().decode([PodcastFeed].self, from: data)) ?? []
    }

    public static func writeFeeds(_ feeds: [PodcastFeed]) -> String {
        guard let data = try? JSONEncoder().encode(feeds), let s = String(data: data, encoding: .utf8) else { return "[]" }
        return s
    }
}

private extension String { var nilIfEmpty: String? { isEmpty ? nil : self } }
