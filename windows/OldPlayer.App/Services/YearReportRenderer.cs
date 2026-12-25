using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Services;

/// <summary>Renders a 1080×1920 shareable listening year-in-review card with WPF DrawingVisual.</summary>
public static class YearReportRenderer
{
    private const int Width = 1080;
    private const int Height = 1920;

    public static BitmapSource Render(YearReportData data)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bg = new LinearGradientBrush(
                Color.FromRgb(18, 22, 36), Color.FromRgb(10, 12, 20), new Point(0, 0), new Point(1, 1));
            dc.DrawRectangle(bg, null, new Rect(0, 0, Width, Height));

            var glow1 = new RadialGradientBrush(Color.FromArgb(90, 56, 180, 240), Colors.Transparent);
            dc.DrawEllipse(glow1, null, new Point(180, 260), 420, 420);
            var glow2 = new RadialGradientBrush(Color.FromArgb(70, 229, 46, 113), Colors.Transparent);
            dc.DrawEllipse(glow2, null, new Point(920, 1520), 460, 460);

            var face = new Typeface(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            var bold = new Typeface(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var white = Brushes.White;
            var dim = new SolidColorBrush(Color.FromRgb(176, 190, 210));
            var accent = new SolidColorBrush(Color.FromRgb(86, 200, 245));
            var pink = new SolidColorBrush(Color.FromRgb(235, 90, 145));

            void Text(string s, double x, double y, double size, Brush brush, Typeface tf, double maxW = 920)
            {
                var ft = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, size, brush, 1.0)
                {
                    MaxTextWidth = maxW,
                    Trimming = TextTrimming.CharacterEllipsis,
                    MaxLineCount = 1,
                };
                dc.DrawText(ft, new Point(x, y));
            }

            Text("OLD PLAYER", 80, 90, 28, accent, bold);
            Text(Tr($"{data.Year} 听歌年报", $"{data.Year} Year in Music"), 80, 140, 72, white, bold);

            var hours = data.TotalMs / 3_600_000.0;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), null, new Rect(80, 270, 920, 210), 24, 24);
            Text($"{data.TotalPlays}", 130, 310, 68, white, bold, 280);
            Text(Tr("播放次数", "Plays"), 130, 398, 26, dim, face, 280);
            Text($"{hours:0.0}h", 430, 310, 68, accent, bold, 280);
            Text(Tr("聆听时长", "Hours"), 430, 398, 26, dim, face, 280);
            Text($"{data.UniqueArtists}", 730, 310, 68, pink, bold, 240);
            Text(Tr("位艺术家", "Artists"), 730, 398, 26, dim, face, 240);

            // Monthly bar chart
            Text(Tr("每月听歌", "Monthly plays"), 80, 535, 34, white, bold);
            var maxMonth = Math.Max(1, data.MonthlyPlays.Max());
            for (var m = 0; m < 12; m++)
            {
                var x = 88 + m * 76;
                var h = Math.Max(8, 200.0 * data.MonthlyPlays[m] / maxMonth);
                dc.DrawRoundedRectangle(accent, null, new Rect(x, 810 - h, 46, h), 8, 8);
                Text($"{m + 1}", x + (m >= 9 ? 8 : 15), 822, 22, dim, face, 60);
            }

            double ListSection(string title, IReadOnlyList<PlayStat> items, double y, Brush bar)
            {
                Text(title, 80, y, 34, white, bold);
                y += 58;
                var max = Math.Max(1, items.Count > 0 ? items[0].Plays : 1);
                for (var i = 0; i < Math.Min(5, items.Count); i++)
                {
                    var item = items[i];
                    Text($"{i + 1}. {item.Label}", 80, y, 28, white, face, 720);
                    Text(Tr($"{item.Plays} 次", $"{item.Plays}"), 820, y, 26, dim, face, 180);
                    dc.DrawRoundedRectangle(bar, null, new Rect(80, y + 40, Math.Max(20, 920.0 * item.Plays / max), 8), 4, 4);
                    y += 66;
                }
                if (items.Count == 0)
                {
                    Text(Tr("暂无记录", "No data yet"), 80, y, 26, dim, face);
                    y += 52;
                }
                return y + 36;
            }

            var curY = 910.0;
            curY = ListSection(Tr("最常听的艺术家", "Top artists"), data.TopArtists, curY, accent);
            ListSection(Tr("最常听的歌曲", "Top songs"), data.TopSongs, curY, pink);

            if (!string.IsNullOrWhiteSpace(data.TopGenre))
                Text(Tr($"最爱流派：{data.TopGenre}", $"Top genre: {data.TopGenre}"), 80, 1740, 32, accent, bold);
            Text(Tr("由 Old Player 本地数据生成", "Generated locally by Old Player"), 80, 1815, 24, dim, face);
        }

        var bmp = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    public static void SavePng(BitmapSource bitmap, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bitmap));
        var tmp = path + ".tmp";
        using (var fs = File.Create(tmp)) enc.Save(fs);
        File.Move(tmp, path, true);
    }
}
