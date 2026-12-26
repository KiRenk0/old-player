import XCTest
@testable import OldPlayerCore

/// `StreamingTests.cs` and `StreamingTest.kt` check the same `shared/testdata/streaming.json`.
final class StreamingTests: XCTestCase {
    private func cases(_ name: String) throws -> [(String, String?)] {
        var root = URL(fileURLWithPath: #filePath)
        for _ in 0..<5 { root.deleteLastPathComponent() }
        let data = try Data(contentsOf: root.appendingPathComponent("shared/testdata/streaming.json"))
        let json = try XCTUnwrap(JSONSerialization.jsonObject(with: data) as? [String: Any])
        return try XCTUnwrap(json[name] as? [[Any]]).map { (try XCTUnwrap($0[0] as? String), $0[1] as? String) }
    }

    func testLockedNamesMatchTheSharedFile() throws {
        for (name, want) in try cases("locked") { XCTAssertEqual(StreamingDownloads.lockedBy(name)?.id, want, name) }
    }

    func testPlacesMatchTheSharedFile() throws {
        for (path, want) in try cases("places") { XCTAssertEqual(StreamingDownloads.placeOf(path)?.id, want, path) }
    }

    func testDescribe() {
        let before = AppLang.isEnglish
        defer { AppLang.isEnglish = before }
        AppLang.isEnglish = true
        XCTAssertEqual(StreamingDownloads.describe(["kugou": 1, "qq": 2, "kuwo": 0]), "2 from QQ Music, 1 from KuGou")
    }
}
