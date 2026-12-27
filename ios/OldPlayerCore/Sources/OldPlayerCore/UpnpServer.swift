import Foundation

public struct UpnpContainer: Equatable, Sendable { public let id: String; public let title: String }
public struct UpnpItem: Equatable, Sendable { public let id: String; public let title: String; public let artist: String; public let album: String; public let mediaUrl: String; public let durationMs: Int64 }
public struct UpnpBrowseResult: Equatable, Sendable { public let containers: [UpnpContainer]; public let items: [UpnpItem] }

public enum UpnpMediaServerBrowser {
    public static func parseDurationMs(_ text: String?) -> Int64 {
        guard let text else { return 0 }
        let base = text.trimmingCharacters(in: .whitespaces).split(separator: ".").first.map(String.init) ?? ""
        let p = base.split(separator: ":").compactMap { Int64($0) }
        guard p.count == 3 else { return 0 }
        return (p[0] * 3600 + p[1] * 60 + p[2]) * 1000
    }

    public static func parseDidl(_ xml: String) -> UpnpBrowseResult {
        let p = DidlParser()
        let xp = XMLParser(data: Data(xml.utf8))
        xp.delegate = p
        xp.parse()
        return UpnpBrowseResult(containers: p.containers, items: p.items)
    }

    private final class DidlParser: NSObject, XMLParserDelegate {
        var containers: [UpnpContainer] = []
        var items: [UpnpItem] = []
        private var inContainer = false, inItem = false
        private var curId = "", curTitle = "", curArtist = "", curAlbum = "", curUrl = "", curDur = "", buf = ""

        func parser(_ parser: XMLParser, didStartElement name: String, namespaceURI: String?, qualifiedName qName: String?, attributes attr: [String: String] = [:]) {
            let tag = name.split(separator: ":").last.map(String.init)?.lowercased() ?? name.lowercased()
            buf = ""
            if tag == "container" { inContainer = true; curId = attr["id"] ?? ""; curTitle = "" }
            else if tag == "item" { inItem = true; curId = attr["id"] ?? ""; curTitle = ""; curArtist = ""; curAlbum = ""; curUrl = ""; curDur = "" }
            else if tag == "res", inItem { curDur = attr["duration"] ?? "" }
        }

        func parser(_ parser: XMLParser, foundCharacters string: String) { buf += string }

        func parser(_ parser: XMLParser, didEndElement name: String, namespaceURI: String?, qualifiedName qName: String?) {
            let tag = name.split(separator: ":").last.map(String.init)?.lowercased() ?? name.lowercased()
            let val = buf.trimmingCharacters(in: .whitespacesAndNewlines)
            if inContainer {
                if tag == "title" { curTitle = val }
                else if tag == "container" { containers.append(UpnpContainer(id: curId, title: curTitle.isEmpty ? curId : curTitle)); inContainer = false }
            } else if inItem {
                if tag == "title" { curTitle = val }
                else if tag == "creator" { curArtist = val }
                else if tag == "album" { curAlbum = val }
                else if tag == "res" { curUrl = val }
                else if tag == "item" {
                    if !curUrl.isEmpty {
                        items.append(UpnpItem(id: curId, title: curTitle.isEmpty ? curUrl : curTitle, artist: curArtist, album: curAlbum, mediaUrl: curUrl, durationMs: UpnpMediaServerBrowser.parseDurationMs(curDur)))
                    }
                    inItem = false
                }
            }
        }
    }
}
