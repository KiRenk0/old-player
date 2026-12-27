using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Dialogs;

/// <summary>Turns songs into another format. Shows every file before it starts, and what became of it afterwards.</summary>
public sealed class ConvertDialog : ToolDialog
{
    private sealed class Line(string from, string to, string state) : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private string _state = state;
        public string From { get; } = from;
        public string To { get; } = to;
        public string State { get => _state; set { _state = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(State))); } }
    }

    private readonly IReadOnlyList<Track> _songs;
    private readonly RipReport? _rip;
    private readonly ObservableCollection<Line> _rows = [];
    private readonly StackPanel _inputs = new();
    private ConvertPreset _preset;
    private string _folder;
    private IReadOnlyList<ConvertItem> _plan = [];
    private bool _done;

    private List<ConvertPreset> Own => ConvertPreset.Read(Model.Settings.ConvertPresets);
    private IEnumerable<ConvertPreset> All => [.. Own, .. ConvertPreset.Usual.Where(u => Own.All(o => o.Name != u.Name))];

    /// <param name="rip">Set for songs on a CD, which are then read with care.</param>
    public ConvertDialog(MainViewModel model, IReadOnlyList<Track> songs, RipReport? rip = null) : base(model, rip is null ? Tr("转换格式", "Convert") : Tr("抓取 CD", "Rip CD"), 860, 620)
    {
        (_songs, _rip) = (songs, rip);
        _preset = All.FirstOrDefault(p => p.Name == model.Settings.ConvertPreset) ?? All.First();
        _folder = model.Settings.ConvertFolder.Length > 0 ? model.Settings.ConvertFolder : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Old Player");
        var table = Table((Tr("歌曲", "Song"), nameof(Line.From), 250), (Tr("新文件", "New file"), nameof(Line.To), 340), (Tr("状态", "Status"), nameof(Line.State), 200));
        table.ItemsSource = _rows;
        Compose(_inputs, table, Button(Tr("开始", "Start"), () => _ = Start()));
        Build();
    }

    private void Set(ConvertPreset p, bool rebuild = false)
    {
        _preset = p;
        if (rebuild) Build(); else Preview();
    }

    private void Build()
    {
        var f = _preset.Format;
        _inputs.Children.Clear();
        var preset = Pick(All.Select(p => (p.Name, p)), _preset, 170, p => { Model.Settings.ConvertPreset = p.Name; Set(p, true); });
        var forget = Button(Tr("删除", "Delete"), () => { Model.Settings.ConvertPresets = ConvertPreset.Write(Own.Where(p => p.Name != _preset.Name)); Model.Settings.Save(); Set(All.First(), true); });
        forget.IsEnabled = Own.Any(p => p.Name == _preset.Name); // the ones that come with the player stay
        _inputs.Children.Add(Row(Text(Tr("预设", "Preset"), 60), preset, Button(Tr("保存为…", "Save as…"), Save), forget));

        var quality = Pick(AudioFormats.QualitiesOf(f).Select(q => (QualityName(q), q)), AudioFormats.QualityOf(f, _preset.Quality), 170, q => Set(_preset with { Quality = q }));
        quality.IsEnabled = AudioFormats.QualitiesOf(f).Count > 1;
        var bits = Pick([(Tr("位深同原文件", "Source bit depth"), 0), .. AudioFormats.BitsOf(f).Select(b => (b == 32 ? Tr("32 位浮点", "32-bit float") : Tr($"{b} 位", $"{b}-bit"), b))], _preset.Bits, 130, b => Set(_preset with { Bits = b }));
        bits.IsEnabled = AudioFormats.IsLossless(f);
        _inputs.Children.Add(Row(Text(Tr("格式", "Format"), 60),
            Pick(Enum.GetValues<AudioFormat>().Select(x => (AudioFormats.NameOf(x), x)), f, 110, x => Set(_preset with { Format = x, Quality = "", Bits = AudioFormats.BitsOf(x).Contains(_preset.Bits) ? _preset.Bits : 0 }, true)),
            quality, bits,
            Pick([(Tr("采样率同原文件", "Source sample rate"), 0), .. new[] { 44100, 48000, 88200, 96000, 176400, 192000 }.Where(r => AudioFormats.FitRate(f, r) == r).Select(r => ($"{r / 1000.0:0.#} kHz", r))], _preset.Rate, 140, r => Set(_preset with { Rate = r })),
            Pick([(Tr("声道同原文件", "Source channels"), 0), (Tr("立体声", "Stereo"), 2), (Tr("单声道", "Mono"), 1)], _preset.Channels, 120, c => Set(_preset with { Channels = c }))));

        _inputs.Children.Add(Row(Text("", 60), Tick(Tr("标签和歌词", "Tags and lyrics"), _preset.Tags, () => Set(_preset with { Tags = !_preset.Tags })), Tick(Tr("封面", "Cover"), _preset.Cover, () => Set(_preset with { Cover = !_preset.Cover })),
            Tick(Tr("应用当前的效果和均衡器", "Apply the effects and equalisers in use"), _preset.Effects, () => Set(_preset with { Effects = !_preset.Effects })),
            Tick(Tr("合并为一个文件，并生成 CUE", "One file for all, with a CUE sheet"), _preset.Merge, () => Set(_preset with { Merge = !_preset.Merge }, true)),
            Pick([(Tr("不改变响度", "Loudness as it is"), ReplayGainMode.Off), (Tr("按单曲调整响度", "Even out songs"), ReplayGainMode.Track), (Tr("按专辑调整响度", "Even out albums"), ReplayGainMode.Album)], _preset.Gain, 150, g => Set(_preset with { Gain = g }))));

        var folder = Box(_folder);
        folder.TextChanged += (_, _) => { _folder = folder.Text.Trim(); Preview(); };
        _inputs.Children.Add(Wide(Text(Tr("保存到", "Save in"), 60), folder, Button(Tr("浏览…", "Browse…"), () => { if (AskFolder(this, _folder) is { } to) folder.Text = to; })));
        var pattern = Box(_preset.Pattern);
        pattern.IsEnabled = !_preset.Merge;
        pattern.ToolTip = Tr("标题格式。“/”分出文件夹，例如 %album artist%/%album%/%tracknumber% %title%", "Title formatting. “/” makes folders, such as %album artist%/%album%/%tracknumber% %title%");
        pattern.TextChanged += (_, _) => Set(_preset with { Pattern = pattern.Text });
        _inputs.Children.Add(Wide(Text(Tr("文件名", "File name"), 60), pattern,
            Pick([(Tr("已有文件：跳过", "Existing files: skip"), WhenExists.Skip), (Tr("已有文件：加编号", "Existing files: number"), WhenExists.Number), (Tr("已有文件：替换", "Existing files: replace"), WhenExists.Replace)], _preset.Exists, 170, x => Set(_preset with { Exists = x }))));
        Preview();
    }

    private static string QualityName(string q) => q.Length == 0 ? "—" : q[0] switch
    {
        'L' => Tr($"压缩级别 {q[1..]}", $"Compression {q[1..]}"), 'V' => $"VBR {q}", 'Q' => Tr($"质量 {q[1..]}", $"Quality {q[1..]}"), _ => $"{q} kbps",
    };

    private void Save()
    {
        if (Prompt.Ask(this, Tr("预设名称", "Name of the preset"), _preset.Name) is not { } name) return;
        _preset = _preset with { Name = name };
        Model.Settings.ConvertPresets = ConvertPreset.Write([.. Own.Where(p => p.Name != name), _preset]);
        Model.Settings.ConvertPreset = name;
        Model.Settings.Save();
        Build();
    }

    private void Preview()
    {
        _done = false;
        _rows.Clear();
        if (_folder.Length == 0 || !Path.IsPathFullyQualified(_folder)) { _plan = []; Status = Tr("请选择保存的文件夹", "Choose a folder to save in"); return; }
        try { _plan = Converter.Plan(_songs, _preset, _folder); }
        catch (Exception e) when (e is FormatException or ArgumentException or IOException or NotSupportedException) { _plan = []; Status = e.Message; return; }
        foreach (var p in _plan) _rows.Add(new Line(_preset.Merge ? Tr($"{_songs.Count} 首歌曲", Lang.Many(_songs.Count, "song")) : $"{p.Track.DisplayTitle} – {p.Track.DisplayArtist}", Path.GetRelativePath(_folder, p.To) + (_preset.Merge ? " + .cue" : ""), p.Problem ?? (_preset.Exists == WhenExists.Replace && File.Exists(p.To) ? Tr("替换现有文件", "Replace existing file") : "")));
        var ready = _plan.Count(p => p.Problem is null);
        Status = Tr($"将生成 {ready} 个文件", $"{Lang.Many(ready, "file")} to make") + (ready < _plan.Count ? Tr($"，跳过 {_plan.Count - ready} 个", $", {_plan.Count - ready} skipped") : "");
    }

    private async Task Start()
    {
        if (_done) Preview();
        var todo = _plan.Select((item, i) => (item, row: _rows[i])).Where(x => x.item.Problem is null).ToList();
        if (todo.Count == 0) return;
        var replacing = todo.Where(x => _preset.Exists == WhenExists.Replace && File.Exists(x.item.To)).Select(x => x.item.To).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (replacing.Count > 0 && !ConfirmFiles(this, Tr("确认替换这些文件？", "Replace these files?"), replacing.ToList())) return;
        Model.Settings.ConvertFolder = _folder;
        Model.Settings.Save();
        var (preset, scene) = (_preset, Model.SceneForConverting(_rip));
        var made = new ConcurrentBag<string>();
        var failed = 0;
        var part = new double[todo.Count];
        await Work(async (progress, cancel) =>
        {
            void One((ConvertItem item, Line row) x, int i)
            {
                Ui(() => x.row.State = Tr("正在转换…", "Converting…"));
                void Report(double v) { part[i] = v; progress.Report(part.Sum() / part.Length); }
                try
                {
                    var before = (_rip?.Repeated ?? 0, _rip?.Doubtful ?? 0);
                    var sink = new Direct(Report);
                    var write = replacing.Contains(x.item.To) ? preset : preset with { Exists = WhenExists.Skip };
                    var r = write.Merge ? Converter.Merge(x.item.To, _songs, write, scene, sink, cancel) : Converter.One(x.item, write, scene, sink, cancel);
                    made.Add(r.To);
                    var state = r.Exact && _rip == null ? Tr("完成，逐位一致", "Done, bit for bit") : Tr("完成", "Done");
                    if (_rip != null && (_rip.Repeated - before.Item1, _rip.Doubtful - before.Item2) is var (again, doubt) && again > 0)
                        state += doubt > 0 ? Tr($"；{doubt} 处读取不稳定", $"; {Lang.Many(doubt, "place")} read differently every time") : Tr($"；重读 {again} 处", $"; read {Lang.Many(again, "place")} again");
                    Ui(() => x.row.State = state);
                }
                catch (OperationCanceledException) { Ui(() => x.row.State = Tr("已停止", "Stopped")); throw; }
                catch (Exception e) // whatever goes wrong with one song, the others still get their turn
                {
                    Interlocked.Increment(ref failed);
                    Report(1);
                    Ui(() => x.row.State = Why(e));
                }
            }
            // A CD has one head.
            var many = _rip != null ? 1 : Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
            await Parallel.ForEachAsync(Enumerable.Range(0, todo.Count), new ParallelOptions { MaxDegreeOfParallelism = many, CancellationToken = cancel }, (i, _) => { One(todo[i], i); return ValueTask.CompletedTask; });
        });
        _done = true;
        Status = Tr($"已生成 {made.Count} 个文件", $"Made {Lang.Many(made.Count, "file")}") + (failed > 0 ? Tr($"，{failed} 个失败", $", {failed} failed") : "");
        Model.AfterNewFiles(made);
    }

    /// <summary>Progress{T} goes through the window's queue for every call, which hundreds of thousands of calls would clog.</summary>
    private sealed class Direct(Action<double> report) : IProgress<double>
    {
        private double _last;
        public void Report(double v) { if (v - _last < 0.02 && v < 1) return; _last = v; report(v); }
    }
}
