using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Audio;

namespace OldPlayer.App.Dialogs;

/// <summary>Discovers x64 VST3 plugins and adds them safely to the effect chain.</summary>
public sealed class Vst3Dialog : DialogWindow
{
    private readonly MainViewModel _model;
    private readonly ListBox _folderList = new();
    private readonly ListBox _pluginList = new();
    private readonly TextBlock _status = new();
    private List<Vst3PluginInfo> _plugins = [];

    public Vst3Dialog(MainViewModel model)
    {
        _model = model;
        Title = Tr("VST3 插件管理", "VST3 Plugins");
        Width = 660;
        Height = 500;
        MinWidth = 540;
        MinHeight = 400;

        var root = new DockPanel { Margin = new Thickness(16) };
        var hint = new TextBlock
        {
            Text = Tr("仅加载 64 位 (x64) VST3 模块；插件缺失、架构不符或初始化失败时会自动安全直通，不会中断播放。",
                "Only 64-bit (x64) VST3 modules are loaded. Missing, incompatible, or failing plugins safely bypass to pass-through without interrupting playback."),
            TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 10),
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(hint);

        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        var scanBtn = MakeBtn(Tr("重新扫描", "Rescan"), (_, _) => Rescan());
        var addChainBtn = MakeBtn(Tr("添加到音效链", "Add to chain"), OnAddToChain);
        scanBtn.Margin = new Thickness(0, 0, 8, 0);
        btns.Children.Add(scanBtn);
        btns.Children.Add(addChainBtn);
        DockPanel.SetDock(btns, Dock.Right);
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.TextWrapping = TextWrapping.Wrap;
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
        bottom.Children.Add(btns);
        bottom.Children.Add(_status);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        var split = new Grid();
        split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(130) });
        split.RowDefinitions.Add(new RowDefinition());

        var folderDock = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var fHead = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var fBtns = new StackPanel { Orientation = Orientation.Horizontal };
        var addFolder = MakeBtn(Tr("添加目录…", "Add folder…"), OnAddFolder);
        addFolder.Margin = new Thickness(0, 0, 6, 0);
        fBtns.Children.Add(addFolder);
        fBtns.Children.Add(MakeBtn(Tr("移除", "Remove"), OnRemoveFolder));
        DockPanel.SetDock(fBtns, Dock.Right);
        fHead.Children.Add(fBtns);
        fHead.Children.Add(new TextBlock { Text = Tr("搜索目录（含系统默认 VST3 目录）", "Search folders (plus default VST3 paths)"), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold });
        DockPanel.SetDock(fHead, Dock.Top);
        folderDock.Children.Add(fHead);
        _folderList.SetResourceReference(StyleProperty, "PlainList");
        _folderList.SetResourceReference(ListBox.ItemContainerStyleProperty, "GlassRow");
        folderDock.Children.Add(_folderList);
        split.Children.Add(folderDock);

        var pluginDock = new DockPanel();
        var pHead = new TextBlock { Text = Tr("已发现插件", "Discovered plugins"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(pHead, Dock.Top);
        pluginDock.Children.Add(pHead);
        _pluginList.SetResourceReference(StyleProperty, "PlainList");
        _pluginList.SetResourceReference(ListBox.ItemContainerStyleProperty, "GlassRow");
        _pluginList.MouseDoubleClick += (_, _) => OnAddToChain(null, new RoutedEventArgs());
        pluginDock.Children.Add(_pluginList);
        Grid.SetRow(pluginDock, 1);
        split.Children.Add(pluginDock);

        root.Children.Add(split);
        Content = root;

        RefreshFolders();
        Rescan();
    }

    private Button MakeBtn(string text, RoutedEventHandler click)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 4, 12, 4) };
        b.SetResourceReference(StyleProperty, "GlossButton");
        b.Click += click;
        return b;
    }

    private void RefreshFolders()
    {
        var all = Vst3Scanner.DefaultFolders().Concat(_model.Settings.Vst3Folders).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _folderList.ItemsSource = all;
    }

    private void Rescan()
    {
        var all = Vst3Scanner.DefaultFolders().Concat(_model.Settings.Vst3Folders).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _plugins = Vst3Scanner.Scan(all);
        _pluginList.ItemsSource = _plugins.Select(p =>
        {
            var arch = p.IsX64 ? "x64" : "x86";
            var vendor = string.IsNullOrEmpty(p.Vendor) ? "" : $" · {p.Vendor}";
            return $"[{arch}] {p.Name}{vendor} — {Path.GetFileName(p.Path)}";
        }).ToList();
        _status.Text = _plugins.Count == 0
            ? Tr("未发现 VST3 插件，可添加自定义目录后重新扫描。", "No VST3 plugins found. Add a custom folder and rescan.")
            : Tr($"发现 {_plugins.Count} 个 VST3 插件。", $"Found {_plugins.Count} VST3 plugin(s).");
    }

    private void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = Tr("选择 VST3 插件目录", "Choose a VST3 plugin folder") };
        if (dlg.ShowDialog(this) != true) return;
        if (!_model.Settings.Vst3Folders.Contains(dlg.FolderName, StringComparer.OrdinalIgnoreCase))
        {
            _model.Settings.Vst3Folders.Add(dlg.FolderName);
            _model.Settings.Save();
        }
        RefreshFolders();
        Rescan();
    }

    private void OnRemoveFolder(object sender, RoutedEventArgs e)
    {
        if (_folderList.SelectedItem is not string folder) return;
        if (_model.Settings.Vst3Folders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase)) > 0)
        {
            _model.Settings.Save();
            RefreshFolders();
            Rescan();
        }
        else
        {
            _status.Text = Tr("系统默认 VST3 目录不可移除。", "Default system VST3 paths cannot be removed.");
        }
    }

    private void OnAddToChain(object? sender, RoutedEventArgs e)
    {
        var idx = _pluginList.SelectedIndex;
        if (idx < 0 || idx >= _plugins.Count) return;
        var p = _plugins[idx];
        var chain = _model.Effects.ToList();
        if (chain.Count >= EffectBook.Most)
        {
            _status.Text = Tr("音效链已达上限。", "Effect chain is full.");
            return;
        }
        chain.Add(new EffectSpec(EffectKind.Vst3, true, null, p.Path));
        _model.SetEffects(chain);
        _model.Settings.Save();
        _status.Text = Tr($"已添加到音效链：{p.Name}", $"Added to chain: {p.Name}");
    }
}
