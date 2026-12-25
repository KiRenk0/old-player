using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OldPlayer.App.Services;
using OldPlayer.Core.Plugins;

namespace OldPlayer.App.Dialogs;

/// <summary>The page about plugins.</summary>
public partial class SettingsDialog
{
    private const string Guide = $"https://github.com/{Updates.Repository}/blob/main/docs/plugins.md";
    private Plugin? Chosen => (PluginList.SelectedItem as Choice)?.Value as Plugin;

    private void OnPluginsChanged() => Dispatcher.BeginInvoke(() => { ShowPlugins(); ShowEqPresets(); });

    private void ShowPlugins(string? pick = null)
    {
        pick ??= Chosen?.Manifest.Id;
        var all = _model.Plugins.All.Select(p => new Choice($"{p.Manifest.Name} {p.Manifest.Version}" + (!p.Enabled ? Tr("（已关闭）", " (off)") : p.Trouble.Length > 0 ? Tr("（出错）", " (failed)") : ""), p)).ToList();
        PluginList.ItemsSource = all;
        PluginList.SelectedItem = all.FirstOrDefault(c => ((Plugin)c.Value!).Manifest.Id == pick) ?? all.FirstOrDefault();
        if (PluginList.SelectedItem != null) PluginList.ScrollIntoView(PluginList.SelectedItem);
        if (all.Count == 0) ShowPlugin();
    }

    private void OnPluginPicked(object sender, SelectionChangedEventArgs e) => ShowPlugin();

    private static string HostsText(PluginManifest m) => (m.Hosts.Count == 0 ? Tr("不访问网络", "Does not use the network")
        : m.Hosts.Contains(PluginManifest.Anywhere) ? Tr("可以访问任何网络地址，包括局域网", "May reach any network address, your local network included")
        : Tr("可以访问：", "May reach: ") + string.Join(Tr("、", ", "), m.Hosts))
        + (m.Permissions.Contains("library") ? Tr("\n权限：可以读取曲库信息并创建播放列表", "\nPermission: may read your library metadata and create playlists") : "");

    /// <summary>Text typed into the fields of a plugin and not kept yet.</summary>
    private readonly Dictionary<Control, Action> _typed = [];

    private void KeepFields()
    {
        var acts = _typed.Values.ToList();
        _typed.Clear();
        foreach (var act in acts) act();
    }

    private void ShowPlugin()
    {
        KeepFields();
        PluginAbout.Children.Clear();
        RemovePlugin.IsEnabled = Chosen != null;
        PluginLog.IsEnabled = Chosen is { HasScript: true };
        TextBlock Hint(string text) => new() { Text = text, Style = (Style)FindResource("Hint") };
        if (_model.Plugins.Troubles.Count > 0) PluginAbout.Children.Add(Hint(Tr("没有载入：", "Not loaded: ") + string.Join('\n', _model.Plugins.Troubles)));
        if (Chosen is not { } plugin)
        {
            PluginAbout.Children.Add(Hint(Tr("还没有插件。插件可以增加可视化效果、均衡器预设、歌词来源和歌曲菜单里的命令。", "No plugins yet. They can add visualisations, equaliser presets, sources of lyrics and commands in the song menu.")));
            return;
        }
        var m = plugin.Manifest;
        var on = new CheckBox { Content = Tr("启用", "On"), IsChecked = plugin.Enabled, Margin = new Thickness(0, 0, 0, 8) };
        // Not Click: screen readers switch a box without clicking it.
        void Switch(object s, RoutedEventArgs e) => Try(() => _model.Plugins.Enable(plugin, on.IsChecked == true));
        on.Checked += Switch;
        on.Unchecked += Switch;
        PluginAbout.Children.Add(on);
        if (plugin.Trouble.Length > 0) PluginAbout.Children.Add(Hint(Tr("脚本已停止：", "The script has ended: ") + plugin.Trouble.Split('\n')[0]));
        if (m.About.Length > 0) PluginAbout.Children.Add(new TextBlock { Text = m.About, TextWrapping = TextWrapping.Wrap });
        PluginAbout.Children.Add(Hint((m.Author.Length > 0 ? Tr("作者：", "By ") + m.Author + "\n" : "") + HostsText(m)));

        foreach (var s in m.Settings)
        {
            var value = _model.Plugins.Setting(plugin, s);
            void Keep(JsonNode v) => Try(() => _model.Plugins.SetSetting(plugin, s, v));
            if (s.Kind == "switch")
            {
                var box = new CheckBox { Content = s.Name, IsChecked = value.GetValue<bool>(), Margin = new Thickness(0, 0, 0, 10) };
                box.Checked += (_, _) => Keep(true);
                box.Unchecked += (_, _) => Keep(false);
                PluginAbout.Children.Add(box);
                continue;
            }
            PluginAbout.Children.Add(new TextBlock { Text = s.Name, Margin = new Thickness(0, 0, 0, 3) });
            Control field;
            if (s.Kind == "secret")
            {
                var box = new PasswordBox { Password = value.GetValue<string>(), Padding = new Thickness(4, 3, 4, 3) };
                box.PasswordChanged += (_, _) => _typed[box] = () => Keep(box.Password.Trim());
                field = box;
            }
            else
            {
                var box = new TextBox { Text = value.GetValue<string>(), Style = (Style)FindResource("FieldBox") };
                box.TextChanged += (_, _) => _typed[box] = () => Keep(box.Text.Trim());
                field = box;
            }
            field.Margin = new Thickness(0, 0, 0, 10);
            field.LostKeyboardFocus += (_, _) => KeepFields();
            System.Windows.Automation.AutomationProperties.SetName(field, s.Name);
            PluginAbout.Children.Add(field);
        }
    }

    /// <summary>True when it worked; otherwise the user has been told why not.</summary>
    private bool Try(Action act)
    {
        try { act(); return true; }
        catch (Exception e) when (e is PluginException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, e.Message, "Old Player", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private void OnInstallPlugin(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = Tr("选择插件", "Choose a plugin"), Filter = Tr("插件 (*.zip)|*.zip", "Plugins (*.zip)|*.zip") };
        if (dialog.ShowDialog(this) != true) return;
        InstallZipWithConsent(dialog.FileName);
    }

    private void OnBrowsePlugins(object sender, RoutedEventArgs e)
    {
        var dialog = new PluginCatalogDialog(_model) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.DownloadedZipPath is not { } zip) return;
        try { InstallZipWithConsent(zip); }
        finally { try { File.Delete(zip); } catch (IOException) { } }
    }

    private void InstallZipWithConsent(string zipPath) => Try(() =>
    {
        var (m, script) = PluginBook.Inspect(zipPath);
        var before = _model.Plugins.All.FirstOrDefault(p => p.Manifest.Id == m.Id)?.Manifest.Version;
        var question = Tr($"安装“{m.Name}” {m.Version}？", $"Install “{m.Name}” {m.Version}?") + (before is null ? "" : Tr($"\n会替换现有的 {before}，设置保留。", $"\nIt replaces version {before}; its settings stay."))
            + (m.Author.Length > 0 ? Tr($"\n作者：{m.Author}", $"\nBy {m.Author}") : "") + (m.About.Length > 0 ? $"\n\n{m.About}" : "")
            + "\n\n" + (script ? Tr("它含有脚本，能看到你播放的歌曲信息，但读不到你的文件。", "It contains a script, which learns what you play but cannot read your files.") : Tr("它不含脚本。", "It contains no script."))
            + "\n" + HostsText(m);
        var warn = m.Hosts.Contains(PluginManifest.Anywhere) || m.Permissions.Contains("library");
        if (MessageBox.Show(this, question, Tr("安装插件", "Install a plugin"), MessageBoxButton.OKCancel, warn ? MessageBoxImage.Warning : MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _model.Plugins.Install(zipPath);
        ShowPlugins(m.Id);
    });

    private void OnRemovePlugin(object sender, RoutedEventArgs e)
    {
        if (Chosen is not { } plugin || MessageBox.Show(this, Tr($"移除“{plugin.Manifest.Name}”？它的设置和保存的数据也会删除。", $"Remove “{plugin.Manifest.Name}”? Its settings and stored data go too."), "Old Player", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        _typed.Clear();
        if (!Try(() => _model.Plugins.Remove(plugin))) _model.Plugins.Reload();
    }

    private void OnPluginLog(object sender, RoutedEventArgs e)
    {
        if (Chosen is { } plugin) ShowText(Tr("日志：", "Log: ") + plugin.Manifest.Name, plugin.Log is { Length: > 0 } log ? log : Tr("（空）", "(empty)"));
    }

    private void OnReloadPlugins(object sender, RoutedEventArgs e) => Try(_model.Plugins.Reload);
    private void OnPluginFolder(object sender, RoutedEventArgs e) => Launch(Path.Combine(Settings.DataFolder, "plugins"));
    private void OnPluginGuide(object sender, RoutedEventArgs e) => Launch(Guide);
    private static void Launch(string what) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(what) { UseShellExecute = true })?.Dispose();
}
