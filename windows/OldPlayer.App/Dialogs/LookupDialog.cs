using System.IO;
using System.Windows;
using System.Windows.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;
using OldPlayer.Core.Sources;

namespace OldPlayer.App.Dialogs;

/// <summary>Finds an album at MusicBrainz, by name or by sound, and writes its tags into the files.</summary>
public sealed class LookupDialog : ToolDialog
{
    private sealed record Line(string File, string Track, string Tags);
    private IReadOnlyList<Track> _files;
    private readonly TextBox _artist, _album;
    private readonly ListBox _hits = new() { Height = 130 };
    private readonly ListView _table = Table((Tr("文件", "File"), nameof(Line.File), 250), (Tr("对应的曲目", "Track"), nameof(Line.Track), 270), (Tr("会改动的标签", "Tags that change"), nameof(Line.Tags), 300));
    private readonly CheckBox _onlyEmpty, _cover;
    private ReleaseInfo? _release;
    private int[] _match = [];

    private sealed record Hit(ReleaseHit Release)
    {
        public override string ToString() => $"{Release.Title} – {Release.Artist}   " + string.Join(" · ", new[] { Release.Date, Release.Country, Release.Format, Release.Tracks > 0 ? Tr($"{Release.Tracks} 首", Lang.Many(Release.Tracks, "track")) : "" }.Where(s => s.Length > 0));
    }

    /// <summary>Asks once, and says what is sent. False when the answer is no.</summary>
    public static bool Allowed(Window owner, MainViewModel model)
    {
        if (model.Settings.TagLookup) return true;
        if (MessageBox.Show(owner, Tr("查询时会把艺术家、专辑和歌曲名发送到 musicbrainz.org，封面从 coverartarchive.org 下载。\n使用声纹识别时，会把声纹和歌曲长度发送到 acoustid.org，不发送音频本身。\n\n要开启联网查询吗？可以随时在“设置 → 其他”里关闭。",
            "Looking things up sends artist, album and song names to musicbrainz.org; covers come from coverartarchive.org.\nRecognising by sound sends a fingerprint and the length to acoustid.org, never the music itself.\n\nSwitch this on? You can turn it off under Settings → Other at any time."),
            Tr("联网查询标签", "Look up tags"), MessageBoxButton.OKCancel) != MessageBoxResult.OK) return false;
        model.Settings.TagLookup = true;
        model.Settings.Save();
        return true;
    }

    public LookupDialog(MainViewModel model, IReadOnlyList<Track> files) : base(model, Tr("联网查找标签", "Look up tags"), 900, 640)
    {
        _files = [.. files.DistinctBy(t => t.Uri, StringComparer.OrdinalIgnoreCase).OrderBy(t => t.DiscNo).ThenBy(t => t.TrackNo).ThenBy(t => t.Uri, StringComparer.CurrentCultureIgnoreCase)];
        string Common(Func<Track, string> of) => files.Select(of).Where(s => s.Length > 0).GroupBy(s => s).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? "";
        (_artist, _album) = (Box(Common(t => t.AlbumArtist.Length > 0 ? t.AlbumArtist : t.Artist), 200), Box(Common(t => t.Album), 240));
        _hits.SetResourceReference(StyleProperty, "PlainList");
        _hits.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "GlassRow");
        _artist.TextChanged += (_, _) => ClearRelease(true);
        _album.TextChanged += (_, _) => ClearRelease(true);
        _hits.SelectionChanged += (_, _) => { if (_hits.SelectedItem is Hit h) _ = Load(h.Release.Id); };
        var frame = new Border { Child = _hits, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 8) };
        frame.SetResourceReference(Border.BorderBrushProperty, "Pane.Line");
        _onlyEmpty = Tick(Tr("只补空缺的标签", "Only fill in what is missing"), false, Preview);
        _cover = Tick(Tr("也写入封面", "Cover as well"), true);
        Compose(Stack(Row(Text(Tr("艺术家", "Artist")), _artist, Text(Tr("专辑", "Album")), _album, Button(Tr("查找", "Search"), () => _ = Search()), Button(Tr("按声纹识别", "Recognise by sound"), () => _ = BySound())), frame, Row(_onlyEmpty, _cover)),
            _table, Button(Tr("写入文件", "Write to files"), () => _ = Apply()));
        Status = Tr("从 MusicBrainz 查找。选中一张专辑后可以预览。", "Searches MusicBrainz. Choose an album to see what would change.");
    }

    /// <summary>For pictures and tests: shows an answer without asking anybody.</summary>
    internal void Pretend(IReadOnlyList<ReleaseHit> hits, ReleaseInfo release) { _hits.ItemsSource = hits.Select(h => new Hit(h)).ToList(); _release = release; Preview(); }

    private void List(IReadOnlyList<ReleaseHit> hits)
    {
        // The right number of tracks is a better sign than the order the server has them in.
        _hits.ItemsSource = hits.OrderByDescending(h => h.Tracks == _files.Count && _files.Count > 1).Select(h => new Hit(h)).ToList();
        Status = hits.Count == 0 ? Tr("没有找到", "Nothing found") : Tr($"找到 {hits.Count} 个版本", $"Found {Lang.Many(hits.Count, "release")}");
        if (hits.Count > 0) _hits.SelectedIndex = 0;
    }

    private void ClearRelease(bool clearHits)
    {
        _release = null;
        _match = [];
        _table.ItemsSource = null;
        if (clearHits) _hits.ItemsSource = null;
        Status = "";
    }

    private async Task Search()
    {
        ClearRelease(true);
        if (!Allowed(this, Model)) return;
        var (artist, album) = (_artist.Text, _album.Text);
        IReadOnlyList<ReleaseHit>? hits = null;
        await Work(async (_, cancel) => hits = album.Trim().Length > 0 ? await TagLookup.Search(artist, album, _files.Count, cancel) : _files[0].Title.Length > 0 ? await TagLookup.SearchSong(artist, _files[0].Title, cancel) : []);
        if (hits != null) List(hits);
    }

    private async Task BySound()
    {
        ClearRelease(true);
        if (!Allowed(this, Model)) return;
        if (Model.Settings.AcoustIdKey.Length == 0)
        {
            if (Prompt.Ask(this, Tr("AcoustID 应用密钥（在 acoustid.org 免费申请）", "AcoustID application key (free from acoustid.org)"), "") is not { } key) return;
            Model.Settings.AcoustIdKey = key;
            Model.Settings.Save();
        }
        IReadOnlyList<ReleaseHit>? hits = null;
        await Work(async (progress, cancel) =>
        {
            // A few songs are enough to know the album; the release most of them are on comes first.
            var votes = new Dictionary<string, int>();
            SoundHit? best = null;
            var some = _files.Take(4).ToList();
            foreach (var (t, i) in some.Select((t, i) => (t, i)))
            {
                string print;
                using (var d = Model.OpenSong(t)) print = Fingerprint.Of(d, TimeSpan.FromMilliseconds(t.CueStartMs), cancel);
                var found = await TagLookup.BySound(Model.Settings.AcoustIdKey, print, (int)(t.DurationMs / 1000), cancel);
                best ??= found.FirstOrDefault();
                foreach (var id in found.SelectMany(f => f.ReleaseIds).Distinct()) votes[id] = votes.GetValueOrDefault(id) + 1;
                progress.Report((i + 1.0) / some.Count);
                await Task.Delay(350, cancel); // three questions a second are allowed
            }
            var list = new List<ReleaseHit>();
            foreach (var (id, n) in votes.OrderByDescending(v => v.Value).Take(5))
                if (await TagLookup.Release(id, cancel) is { } r) list.Add(new ReleaseHit(r.Id, r.Title, r.Artist, r.Date, r.Country, "", r.Tracks.Count, n));
            if (list.Count == 0 && best != null) list.AddRange(await TagLookup.SearchSong(best.Artist, best.Title, cancel));
            hits = list;
        });
        if (hits != null) List(hits);
    }

    private async Task Load(string id)
    {
        ClearRelease(false);
        if (!Allowed(this, Model)) return;
        ReleaseInfo? r = null;
        await Work(async (_, cancel) => r = await TagLookup.Release(id, cancel));
        if (r == null || r.Id != id || _hits.SelectedItem is not Hit hit || hit.Release.Id != id) return;
        _release = r;
        Preview();
    }

    private Dictionary<string, string> Changes(int i)
    {
        if (_release is null || _match[i] < 0) return [];
        var old = TagFields.Of(_files[i]);
        return TagLookup.TagsOf(_release, _release.Tracks[_match[i]]).Where(t => old.GetValueOrDefault(t.Key, "") is var now && now != t.Value && (now.Length == 0 || _onlyEmpty.IsChecked != true)).ToDictionary();
    }

    private void Preview()
    {
        if (_release is not { } r) return;
        _match = TagLookup.Match(_files, r);
        _table.ItemsSource = _files.Select((t, i) => new Line(Path.GetFileName(t.Uri), _match[i] < 0 ? Tr("（没有对应的曲目）", "(no track like it)") : r.Tracks[_match[i]] is var k ? $"{k.Disc}-{k.No:00} {k.Title}" : "",
            string.Join(", ", Changes(i).Select(p => $"{p.Key}={p.Value}")))).ToList();
        var found = _match.Count(m => m >= 0);
        Status = Tr($"{r.Title}：{_files.Count} 个文件里有 {found} 个对应上了", $"{r.Title}: {found} of {Lang.Many(_files.Count, "file")} matched");
    }

    private async Task Apply()
    {
        if (_release is not { } r) return;
        var edits = _files.Select((t, i) => (Track: t, t.Uri, Tags: Changes(i), Matched: _match[i] >= 0)).Where(x => x.Matched).ToList();
        var withCover = _cover.IsChecked == true;
        var emptyOnly = _onlyEmpty.IsChecked == true;
        if (withCover && !Allowed(this, Model)) return;
        var written = new List<string>();
        var problems = new List<string>();
        await Work(async (progress, cancel) =>
        {
            byte[]? cover = null;
            if (withCover) try { cover = await TagLookup.Cover(r.Id, cancel); } catch (System.Net.Http.HttpRequestException) { } // the tags are worth having without it
            for (var i = 0; i < edits.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                try
                {
                    var edit = edits[i];
                    var picture = emptyOnly && cover != null && TagService.ReadCover(edit.Uri) != null ? null : cover;
                    if (emptyOnly)
                    {
                        var current = TagFields.Of(TagService.Read(edit.Uri));
                        foreach (var name in current.Keys) edit.Tags.Remove(name);
                    }
                    if (edit.Tags.Count > 0 || picture != null)
                    {
                        TagService.Write(edit.Uri, TagEdit.From(edit.Tags) with { Cover = picture }, edit.Track);
                        written.Add(edit.Uri);
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException) { problems.Add($"{Path.GetFileName(edits[i].Uri)}: {Why(e)}"); }
                progress.Report((i + 1.0) / edits.Count);
            }
        });
        if (written.Count > 0)
        {
            Model.AfterTagEdit(written);
            var updated = Model.EveryTrack.ToDictionary(t => t.Id);
            _files = [.. _files.Select(t => updated.GetValueOrDefault(t.Id, t))];
            ClearRelease(true);
        }
        Status = Tr($"已写入 {written.Count} 个文件", $"Wrote {Lang.Many(written.Count, "file")}") + (problems.Count > 0 ? Tr($"；{problems.Count} 个没有改动：{problems[0]}", $"; {problems.Count} left alone: {problems[0]}") : "");
    }
}
