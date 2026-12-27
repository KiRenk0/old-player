using System.Windows;
using System.Windows.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Dialogs;

public partial class SmartPlaylistDialog
{
    private sealed record Choice(string Label, string Value)
    {
        public override string ToString() => Label;
    }

    private readonly MainViewModel _model;
    private readonly long? _editingId;

    public SmartPlaylistDialog(MainViewModel model, SmartPlaylist? existing = null)
    {
        _model = model;
        _editingId = existing?.Id;
        InitializeComponent();

        SortBox.ItemsSource = new List<Choice>
        {
            new(Tr("默认", "Default"), ""),
            new(Tr("标题", "Title"), "title"),
            new(Tr("艺术家", "Artist"), "artist"),
            new(Tr("年份", "Year"), "year"),
            new(Tr("添加时间", "Date added"), "added"),
            new(Tr("播放次数", "Plays"), "plays"),
            new(Tr("星级", "Rating"), "rating"),
        };

        foreach (var preset in SmartPlaylistPresets.All)
        {
            var btn = new Button { Content = Tr(preset.Zh, preset.En), Margin = new Thickness(0, 0, 6, 4) };
            btn.SetResourceReference(StyleProperty, "GlossButton");
            btn.Click += (_, _) =>
            {
                NameBox.Text = Tr(preset.Zh, preset.En);
                LoadSpec(preset.Spec);
            };
            PresetBar.Children.Add(btn);
        }

        if (existing != null)
        {
            Title = Tr("编辑智能播放列表", "Edit smart playlist");
            NameBox.Text = existing.Name;
            LoadSpec(SmartSpec.Parse(existing.RulesJson));
        }
        else
        {
            LoadSpec(new SmartSpec(true, [new("rating", ">=", "4")]));
        }

        MatchMode.SelectionChanged += (_, _) => UpdatePreview();
        SortBox.SelectionChanged += (_, _) => UpdatePreview();
        SortDescBox.Checked += (_, _) => UpdatePreview();
        SortDescBox.Unchecked += (_, _) => UpdatePreview();
        LimitBox.TextChanged += (_, _) => UpdatePreview();
        QueryBox.TextChanged += (_, _) => UpdatePreview();
    }

    private void LoadSpec(SmartSpec spec)
    {
        MatchMode.SelectedIndex = spec.MatchAll ? 0 : 1;
        SortBox.SelectedItem = SortBox.Items.Cast<Choice>().FirstOrDefault(c => c.Value == spec.SortBy) ?? SortBox.Items[0];
        SortDescBox.IsChecked = spec.SortDesc;
        LimitBox.Text = spec.Limit.ToString();
        QueryBox.Text = spec.Query;
        RuleRows.Children.Clear();
        if (spec.Rules.Count == 0 && spec.Query.Length == 0) AddRuleRow(new("rating", ">=", "4"));
        else foreach (var r in spec.Rules) AddRuleRow(r);
        UpdatePreview();
    }

    private void AddRuleRow(SmartRule rule)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(145) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var fieldBox = new ComboBox { DisplayMemberPath = "Label", Margin = new Thickness(0, 0, 6, 0) };
        fieldBox.ItemsSource = SmartPlaylistEngine.Fields.Select(f => new Choice(Tr(f.Zh, f.En), f.Field)).ToList();
        fieldBox.SelectedItem = fieldBox.Items.Cast<Choice>().FirstOrDefault(c => c.Value == rule.Field) ?? fieldBox.Items[0];

        var opBox = new ComboBox { DisplayMemberPath = "Label", Margin = new Thickness(0, 0, 6, 0) };
        void FillOps(string preferred)
        {
            var field = ((Choice)fieldBox.SelectedItem).Value;
            var ops = SmartPlaylistEngine.IsNumeric(field) ? SmartPlaylistEngine.NumericOps : SmartPlaylistEngine.TextOps;
            opBox.ItemsSource = ops.Select(o => new Choice(Tr(o.Zh, o.En), o.Op)).ToList();
            opBox.SelectedItem = opBox.Items.Cast<Choice>().FirstOrDefault(c => c.Value == preferred) ?? opBox.Items[0];
        }
        FillOps(rule.Op);

        var valueBox = new TextBox { Text = rule.Value, Margin = new Thickness(0, 0, 6, 0) };
        valueBox.SetResourceReference(StyleProperty, "FieldBox");

        var removeBtn = new Button { Content = "✕", Padding = new Thickness(6, 2, 6, 2) };
        removeBtn.SetResourceReference(StyleProperty, "GlossButton");
        removeBtn.Click += (_, _) => { RuleRows.Children.Remove(row); UpdatePreview(); };

        fieldBox.SelectionChanged += (_, _) => { FillOps(""); UpdatePreview(); };
        opBox.SelectionChanged += (_, _) => UpdatePreview();
        valueBox.TextChanged += (_, _) => UpdatePreview();

        Grid.SetColumn(fieldBox, 0);
        Grid.SetColumn(opBox, 1);
        Grid.SetColumn(valueBox, 2);
        Grid.SetColumn(removeBtn, 3);
        row.Children.Add(fieldBox);
        row.Children.Add(opBox);
        row.Children.Add(valueBox);
        row.Children.Add(removeBtn);
        row.Tag = (fieldBox, opBox, valueBox);
        RuleRows.Children.Add(row);
    }

    private SmartSpec BuildSpec()
    {
        var rules = new List<SmartRule>();
        foreach (Grid row in RuleRows.Children)
        {
            var (fieldBox, opBox, valueBox) = ((ComboBox, ComboBox, TextBox))row.Tag;
            var v = valueBox.Text.Trim();
            if (v.Length == 0) continue;
            rules.Add(new SmartRule(((Choice)fieldBox.SelectedItem).Value, ((Choice)opBox.SelectedItem).Value, v));
        }
        _ = int.TryParse(LimitBox.Text.Trim(), out var limit);
        var sortBy = (SortBox.SelectedItem as Choice)?.Value ?? "";
        return new SmartSpec(MatchMode.SelectedIndex == 0, rules, sortBy, SortDescBox.IsChecked == true, Math.Max(0, limit), QueryBox.Text.Trim());
    }

    private void UpdatePreview()
    {
        if (PreviewText is null) return;
        if (TrackQuery.Parse(QueryBox.Text, TrackQuery.NamesIn(_model.AllTracks), out var error) is null && error != null) { PreviewText.Text = error; return; }
        var count = SmartPlaylistEngine.Evaluate(_model.AllTracks, BuildSpec()).Count;
        PreviewText.Text = Tr($"当前匹配 {count} 首", $"{count} matching now");
    }

    private void OnAddRule(object sender, RoutedEventArgs e)
    {
        AddRuleRow(new("genre", "contains", ""));
        UpdatePreview();
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            MessageBox.Show(this, Tr("请输入名称", "Enter a name"), "Old Player", MessageBoxButton.OK);
            return;
        }
        var json = BuildSpec().ToJson();
        if (_editingId is { } id) _model.Library.UpdateSmartPlaylist(id, name, json);
        else _model.Library.CreateSmartPlaylist(name, json);
        _model.Reload();
        DialogResult = true;
    }
}
