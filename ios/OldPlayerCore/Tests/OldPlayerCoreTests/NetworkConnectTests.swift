import Foundation
import XCTest
@testable import OldPlayerCore

final class NetworkConnectTests: XCTestCase {
    private func loadData() throws -> [String: Any] {
        var dir = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
        while !FileManager.default.fileExists(atPath: dir.appendingPathComponent("shared/testdata/network-connect.json").path) {
            let parent = dir.deletingLastPathComponent()
            if parent == dir { XCTFail("network-connect.json not found"); return [:] }
            dir = parent
        }
        let data = try Data(contentsOf: dir.appendingPathComponent("shared/testdata/network-connect.json"))
        return try JSONSerialization.jsonObject(with: data) as! [String: Any]
    }

    func testRadioPodcastJellyfinFtpUpnpLan() throws {
        let data = try loadData()
        let rp = data["radioPlaylists"] as! [String: Any]
        XCTAssertEqual(2, RadioPlaylistParser.parsePls(rp["pls"] as! String).count)
        XCTAssertEqual(2, RadioPlaylistParser.parseM3u(rp["m3u"] as! String).count)
        XCTAssertEqual("Aki Mori", RadioPlaylistParser.parseIcy(rp["icyMeta"] as? String)?.artist)

        let pf = data["podcastFeeds"] as! [String: Any]
        let feed = try PodcastParser.parse(xml: pf["rss"] as! String, feedUrl: "https://pod.example.com/rss")
        XCTAssertEqual("Old Tape Radio", feed.title)
        XCTAssertEqual(3, feed.episodes.count)
        XCTAssertEqual(3723, feed.episodes[0].durationSeconds)

        let jf = data["jellyfinItems"] as! [String: Any]
        let jfData = try JSONSerialization.data(withJSONObject: jf["json"]!)
        let tracks = ExtraSourceParsers.parseJellyfinItems(json: String(data: jfData, encoding: .utf8)!, sourceId: "jf1")
        XCTAssertEqual(1, tracks.count)
        XCTAssertEqual(243000, tracks[0].durationMs)

        let ftp = data["ftpList"] as! [String: Any]
        XCTAssertEqual(2, ExtraSourceParsers.parseFtpMlsd(ftp["mlsd"] as! String).count)

        let didl = (data["upnpDidl"] as! [String: Any])["didl"] as! String
        let res = UpnpMediaServerBrowser.parseDidl(didl)
        XCTAssertEqual(1, res.containers.count)
        XCTAssertEqual(1, res.items.count)

        let auth = LanAuth(fixedCode: "482910")
        XCTAssertNil(auth.tryPair(code: "000000"))
        let tok = auth.tryPair(code: "482910")
        XCTAssertTrue(auth.validateToken(tok))
        XCTAssertFalse(auth.isRouteAllowed("/api/library"))
        auth.shareLibrary = true
        XCTAssertTrue(auth.isRouteAllowed("/api/library"))
    }
}
