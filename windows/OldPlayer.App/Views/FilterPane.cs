using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Views;

/// <summary>Columns of genres, artists, albums and so on, each narrowing the next and the song list below.</summary>
public sealed class FilterPane : Grid
{
    private readonly List<(FacetColumn Column, ListBox List)> _lists = [];
    private MainViewModel? _model;
    private bool _showing;

    public FilterPane()
    {
        Height = 170;
        Loaded += (_, _) =>
        {
            if (_model != null || DataContext is not MainViewModel model) return;
            _model = model;
            model.FiltersChanged += Show;
            Show();
        };
        Unloaded += (_, _) => { if (_model != null) _model.FiltersChanged -= Show; _model = null; };
    }

    private void Show()
    {
        if (_model is not { ShowsFilters: true } model) return;
        if (!_lists.Select(l => l.Column).SequenceEqual(model.Filters)) Build(model);
        _showing = true;
        foreach (var (column, list) in _lists)
        {
            // An unchanged list keeps its place.
            if (list.ItemsSource is not IReadOnlyList<FacetValue> old || !old.SequenceEqual(column.Values)) list.ItemsSource = column.Values;
            var wanted = column.Values.Where(v => v.Key is null ? column.Chosen.Count == 0 : column.Chosen.Contains(v.Key)).ToList();
            if (list.SelectedItems.Cast<FacetValue>().ToHashSet().SetEquals(wanted)) continue;
            list.SelectedItems.Clear();
            foreach (var v in wanted) list.SelectedItems.Add(v);
        }
        _showing = false;
    }

    private void Build(MainViewModel model)
    {
        Children.Clear();
        ColumnDefinitions.Clear();
        _lists.Clear();
        foreach (var column in model.Filters)
        {
            ColumnDefinitions.Add(new ColumnDefinition());
            var heading = new Button { Content = LibraryViews.NameOf(column.Facet) + " ▾", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 4, 0, 4) };
            heading.SetResourceReference(StyleProperty, "LinkButton");
            heading.Click += (_, _) => { var menu = Menu(model, column); menu.PlacementTarget = heading; menu.IsOpen = true; };
            var list = new ListBox { SelectionMode = SelectionMode.Extended, ItemTemplate = Row() };
            AutomationProperties.SetName(list, LibraryViews.NameOf(column.Facet));
            list.SetResourceReference(StyleProperty, "PlainList");
            list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "GlassRow");
            list.SelectionChanged += (_, _) => Chosen(column, list);
            var dock = new DockPanel { Children = { heading, list } };
            DockPanel.SetDock(heading, Dock.Top);
            var frame = new Border { Child = dock, BorderThickness = new Thickness(0, 0, 1, 1) };
            frame.SetResourceReference(Border.BorderBrushProperty, "Pane.Line");
            SetColumn(frame, ColumnDefinitions.Count - 1);
            Children.Add(frame);
            _lists.Add((column, list));
        }
    }

    private static DataTemplate Row()
    {
        var dock = new FrameworkElementFactory(typeof(DockPanel));
        var count = new FrameworkElementFactory(typeof(TextBlock));
        count.SetValue(DockPanel.DockProperty, Dock.Right);
        count.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(FacetValue.Count)));
        count.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(FacetValue.Title)));
        name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        name.SetValue(MarginProperty, new Thickness(2, 0, 8, 0));
        dock.AppendChild(count);
        dock.AppendChild(name);
        return new DataTemplate { VisualTree = dock };
    }

    private void Chosen(FacetColumn column, ListBox list)
    {
        if (_showing || _model is null) return;
        var chosen = list.SelectedItems.Cast<FacetValue>().ToList();
        // "All" gives way as soon as something else is added to it.
        var all = chosen.Count == 0 || chosen.Any(v => v.Key is null) && column.Chosen.Count > 0;
        _model.ChooseFilter(column, all ? [] : chosen.Where(v => v.Key != null).Select(v => v.Key!));
    }

    private static ContextMenu Menu(MainViewModel model, FacetColumn column)
    {
        var menu = new ContextMenu();
        var facets = model.Filters.Select(f => f.Facet).ToList();
        var at = facets.IndexOf(column.Facet);
        MenuItem Item(string text, Action act, bool on = false)
        {
            var item = new MenuItem { Header = text, IsChecked = on };
            item.Click += (_, _) => act();
            return item;
        }
        foreach (var f in Enum.GetValues<Facet>().Where(f => f == column.Facet || !facets.Contains(f)))
            menu.Items.Add(Item(LibraryViews.NameOf(f), () => { facets[at] = f; model.SetFilterFacets(facets); }, f == column.Facet));
        menu.Items.Add(new Separator());
        if (facets.Count < 4) menu.Items.Add(Item(Tr("增加一栏", "Add a column"), () => { facets.Insert(at + 1, Enum.GetValues<Facet>().First(f => !facets.Contains(f))); model.SetFilterFacets(facets); }));
        if (facets.Count > 1) menu.Items.Add(Item(Tr("去掉这一栏", "Remove this column"), () => { facets.RemoveAt(at); model.SetFilterFacets(facets); }));
        return menu;
    }
}
