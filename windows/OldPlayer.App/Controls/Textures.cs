using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OldPlayer.App.Controls;

/// <summary>Cloth and leather computed at start; tiles without a seam.</summary>
public static class Textures
{
    private const int N = 256;

    public static Brush Linen { get; } = Tile((x, y, noise) =>
    {
        // Long threads: noise stretched along each direction, crossing in a fine weave.
        double across = 0, down = 0;
        for (var k = -7; k <= 7; k++) { across += noise(x + k, y); down += noise(x, y + k + 97); }
        var weave = ((x + y) & 1) == 0 ? 3 : -3;
        var v = 52 + (across / 15 - 0.5) * 46 + (down / 15 - 0.5) * 46 + weave;
        return Color.FromRgb(B(v), B(v + 2), B(v + 6));
    });

    public static Brush Leather { get; } = Tile((x, y, noise) =>
    {
        // Cells around scattered points give the pebbled grain; the slope between neighbours gives the light.
        double Height(int px, int py)
        {
            const int cell = 8;
            double first = 99, second = 99;
            int cx = (int)Math.Floor(px / (double)cell), cy = (int)Math.Floor(py / (double)cell);
            for (var j = -1; j <= 1; j++)
                for (var i = -1; i <= 1; i++)
                {
                    int gx = cx + i, gy = cy + j;
                    var dx = (gx + noise(gx * 31, gy * 17)) * cell - px;
                    var dy = (gy + noise(gx * 13 + 5, gy * 29 + 3)) * cell - py;
                    var d = Math.Sqrt(dx * dx + dy * dy);
                    if (d < first) (first, second) = (d, first); else if (d < second) second = d;
                }
            return Math.Min(1, (second - first) / 3.5);
        }
        var h = Height(x, y);
        var light = Height(x - 1, y - 1) - h;
        var v = 0.72 + h * 0.28 - light * 0.38 + (noise(x, y) - 0.5) * 0.05;
        return Color.FromRgb(B(112 * v), B(66 * v), B(38 * v));
    });

    private static byte B(double v) => (byte)Math.Clamp(v, 0, 255);

    private static Brush Tile(Func<int, int, Func<int, int, double>, Color> shade)
    {
        var random = new Random(7);
        var table = new double[N * N];
        for (var i = 0; i < table.Length; i++) table[i] = random.NextDouble();
        // Cell coordinates wrap every N/8 = 32 cells, pixel coordinates every N, so both tile.
        double Noise(int x, int y) => table[(y & (N - 1)) * N + (x & (N - 1))];
        var pixels = new byte[N * N * 4];
        for (var y = 0; y < N; y++)
            for (var x = 0; x < N; x++)
            {
                var c = shade(x, y, Noise);
                var i = (y * N + x) * 4;
                (pixels[i], pixels[i + 1], pixels[i + 2]) = (c.B, c.G, c.R);
            }
        var image = BitmapSource.Create(N, N, 96, 96, PixelFormats.Bgr32, null, pixels, N * 4);
        var brush = new ImageBrush(image) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, N / 1.5, N / 1.5) };
        brush.Freeze();
        return brush;
    }
}
