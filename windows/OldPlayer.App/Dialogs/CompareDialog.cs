using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using OldPlayer.App.Services;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;

namespace OldPlayer.App.Dialogs;

/// <summary>Two songs side by side: whether they are the same bit for bit, and whether anybody can hear a difference.</summary>
public sealed class CompareDialog : ToolDialog
{
    private readonly Track _a, _b;
    private readonly TextBlock _bits = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) }, _score = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Slider _start = new() { Width = 260, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _place = Text("0:00", 50);
    private readonly CheckBox _even, _show;
    private readonly Button _playA, _playB, _playX;
    private readonly StackPanel _answers;
    private TwoSongs? _sound;
    private AbxTest _test = NewTest();
    private static AbxTest NewTest() => new(() => RandomNumberGenerator.GetInt32(2) == 0);

    public CompareDialog(MainViewModel model, Track a, Track b) : base(model, Tr("比较两首歌曲", "Compare two songs"), 640, 520)
    {
        (_a, _b) = (a, b);
        TextBlock Head(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 6) };
        static string About(Track t) => $"{t.DisplayTitle} – {t.DisplayArtist}  ({string.Join(" · ", new[] { t.Codec, t.BitDepth > 0 ? $"{t.BitDepth} bit" : "", t.SampleRate > 0 ? $"{t.SampleRate / 1000.0:0.#} kHz" : "", t.BitRate > 0 ? $"{t.BitRate} kbps" : "" }.Where(s => s.Length > 0))})";
        _start.Maximum = Math.Max(0, Math.Min(a.DurationMs, b.DurationMs) / 1000.0 - 5);
        _start.ValueChanged += (_, _) => { _place.Text = Track.Format(TimeSpan.FromSeconds(_start.Value)); Silence(); };
        _even = Tick(Tr("让两首一样响", "Make both equally loud"), true, Silence, Tr("响一点的总会显得更好听", "The louder one always seems the better one"));
        _show = Tick(Tr("显示成绩", "Show the score"), false, Score, Tr("看着成绩做测试会影响判断，建议做完再看", "Seeing the score while testing sways the answers; better look at the end"));
        (_playA, _playB, _playX) = (Button("A", () => Hear(0)), Button("B", () => Hear(1)), Button("X", () => Hear(2)));
        _answers = new StackPanel { Orientation = Orientation.Horizontal, Children = { Button(Tr("X 就是 A", "X is A"), () => Answer(true)), Button(Tr("X 就是 B", "X is B"), () => Answer(false)) } };
        var top = Stack(new TextBlock { Text = "A   " + About(a), TextTrimming = TextTrimming.CharacterEllipsis }, new TextBlock { Text = "B   " + About(b), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0) },
            Head(Tr("逐位比较", "Bit for bit")), Row(Button(Tr("开始比较", "Compare"), () => _ = Bits())), _bits,
            Head(Tr("盲听测试 (ABX)", "Blind test (ABX)")),
            Hint(Tr("X 随机是 A 或 B。随时切换着听，再判断 X 是哪一个，至少做 10 轮。靠猜的机会低于 5% 时，才能说确实听得出区别。", "X is A or B, by chance. Switch between them as you like and say which one it is, for ten rounds or more. Only when guessing would do as well less than 5% of the time is there a difference you can hear.")),
            Row(Text(Tr("从这里开始", "Start at")), _start, _place, _even), Row(_playA, _playB, _playX, Button(Tr("停止", "Stop"), Silence)), Row(_answers, _show, Button(Tr("重新开始", "Start over"), () => { Silence(); _test = NewTest(); Score(); })), _score);
        Compose(top, new Border());
        _answers.IsEnabled = false;
        Closed += (_, _) => Silence();
        Score();
    }

    private async Task Bits()
    {
        Silence();
        _bits.Text = Status = "";
        CompareResult? r = null;
        await Work((progress, cancel) => { r = BitCompare.Run(() => Model.OpenSong(_a), () => Model.OpenSong(_b), progress, cancel, _a, _b); return Task.CompletedTask; });
        if (r is null) return;
        _bits.Text = r.Problem ?? (r.Same ? Tr($"完全相同：{r.Compared:N0} 个采样逐一相等。", $"Identical: all {r.Compared:N0} samples are the same.")
            : r.SameMusic ? Tr("声音相同，", "The music is the same, ") + (r.Offset != 0 ? Tr($"但 B 比 A {(r.Offset > 0 ? "晚" : "早")}开始 {Math.Abs(r.Offset)} 个采样。", $"but B starts {Math.Abs(r.Offset)} samples {(r.Offset > 0 ? "later" : "earlier")} than A.") : Tr($"但长度不同：{r.FramesA:N0} 和 {r.FramesB:N0} 个采样。", $"but the lengths differ: {r.FramesA:N0} and {r.FramesB:N0} samples."))
            : Tr($"不同：{r.Compared:N0} 个采样里有 {r.Different:N0} 个不相等，第一处在 {Track.Format(TimeSpan.FromSeconds(r.FirstAt ?? 0))}，最大相差 {20 * Math.Log10(Math.Max(r.Peak, 1e-9)):0.0} dBFS。", $"Different: {r.Different:N0} of {r.Compared:N0} samples, first at {Track.Format(TimeSpan.FromSeconds(r.FirstAt ?? 0))}, by up to {20 * Math.Log10(Math.Max(r.Peak, 1e-9)):0.0} dBFS."));
    }

    private void Silence() { _answers.IsEnabled = false; _sound?.Dispose(); _sound = null; Mark(-1); }

    private void Mark(int which) { foreach (var (b, i) in new[] { (_playA, 0), (_playB, 1), (_playX, 2) }) b.FontWeight = i == which ? FontWeights.Bold : FontWeights.Normal; }

    private async void Hear(int which)
    {
        if (_sound is null)
        {
            if (Model.IsPlaying) Model.PlayPauseCommand.Execute(null);
            var (start, even) = (TimeSpan.FromSeconds(_start.Value), _even.IsChecked == true);
            TwoSongs? made = null;
            await Work((_, cancel) =>
            {
                using var a = Model.OpenSong(_a);
                using var b = Model.OpenSong(_b);
                var sample = new TwoSongs(a, b, _a, _b, start, 20, even, Model.Player.Engine.Loudness, cancel);
                if (cancel.IsCancellationRequested) sample.Dispose(); else made = sample;
                return Task.CompletedTask;
            });
            if (made is null) return;
            if (!IsVisible) { made.Dispose(); return; }
            _sound = made;
            _sound.PlaysB = which == 1 || which == 2 && !_test.XIsA;
            try { _sound.Play(); }
            catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException or NAudio.MmException) { Silence(); Status = e.Message; return; }
        }
        else _sound.PlaysB = which == 1 || which == 2 && !_test.XIsA;
        if (which == 2) _answers.IsEnabled = true;
        Mark(which);
    }

    private void Answer(bool saysA)
    {
        _answers.IsEnabled = false;
        _test.Answer(saysA);
        // The new X must not give itself away by staying on or changing over.
        if (_sound != null) _sound.PlaysB = false;
        Mark(_sound is null ? -1 : 0);
        Score();
    }

    private void Score() => _score.Text = _test.Rounds == 0 ? Tr("还没有开始", "Not started yet") : Tr($"第 {_test.Rounds} 轮完成", $"{Lang.Many(_test.Rounds, "round")} done")
        + (_show.IsChecked != true ? "" : Tr($"，答对 {_test.Right} 轮。全靠猜也能这样的机会：{_test.Chance:0.0%}", $", {_test.Right} right. Somebody who only guesses does as well {_test.Chance:0.0%} of the time"));
}
