using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OldPlayer.Core.Library;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.App.Services;

public enum CardStyle { Cover, Dark, Light }

/// <summary>Some lines of a song with its cover, as a picture 1080 points wide and as high as the words need.</summary>
public static class LyricCardRenderer
{
    private const double Width = 1080, Side = 84, CoverSize = 168;

    public static BitmapSource Render(Track track, ImageSource? cover, ImageSource? backdrop, IReadOnlyList<LyricLine> lines, CardStyle style, LyricLook look)
    {
        var ink = style == CardStyle.Light ? Color.FromRgb(0x1C, 0x1F, 0x26) : Colors.White;
        var font = new FontFamily((look.Font.Length > 0 ? look.Font + ", " : "") + "Segoe UI, Microsoft YaHei UI");
        FormattedText Text(string s, double size, FontWeight weight, double alpha, int most = 0)
        {
            var t = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(font, FontStyles.Normal, weight, FontStretches.Normal), size, new SolidColorBrush(ink) { Opacity = alpha }, 1)
            { MaxTextWidth = Width - 2 * Side, LineHeight = size * 1.32, TextAlignment = look.Centered ? TextAlignment.Center : TextAlignment.Left };
            if (most > 0) (t.MaxLineCount, t.Trimming) = (most, TextTrimming.CharacterEllipsis);
            return t;
        }

        var parts = new List<(FormattedText Text, double Gap)>();
        var size = lines.Count > 8 ? 46 : lines.Sum(l => l.Text.Length) > 160 ? 50 : 58;
        foreach (var l in lines)
        {
            parts.Add((Text(l.Text, size, FontWeights.Bold, 1), parts.Count == 0 ? 0 : size * 0.55));
            if (look.Roman && (l.Reading?.Text ?? l.Roman) is { Length: > 0 } roman) parts.Add((Text(roman, size * 0.52, FontWeights.SemiBold, 0.7), size * 0.08));
            if (look.Translation && l.Translation is { Length: > 0 } translation) parts.Add((Text(translation, size * 0.6, FontWeights.SemiBold, 0.72), size * 0.12));
        }
        var words = parts.Sum(p => p.Text.Height + p.Gap);
        var top = Side + CoverSize + 72;
        var height = Math.Ceiling(Math.Max(Width, top + words + 72 + 40 + Side));

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var all = new Rect(0, 0, Width, height);
            var plain = style == CardStyle.Light ? new LinearGradientBrush(Color.FromRgb(0xFB, 0xFC, 0xFD), Color.FromRgb(0xE4, 0xE8, 0xEE), 90) : new LinearGradientBrush(Color.FromRgb(0x23, 0x27, 0x33), Color.FromRgb(0x0D, 0x0F, 0x15), 90);
            dc.DrawRectangle(plain, null, all);
            if (style == CardStyle.Cover && backdrop != null)
            {
                dc.DrawRectangle(new ImageBrush(backdrop) { Stretch = Stretch.UniformToFill }, null, all);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x78, 0, 0, 0)), null, all); // light covers too must leave white letters readable
            }
            var place = new Rect(Side, Side, CoverSize, CoverSize);
            var round = new RectangleGeometry(place, 14, 14);
            if (cover != null) { dc.PushClip(round); dc.DrawRectangle(new ImageBrush(cover) { Stretch = Stretch.UniformToFill }, null, place); dc.Pop(); }
            else dc.DrawGeometry(new SolidColorBrush(ink) { Opacity = 0.12 }, null, round);
            FormattedText Beside(string s, double em, FontWeight weight, double alpha) { var t = Text(s, em, weight, alpha, 1); (t.MaxTextWidth, t.TextAlignment) = (Width - 2 * Side - CoverSize - 36, TextAlignment.Left); return t; }
            FormattedText title = Beside(track.DisplayTitle, 42, FontWeights.Bold, 1), artist = Beside(track.DisplayArtist, 32, FontWeights.SemiBold, 0.75);
            var y = Side + (CoverSize - title.Height - artist.Height) / 2;
            dc.DrawText(title, new Point(Side + CoverSize + 36, y));
            dc.DrawText(artist, new Point(Side + CoverSize + 36, y + title.Height));
            // The words stand in the middle of what is left when the picture is higher than they need.
            y = top + Math.Max(0, (height - Side - 112 - top - words) / 2);
            foreach (var (text, gap) in parts)
            {
                y += gap;
                dc.DrawText(text, new Point(Side, y));
                y += text.Height;
            }
            dc.DrawText(Text("Old Player", 26, FontWeights.SemiBold, 0.5), new Point(Side, height - Side - 34));
        }
        var bitmap = new RenderTargetBitmap((int)Width, (int)height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
