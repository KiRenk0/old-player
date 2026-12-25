using System.IO;
using System.Windows;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Plugins;

namespace OldPlayer.App.Dialogs;

public partial class PluginCatalogDialog
{
    private sealed record Row(string Label, PluginCatalogEntry Entry, CatalogStatus Status);

    private readonly MainViewModel _model;
    public string? DownloadedZipPath { get; private set; }

    public PluginCatalogDialog(MainViewModel model)
    {
        _model = model;
        InitializeComponent();
        Loaded += (_, _) => _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        RefreshBtn.IsEnabled = false;
        StatusText.Text = Tr("正在获取插件列表…", "Fetching plugin catalog…");
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var entries = await PluginCatalog.FetchAsync(cts.Token);
            var rows = entries.Select(e =>
            {
                var st = PluginCatalog.StatusOf(e, _model.Plugins.All);
                var badge = st switch
                {
                    CatalogStatus.Installed => Tr("已安装", "Installed"),
                    CatalogStatus.UpdateAvailable => Tr("可更新", "Update"),
                    _ => Tr("未安装", "Available"),
                };
                return new Row($"{e.DisplayName} {e.Version} [{badge}] — {e.DisplayAbout}", e, st);
            }).ToList();
            CatalogList.ItemsSource = rows;
            StatusText.Text = Tr($"共 {rows.Count} 个插件", $"{rows.Count} plugin(s) listed");
        }
        catch (Exception e)
        {
            StatusText.Text = Tr($"获取失败：{e.Message}", $"Fetch failed: {e.Message}");
        }
        finally { RefreshBtn.IsEnabled = true; }
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => _ = LoadAsync();

    private void OnSelected(object sender, System.Windows.Controls.SelectionChangedEventArgs e) =>
        InstallBtn.IsEnabled = CatalogList.SelectedItem is Row;

    private async void OnInstall(object sender, RoutedEventArgs e)
    {
        if (CatalogList.SelectedItem is not Row row) return;
        InstallBtn.IsEnabled = false;
        StatusText.Text = Tr($"正在下载 {row.Entry.DisplayName}…", $"Downloading {row.Entry.DisplayName}…");
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            DownloadedZipPath = await PluginCatalog.DownloadZipAsync(row.Entry.DownloadUrl, cts.Token);
            DialogResult = true;
        }
        catch (Exception x)
        {
            StatusText.Text = Tr($"下载失败：{x.Message}", $"Download failed: {x.Message}");
            InstallBtn.IsEnabled = true;
        }
    }
}
