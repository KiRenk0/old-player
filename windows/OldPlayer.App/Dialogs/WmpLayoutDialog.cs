using System.Windows;
using System.Windows.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core;

namespace OldPlayer.App.Dialogs;

/// <summary>Edits WMP-family skin panels: show/hide, dock position, order, or reset to the untouched classic default.</summary>
public sealed class WmpLayoutDialog : DialogWindow
{
    private readonly MainViewModel _model;
    private readonly StackPanel _rows = new() { Margin = new Thickness(0, 8, 0, 8) };

    public WmpLayoutDialog(MainViewModel model)
    {
        _model = model;
        Title = Tr("编辑 WMP 布局", "Edit WMP layout");
        Width = 540;
        Height = 340;
        ResizeMode = ResizeMode.NoResize;

        var root = new DockPanel { Margin = new Thickness(18) };
        var head = new TextBlock { Text = Tr("WMP 面板布局", "WMP panel layout"), FontSize = 15, Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        var hint = new TextBlock
        {
            Text = Tr("调整侧栏、队列和仪表栏的显示与停靠位置。默认布局与原版完全一致。", "Show, hide, reorder or dock panels. The default matches the classic layout exactly."),
            TextWrapping = TextWrapping.Wrap, FontSize = 11.5,
            Foreground = TryFindResource("Pane.Dim") as System.Windows.Media.Brush,
            Margin = new Thickness(0, 0, 0, 8),
        };
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(hint);

        var foot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var reset = new Button { Content = Tr("恢复默认", "Reset default"), Style = TryFindResource("GlossButton") as Style, Margin = new Thickness(0, 0, 8, 0) };
        reset.Click += (_, _) => { _model.UpdateWmpLayout(WmpLayout.Default); Rebuild(); };
        var done = new Button { Content = Tr("完成", "Done"), Style = TryFindResource("GlossButton") as Style, IsDefault = true };
        done.Click += (_, _) => Close();
        foot.Children.Add(reset);
        foot.Children.Add(done);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);

        root.Children.Add(new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        Rebuild();
    }

    private void Rebuild()
    {
        _rows.Children.Clear();
        var layout = _model.WmpLayout;
        for (var i = 0; i < layout.Panels.Count; i++)
        {
            var p = layout.Panels[i];
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var cb = new CheckBox
            {
                Content = PanelName(p.Id),
                IsChecked = p.Visible,
                IsEnabled = p.Id != WmpPanelId.Main,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var id = p.Id;
            cb.Checked += (_, _) => _model.UpdateWmpLayout(_model.WmpLayout.Toggle(id, true));
            cb.Unchecked += (_, _) => _model.UpdateWmpLayout(_model.WmpLayout.Toggle(id, false));
            row.Children.Add(cb);

            if (p.Id != WmpPanelId.Main)
            {
                var dock = new ComboBox { Width = 88, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                var choices = p.Id == WmpPanelId.Meters
                    ? new[] { ("bottom", Tr("底部", "Bottom")), ("top", Tr("顶部", "Top")) }
                    : new[] { ("left", Tr("左侧", "Left")), ("right", Tr("右侧", "Right")) };
                foreach (var (k, label) in choices) dock.Items.Add(new ComboBoxItem { Tag = k, Content = label });
                dock.SelectedIndex = Math.Max(0, Array.FindIndex(choices, x => x.Item1 == p.Dock));
                dock.SelectionChanged += (_, _) =>
                {
                    if (dock.SelectedItem is ComboBoxItem ci && ci.Tag is string d)
                        _model.UpdateWmpLayout(_model.WmpLayout.SetDock(id, d));
                };
                Grid.SetColumn(dock, 1);
                row.Children.Add(dock);
            }

            var up = new Button { Content = "↑", Width = 32, MinWidth = 32, Padding = new Thickness(0, 2, 0, 2), Margin = new Thickness(2, 0, 2, 0), IsEnabled = i > 0, Style = TryFindResource("GlossButton") as Style };
            up.Click += (_, _) => { _model.UpdateWmpLayout(_model.WmpLayout.Move(id, -1)); Rebuild(); };
            Grid.SetColumn(up, 2);
            row.Children.Add(up);

            var down = new Button { Content = "↓", Width = 32, MinWidth = 32, Padding = new Thickness(0, 2, 0, 2), Margin = new Thickness(2, 0, 0, 0), IsEnabled = i < layout.Panels.Count - 1, Style = TryFindResource("GlossButton") as Style };
            down.Click += (_, _) => { _model.UpdateWmpLayout(_model.WmpLayout.Move(id, 1)); Rebuild(); };
            Grid.SetColumn(down, 3);
            row.Children.Add(down);

            _rows.Children.Add(row);
        }
    }

    private static string PanelName(string id) => id switch
    {
        WmpPanelId.Nav => Tr("导航栏 / 侧栏（WMP 9）", "Navigation rail (WMP 9)"),
        WmpPanelId.Main => Tr("主内容区（不可隐藏）", "Main area (always visible)"),
        WmpPanelId.Queue => Tr("播放队列侧栏", "Now Playing queue"),
        WmpPanelId.Meters => Tr("音频仪表栏", "Audio meters bar"),
        _ => id,
    };
}
