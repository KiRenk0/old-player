using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.App.Dialogs;

/// <summary>Changes lyrics and times them along with the song. See <see cref="LyricEditor"/>.</summary>
public sealed class LyricEditorDialog : DialogWindow
{
    private readonly MainViewModel _model;
    private readonly Track _track;
    private readonly LyricEditor _edit;
    private readonly ListBox _list = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _clock = new() { VerticalAlignment = VerticalAlignment.Center, Width = 92, FontSize = 14 }, _now = new() { FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MinHeight = 28 }, _status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _text = new(), _roman = new(), _translation = new() { AcceptsReturn = true, MaxLines = 3 };
    private readonly CheckBox _second = new() { Content = Tr("第二位歌手（靠右）", "Second singer (at the right)") };
    private readonly RadioButton _byLine = new() { Content = Tr("逐行", "By line"), IsChecked = true, Margin = new Thickness(0, 0, 10, 0) }, _byWord = new() { Content = Tr("逐字", "By word") };
    private readonly Button _save, _tap, _stop, _undo;
    private readonly DispatcherTimer _timer;
    private bool _loading, _dirty;

    public LyricEditorDialog(MainViewModel model, Track track)
    {
        (_model, _track, _edit) = (model, track, model.EditLyrics());
        (Title, Width, Height, MinWidth, MinHeight) = (Tr($"编辑歌词：{track.DisplayTitle}", $"Edit lyrics: {track.DisplayTitle}"), 860, 640, 700, 480);

        Button Make(string text, string hint, Action act)
        {
            var b = new Button { Content = text, ToolTip = hint.Length > 0 ? hint : null, Margin = new Thickness(0, 0, 6, 6), Focusable = false };
            b.SetResourceReference(StyleProperty, "GlossButton");
            b.Click += (_, _) => act();
            return b;
        }
        StackPanel Row(params UIElement[] parts) { var p = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var x in parts) p.Children.Add(x); return p; }
        void Dim(TextBlock t) => t.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");

        // ---- the song and the taps
        _tap = Make(Tr("打点（空格）", "Tap (Space)"), Tr("唱到标出的这一行或这个字时按一下", "Press when the marked line or word is sung"), Tap);
        _stop = Make(Tr("唱完（E）", "End (E)"), Tr("这一行唱完了，后面是间奏", "The line has ended and a rest follows"), () => Do(e => e.Stop(NowMs)));
        _undo = Make(Tr("撤销（Ctrl+Z）", "Undo (Ctrl+Z)"), "", Undo);
        _byWord.Checked += (_, _) => { _edit.SetByWord(true); Show(); };
        _byLine.Checked += (_, _) => { _edit.SetByWord(false); Show(); };
        foreach (var r in new[] { _byLine, _byWord }) (r.Focusable, r.VerticalAlignment, r.GroupName) = (false, VerticalAlignment.Center, "how");
        var speeds = new ComboBox { Width = 74, Focusable = false, VerticalAlignment = VerticalAlignment.Center, ItemsSource = new[] { "0.5x", "0.75x", "1x" }, SelectedIndex = 2 };
        AutomationProperties.SetName(speeds, Tr("打轴时的播放速度", "Speed while timing"));
        var usual = model.Settings.Engine.PlaybackSpeed;
        speeds.SelectionChanged += (_, _) => model.Player.Apply(model.Settings.Engine with { PlaybackSpeed = new[] { 0.5, 0.75, usual }[speeds.SelectedIndex] });
        var top = new StackPanel
        {
            Children =
            {
                Row(Make(Tr("播放 / 暂停", "Play / pause"), "", TogglePlay), Make(Tr("退 3 秒", "Back 3 s"), "←", () => Jump(-3)), Make(Tr("进 3 秒", "On 3 s"), "→", () => Jump(3)), _clock,
                    new TextBlock { Text = Tr("速度", "Speed"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) }, speeds),
                Row(_tap, _stop, _undo, _byLine, _byWord), _now,
            },
        };
        _now.Margin = new Thickness(0, 4, 0, 10);

        // ---- one line
        void Field(StackPanel to, string name, TextBox box, double height = double.NaN)
        {
            box.SetResourceReference(StyleProperty, "FieldBox");
            (box.Margin, box.Height, box.TextWrapping) = (new Thickness(0, 3, 0, 9), height, double.IsNaN(height) ? TextWrapping.NoWrap : TextWrapping.Wrap);
            AutomationProperties.SetName(box, name);
            to.Children.Add(new TextBlock { Text = name });
            to.Children.Add(box);
        }
        var one = new StackPanel { Width = 270, Margin = new Thickness(16, 0, 0, 0) };
        Field(one, Tr("这一行的歌词", "Words of the line"), _text);
        Field(one, Tr("音译", "Transliteration"), _roman);
        Field(one, Tr("翻译", "Translation"), _translation, 54);
        _second.Margin = new Thickness(0, 0, 0, 10);
        one.Children.Add(_second);
        one.Children.Add(Row(Make(Tr("应用修改", "Apply"), "", ApplyFields), Make(Tr("在下面加一行", "Add a line below"), "", AddLine)));
        one.Children.Add(Row(Make("−50 ms", Tr("这一行提前", "The line earlier"), () => Move(-50)), Make("+50 ms", Tr("这一行推后", "The line later"), () => Move(50)), Make(Tr("删除", "Delete"), Tr("删除这一行", "Delete the line"), Delete)));
        one.Children.Add(Row(Make(Tr("从这里放", "Play from here"), "", PlayLine), Make(Tr("从这里打轴", "Time from here"), Tr("打点从这一行继续", "Taps go on from this line"), () => { if (_list.SelectedIndex >= 0) Do(e => e.Select(_list.SelectedIndex)); })));
        var all = new TextBlock { Text = Tr("全部歌词", "All lines"), Margin = new Thickness(0, 10, 0, 5) };
        one.Children.Add(all);
        one.Children.Add(Row(Make("−100 ms", Tr("全部提前", "All earlier"), () => Do(e => e.MoveAll(-100))), Make("+100 ms", Tr("全部推后", "All later"), () => Do(e => e.MoveAll(100))), Make(Tr("清除时间", "Clear times"), "", () => Do(e => e.Clear()))));
        one.Children.Add(Row(Make(Tr("粘贴歌词…", "Paste lyrics…"), Tr("换成另一份歌词，可以没有时间", "Other lyrics instead, with or without times"), Paste)));
        foreach (var box in new[] { _text, _roman }) box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyFields(); e.Handled = true; } };

        // ---- keeping it
        _save = Make(Tr("保存到曲库", "Save in the library"), Tr("不改动任何文件，以后优先显示", "Touches no file and is shown first from now on"), () => { Save(); });
        _save.IsEnabled = track.Id > 0;
        var tag = Make(Tr("写进歌曲标签…", "Write into the song…"), "", WriteTag);
        tag.IsEnabled = track is { IsNetwork: false, IsCue: false };
        var original = Make(Tr("恢复原来的歌词", "Original lyrics"), Tr("删除保存在曲库里的这份", "Deletes the copy in the library"), () =>
        {
            if (MessageBox.Show(this, Tr("删除你保存的歌词，恢复原来的？", "Delete the lyrics you saved and go back to the original ones?"), "Old Player", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            _dirty = false;
            _model.DropOwnLyrics(_track);
            Close();
        });
        original.Visibility = model.HasOwnLyrics(track) ? Visibility.Visible : Visibility.Collapsed;
        var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var keep = Row(_save, Make(Tr("导出 .lrc…", "Export .lrc…"), "", Export), tag, original);
        DockPanel.SetDock(keep, Dock.Left);
        bottom.Children.Add(keep);
        bottom.Children.Add(_status);
        Dim(_status);
        _status.Margin = new Thickness(8, 0, 0, 6);

        _list.SetResourceReference(StyleProperty, "PlainList");
        _list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "GlassRow");
        _list.SelectionChanged += (_, _) => { if (!_loading) ShowLine(); };
        _list.MouseDoubleClick += (_, _) => PlayLine();
        var frame = new Border { BorderThickness = new Thickness(1), Child = _list };
        frame.SetResourceReference(Border.BorderBrushProperty, "Pane.Line");
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        var side = new ScrollViewer { Content = one, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        DockPanel.SetDock(side, Dock.Right);
        Content = new DockPanel { Margin = new Thickness(18), Children = { top, bottom, side, frame } };

        PreviewKeyDown += OnKey;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Tick(), Dispatcher);
        Closing += (_, e) => e.Cancel = _dirty && MessageBox.Show(this, Tr("歌词还没有保存，要放弃修改吗？", "The lyrics are not saved. Discard the changes?"), "Old Player", MessageBoxButton.OKCancel) != MessageBoxResult.OK;
        Closed += (_, _) => { _timer.Stop(); if (speeds.SelectedIndex != 2) model.Player.Apply(model.Settings.Engine); };
        Show(true);
        Tick();
    }

    private bool IsCurrent => _model.Current is { } t && t.Id == _track.Id && t.Uri == _track.Uri;
    private int NowMs => (int)_model.Player.Position.TotalMilliseconds;
    private static string Time(int? ms) => ms is { } m ? $"{m / 60000}:{m / 1000 % 60:00}.{m / 10 % 100:00}" : "–";

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control && e.OriginalSource is not TextBox) { Undo(); e.Handled = true; return; }
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { Save(); e.Handled = true; return; }
        if (Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is TextBox) return;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Space: if (!e.IsRepeat) Tap(); break;
            case Key.E: Do(x => x.Stop(NowMs)); break;
            case Key.Back: Undo(); break;
            case Key.Left: Jump(-3); break;
            case Key.Right: Jump(3); break;
            default: e.Handled = false; break;
        }
    }

    private void Tick()
    {
        _clock.Text = IsCurrent ? Time(NowMs) : "";
        _tap.IsEnabled = _stop.IsEnabled = IsCurrent && !_model.IsStopped;
        _undo.IsEnabled = _edit.CanUndo;
        _status.Text = !IsCurrent ? Tr("现在放的是别的歌。按“播放”回到这首。", "Another song is playing. Press Play to come back to this one.")
            : _edit.Missing is var n && n > 0 && n < _edit.Lines.Count ? Tr($"还有 {n} 行没有时间，标完才能保存", $"{n} lines have no time yet; time them all before saving") : "";
    }

    private void TogglePlay()
    {
        if (!IsCurrent) _model.Player.PlayAll([_track]);
        else _model.PlayPauseCommand.Execute(null);
    }

    private void Jump(double seconds) { if (IsCurrent) _model.Player.Seek(TimeSpan.FromSeconds(Math.Max(0, _model.Player.Position.TotalSeconds + seconds))); }
    private void Tap() { if (_tap.IsEnabled) Do(e => e.Tap(NowMs)); }
    private void Undo() { if (_edit.Undo()) { _dirty = true; Show(true); } }

    private void Do(Action<LyricEditor> act)
    {
        act(_edit);
        _dirty = true;
        Show(true);
    }

    private void PlayLine()
    {
        if (_list.SelectedIndex < 0 || _edit.Lines[_list.SelectedIndex].Start is not { } start) return;
        var at = TimeSpan.FromMilliseconds(Math.Max(0, start - 300));
        if (IsCurrent && !_model.IsStopped) _model.Player.Seek(at); else _model.Player.PlayAll([_track], 0, at);
    }

    private void Move(int by) { var i = _list.SelectedIndex; if (i >= 0) { _edit.Move(i, by); _dirty = true; Show(select: i); } }
    private void Delete() { var i = _list.SelectedIndex; if (i >= 0) { _edit.Remove(i); _dirty = true; Show(select: Math.Min(i, _edit.Lines.Count - 1)); } }

    private void ApplyFields()
    {
        var i = _list.SelectedIndex;
        if (i < 0) return;
        _edit.SetText(i, _text.Text);
        _edit.SetExtras(i, _translation.Text, _roman.Text, _second.IsChecked == true);
        _dirty = true;
        Show(select: i);
    }

    private void AddLine()
    {
        if (Prompt.Ask(this, Tr("新的一行歌词", "A new line"), "") is not { } text) return;
        var at = _list.SelectedIndex + 1;
        _edit.Insert(at, text);
        _dirty = true;
        Show(select: at);
    }

    private void Paste()
    {
        var box = new TextBox { AcceptsReturn = true, Width = 480, Height = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Text = Clipboard.ContainsText() ? Clipboard.GetText() : "" };
        box.SetResourceReference(StyleProperty, "FieldBox");
        var ok = new Button { Content = Tr("使用", "Use"), Margin = new Thickness(0, 12, 8, 0) };
        var cancel = new Button { Content = Tr("取消", "Cancel"), IsCancel = true, Margin = new Thickness(0, 12, 0, 0) };
        foreach (var b in new[] { ok, cancel }) b.SetResourceReference(StyleProperty, "GlossButton");
        var window = new DialogWindow
        {
            Title = Tr("粘贴歌词，每行一句", "Paste lyrics, one line each"), Owner = this, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            Content = new StackPanel { Margin = new Thickness(18), Children = { box, new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } } } },
        };
        ok.Click += (_, _) => window.DialogResult = true;
        if (window.ShowDialog() == true && box.Text.Trim().Length > 0) Do(e => e.Replace(box.Text));
    }

    // ---- what is shown -------------------------------------------------------------------------

    private void Show(bool follow = false, int select = -1)
    {
        _loading = true;
        if (select < 0) select = follow ? Math.Min(_edit.Line, _edit.Lines.Count - 1) : _list.SelectedIndex;
        _list.Items.Clear();
        for (var i = 0; i < _edit.Lines.Count; i++)
        {
            var l = _edit.Lines[i];
            var time = new TextBlock { Text = (i == _edit.Line ? "▶ " : "") + Time(l.Start), Width = 84, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 12, 0) };
            time.SetResourceReference(TextBlock.ForegroundProperty, l.Start is null ? "Pane.Dim" : "Accent");
            var words = new TextBlock { Text = l.Text + (l.Words.Count > 1 ? "  ·" : ""), TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = l.Right ? TextAlignment.Right : TextAlignment.Left };
            var row = new DockPanel { Children = { time, words } };
            AutomationProperties.SetName(row, $"{Time(l.Start)} {l.Text}");
            _list.Items.Add(row);
        }
        _list.SelectedIndex = select;
        if (_list.SelectedItem != null) _list.ScrollIntoView(_list.Items[Math.Min(select + 3, _list.Items.Count - 1)]);
        if (_list.SelectedItem != null) _list.ScrollIntoView(_list.SelectedItem);
        _loading = false;
        ShowLine();
        ShowNow();
        Tick();
    }

    private void ShowLine()
    {
        var l = _list.SelectedIndex >= 0 ? _edit.Lines[_list.SelectedIndex] : null;
        (_text.Text, _roman.Text, _translation.Text, _second.IsChecked) = (l?.Text ?? "", l?.Roman ?? "", l?.Translation ?? "", l?.Right == true);
    }

    /// <summary>The line being timed, with the word the next tap is for.</summary>
    private void ShowNow()
    {
        _now.Inlines.Clear();
        if (_edit.Lines.Count == 0) { _now.Text = Tr("还没有歌词。点“粘贴歌词…”开始。", "No lyrics yet. Begin with “Paste lyrics…”."); return; }
        if (_edit.Line >= _edit.Lines.Count) { _now.Text = Tr("全部标完了", "All lines are timed"); return; }
        var l = _edit.Lines[_edit.Line];
        if (!_edit.ByWord) { _now.Text = l.Text; return; }
        var words = _edit.Word > 0 ? l.Words.Select(w => w.Text).ToList() : [.. new LyricLine(0, 0, l.Text, [], null).KaraokeWords().Select(w => w.Text)];
        for (var i = 0; i < words.Count; i++)
        {
            var run = new Run(words[i]);
            if (i == _edit.Word) run.TextDecorations = TextDecorations.Underline;
            if (i <= _edit.Word) run.SetResourceReference(TextElement.ForegroundProperty, i < _edit.Word ? "Pane.Dim" : "Accent");
            _now.Inlines.Add(run);
        }
    }

    // ---- keeping it ----------------------------------------------------------------------------

    private bool Ready()
    {
        if (_edit.CanSave) return true;
        MessageBox.Show(this, _edit.Lines.Count == 0 ? Tr("没有歌词可以保存", "There are no lyrics to save")
            : Tr("有些行还没有时间。请标完，或者清除全部时间，保存成不滚动的歌词。", "Some lines have no time. Time them all, or clear all times to save lyrics that do not scroll."), "Old Player");
        return false;
    }

    private void Save()
    {
        if (_track.Id <= 0 || !Ready()) return;
        _model.SaveLyrics(_track, _edit.Document());
        _dirty = false;
        Close();
    }

    private void Export()
    {
        if (!Ready()) return;
        var file = MainViewModel.LyricFile(_track);
        var folder = _track.IsNetwork ? null : System.IO.Path.GetDirectoryName(file);
        var dialog = new SaveFileDialog { Title = Tr("导出歌词", "Export lyrics"), Filter = "LRC (*.lrc)|*.lrc", FileName = System.IO.Path.GetFileName(file), InitialDirectory = folder ?? "" };
        if (dialog.ShowDialog(this) != true) return;
        _model.ExportLyrics(_track, _edit.Document(), dialog.FileName);
        _dirty = false;
    }

    private async void WriteTag()
    {
        if (!Ready() || MessageBox.Show(this, Tr("把歌词写进歌曲文件？正在播放时要先停止。", "Write the lyrics into the song file? It has to be stopped first."), "Old Player", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        if (IsCurrent) _model.Player.Stop();
        IsEnabled = false;
        // Stopping is done by the player's own thread, and lets go of the file a moment later.
        for (var i = 0; i < 40 && !_model.IsStopped; i++) await Task.Delay(50);
        await Task.Delay(200);
        var problem = await _model.TagLyricsAsync(_track, _edit.Document());
        IsEnabled = true;
        if (problem is null) _dirty = false;
        MessageBox.Show(this, problem ?? Tr("已写进歌曲文件", "Written into the song file"), "Old Player");
    }

    /// <summary>For checks without a hand: taps, or shows what it looks like by word.</summary>
    internal void Pose(string how)
    {
        if (how == "word") _byWord.IsChecked = true;
        else if (how == "tap") Tap();
    }
}
