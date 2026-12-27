using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using OldPlayer.App.Services;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Controls;

/// <summary>What a column of the song list shows and how it is sorted.</summary>
/// <param name="Share">Its part of the width that the fixed columns leave; 0 for a fixed one.</param>
public sealed record ColumnKind(string Id, string Heading, double Width, double Share = 0, string Path = "", bool Dim = true, SongSort Sort = SongSort.Default, string Pattern = "");

public static class SongColumns
{
    public static IReadOnlyList<ColumnKind> Usual { get; } =
    [
        new("no", "#", 36, Path: "TrackNo", Pattern: "%tracknumber%"),
        new("title", Tr("标题", "Title"), 220, 0.42, "DisplayTitle", false, SongSort.Title),
        new("length", Tr("时长", "Length"), 52, Path: "DurationText", Pattern: "%length_seconds%"),
        new("artist", Tr("艺术家", "Artist"), 140, 0.27, "DisplayArtist", false, SongSort.Artist),
        new("album", Tr("专辑", "Album"), 160, 0.31, "DisplayAlbum", false, Pattern: "%album%"),
        new("year", Tr("年份", "Year"), 46, Path: "Year", Sort: SongSort.Year),
        new("rating", Tr("星级", "Rating"), 78, Pattern: "%rating%"),
        new("codec", Tr("格式", "Format"), 54, Path: "Codec", Pattern: "%codec%"),
        new("plays", Tr("次数", "Plays"), 44, Path: "PlayCount", Sort: SongSort.Plays),
    ];

    private static readonly HashSet<string> Covered = ["title", "artist", "album", "date", "tracknumber", "length", "length_seconds", "codec", "rating", "play_count", "filesize"];
    /// <summary>Every other fact about a song, as plain text.</summary>
    public static IReadOnlyList<ColumnKind> More { get; } =
        [.. TitleFields.Known.Where(f => !Covered.Contains(f.Name)).Select(f => new ColumnKind(f.Name, Tr(f.Zh, f.En), 96, Pattern: $"%{f.Name}%"))];

    public static ColumnKind? KindOf(SongColumn c) => c.Pattern.Length > 0 ? new ColumnKind(c.Id, c.Title, 120, Pattern: c.Pattern)
        : Usual.Concat(More).FirstOrDefault(k => k.Id == c.Id);

    /// <summary>The listener's columns, or the usual ones.</summary>
    public static List<SongColumn> Chosen(Settings settings) =>
        settings.SongColumns.Where(c => KindOf(c) != null).ToList() is { Count: > 0 } own ? own : [.. Usual.Select(k => new SongColumn(k.Id))];

    public static GridViewColumn Make(ColumnKind kind, double width, FrameworkElement styles) => new()
    {
        Header = kind.Heading, Width = width > 0 ? width : kind.Width, CellTemplate = Cell(kind, styles),
    };

    private static DataTemplate Cell(ColumnKind kind, FrameworkElement styles)
    {
        FrameworkElementFactory cell;
        if (kind.Id == "rating")
        {
            cell = new FrameworkElementFactory(typeof(StarRating));
            cell.SetBinding(StarRating.TrackProperty, new Binding());
            cell.SetBinding(StarRating.RatingProperty, new Binding("Rating"));
        }
        else
        {
            cell = new FrameworkElementFactory(typeof(TextBlock));
            cell.SetValue(FrameworkElement.StyleProperty, styles.FindResource(kind.Dim ? "DimCell" : "Cell"));
            cell.SetBinding(TextBlock.TextProperty, kind.Path.Length == 0 ? new Binding { Converter = new Formatted(kind.Pattern) }
                : new Binding(kind.Path) { StringFormat = kind.Id is "no" or "year" or "plays" ? "{0:#}" : null });
        }
        return new DataTemplate { VisualTree = cell };
    }

    /// <summary>The box that ticks a row along with its selection.</summary>
    public static GridViewColumn CheckColumn()
    {
        var box = new FrameworkElementFactory(typeof(CheckBox));
        box.SetResourceReference(Control.TemplateProperty, "TickBox");
        box.SetValue(UIElement.FocusableProperty, false);
        box.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        box.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
            new Binding("IsSelected") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListViewItem), 1), Mode = BindingMode.TwoWay });
        return new GridViewColumn { Header = "✓", Width = 30, CellTemplate = new DataTemplate { VisualTree = box } };
    }

    private sealed class Formatted : IValueConverter
    {
        private readonly TitleFormat? _format;
        public Formatted(string pattern)
        {
            try { _format = TitleFormat.Parse(pattern); }
            catch (FormatException) { } // stored by a later version
        }
        public object Convert(object? value, Type type, object? parameter, CultureInfo culture) => value is Track t && _format != null ? _format.Find(t) ?? "" : "";
        public object ConvertBack(object value, Type type, object? parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}

public sealed class FolderLabel : System.Windows.Data.IValueConverter
{
    public object Convert(object? value, Type type, object? parameter, System.Globalization.CultureInfo culture) =>
        value is OldPlayer.Core.Library.FolderNode node && App.Model is { } model ? model.FolderLabel(node) : "";
    public object ConvertBack(object? value, Type type, object? parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
}
