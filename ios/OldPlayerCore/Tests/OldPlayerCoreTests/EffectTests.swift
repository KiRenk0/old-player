import XCTest
@testable import OldPlayerCore

/// Checks `shared/testdata/effects.json`, which the C# tests write and the Kotlin tests check too.
final class EffectTests: XCTestCase {
    private func data() throws -> [String: Any] {
        var root = URL(fileURLWithPath: #filePath)
        for _ in 0..<5 { root.deleteLastPathComponent() }
        let bytes = try Data(contentsOf: root.appendingPathComponent("shared/testdata/effects.json"))
        return try XCTUnwrap(JSONSerialization.jsonObject(with: bytes) as? [String: Any])
    }

    private func noise(_ count: Int, seed: UInt32 = 1) -> [Float] {
        var x = seed
        return (0..<count).map { _ in
            x = x &* 1664525 &+ 1013904223
            return Float(Int(x >> 16)) / 32768 - 1
        }
    }

    private func impulse() -> [[Float]] {
        let n = noise(1500, seed: 7)
        return [(0..<1500).map { n[$0] * 0.1 * powf(0.995, Float($0)) }, (0..<1500).map { n[1499 - $0] * 0.1 * powf(0.99, Float($0)) }]
    }

    private func chain(_ channels: Int, _ effects: [EffectSpec]) -> EffectChain {
        let sound = impulse()
        let made = EffectChain(rate: 48000, channels: channels, equalizer: { _, _ in }, parametric: { _, _ in }, impulse: { _, _ in sound })
        made.set(effects)
        return made
    }

    private func run(_ chain: EffectChain, _ sound: [Float], _ channels: Int) -> [Float] {
        var out = sound
        let sizes = [441, 64, 1000, 7, 480]
        out.withUnsafeMutableBufferPointer { all in
            guard let base = all.baseAddress else { return }
            var at = 0, i = 0
            while at < all.count {
                let frames = min(sizes[i % 5], (all.count - at) / channels)
                chain.process(base + at, frames: frames)
                at += frames * channels
                i += 1
            }
        }
        return out
    }

    func testEffectsHaveTheSameNamesAndRanges() throws {
        let wanted = try XCTUnwrap(try data()["effects"] as? [[String: Any]])
        XCTAssertEqual(wanted.compactMap { $0["kind"] as? String }, EffectKind.allCases.map(\.rawValue))
        for (w, kind) in zip(wanted, EffectKind.allCases) {
            let values = try XCTUnwrap(w["values"] as? [[String: Any]])
            XCTAssertEqual(values.compactMap { $0["name"] as? String }, kind.values.map(\.name))
            for (v, own) in zip(values, kind.values) {
                let numbers = ["least", "most", "usual", "step"].map { (v[$0] as? NSNumber)?.doubleValue ?? .nan }
                XCTAssertEqual(numbers, [own.least, own.most, own.usual, own.step], "\(kind) \(own.name)")
            }
        }
    }

    func testAnswersMatchTheSharedFile() throws {
        func text(_ v: Any?) throws -> String {
            let bytes = try JSONSerialization.data(withJSONObject: try XCTUnwrap(v))
            return try XCTUnwrap(String(data: bytes, encoding: .utf8))
        }
        for c in try XCTUnwrap(try data()["cases"] as? [[String: Any]]) {
            let name = c["name"] as? String ?? ""
            let channels = try XCTUnwrap(c["channels"] as? NSNumber).intValue
            let effects = EffectBook.read(try text(c["chain"]))
            XCTAssertEqual(effects, EffectBook.read(try text(c["tidy"])), name)
            let got = run(chain(channels, effects), noise(9600 * channels), channels)
            let wanted = try XCTUnwrap(c["sound"] as? [NSNumber])
            for (i, w) in wanted.enumerated() { XCTAssertEqual(Double(got[i * 199 % got.count]), w.doubleValue, accuracy: 2e-5, "\(name) \(i)") }
        }
    }

    func testNothingPassesTheCeiling() {
        let sound = noise(96000).enumerated().map { i, v in i / 4000 % 5 == 0 ? v * 1.5 : v * 0.05 }
        for gain in [0.0, 12, 24] {
            let loudest = run(chain(2, [EffectSpec(.limiter).with("gain", gain)]), sound, 2).map { abs($0) }.max() ?? 0
            XCTAssertLessThanOrEqual(Double(loudest), pow(10, -1 / 20.0) + 1e-6)
        }
    }

    func testAnEffectKeepsRingingWhileOthersChange() {
        let echo = EffectSpec(.echo).with("delay", 20)
        let moved = chain(1, [echo])
        var click = [Float](repeating: 0, count: 600), rest = [Float](repeating: 0, count: 1000)
        click[0] = 1
        moved.process(&click, frames: 600)
        moved.set([EffectSpec(.channels), echo])
        moved.process(&rest, frames: 1000)
        XCTAssertEqual(rest[360], 0.3)
        moved.reset()
        rest = [Float](repeating: 0, count: 1000)
        moved.process(&rest, frames: 1000)
        XCTAssertEqual(rest.map { abs($0) }.max(), 0)
    }

    func testAChainSurvivesBeingWrittenDown() {
        let chain = EffectBook.tidy([EffectSpec(.reverb, on: false), EffectSpec(.echo).with("delay", 250), EffectSpec(.convolution, file: "房间.wav")])
        XCTAssertEqual(EffectBook.read(EffectBook.write(chain)), chain)
        let odd = EffectBook.read(#"[{"kind":"Warp"},{"kind":"Echo","values":{"delay":1e9,"mix":"loud"}},{"kind":"Equalizer"},{"kind":"Equalizer"},7]"#)
        XCTAssertEqual(odd.map(\.kind), [.echo, .equalizer, .parametric])
        XCTAssertEqual(odd[0]["delay"], 1000)
        XCTAssertEqual(odd[0]["mix"], 30)
        for bad in ["", "{", "{}", "null"] { XCTAssertEqual(EffectBook.read(bad), EffectBook.usual) }
    }

    /// The values of `Dsp.cs` for a peak and a low shelf, by the size of what comes out at a few pitches.
    func testTheParametricEqualiserLiftsWhatItShould() {
        let eq = ParametricEqualizer(rate: 48000, channels: 1)
        eq.set(enabled: true, preampDb: 0, bands: [ParametricBand(kind: .peaking, frequency: 1000, gainDb: 6, q: 1), ParametricBand(kind: .lowShelf, frequency: 100, gainDb: -6, q: 0.7)])
        for (pitch, db) in [(1000.0, 6.0), (20.0, -6.0), (15000.0, 0.0)] {
            var wave = (0..<48000).map { Float(sin(2 * Double.pi * pitch * Double($0) / 48000)) * 0.25 }
            eq.process(&wave, frames: 48000)
            let loud = Double(wave[24000...].map { abs($0) }.max() ?? 0) / 0.25
            XCTAssertEqual(20 * log10(loud), db, accuracy: 0.3, "\(pitch) Hz")
        }
    }
}
