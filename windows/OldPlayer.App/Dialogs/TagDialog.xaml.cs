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
        Heading.Text = files.Count == 1 ? files[0].Uri : $"{files.Count} 个文件。留空未改动的项目会保持各文件原来的值。";
        Heading.ToolTip = Heading.Text;
        Field("title", "标题", t => t.Title);
        Field("artist", "艺术家", t => t.Artist);
        Field("album", "专辑", t => t.Album);
        Field("albumArtist", "专辑艺术家", t => t.AlbumArtist);
        Field("genre", "流派", t => t.Genre);
        Field("composer", "作曲", t => t.Composer);
        Field("year", "年份", t => t.Year > 0 ? t.Year.ToString() : "");
        Field("track", "音轨号", t => t.TrackNo > 0 ? t.TrackNo.ToString() : "");
        Field("disc", "碟号", t => t.DiscNo > 0 ? t.DiscNo.ToString() : "");
        if (files.Count == 1) Field("lyrics", "歌词", t => TagService.ReadLyrics(t.Uri) ?? "", true);
        ShowCover(TagService.ReadCover(files[0].Uri));
    }

    private void Field(string key, string label, Func<Track, string> value, bool tall = false)
    {
        var row = Fields.RowDefinitions.Count;
        Fields.RowDefinitions.Add(new RowDefinition { Height = tall ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        var values = _files.Select(value).Distinct().Take(2).ToList();
        var name = new TextBlock { Text = label, Margin = new Thickness(0, 5, 8, 0) };
        var box = new TextBox { Text = values.Count == 1 ? values[0] : "", Margin = new Thickness(0, 0, 0, 7), ToolTip = values.Count > 1 ? "各文件的值不同" : null };
        box.SetResourceReference(StyleProperty, "FieldBox");
        if (tall) { box.AcceptsReturn = true; box.TextWrapping = TextWrapping.Wrap; box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; }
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
        var dialog = new OpenFileDialog { Filter = "图片|*.jpg;*.jpeg;*.png;*.bmp;*.webp" };
        if (dialog.ShowDialog(this) != true) return;
        var bytes = File.ReadAllBytes(dialog.FileName);
        ShowCover(bytes);
        if (CoverView.Source is null) { Status.Text = "这张图片无法识别"; return; }
        _cover = bytes;
    }

    private void OnRemoveCover(object sender, RoutedEventArgs e) { _cover = []; ShowCover(null); }

    private string? Text(string key) => _touched.Contains(key) ? _boxes[key].Text.Trim() : null;

    private bool Number(string key, out int? value)
    {
        value = null;
        if (Text(key) is not { } text) return true;
        if (text.Length == 0) { value = 0; return true; }
        if (!int.TryParse(text, out var n) || n < 0) { Status.Text = "年份、音轨号和碟号只能填数字"; _boxes[key].Focus(); return false; }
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
        };
        IsEnabled = false;
        var written = new List<string>();
        var problems = new List<string>();
        var progress = new Progress<int>(n => Status.Text = $"正在写入 {n} / {_files.Count}");
        await Task.Run(() =>
        {
            for (var i = 0; i < _files.Count; i++)
            {
                var path = _files[i].Uri;
                try { TagService.Write(path, edit); written.Add(path); }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException or DecoderException or InvalidDataException
                                              or TagLib.UnsupportedFormatException or TagLib.CorruptFileException or NotSupportedException)
                {
                    problems.Add($"{Path.GetFileName(path)}：{(x is IOException ? "文件正被占用（正在播放的歌请先停止）" : x.Message)}");
                }
                ((IProgress<int>)progress).Report(i + 1);
            }
        });
        if (written.Count > 0) _model.AfterTagEdit(written);
        IsEnabled = true;
        if (problems.Count == 0) { Close(); return; }
        MessageBox.Show(this, string.Join('\n', problems.Take(12)) + (problems.Count > 12 ? $"\n…共 {problems.Count} 个" : ""), "以下文件没有改动");
    }
}
