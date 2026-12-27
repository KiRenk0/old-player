using System.IO;
using System.Windows.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Dialogs;

/// <summary>Decodes songs from end to end and lists the ones that are damaged.</summary>
public sealed class CheckDialog : ToolDialog
{
    private sealed record Line(string Song, string Verdict, string Detail, Track Track, bool Bad);
    private readonly List<Line> _lines = [];
    private readonly ListView _table = Table((Tr("文件", "File"), nameof(Line.Song), 330), (Tr("结果", "Result"), nameof(Line.Verdict), 90), (Tr("说明", "Detail"), nameof(Line.Detail), 280));
    private readonly CheckBox _onlyBad;

    public CheckDialog(MainViewModel model, IReadOnlyList<Track> songs) : base(model, Tr("检查文件完整性", "Check files"), 780, 520)
    {
        var files = songs.Where(t => !t.IsNetwork).DistinctBy(t => t.Uri, StringComparer.OrdinalIgnoreCase).ToList();
        _onlyBad = Tick(Tr("只显示有问题的", "Only those with problems"), false, Refresh);
        Compose(Stack(Hint(Tr("完整解码每个文件，不改动它们。FLAC 还会核对文件内的 MD5；其他格式只能发现无法解码或缺失的部分。", "Decodes every file completely and changes none. FLAC files are also compared with the MD5 inside them; in other formats only parts that do not decode or are missing can be found.")), Row(_onlyBad)),
            _table, Button(Tr("开始", "Start"), () => _ = Run(files)));
        _table.MouseDoubleClick += (_, _) => { if (_table.SelectedItem is Line l) Model.Player.PlayAll([l.Track]); };
        Status = Tr($"{files.Count} 个文件", Lang.Many(files.Count, "file"));
    }

    private void Refresh() => _table.ItemsSource = _lines.Where(l => l.Bad || _onlyBad.IsChecked != true).ToList();

    private async Task Run(List<Track> files)
    {
        _lines.Clear();
        Refresh();
        var done = 0;
        await Work((progress, cancel) => Parallel.ForEachAsync(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 8), CancellationToken = cancel }, (t, stop) =>
        {
            var r = FileCheck.Run(() => new FFmpegDecoder(t.Uri, false, true), null, stop);
            var line = new Line(Path.GetFileName(t.Uri), r.Verdict switch { CheckVerdict.Good => Tr("完好", "Good"), CheckVerdict.Damaged => Tr("损坏", "Damaged"), CheckVerdict.Short => Tr("不完整", "Cut short"), _ => Tr("无法读取", "Unreadable") }, r.Detail, t, r.Verdict != CheckVerdict.Good);
            var n = Interlocked.Increment(ref done);
            progress.Report(n / (double)files.Count);
            Ui(() =>
            {
                _lines.Add(line);
                if (_lines.Count % 20 == 0 || _lines.Count == files.Count || line.Bad) Refresh();
            });
            return ValueTask.CompletedTask;
        }));
        Ui(() =>
        {
            Refresh();
            var bad = _lines.Count(l => l.Bad);
            Status = Tr($"已检查 {_lines.Count} 个文件，", $"Checked {Lang.Many(_lines.Count, "file")}, ") + (bad == 0 ? Tr("没有发现问题", "no problems") : Tr($"{bad} 个有问题", $"{bad} with problems"));
        });
    }
}
