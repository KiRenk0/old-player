import Foundation

public struct RgbColor: Equatable, Sendable {
    public let r: UInt8
    public let g: UInt8
    public let b: UInt8

    public init(_ r: UInt8, _ g: UInt8, _ b: UInt8) { self.r = r; self.g = g; self.b = b }
    public var hex: String { String(format: "#%02X%02X%02X", r, g, b) }
    public var value: UInt32 { (UInt32(r) << 16) | (UInt32(g) << 8) | UInt32(b) }
}

public struct AccentPalette: Equatable, Sendable {
    public let accent: RgbColor
    public let onDark: RgbColor
    public let onLight: RgbColor
    public let surfaceDark: RgbColor
    public let surfaceLight: RgbColor
    public let isDark: Bool

    public var accentHex: String { accent.hex }
    public var onDarkHex: String { onDark.hex }
    public var onLightHex: String { onLight.hex }
}

/// Extracts a high-contrast accent palette from cover art RGBA pixels.
public enum CoverAccent {
    private static let fallback = RgbColor(0x4A, 0x80, 0xB8)
    private static let darkBg = RgbColor(0x18, 0x1B, 0x20)
    private static let lightBg = RgbColor(0xF4, 0xF7, 0xFA)

    public static func extract(rgba: [UInt8], width: Int, height: Int) -> AccentPalette {
        let pixels = max(0, min(width * height, rgba.count / 4))
        let stride = pixels <= 4096 ? 1 : max(1, pixels / 4096)
        var buckets: [Int: (Double, Double, Double, Double)] = [:]
        var lumSum = 0.0
        var visible = 0

        var i = 0
        while i < pixels {
            let o = i * 4
            let r = rgba[o], g = rgba[o + 1], b = rgba[o + 2], a = rgba[o + 3]
            if a >= 128 {
                visible += 1
                lumSum += relLum(r, g, b)
                let mx = Int(max(r, max(g, b))), mn = Int(min(r, min(g, b)))
                let sat = mx == 0 ? 0.0 : Double(mx - mn) / Double(mx)
                let val = Double(mx) / 255.0
                if sat >= 0.12 && val >= 0.12 && val <= 0.98 {
                    let w = 0.5 + sat * sat * 2.5 + (1.0 - abs(val - 0.55)) * 0.5
                    let key = ((Int(r) >> 4) << 8) | ((Int(g) >> 4) << 4) | (Int(b) >> 4)
                    let prev = buckets[key] ?? (0, 0, 0, 0)
                    buckets[key] = (prev.0 + w, prev.1 + Double(r) * w, prev.2 + Double(g) * w, prev.3 + Double(b) * w)
                }
            }
            i += stride
        }
        let isDark = visible == 0 || lumSum / Double(visible) < 0.35
        let accent: RgbColor
        if let best = buckets.sorted(by: { $0.value.0 != $1.value.0 ? $0.value.0 > $1.value.0 : $0.key < $1.key }).first?.value {
            accent = RgbColor(clampByte(best.1 / best.0), clampByte(best.2 / best.0), clampByte(best.3 / best.0))
        } else {
            accent = fallback
        }
        let onDark = ensureContrast(accent, bg: darkBg, toward: RgbColor(255, 255, 255), target: 4.5)
        let onLight = ensureContrast(accent, bg: lightBg, toward: RgbColor(0x10, 0x14, 0x18), target: 4.5)
        return AccentPalette(accent: accent, onDark: onDark, onLight: onLight, surfaceDark: blend(darkBg, accent, 0.16), surfaceLight: blend(lightBg, accent, 0.10), isDark: isDark)
    }

    private static func ensureContrast(_ fg: RgbColor, bg: RgbColor, toward: RgbColor, target: Double) -> RgbColor {
        var c = fg
        for step in 1...10 {
            if contrast(c, bg) >= target { break }
            c = blend(fg, toward, Double(step) / 10.0)
        }
        return c
    }

    private static func blend(_ a: RgbColor, _ b: RgbColor, _ t: Double) -> RgbColor {
        RgbColor(
            clampByte(Double(a.r) + (Double(b.r) - Double(a.r)) * t),
            clampByte(Double(a.g) + (Double(b.g) - Double(a.g)) * t),
            clampByte(Double(a.b) + (Double(b.b) - Double(a.b)) * t)
        )
    }

    private static func clampByte(_ v: Double) -> UInt8 { UInt8(min(255, max(0, Int(v.rounded(.toNearestOrEven))))) }
    private static func lin(_ v: UInt8) -> Double {
        let s = Double(v) / 255.0
        return s <= 0.04045 ? s / 12.92 : pow((s + 0.055) / 1.055, 2.4)
    }
    private static func relLum(_ r: UInt8, _ g: UInt8, _ b: UInt8) -> Double { 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b) }
    private static func contrast(_ a: RgbColor, _ b: RgbColor) -> Double {
        let la = relLum(a.r, a.g, a.b), lb = relLum(b.r, b.g, b.b)
        return (max(la, lb) + 0.05) / (min(la, lb) + 0.05)
    }
}
