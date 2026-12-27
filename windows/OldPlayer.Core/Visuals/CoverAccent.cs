namespace OldPlayer.Core.Visuals;

public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";
}

public sealed record AccentPalette(
    RgbColor Accent, RgbColor OnDark, RgbColor OnLight,
    RgbColor SurfaceDark, RgbColor SurfaceLight, bool IsDark)
{
    public string AccentHex => Accent.ToHex();
    public string OnDarkHex => OnDark.ToHex();
    public string OnLightHex => OnLight.ToHex();
}

/// <summary>Extracts a high-contrast accent palette from cover art RGBA pixels.</summary>
public static class CoverAccent
{
    private static readonly RgbColor FallbackAccent = new(0x4A, 0x80, 0xB8);
    private static readonly RgbColor DarkBg = new(0x18, 0x1B, 0x20);
    private static readonly RgbColor LightBg = new(0xF4, 0xF7, 0xFA);

    public static AccentPalette Extract(ReadOnlySpan<byte> rgba, int width, int height)
    {
        var pixels = Math.Max(0, Math.Min(width * height, rgba.Length / 4));
        var stride = pixels <= 4096 ? 1 : Math.Max(1, pixels / 4096);
        var buckets = new Dictionary<int, (double W, double R, double G, double B)>();
        double lumSum = 0;
        var visible = 0;

        for (var i = 0; i < pixels; i += stride)
        {
            var o = i * 4;
            byte r = rgba[o], g = rgba[o + 1], b = rgba[o + 2], a = rgba[o + 3];
            if (a < 128) continue;
            visible++;
            lumSum += RelativeLuminance(r, g, b);
            int mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
            var sat = mx == 0 ? 0.0 : (mx - mn) / (double)mx;
            var val = mx / 255.0;
            if (sat >= 0.12 && val >= 0.12 && val <= 0.98)
            {
                var w = 0.5 + sat * sat * 2.5 + (1.0 - Math.Abs(val - 0.55)) * 0.5;
                var key = ((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4);
                if (buckets.TryGetValue(key, out var prev))
                    buckets[key] = (prev.W + w, prev.R + r * w, prev.G + g * w, prev.B + b * w);
                else
                    buckets[key] = (w, r * w, g * w, b * w);
            }
        }

        var isDark = visible == 0 || lumSum / visible < 0.35;
        RgbColor accent;
        if (buckets.Count > 0)
        {
            var best = buckets.OrderByDescending(kv => kv.Value.W).ThenBy(kv => kv.Key).First().Value;
            accent = new RgbColor(ClampByte(best.R / best.W), ClampByte(best.G / best.W), ClampByte(best.B / best.W));
        }
        else
        {
            accent = FallbackAccent;
        }

        var onDark = EnsureContrast(accent, DarkBg, new RgbColor(255, 255, 255), 4.5);
        var onLight = EnsureContrast(accent, LightBg, new RgbColor(0x10, 0x14, 0x18), 4.5);
        var surfaceDark = Blend(DarkBg, accent, 0.16);
        var surfaceLight = Blend(LightBg, accent, 0.10);
        return new AccentPalette(accent, onDark, onLight, surfaceDark, surfaceLight, isDark);
    }

    private static RgbColor EnsureContrast(RgbColor fg, RgbColor bg, RgbColor toward, double target)
    {
        var candidate = fg;
        for (var step = 1; step <= 10; step++)
        {
            if (ContrastRatio(candidate, bg) >= target) break;
            candidate = Blend(fg, toward, step / 10.0);
        }
        return candidate;
    }

    private static RgbColor Blend(RgbColor a, RgbColor b, double t) => new(
        ClampByte(a.R + (b.R - a.R) * t),
        ClampByte(a.G + (b.G - a.G) * t),
        ClampByte(a.B + (b.B - a.B) * t));

    private static byte ClampByte(double v) => (byte)Math.Clamp((int)Math.Round(v, MidpointRounding.ToEven), 0, 255);

    private static double LinearChannel(byte v)
    {
        var s = v / 255.0;
        return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    private static double RelativeLuminance(byte r, byte g, byte b) =>
        0.2126 * LinearChannel(r) + 0.7152 * LinearChannel(g) + 0.0722 * LinearChannel(b);

    private static double ContrastRatio(RgbColor a, RgbColor b)
    {
        var la = RelativeLuminance(a.R, a.G, a.B);
        var lb = RelativeLuminance(b.R, b.G, b.B);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }
}
