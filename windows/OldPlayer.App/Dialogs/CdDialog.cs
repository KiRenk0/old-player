using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;
using OldPlayer.Core.Sources;

namespace OldPlayer.App.Dialogs;

/// <summary>The CD in the drive: what is on it, playing it and turning it into files.</summary>
public sealed class CdDialog : ToolDialog
{
    private readonly ListView _table = Table(("#", nameof(Track.TrackNo), 40), (Tr("标题", "Title"), nameof(Track.DisplayTitle), 280), (Tr("艺术家", "Artist"), nameof(Track.DisplayArtist), 200), (Tr("时长", "Length"), nameof(Track.DurationText), 70));
    private readonly ComboBox _releases = new() { Width = 420, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 8, 0) };
    private char _letter;
    private CdContents? _disc;
    private IReadOnlyList<Track> _songs = [];

    private sealed record Release(ReleaseHit Hit) { public override string ToString() => $"{Hit.Title} – {Hit.Artist}  {Hit.Date} {Hit.Country}".TrimEnd(); }

    public CdDialog(MainViewModel model) : base(model, Tr("音乐 CD", "Music CD"), 700, 520)
    {
        var letters = CdDrive.Letters;
        _letter = letters.FirstOrDefault();
        _table.SelectionMode = SelectionMode.Extended;
        _table.MouseDoubleClick += (_, _) => { if (_table.SelectedIndex >= 0) Model.Player.PlayAll(_songs, _table.SelectedIndex); };
        _releases.SelectionChanged += (_, _) => { if (_releases.SelectedItem is Release r) _ = Label(r.Hit.Id); };
        var offset = Box(model.Settings.CdOffset.ToString(), 60);
        offset.ToolTip = Tr("光驱读取时偏差的采样数，可以在 AccurateRip 的光驱列表里查到。不清楚就填 0。", "Samples the drive is off by when it reads; AccurateRip has a list of drives. Leave it at 0 if you do not know.");
        offset.TextChanged += (_, _) => { if (int.TryParse(offset.Text, out var n) && n is > -6000 and < 6000) { Model.Settings.CdOffset = n; Model.Settings.Save(); } };
        Compose(Stack(Row(Text(Tr("光驱", "Drive")), Pick(letters.Select(l => ($"{l}:", l)), _letter, 70, l => { _letter = l; _ = Look(); }), Button(Tr("重新读取", "Read again"), () => _ = Look()), Button(Tr("查找专辑信息", "Look up the album"), () => _ = Find()),
                Text(Tr("读取偏移", "Read offset")), offset), Row(_releases)), _table,
            Button(Tr("播放", "Play"), () => { if (_songs.Count > 0) Model.Player.PlayAll(_songs, Math.Max(0, _table.SelectedIndex)); }), Button(Tr("抓取…", "Rip…"), Rip));
        if (letters.Count == 0) Status = Tr("这台电脑没有光驱", "This computer has no CD drive"); else Loaded += (_, _) => _ = Look();
    }

    private async Task Look()
    {
        (_disc, _songs, _table.ItemsSource) = (null, [], null);
        _releases.Visibility = Visibility.Collapsed;
        await Work((_, _) => { using var drive = new CdDrive(_letter); _disc = drive.Contents; return Task.CompletedTask; });
        if (_disc is null) return;
        Fill(CdDrive.Songs(_letter, _disc));
        Status = Tr($"{_songs.Count} 首，{Track.Format(TimeSpan.FromMilliseconds(_songs.Sum(t => t.DurationMs)))}", $"{Lang.Many(_songs.Count, "track")}, {Track.Format(TimeSpan.FromMilliseconds(_songs.Sum(t => t.DurationMs)))}");
    }

    private void Fill(IReadOnlyList<Track> songs) => (_songs, _table.ItemsSource) = (songs, songs);

    private async Task Find()
    {
        if (_disc is null || !LookupDialog.Allowed(this, Model)) return;
        IReadOnlyList<ReleaseHit>? hits = null;
        await Work(async (_, cancel) =>
        {
            try { hits = await TagLookup.Disc(_disc.DiscId, cancel); }
            catch (System.Net.Http.HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { hits = []; }
        });
        if (hits is null) return;
        if (hits.Count == 0) { Status = Tr("MusicBrainz 不认识这张 CD", "MusicBrainz does not know this CD"); return; }
        _releases.ItemsSource = hits.Select(h => new Release(h)).ToList();
        _releases.Visibility = Visibility.Visible;
        _releases.SelectedIndex = 0;
    }

    private async Task Label(string id)
    {
        ReleaseInfo? r = null;
        await Work(async (_, cancel) => r = await TagLookup.Release(id, cancel));
        if (r is null || _disc is null || r.Tracks.Count == 0) return;
        // The disc of the set whose lengths fit this one.
        var disc = r.Tracks.GroupBy(t => t.Disc).OrderBy(g => Math.Abs(g.Count() - _songs.Count) * 1e9 + g.Zip(_songs, (a, b) => Math.Abs(a.LengthMs - b.DurationMs)).Sum()).First().ToList();
        Fill([.. _songs.Select(s => disc.Find(t => t.No == s.TrackNo) is { } t ? TagFields.Put(s, TagLookup.TagsOf(r, t)) : s)]);
        Status = $"{r.Title} – {r.Artist}";
    }

    private void Rip()
    {
        var songs = _table.SelectedItems.Count > 0 ? _table.SelectedItems.OfType<Track>().OrderBy(t => t.TrackNo).ToList() : _songs;
        if (songs.Count == 0) return;
        // The head cannot be in two places.
        if (Model.Current is { } now && CdDrive.IsCd(now.Uri)) Model.StopCommand.Execute(null);
        new ConvertDialog(Model, songs, new RipReport()) { Owner = this }.ShowDialog();
    }
}
