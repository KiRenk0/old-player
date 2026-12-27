import XCTest
@testable import OldPlayerCore

/// Run on macOS against the same native framework as the app. No account, external music or sound device is needed.
final class MediaFileTests: XCTestCase {
    private func scratch(_ suffix: String) -> URL {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString).appendingPathExtension(suffix)
        addTeardownBlock { try? FileManager.default.removeItem(at: url) }
        return url
    }

    /// Deterministic signed samples with bits set at every position. The last block is deliberately short.
    private func pcm(_ bits: Int, count: Int = 48014) -> [Float] {
        var state: UInt32 = 2026
        return (0..<count).map { _ in
            state = state &* 1664525 &+ 1013904223
            return Float(Int32(bitPattern: state) >> (32 - bits)) / Float(1 << (bits - 1))
        }
    }

    private func make(_ url: URL, format: String = "Flac", bits: Int = 16, quality: String = "", samples: [Float]) throws {
        let writer = try MediaEncoder(url, format: format, rate: 48000, channels: 2, bits: bits, quality: quality)
        try writer.write(samples, count: samples.count)
        try writer.finish()
    }

    private func decode(_ url: URL) throws -> [Float] {
        let input = try MediaFile(url, strict: true)
        XCTAssertEqual(input.channels, 2)
        XCTAssertEqual(input.sampleRate, 48000)
        var buffer = [Float](repeating: 0, count: 4096), all: [Float] = []
        while true {
            let n = try input.read(&buffer)
            if n == 0 { break }
            all.append(contentsOf: buffer.prefix(n))
        }
        XCTAssertEqual(input.damage, 0)
        return all
    }

    func testLosslessRoundTrips() throws {
        for bits in [16, 24] {
            let input = pcm(bits)
            for (format, ext) in [("Flac", "flac"), ("Alac", "m4a"), ("Wav", "wav"), ("WavPack", "wv")] {
                let url = scratch(ext)
                try make(url, format: format, bits: bits, samples: input)
                XCTAssertTrue(try decode(url) == input, "\(format), \(bits) bits")
            }
        }
    }

    func testLossyEncodersAndFingerprint() throws {
        let input = pcm(16, count: 48000 * 2 * 8)
        for (format, ext, quality) in [("Mp3", "mp3", "192"), ("Opus", "opus", "160"), ("Vorbis", "ogg", "Q6"), ("Aac", "m4a", "256")] {
            let url = scratch(ext)
            try make(url, format: format, bits: 0, quality: quality, samples: input)
            let decoded = try decode(url)
            XCTAssertLessThan(abs(decoded.count - input.count), 4800, format)
            if format == "Mp3" { XCTAssertFalse(try MediaFile(url).fingerprint().isEmpty) }
        }
    }

    func testTagsArtworkAndInterruption() throws {
        let url = scratch("flac"), samples = pcm(24)
        try make(url, bits: 24, samples: samples)
        let picture = try XCTUnwrap(Data(base64Encoded: "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII="))
        let fields = ["TITLE": "夜色 🌃", "ARTIST": "A / B", "TEST FIELD": "word", "LYRICS": "[00:01.00]一\n[00:02.00]二", "REPLAYGAIN_TRACK_GAIN": "-2.00 dB", "TRACKNUMBER": "3", "TOTALTRACKS": "12"]
        try MediaFile.write(url, fields: fields, cover: picture)
        let result = try MediaFile(url)
        for (key, value) in fields { XCTAssertEqual(result.tags[key], value, key) }
        XCTAssertEqual(result.cover, picture)
        XCTAssertTrue(try decode(url) == samples)

        let before = try Data(contentsOf: url)
        var reachedReplace = false
        XCTAssertThrowsError(try MediaFile.editCopy(url, fields: ["TITLE": "Interrupted"], cover: nil) {
            reachedReplace = true
            throw CancellationError()
        })
        XCTAssertTrue(reachedReplace)
        XCTAssertEqual(try Data(contentsOf: url), before)
        XCTAssertThrowsError(try MediaFile.write(url, fields: ["BAD=NAME": "bad"]))
        XCTAssertEqual(try Data(contentsOf: url), before)
        try MediaFile.write(url, fields: ["TEST FIELD": ""], cover: Data())
        let changed = try MediaFile(url)
        XCTAssertNil(changed.tags["TEST FIELD"])
        XCTAssertNil(changed.cover)
        XCTAssertEqual(changed.tags["LYRICS"], fields["LYRICS"])
    }
}
