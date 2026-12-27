using System.Windows;
using OldPlayer.Core.Sources;

namespace OldPlayer.App.Dialogs;

public partial class SettingsDialog
{
    private void LoadConnect()
    {
        if (LbEnabledCheck is null) return;
        LbEnabledCheck.IsChecked = Settings.ListenBrainzEnabled;
        LbUserBox.Text = Settings.ListenBrainzUser;
        LbTokenBox.Clear();
        DiscordCheck.IsChecked = Settings.DiscordPresenceEnabled;
        UpnpRendererCheck.IsChecked = Settings.UpnpRendererEnabled;
        UpdateConnectStatus();
    }

    private void UpdateConnectStatus()
    {
        var hasTok = Settings.ListenBrainzProtectedToken.Length > 0;
        LbStatusText.Text = Tr(
            $"Token：{(hasTok ? "已加密保存" : "未设置")} · 待补发：{_model.ListenBrainzPendingCount} 条",
            $"Token: {(hasTok ? "saved (encrypted)" : "not set")} · Queued: {_model.ListenBrainzPendingCount}");
    }

    private void OnSaveListenBrainz(object sender, RoutedEventArgs e)
    {
        _model.SaveListenBrainz(LbEnabledCheck.IsChecked == true, LbUserBox.Text, LbTokenBox.Password);
        LbTokenBox.Clear();
        UpdateConnectStatus();
        LbStatusText.Text += Tr(" · 已保存", " · Saved");
    }

    private async void OnFlushListenBrainz(object sender, RoutedEventArgs e)
    {
        var (submitted, remaining) = await _model.FlushListenBrainzAsync();
        LbStatusText.Text = Tr($"已补发 {submitted} 条，待发 {remaining} 条。", $"Submitted {submitted}, {remaining} pending.");
    }

    private void OnClearListenBrainz(object sender, RoutedEventArgs e)
    {
        _model.ClearListenBrainz();
        LoadConnect();
    }

    private void OnConnectToggle(object sender, RoutedEventArgs e)
    {
        if (_loading || DiscordCheck is null || UpnpRendererCheck is null) return;
        _model.SetDiscordPresence(DiscordCheck.IsChecked == true);
        _model.SetUpnpRenderer(UpnpRendererCheck.IsChecked == true);
    }

    private void OnOpenRadioDialog(object sender, RoutedEventArgs e) => new RadioPodcastDialog(_model) { Owner = this }.ShowDialog();
    private void OnOpenUpnpDialog(object sender, RoutedEventArgs e) => new UpnpBrowseDialog(_model) { Owner = this }.ShowDialog();
    private void OnOpenLanDialog(object sender, RoutedEventArgs e) => new LanRemoteDialog(_model) { Owner = this }.ShowDialog();
}
