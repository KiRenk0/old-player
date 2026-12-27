using System.IO;
using System.Windows;
using System.Windows.Controls;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Dialogs;

/// <summary>Changes the tags of many files by steps: setting, replacing, numbering, reading them out of file names.</summary>
public sealed class TagToolsDialog : ToolDialog
{
    private sealed record Line(string Song, string Field, string Old, string New);

    private static List<(Track File, Dictionary<string, string> Tags)> _undo = [];
    private readonly StackPanel _steps = new();
    private readonly ListView _table;
    private readonly ComboBox _scripts = new() { Width = 170, Margin = new Thickness(0, 0, 8, 0) };
    private List<Track> _files;
    private List<TagStep> _script = [new(TagAction.Trim, "*")];
    private IReadOnlyList<TagChange> _changes = [];

    private static (string Label, TagAction Do)[] Actions =>
    [
        (Tr("设为", "Set"), TagAction.Set), (Tr("从文件名读取", "Read from file name"), TagAction.Guess), (Tr("替换文字", "Replace text"), TagAction.Replace), (Tr("自动编号", "Number"), TagAction.Number),
        (Tr("改大小写", "Change case"), TagAction.Case), (Tr("整理空格", "Tidy spaces"), TagAction.Trim), (Tr("删除字段", "Remove field"), TagAction.Remove), (Tr("只保留这些字段", "Keep only these fields"), TagAction.Keep),
    ];

    public TagToolsDialog(MainViewModel model, IReadOnlyList<Track> files) : base(model, Tr("批量处理标签", "Batch tag tools"), 900, 620)
    {
        _files = [.. files.DistinctBy(t => t.Uri, StringComparer.OrdinalIgnoreCase)];
        _table = Table((Tr("文件", "File"), nameof(Line.Song), 250), (Tr("字段", "Field"), nameof(Line.Field), 130), (Tr("现在", "Now"), nameof(Line.Old), 220), (Tr("改为", "Becomes"), nameof(Line.New), 220));
        _scripts.SelectionChanged += (_, _) => { if (_scripts.SelectedItem is string name && Model.Settings.TagScripts.TryGetValue(name, out var json)) { _script = TagScript.Read(json); Build(); } };
        var top = Stack(
            Row(Text(Tr("脚本", "Script")), _scripts, Button(Tr("保存为…", "Save as…"), Save), Button(Tr("删除", "Delete"), Forget)),
            new ScrollViewer { MaxHeight = 190, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _steps },
            Row(Button(Tr("添加步骤", "Add a step"), () => { _script.Add(new TagStep(TagAction.Set, "TITLE", "%title%")); Build(); })));
        Compose(top, _table, Button(Tr("撤销上次", "Undo last"), () => _ = Undo()), Button(Tr("写入文件", "Write to files"), () => _ = Apply()));
        ListScripts(null);
        Build();
    }

    private void ListScripts(string? now) => (_scripts.ItemsSource, _scripts.SelectedItem) = (Model.Settings.TagScripts.Keys.Order(StringComparer.CurrentCultureIgnoreCase).ToList(), now);

    private void Save()
    {
        if (Prompt.Ask(this, Tr("脚本名称", "Name of the script"), _scripts.SelectedItem as string ?? "") is not { } name) return;
        Model.Settings.TagScripts[name] = TagScript.Write(_script);
        Model.Settings.Save();
        ListScripts(name);
    }

    private void Forget()
    {
        if (_scripts.SelectedItem is not string name) return;
        Model.Settings.TagScripts.Remove(name);
        Model.Settings.Save();
        ListScripts(null);
    }

    private void Build()
    {
        _steps.Children.Clear();
        for (var n = 0; n < _script.Count; n++)
        {
            var i = n;
            var step = _script[i];
            void Set(TagStep s, bool rebuild = false) { _script[i] = s; if (rebuild) Build(); else Preview(); }
            var parts = new List<UIElement> { Text($"{i + 1}.", 20), Pick(Actions, step.Do, 150, d => Set(new TagStep(d, d is TagAction.Trim or TagAction.Case or TagAction.Replace ? "*" : d is TagAction.Number ? "TRACKNUMBER" : step.Field is "*" ? "TITLE" : step.Field,
                d switch { TagAction.Guess => "%artist% - %title%", TagAction.Number => "1", TagAction.Set => "%title%", TagAction.Keep => "TITLE; ARTIST; ALBUM; ALBUMARTIST; TRACKNUMBER; DISCNUMBER; DATE; GENRE", _ => "" }, d == TagAction.Case ? "title" : d == TagAction.Number ? "album" : ""), true)) };
            TextBox Word(string text, double width, Func<string, TagStep> change, string tip)
            {
                var box = Box(text, width);
                box.ToolTip = tip;
                box.TextChanged += (_, _) => Set(change(box.Text));
                return box;
            }
            void Field(bool all)
            {
                var box = new ComboBox { IsEditable = true, Text = step.Field, Width = 150, Margin = new Thickness(0, 0, 8, 0), ItemsSource = all ? ["*", .. TagFields.Known] : TagFields.Known, ToolTip = all ? Tr("字段名；* 表示全部字段", "Name of a field; * means all of them") : Tr("字段名，可以自己起", "Name of a field; you can make up your own") };
                box.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Set(_script[i] with { Field = box.Text })));
                parts.Add(box);
            }
            switch (step.Do)
            {
                case TagAction.Set: Field(false); parts.Add(Text("=")); parts.Add(Word(step.Text, 330, t => _script[i] with { Text = t }, Tr("标题格式，例如 $caps(%title%)", "Title formatting, such as $caps(%title%)"))); break;
                case TagAction.Guess: parts.Add(Word(step.Text, 420, t => _script[i] with { Text = t }, Tr("例如 %artist%/%album%/%tracknumber% - %title%；不要的部分写 %dummy%", "Such as %artist%/%album%/%tracknumber% - %title%; write %dummy% for parts to leave out"))); break;
                case TagAction.Replace:
                    Field(true);
                    parts.Add(Word(step.Text, 150, t => _script[i] with { Text = t }, Tr("查找", "Find")));
                    parts.Add(Text("→"));
                    parts.Add(Word(step.With, 150, t => _script[i] with { With = t }, Tr("替换为；留空就是删除", "Replace with; nothing removes it")));
                    break;
                case TagAction.Number:
                    Field(false);
                    parts.Add(Text(Tr("从", "from")));
                    parts.Add(Word(step.Text, 50, t => _script[i] with { Text = t }, Tr("第一个数", "First number")));
                    parts.Add(Pick([(Tr("连续编号", "All in one go"), ""), (Tr("每张专辑重新开始", "Afresh for each album"), "album"), (Tr("每张碟重新开始", "Afresh for each disc"), "disc")], step.With, 170, w => Set(_script[i] with { With = w })));
                    break;
                case TagAction.Case:
                    Field(true);
                    parts.Add(Pick([(Tr("每个词首字母大写", "Every Word"), "title"), (Tr("只有第一个字母大写", "First letter only"), "first"), (Tr("全部大写", "ALL CAPITALS"), "upper"), (Tr("全部小写", "all small"), "lower")], step.With, 170, w => Set(_script[i] with { With = w })));
                    break;
                case TagAction.Keep: parts.Add(Word(step.Text, 420, t => _script[i] with { Text = t }, Tr("用分号隔开", "Separated by semicolons"))); break;
                default: Field(true); break;
            }
            var up = Button("↑", () => { if (i > 0) { (_script[i - 1], _script[i]) = (_script[i], _script[i - 1]); Build(); } });
            var gone = Button("×", () => { _script.RemoveAt(i); Build(); });
            (up.MinWidth, gone.MinWidth, up.ToolTip, gone.ToolTip) = (0, 0, Tr("上移", "Move up"), Tr("删除这一步", "Remove this step"));
            (up.Margin, gone.Margin) = (new Thickness(0, 0, 4, 0), new Thickness());
            _steps.Children.Add(Row([.. parts, up, gone]));
        }
        Preview();
    }

    private void Preview()
    {
        try { _changes = TagScript.Run(_files, _script); }
        catch (FormatException e) { (_changes, _table.ItemsSource, Status) = ([], null, e.Message); return; }
        _table.ItemsSource = _changes.Select(c => new Line(Path.GetFileName(c.Track.Uri), c.Field, c.Old, c.New.Length > 0 ? c.New : Tr("（删除）", "(removed)"))).ToList();
        var songs = _changes.Select(c => c.Track.Uri).Distinct().Count();
        Status = songs == 0 ? Tr("没有需要改动的标签", "No tags would change") : Tr($"{songs} 个文件，{_changes.Count} 处改动", $"{Lang.Many(_changes.Count, "change")} in {Lang.Many(songs, "file")}");
    }

    private Task Apply() => Write([.. _changes.GroupBy(c => c.Track).Select(g => (g.Key, g.ToDictionary(c => c.Field, c => c.New)))],
        _changes.GroupBy(c => c.Track.Uri).ToDictionary(g => g.Key, g => g.ToDictionary(c => c.Field, c => c.Old)));
    private Task Undo() => Write(_undo, null);

    private async Task Write(List<(Track File, Dictionary<string, string> Tags)> edits, Dictionary<string, Dictionary<string, string>>? back)
    {
        if (edits.Count == 0) return;
        var written = new HashSet<string>();
        var undo = new List<(Track, Dictionary<string, string>)>();
        var problems = new List<string>();
        await Work((progress, cancel) =>
        {
            for (var i = 0; i < edits.Count && !cancel.IsCancellationRequested; i++)
            {
                var (track, tags) = edits[i];
                try
                {
                    TagService.Write(track.Uri, TagEdit.From(tags), track);
                    written.Add(track.Uri);
                    if (back != null) undo.Add((TagService.Read(track.Uri), back[track.Uri]));
                }
                catch (Exception e) { problems.Add($"{Path.GetFileName(track.Uri)}: {Why(e)}"); }
                progress.Report((i + 1.0) / edits.Count);
            }
            return Task.CompletedTask;
        });
        if (written.Count > 0) _undo = back == null ? [.. edits.Where(e => !written.Contains(e.File.Uri))] : undo;
        if (written.Count > 0) Model.AfterTagEdit(written);
        var fresh = Model.EveryTrack.ToDictionary(t => t.Id);
        _files = [.. _files.Select(t => fresh.GetValueOrDefault(t.Id, t))];
        Preview();
        Status = Tr($"已写入 {written.Count} 个文件", $"Wrote {Lang.Many(written.Count, "file")}") + (problems.Count > 0 ? Tr($"；{problems.Count} 个没有改动：{problems[0]}", $"; {problems.Count} left alone: {problems[0]}") : "");
    }
}
