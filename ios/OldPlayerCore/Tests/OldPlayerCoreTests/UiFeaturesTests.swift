import Foundation
import XCTest
@testable import OldPlayerCore

final class UiFeaturesTests: XCTestCase {
    private func loadData() throws -> [String: Any] {
        var dir = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
        while !FileManager.default.fileExists(atPath: dir.appendingPathComponent("shared/testdata/ui-features.json").path) {
            let parent = dir.deletingLastPathComponent()
            if parent == dir { XCTFail("ui-features.json not found"); return [:] }
            dir = parent
        }
        let data = try Data(contentsOf: dir.appendingPathComponent("shared/testdata/ui-features.json"))
        return try JSONSerialization.jsonObject(with: data) as! [String: Any]
    }

    func testWaveformMatchesSharedData() throws {
        let arr = try loadData()["waveform"] as! [[String: Any]]
        for c in arr {
            let channels = c["channels"] as! Int
            let buckets = c["buckets"] as! Int
            let samples = (c["samples"] as! [Double]).map(Float.init)
            let expected = (c["expected"] as! [Double]).map(Float.init)
            let actual = WaveformPeaks.fromSamples(samples, channels: channels, buckets: buckets)
            XCTAssertEqual(expected.count, actual.count)
            for i in expected.indices { XCTAssertEqual(expected[i], actual[i], accuracy: 1e-4) }
        }
    }

    func testVuPeakMatchesSharedData() throws {
        let s = try loadData()["vuPeak"] as! [String: Any]
        let dt = s["dt"] as! Double
        let steps = s["steps"] as! [[String: Any]]
        let expected = s["expected"] as! [[String: Any]]
        let analyser = MeterAnalyser()
        for i in steps.indices {
            let l = (steps[i]["left"] as! [Double]).map(Float.init)
            let r = (steps[i]["right"] as! [Double]).map(Float.init)
            let frame = analyser.step(left: l, right: r, sampleRate: 44100, dt: dt)
            let e = expected[i]
            XCTAssertEqual(Float(e["vuLeft"] as! Double), frame.vuLeft, accuracy: 1e-3)
            XCTAssertEqual(Float(e["vuRight"] as! Double), frame.vuRight, accuracy: 1e-3)
            XCTAssertEqual(Float(e["peakLeft"] as! Double), frame.peakLeft, accuracy: 1e-3)
            XCTAssertEqual(Float(e["peakRight"] as! Double), frame.peakRight, accuracy: 1e-3)
            XCTAssertEqual(Float(e["holdLeft"] as! Double), frame.holdLeft, accuracy: 1e-3)
            XCTAssertEqual(e["clipLeft"] as! Bool, frame.clipLeft)
        }
    }

    func testCoverAccentMatchesSharedData() throws {
        let arr = try loadData()["coverAccent"] as! [[String: Any]]
        for c in arr {
            let rgba = (c["rgba"] as! [Int]).map { UInt8($0) }
            let e = c["expected"] as! [String: Any]
            let actual = CoverAccent.extract(rgba: rgba, width: c["width"] as! Int, height: c["height"] as! Int)
            XCTAssertEqual(e["accentHex"] as! String, actual.accentHex)
            XCTAssertEqual(e["onDarkHex"] as! String, actual.onDarkHex)
            XCTAssertEqual(e["onLightHex"] as! String, actual.onLightHex)
            XCTAssertEqual(e["isDark"] as! Bool, actual.isDark)
        }
    }

    func testWmpLayoutMatchesSharedData() throws {
        let s = try loadData()["wmpLayout"] as! [String: Any]
        XCTAssertTrue(WmpLayout.parse(s["brokenJson"] as? String).isDefault)
        XCTAssertTrue(WmpLayout.default.toggle("main", visible: false).get("main").visible)
        var layout = WmpLayout.default
        for op in s["sequence"] as! [[String: Any]] {
            switch op["op"] as! String {
            case "toggle": layout = layout.toggle(op["id"] as! String, visible: op["visible"] as! Bool)
            case "dock": layout = layout.setDock(op["id"] as! String, dock: op["dock"] as! String)
            case "move": layout = layout.move(op["id"] as! String, delta: op["delta"] as! Int)
            default: break
            }
        }
        let rt = WmpLayout.parse(layout.write())
        XCTAssertEqual(s["expectedOrder"] as! [String], rt.panels.map(\.id))
        for (k, v) in s["expectedVisible"] as! [String: Bool] { XCTAssertEqual(v, rt.get(k).visible) }
        for (k, v) in s["expectedDock"] as! [String: String] { XCTAssertEqual(v, rt.get(k).dock) }
    }

    func testSongMenuMatchesSharedData() throws {
        let s = try loadData()["songMenu"] as! [String: Any]
        let cfg = SongMenuConfig(order: s["order"] as! [String], hidden: s["hidden"] as! [String])
        XCTAssertEqual(s["expected"] as! [String], SongMenuConfig.parse(cfg.write()).resolve(s["all"] as! [String]))
    }

    func testHeadsetTapsMatchSharedData() throws {
        let arr = try loadData()["headsetTaps"] as! [[String: Any]]
        for c in arr {
            let det = HeadsetTapDetector()
            var actual: [String] = []
            for ev in c["events"] as! [[String: Any]] {
                let at = Int64(ev["atMs"] as! Int)
                let tap: HeadsetTap?
                switch ev["type"] as! String {
                case "down": tap = det.down(atMs: at)
                case "up": tap = det.up(atMs: at)
                case "tick": tap = det.tick(atMs: at)
                default: tap = nil
                }
                if let t = tap {
                    switch t {
                    case .single: actual.append("single")
                    case .double: actual.append("double")
                    case .triple: actual.append("triple")
                    case .longPress: actual.append("longPress")
                    }
                }
            }
            XCTAssertEqual(c["expected"] as! [String], actual)
        }
    }

    func testCommandSearchMatchesSharedData() throws {
        let s = try loadData()["commandSearch"] as! [String: Any]
        let entries = (s["entries"] as! [[String: Any]]).map {
            CommandEntry(id: $0["id"] as! String, titleZh: $0["titleZh"] as! String, titleEn: $0["titleEn"] as! String, categoryZh: $0["categoryZh"] as! String, categoryEn: $0["categoryEn"] as! String, keywords: $0["keywords"] as! String)
        }
        for q in s["queries"] as! [[String: Any]] {
            XCTAssertEqual(q["expected"] as! [String], CommandSearch.rank(entries, query: q["query"] as? String).map(\.id))
        }
    }

    func testBackupAcceptsOldBackups() throws {
        let old = try Backup.parse("{\"format\":\"oldplayer-backup\",\"version\":1,\"exportedAt\":0,\"settings\":{\"skin\":\"wmp11\"},\"tracks\":[],\"playlists\":[],\"smartPlaylists\":[],\"history\":[]}")
        XCTAssertNil(old.settings.meterMode)
        XCTAssertNil(old.settings.waveformSeek)
    }
}
