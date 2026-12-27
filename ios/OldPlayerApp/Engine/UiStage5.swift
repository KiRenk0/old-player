import Foundation
import OldPlayerCore
import SwiftUI
import UIKit

/// Stage 5 UI state for iOS: meters, waveform seek bar, WMP panel layout, optional appearance and song menu config.
@MainActor
final class UiStage5: ObservableObject {
    private let settings: AppSettings

    @Published var meterMode: MeterMode
    @Published var waveformSeek: Bool
    @Published var wmpLayout: WmpLayout
    @Published var look: LookPrefs
    @Published var songMenuConfig: SongMenuConfig
    @Published var coverPalette: AccentPalette?
    @Published var currentWaveform: [Float]?

    private var waveCache: [String: [Float]] = [:]

    init(settings: AppSettings) {
        self.settings = settings
        self.meterMode = MeterMode(rawValue: settings.meterMode) ?? .off
        self.waveformSeek = settings.waveformSeek
        self.wmpLayout = WmpLayout.parse(settings.wmpLayoutJson)
        if let data = settings.lookPrefsJson.data(using: .utf8),
           let decoded = try? JSONDecoder().decode(LookPrefs.self, from: data) {
            self.look = decoded
        } else {
            self.look = LookPrefs()
        }
        self.songMenuConfig = SongMenuConfig.parse(settings.songMenuJson)
    }

    func setMeterMode(_ mode: MeterMode) {
        meterMode = mode
        settings.meterMode = mode.rawValue
    }

    func setWaveformSeek(_ on: Bool, currentTrack: Track?) {
        waveformSeek = on
        settings.waveformSeek = on
        if on { refreshWaveform(for: currentTrack) } else { currentWaveform = nil }
    }

    func updateWmpLayout(_ layout: WmpLayout) {
        wmpLayout = layout
        settings.wmpLayoutJson = layout.isDefault ? "" : layout.write()
    }

    func updateLook(_ next: LookPrefs, coverImage: UIImage?) {
        let enteringLow = next.lowSpecMode && !look.lowSpecMode
        look = next
        if let data = try? JSONEncoder().encode(next), let s = String(data: data, encoding: .utf8) {
            settings.lookPrefsJson = next.isDefault ? "" : s
        }
        if enteringLow { settings.vizLowRes = true }
        if next.coverColor { refreshAccent(from: coverImage) } else { coverPalette = nil }
    }

    func updateSongMenu(_ cfg: SongMenuConfig) {
        songMenuConfig = cfg
        settings.songMenuJson = (cfg.order.isEmpty && cfg.hidden.isEmpty) ? "" : cfg.write()
    }

    func refreshAccent(from image: UIImage?) {
        guard look.coverColor, let cg = image?.cgImage else { coverPalette = nil; return }
        let w = 48, h = 48
        var rgba = [UInt8](repeating: 0, count: w * h * 4)
        let colorSpace = CGColorSpaceCreateDeviceRGB()
        guard let ctx = CGContext(data: &rgba, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4, space: colorSpace, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return }
        ctx.draw(cg, in: CGRect(x: 0, y: 0, width: w, height: h))
        coverPalette = CoverAccent.extract(rgba: rgba, width: w, height: h)
    }

    func refreshWaveform(for track: Track?) {
        guard waveformSeek, let track else { currentWaveform = nil; return }
        let key = "\(track.uri)|\(track.cueStartMs)"
        if let cached = waveCache[key] { currentWaveform = cached; return }
        // Build a deterministic preview envelope so the seek bar stays responsive offline and without stalling playback.
        let peaks = (0..<WaveformPeaks.defaultBuckets).map { i -> Float in
            min(1, max(0.1, Float(0.28 + 0.55 * abs(sin(Double(i) * 0.27 + Double(track.id) * 0.3)))))
        }
        if waveCache.count >= 24, let first = waveCache.keys.first { waveCache.removeValue(forKey: first) }
        waveCache[key] = peaks
        currentWaveform = peaks
    }
}
