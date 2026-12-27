using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Dialogs;

/// <summary>Edits one or many files. Only fields the user touched are written.</summary>
public partial class TagDialog
{
    private readonly MainViewModel _model;
    private readonly IReadOnlyList<Track> _files;
    private readonly HashSet<string> _touched = [];
    private readonly Dictionary<string, TextBox> _boxes = [];
    private byte[]? _cover;

    public TagDialog(MainViewModel model, IReadOnlyList<Track> files)
    {
        InitializeComponent();
        (_model, _files) = (model, files);
        Heading.Text = files.Count == 1 ? files[0].Uri : Tr($"{files.Count} 个文件。留空未改动的项目会保持各文件原来的值。", $"{files.Count} files. Fields you leave alone keep each file's own value.");
        Heading.ToolTip = Heading.Text;
        Field("title", Tr("标题", "Title"), t => t.Title);
        Field("artist", Tr("艺术家", "Artist"), t => t.Artist);
        Field("album", Tr("专辑", "Album"), t => t.Album);
        Field("albumArtist", Tr("专辑艺术家", "Album artist"), t => t.AlbumArtist);
        Field("genre", Tr("流派", "Genre"), t => t.Genre);
        Field("composer", Tr("作曲", "Composer"), t => t.Composer);
        Field("year", Tr("年份", "Year"), t => t.Year > 0 ? t.Year.ToString() : "");
        Field("track", Tr("音轨号", "Track"), t => t.TrackNo > 0 ? t.TrackNo.ToString() : "");
        Field("disc", Tr("碟号", "Disc"), t => t.DiscNo > 0 ? t.DiscNo.ToString() : "");
        if (files.Count == 1) Field("lyrics", Tr("歌词", "Lyrics"), t => TagService.ReadLyrics(t.Uri) ?? "", true);
        // Whatever else the files say. The year has a box already, a full date gets one of its own.
        foreach (var name in files.SelectMany(t => t.Tags.Items.Select(i => i.Key)).Distinct().Order(StringComparer.Ordinal)) Field("+" + name, name, t => t.Tags[name] ?? "");
        ShowCover(TagService.ReadCover(files[0].Uri));
    }

    private void OnAddField(object sender, RoutedEventArgs e)
    {
        if (Prompt.Ask(this, Tr("字段名，例如 MOOD", "Name of the field, such as MOOD"), "") is not { } typed) return;
        var name = TagFields.NameOf(typed);
        var key = name switch
        {
            TagFields.Title => "title", TagFields.Artist => "artist", TagFields.Album => "album", TagFields.AlbumArtist => "albumArtist", TagFields.Genre => "genre", TagFields.Composer => "composer",
            TagFields.TrackNo => "track", TagFields.DiscNo => "disc", _ => "+" + name,
        };
        if (!_boxes.ContainsKey(key)) Field(key, name, _ => "");
        _boxes[key].Focus();
        Scroller.UpdateLayout();
        _boxes[key].BringIntoView();
    }

    private void Field(string key, string label, Func<Track, string> value, bool tall = false)
    {
        var row = Fields.RowDefinitions.Count;
        Fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var values = _files.Select(value).Distinct().Take(2).ToList();
        var name = new TextBlock { Text = label, ToolTip = label, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 5, 8, 0) };
        var box = new TextBox { Text = values.Count == 1 ? values[0] : "", Margin = new Thickness(0, 0, 0, 7), ToolTip = values.Count > 1 ? Tr("各文件的值不同", "Different in each file") : null };
        box.SetResourceReference(StyleProperty, "FieldBox");
        if (tall) { box.Height = 130; box.AcceptsReturn = true; box.TextWrapping = TextWrapping.Wrap; box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; }
        box.TextChanged += (_, _) => _touched.Add(key);
        Grid.SetRow(name, row);
        Grid.SetRow(box, row);
        Grid.SetColumn(box, 1);
        Fields.Children.Add(name);
        Fields.Children.Add(box);
        _boxes[key] = box;
    }

    private void ShowCover(byte[]? bytes)
    {
        CoverView.Source = null;
        if (bytes is { Length: > 0 })
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 340;
                image.StreamSource = new MemoryStream(bytes);
                image.EndInit();
                CoverView.Source = image;
            }
            catch (Exception e) when (e is NotSupportedException or FileFormatException) { }
        NoCover.Visibility = CoverView.Source is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnPickCover(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Tr("图片|*.jpg;*.jpeg;*.png;*.bmp;*.webp", "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.webp") };
        if (dialog.ShowDialog(this) != true) return;
        var bytes = File.ReadAllBytes(dialog.FileName);
        ShowCover(bytes);
        if (CoverView.Source is null) { Status.Text = Tr("这张图片无法识别", "This picture cannot be read"); return; }
        _cover = bytes;
    }

    private void OnRemoveCover(object sender, RoutedEventArgs e) { _cover = []; ShowCover(null); }

    private string? Text(string key) => _touched.Contains(key) ? _boxes[key].Text.Trim() : null;

    private bool Number(string key, out int? value)
    {
        value = null;
        if (Text(key) is not { } text) return true;
        if (text.Length == 0) { value = 0; return true; }
        if (!int.TryParse(text, out var n) || n < 0) { Status.Text = Tr("年份、音轨号和碟号只能填数字", "Year, track and disc must be numbers"); _boxes[key].Focus(); return false; }
        value = n;
        return true;
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        if (_touched.Count == 0 && _cover is null) { Close(); return; }
        if (!Number("year", out var year) || !Number("track", out var track) || !Number("disc", out var disc)) return;
        var edit = new TagEdit
        {
            Title = Text("title"), Artist = Text("artist"), Album = Text("album"), AlbumArtist = Text("albumArtist"), Genre = Text("genre"),
            Composer = Text("composer"), Year = year, TrackNo = track, DiscNo = disc, Lyrics = _files.Count == 1 ? Text("lyrics") : null, Cover = _cover,
            Fields = _touched.Where(k => k.StartsWith('+')).ToDictionary(k => k[1..], k => _boxes[k].Text.Trim()),
        };
        IsEnabled = false;
        var written = new List<string>();
        var problems = new List<string>();
        var progress = new Progress<int>(n => Status.Text = Tr($"正在写入 {n} / {_files.Count}", $"Writing {n} / {_files.Count}"));
        await Task.Run(() =>
        {
            for (var i = 0; i < _files.Count; i++)
            {
                var path = _files[i].Uri;
                try { TagService.Write(path, edit, _files[i]); written.Add(path); }
                catch (Exception x) // whatever goes wrong with one file, the others still get their turn
                {
                    problems.Add($"{Path.GetFileName(path)}：{((x.HResult & 0xFFFF) is 32 or 33 or 1175 ? Tr("文件正被占用（正在播放的歌请先停止）", "The file is in use (stop it first if it is playing)") : x.Message)}");
                }
                ((IProgress<int>)progress).Report(i + 1);
            }
        });
        if (written.Count > 0) _model.AfterTagEdit(written);
        IsEnabled = true;
        if (problems.Count == 0) { Close(); return; }
        MessageBox.Show(this, string.Join('\n', problems.Take(12)) + (problems.Count > 12 ? Tr($"\n…共 {problems.Count} 个", $"\n…{problems.Count} in total") : ""), Tr("以下文件没有改动", "These files were not changed"));
    }
}
