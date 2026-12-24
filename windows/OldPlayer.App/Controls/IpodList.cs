using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace OldPlayer.App.Controls;

public sealed record IpodEntry(string Text, Action Go, bool Leads = false, Track? Cover = null, Func<string>? Value = null);

/// <summary>Rows of text with a glossy blue bar, drawn directly so thousands of songs cost nothing.</summary>
public sealed class IpodList : FrameworkElement
{
    private const double RowHeight = 21.6;
    private static readonly Typeface Face = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Brush Bar = new LinearGradientBrush([new(Color.FromRgb(0x74, 0xBE, 0xF6), 0), new(Color.FromRgb(0x2F, 0x86, 0xE0), 0.5), new(Color.FromRgb(0x1C, 0x6C, 0xCC), 0.51), new(Color.FromRgb(0x2E, 0x88, 0xE4), 1)], 90);
    private static readonly Geometry Arrow = Geometry.Parse("M0,0 L1.8,0 L6,4.5 L1.8,9 L0,9 L4,4.5 Z");
    private int _top;

    public IReadOnlyList<IpodEntry> Entries { get; private set; } = [];
    public int Index { get; private set; }
    private int Rows => Math.Max(1, (int)(ActualHeight / RowHeight));

    public IpodList() => ClipToBounds = true;

    public void Show(IReadOnlyList<IpodEntry> entries, int index)
    {
        Entries = entries;
        _top = 0;
        MoveTo(index);
    }

    public void MoveTo(int index)
    {
        Index = Math.Clamp(index, 0, Math.Max(0, Entries.Count - 1));
        Follow();
        InvalidateVisual();
    }

    private void Follow()
    {
        if (Index < _top) _top = Index;
        else if (Index >= _top + Rows) _top = Index - Rows + 1;
        _top = Math.Clamp(_top, 0, Math.Max(0, Entries.Count - Rows));
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info) { base.OnRenderSizeChanged(info); Follow(); InvalidateVisual(); }

    public int RowAt(double y) => Math.Min(Entries.Count - 1, _top + (int)(y / RowHeight));

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
        var scrolls = Entries.Count > Rows;
        var right = ActualWidth - (scrolls ? 9 : 0);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (var i = _top; i < Math.Min(Entries.Count, _top + Rows); i++)
        {
            var y = (i - _top) * RowHeight;
            var e = Entries[i];
            var on = i == Index;
            if (on) dc.DrawRectangle(Bar, null, new Rect(0, y, right, RowHeight));
            var ink = on ? Brushes.White : Brushes.Black;
            FormattedText Text(string s, double width) => new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, 13, ink, dpi)
            {
                MaxTextWidth = Math.Max(10, width), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
            };
            var end = right - 8;
            if (e.Value?.Invoke() is { Length: > 0 } value)
            {
                var v = Text(value, 120);
                end -= v.WidthIncludingTrailingWhitespace;
                dc.DrawText(v, new Point(end, y + (RowHeight - v.Height) / 2));
                end -= 6;
            }
            else if (e.Leads)
            {
                end -= 7;
                dc.PushTransform(new TranslateTransform(end, y + RowHeight / 2 - 4.5));
                dc.DrawGeometry(on ? Brushes.White : Brushes.Gray, null, Arrow);
                dc.Pop();
                end -= 5;
            }
            var t = Text(e.Text, end - 8);
            dc.DrawText(t, new Point(8, y + (RowHeight - t.Height) / 2));
        }
        if (!scrolls) return;
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xE4, 0xE8, 0xEC)), null, new Rect(right, 0, 9, ActualHeight));
        var length = Math.Max(14, ActualHeight * Rows / Entries.Count);
        var at = (ActualHeight - length) * _top / Math.Max(1, Entries.Count - Rows);
        dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(0x8C, 0xC4, 0xF4), Color.FromRgb(0x2B, 0x7A, 0xD6), 0), null, new Rect(right + 1.5, at + 1, 6, length - 2), 3, 3);
    }
}
