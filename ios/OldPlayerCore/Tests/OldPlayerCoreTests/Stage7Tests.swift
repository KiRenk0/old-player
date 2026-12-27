import Foundation
import XCTest
@testable import OldPlayerCore

final class Stage7Tests: XCTestCase {
    private func loadData() throws -> [String: Any] {
        var url = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
        while !FileManager.default.fileExists(atPath: url.appendingPathComponent("shared/testdata/stage7.json").path) {
            let parent = url.deletingLastPathComponent()
            if parent == url { XCTFail("stage7.json not found"); break }
            url = parent
        }
        let data = try Data(contentsOf: url.appendingPathComponent("shared/testdata/stage7.json"))
        return try JSONSerialization.jsonObject(with: data) as! [String: Any]
    }

    func testEchoCancellerMeetsErleThreshold() throws {
        let cfg = try loadData()["aec"] as! [String: Any]
        let taps = cfg["taps"] as! Int
        let delay = cfg["delaySamples"] as! Int
        let echoGain = Float(cfg["echoGain"] as! Double)
        let minErle = cfg["minErleDb"] as! Double

        let frames = 16000
        var ref = [Float](repeating: 0, count: frames * 2)
        var mic = [Float](repeating: 0, count: frames * 2)
        var seed: UInt64 = 42
        for i in 0..<frames {
            seed = seed &* 6364136223846793005 &+ 1442695040888963407
            let x = Float(Double(seed >> 40) / Double(1 << 24) * 0.8 - 0.4)
            ref[2 * i] = x; ref[2 * i + 1] = x
            let echo = i >= delay ? ref[2 * (i - delay)] * echoGain : 0
            mic[2 * i] = echo; mic[2 * i + 1] = echo
        }

        var before = 0.0
        for i in (frames / 2)..<frames { before += Double(mic[2 * i] * mic[2 * i]) }

        let aec = EchoCanceller(taps: taps)
        aec.process(voiceStereo: &mic, referenceStereo: ref)

        var after = 0.0
        for i in (frames / 2)..<frames { after += Double(mic[2 * i] * mic[2 * i]) }
        let erleDb = 10.0 * log10((before + 1e-12) / (after + 1e-12))
        XCTAssertGreaterThanOrEqual(erleDb, minErle)
    }

    func testArchiveUriAndAuV3ChainRoundTrip() throws {
        let data = try loadData()
        let uris = data["archiveUris"] as! [String: Any]
        for v in uris["valid"] as! [[String: Any]] {
            let arc = v["archivePath"] as! String
            let entry = v["entryPath"] as! String
            let made = try ArchiveUri.make(archivePath: arc, entryPath: entry)
            let parsed = try ArchiveUri.parse(made)
            XCTAssertEqual(parsed.archivePath, arc)
            XCTAssertEqual(parsed.entryPath, entry)
        }
        for bad in uris["invalidEntries"] as! [String] {
            XCTAssertFalse(ArchiveUri.isSafeEntry(bad))
        }

        let au = data["auv3Chain"] as! [String: Any]
        let chain = AuV3ChainEntry.decodeChain(au["json"] as! String)
        XCTAssertEqual(chain.count, au["expectedCount"] as! Int)
        XCTAssertEqual(chain[0].name, au["expectedName"] as! String)
        XCTAssertEqual(chain[0].manufacturerName, au["expectedManufacturer"] as! String)
        XCTAssertEqual(AuV3ChainEntry.decodeChain(AuV3ChainEntry.encodeChain(chain)), chain)
    }
}
