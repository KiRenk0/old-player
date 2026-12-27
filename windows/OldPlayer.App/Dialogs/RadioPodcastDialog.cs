using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Sources;

namespace OldPlayer.App.Dialogs;

/// <summary>Radio stations (PLS/M3U/ICY) and RSS/Atom podcast feeds.</summary>
public sealed class RadioPodcastDialog : DialogWindow
{
    private readonly MainViewModel _model;
    private readonly ListBox _stationList = new();
    private readonly TextBox _stationName = new();
    private readonly TextBox _stationUrl = new();
    private readonly ListBox _feedList = new();
    private readonly ListBox _episodeList = new();
    private readonly TextBox _feedUrl = new();
    private readonly TextBlock _status = new();
    private List<RadioStation> _stations = [];
    private List<PodcastFeed> _feeds = [];

    public RadioPodcastDialog(MainViewModel model)
    {
        _model = model;
        Title = Tr("网络电台与播客", "Radio & Podcasts");
        Width = 660;
        Height = 520;
        MinWidth = 540;
        MinHeight = 420;

        _stations = _model.GetRadioStations();
        _feeds = _model.GetPodcastFeeds();

        var root = new DockPanel { Margin = new Thickness(16) };
        _status.Margin = new Thickness(0, 8, 0, 0);
        _status.TextWrapping = TextWrapping.Wrap;
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(_status);

        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = Tr("网络电台", "Internet Radio"), Content = BuildRadioTab() });
        tabs.Items.Add(new TabItem { Header = Tr("播客订阅", "Podcasts"), Content = BuildPodcastTab() });
        root.Children.Add(tabs);
        Content = root;

        RefreshStations();
        RefreshFeeds();
    }

    private UIElement BuildRadioTab()
    {
        var panel = new DockPanel { Margin = new Thickness(8) };
        var top = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.RowDefinitions.Add(new RowDefinition());
        top.RowDefinitions.Add(new RowDefinition());
        var nameLbl = new TextBlock { Text = Tr("名称", "Name"), FontSize = 11.5, Margin = new Thickness(0, 0, 6, 3) };
        nameLbl.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
        var urlLbl = new TextBlock { Text = Tr("流地址 (http / https)", "Stream URL (http / https)"), FontSize = 11.5, Margin = new Thickness(0, 0, 6, 3) };
        urlLbl.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
        Grid.SetColumn(urlLbl, 1);
        _stationName.SetResourceReference(StyleProperty, "FieldBox");
        _stationName.Margin = new Thickness(0, 0, 6, 0);
        _stationName.ToolTip = Tr("电台名称", "Station name");
        Grid.SetRow(_stationName, 1);
        _stationUrl.SetResourceReference(StyleProperty, "FieldBox");
        _stationUrl.Margin = new Thickness(0, 0, 6, 0);
        _stationUrl.ToolTip = "http:// / https://";
        Grid.SetRow(_stationUrl, 1);
        Grid.SetColumn(_stationUrl, 1);

        var addBtn = MakeBtn(Tr("添加", "Add"), OnAddStation);
        addBtn.Margin = new Thickness(0, 0, 6, 0);
        Grid.SetRow(addBtn, 1);
        Grid.SetColumn(addBtn, 2);
        var importBtn = MakeBtn(Tr("导入 PLS/M3U…", "Import PLS/M3U…"), OnImportPlaylist);
        Grid.SetRow(importBtn, 1);
        Grid.SetColumn(importBtn, 3);
        top.Children.Add(nameLbl);
        top.Children.Add(urlLbl);
        top.Children.Add(_stationName);
        top.Children.Add(_stationUrl);
        top.Children.Add(addBtn);
        top.Children.Add(importBtn);
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);

        var bottom = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var playBtn = MakeBtn(Tr("播放所选", "Play"), OnPlayStation);
        playBtn.Margin = new Thickness(0, 0, 8, 0);
        bottom.Children.Add(playBtn);
        bottom.Children.Add(MakeBtn(Tr("移除", "Remove"), OnRemoveStation));
        DockPanel.SetDock(bottom, Dock.Bottom);
        panel.Children.Add(bottom);

        _stationList.SetResourceReference(StyleProperty, "PlainList");
        _stationList.SetResourceReference(ListBox.ItemContainerStyleProperty, "GlassRow");
        _stationList.MouseDoubleClick += (_, _) => OnPlayStation(null, new RoutedEventArgs());
        panel.Children.Add(_stationList);
        return panel;
    }

    private UIElement BuildPodcastTab()
    {
        var panel = new DockPanel { Margin = new Thickness(8) };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var subBtn = MakeBtn(Tr("订阅", "Subscribe"), OnAddFeed);
        subBtn.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(subBtn, Dock.Right);
        _feedUrl.SetResourceReference(StyleProperty, "FieldBox");
        _feedUrl.ToolTip = "https://example.com/feed.xml";
        top.Children.Add(subBtn);
        top.Children.Add(_feedUrl);
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);

        var bottom = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var refBtn = MakeBtn(Tr("刷新订阅", "Refresh"), OnRefreshFeed);
        refBtn.Margin = new Thickness(0, 0, 8, 0);
        var playBtn = MakeBtn(Tr("播放单集", "Play episode"), OnPlayEpisode);
        playBtn.Margin = new Thickness(0, 0, 8, 0);
        bottom.Children.Add(refBtn);
        bottom.Children.Add(playBtn);
        bottom.Children.Add(MakeBtn(Tr("取消订阅", "Unsubscribe"), OnRemoveFeed));
        DockPanel.SetDock(bottom, Dock.Bottom);
        panel.Children.Add(bottom);

        var split = new Grid();
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        split.ColumnDefinitions.Add(new ColumnDefinition());
        _feedList.SetResourceReference(StyleProperty, "PlainList");
        _feedList.SetResourceReference(ListBox.ItemContainerStyleProperty, "GlassRow");
        _feedList.Margin = new Thickness(0, 0, 8, 0);
        _feedList.SelectionChanged += (_, _) => RefreshEpisodes();
        _episodeList.SetResourceReference(StyleProperty, "PlainList");
        _episodeList.SetResourceReference(ListBox.ItemContainerStyleProperty, "GlassRow");
        _episodeList.MouseDoubleClick += (_, _) => OnPlayEpisode(null, new RoutedEventArgs());
        Grid.SetColumn(_episodeList, 1);
        split.Children.Add(_feedList);
        split.Children.Add(_episodeList);
        panel.Children.Add(split);
        return panel;
    }

    private Button MakeBtn(string text, RoutedEventHandler click)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 4, 12, 4) };
        b.SetResourceReference(StyleProperty, "GlossButton");
        b.Click += click;
        return b;
    }

    private void RefreshStations()
    {
        _stationList.ItemsSource = null;
        _stationList.ItemsSource = _stations.Select(s => $"{s.Name}  —  {s.Url}").ToList();
    }

    private void RefreshFeeds()
    {
        _feedList.ItemsSource = null;
        _feedList.ItemsSource = _feeds.Select(f => $"{f.Title} ({f.Items.Count})").ToList();
        if (_feeds.Count > 0 && _feedList.SelectedIndex < 0) _feedList.SelectedIndex = 0;
        RefreshEpisodes();
    }

    private void RefreshEpisodes()
    {
        var idx = _feedList.SelectedIndex;
        if (idx < 0 || idx >= _feeds.Count) { _episodeList.ItemsSource = null; return; }
        _episodeList.ItemsSource = _feeds[idx].Items.Select(ep =>
        {
            var dur = ep.DurationSeconds > 0 ? $" · {ep.DurationSeconds / 60}:{ep.DurationSeconds % 60:00}" : "";
            return $"{ep.Title}{dur}";
        }).ToList();
    }

    private void OnAddStation(object? sender, RoutedEventArgs e)
    {
        var url = _stationUrl.Text.Trim();
        if (!RadioPlaylistParser.IsStreamUrl(url)) { _status.Text = Tr("流地址必须以 http:// 或 https:// 开头", "Stream URL must start with http:// or https://"); return; }
        var name = _stationName.Text.Trim();
        _stations.Add(new RadioStation(Guid.NewGuid().ToString("N")[..8], name.Length > 0 ? name : url, url));
        _model.SaveRadioStations(_stations);
        _stationName.Clear();
        _stationUrl.Clear();
        RefreshStations();
        _status.Text = Tr("已添加电台（仅保存在本机）。", "Station added (stored locally only).");
    }

    private void OnImportPlaylist(object? sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Radio Playlists (*.pls;*.m3u;*.m3u8)|*.pls;*.m3u;*.m3u8" };
        if (dlg.ShowDialog(this) != true) return;
        var text = File.ReadAllText(dlg.FileName);
        var ext = Path.GetExtension(dlg.FileName).ToLowerInvariant();
        var parsed = ext == ".pls" ? RadioPlaylistParser.ParsePls(text) : RadioPlaylistParser.ParseM3u(text);
        _stations.AddRange(parsed);
        _model.SaveRadioStations(_stations);
        RefreshStations();
        _status.Text = Tr($"已导入 {parsed.Count} 个电台。", $"Imported {parsed.Count} station(s).");
    }

    private void OnPlayStation(object? sender, RoutedEventArgs e)
    {
        var idx = _stationList.SelectedIndex;
        if (idx < 0 || idx >= _stations.Count) return;
        var s = _stations[idx];
        _model.PlayStreamUrl(s.Url, s.Name, Tr("网络电台", "Internet Radio"));
        _status.Text = Tr($"正在连接：{s.Name}", $"Connecting: {s.Name}");
    }

    private void OnRemoveStation(object? sender, RoutedEventArgs e)
    {
        var idx = _stationList.SelectedIndex;
        if (idx < 0 || idx >= _stations.Count) return;
        _stations.RemoveAt(idx);
        _model.SaveRadioStations(_stations);
        RefreshStations();
    }

    private async void OnAddFeed(object? sender, RoutedEventArgs e)
    {
        var url = _feedUrl.Text.Trim();
        if (!RadioPlaylistParser.IsStreamUrl(url)) { _status.Text = Tr("订阅地址必须以 http:// 或 https:// 开头", "Feed URL must start with http:// or https://"); return; }
        _status.Text = Tr("正在读取订阅源…", "Fetching podcast feed…");
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var feed = await PodcastParser.FetchAsync(url, cts.Token);
            _feeds.Add(feed);
            _model.SavePodcastFeeds(_feeds);
            _feedUrl.Clear();
            RefreshFeeds();
            _status.Text = Tr($"已订阅：{feed.Title}（{feed.Items.Count} 集）", $"Subscribed: {feed.Title} ({feed.Items.Count} episodes)");
        }
        catch (Exception x) { _status.Text = Tr($"订阅失败：{x.Message}", $"Subscribe failed: {x.Message}"); }
    }

    private async void OnRefreshFeed(object? sender, RoutedEventArgs e)
    {
        var idx = _feedList.SelectedIndex;
        if (idx < 0 || idx >= _feeds.Count) return;
        var old = _feeds[idx];
        _status.Text = Tr("正在刷新…", "Refreshing…");
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            _feeds[idx] = await PodcastParser.FetchAsync(old.FeedUrl, cts.Token, old.Id);
            _model.SavePodcastFeeds(_feeds);
            RefreshFeeds();
            _status.Text = Tr($"已刷新：{_feeds[idx].Items.Count} 集", $"Refreshed: {_feeds[idx].Items.Count} episodes");
        }
        catch (Exception x) { _status.Text = x.Message; }
    }

    private void OnPlayEpisode(object? sender, RoutedEventArgs e)
    {
        var fi = _feedList.SelectedIndex;
        var ei = _episodeList.SelectedIndex;
        if (fi < 0 || fi >= _feeds.Count || ei < 0 || ei >= _feeds[fi].Items.Count) return;
        var ep = _feeds[fi].Items[ei];
        _model.PlayStreamUrl(ep.AudioUrl, ep.Title, _feeds[fi].Title, Tr("播客", "Podcast"));
        _status.Text = Tr($"正在播放：{ep.Title}", $"Playing: {ep.Title}");
    }

    private void OnRemoveFeed(object? sender, RoutedEventArgs e)
    {
        var idx = _feedList.SelectedIndex;
        if (idx < 0 || idx >= _feeds.Count) return;
        _feeds.RemoveAt(idx);
        _model.SavePodcastFeeds(_feeds);
        RefreshFeeds();
    }
}
