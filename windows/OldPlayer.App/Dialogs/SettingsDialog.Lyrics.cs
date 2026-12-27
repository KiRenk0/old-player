using System.Windows;
using System.Windows.Media;
using OldPlayer.App.Views;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.App.Dialogs;

/// <summary>How lyrics look, and the ones in the taskbar.</summary>
public partial class SettingsDialog
{
    private void LoadLyricLook()
    {
        var look = _model.LyricLook;
        Fill(LyricSize, LyricMenu.Sizes.Select(s => new Choice(s == 1 ? Tr("原来的大小", "Usual size") : $"{s * 100:0}%", s)), look.Scale);
        var language = System.Windows.Markup.XmlLanguage.GetLanguage(Core.Lang.English ? "en-us" : "zh-cn");
        var fonts = Fonts.SystemFontFamilies.Select(f => new Choice(f.FamilyNames.TryGetValue(language, out var name) ? name : f.Source, f.Source)).OrderBy(c => c.Label, StringComparer.CurrentCultureIgnoreCase);
        Fill(LyricFont, fonts.Prepend(new Choice(Tr("原来的字体", "Usual font"), "")), look.Font);
        Fill(LyricSpacing, new[] { 0.5, 0.75, 1, 1.5, 2, 2.5 }.Select(s => new Choice(s == 1 ? Tr("原来的行距", "Usual spacing") : $"{s * 100:0}%", s)), look.Spacing);
        Fill(LyricAlign, [new(Tr("靠左（对唱时第二人靠右）", "Left (the second singer right)"), false), new(Tr("居中", "Centred"), true)], look.Centered);
        (LyricTranslation.IsChecked, LyricRoman.IsChecked, LyricBlur.IsChecked, LyricGlow.IsChecked) = (look.Translation, look.Roman, look.Blur, look.Glow);
        Taskbar.IsChecked = Settings.TaskbarLyrics;
        Fill(TaskbarSide, [new(Tr("任务栏左端", "Left end"), false), new(Tr("时钟旁边", "Beside the clock"), true)], Settings.TaskbarLyricsRight);
    }

    private void OnLyricLook(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _model.SetLyricLook(new LyricLook
        {
            Scale = Picked<double>(LyricSize), Font = Picked<string>(LyricFont), Spacing = Picked<double>(LyricSpacing), Centered = Picked<bool>(LyricAlign),
            Translation = LyricTranslation.IsChecked == true, Roman = LyricRoman.IsChecked == true, Blur = LyricBlur.IsChecked == true, Glow = LyricGlow.IsChecked == true,
        });
    }

    private void OnTaskbar(object sender, RoutedEventArgs e)
    {
        if (!_loading) _model.SetTaskbarLyrics(Taskbar.IsChecked == true, Picked<bool>(TaskbarSide));
    }
}
