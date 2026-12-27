using System.Windows;
using System.Windows.Controls;
using OldPlayer.App.Dialogs;
using OldPlayer.App.ViewModels;

namespace OldPlayer.App.Views;

/// <summary>What can be done with the lyrics: in the main menu, and with the right button on them.</summary>
public static class LyricMenu
{
    public static ContextMenu Build(Window? owner, MainViewModel model)
    {
        var menu = new ContextMenu();
        MenuItem Item(string text, Action action, bool on = false, bool enabled = true)
        {
            var item = new MenuItem { Header = text, IsChecked = on, IsEnabled = enabled };
            item.Click += (_, _) => action();
            return item;
        }
        MenuItem Sub(string text, params MenuItem[] items)
        {
            var sub = new MenuItem { Header = text };
            foreach (var i in items) sub.Items.Add(i);
            return sub;
        }
        var (look, settings) = (model.LyricLook, model.Settings);
        var song = model.Current;
        menu.Items.Add(Item(Tr("编辑和打轴…", "Edit and time…"), () => new LyricEditorDialog(model, song!) { Owner = owner }.ShowDialog(), enabled: song != null));
        menu.Items.Add(Item(Tr("做成分享图…", "Make a picture to share…"), () => new LyricCardDialog(model, song!) { Owner = owner }.ShowDialog(), enabled: model.Lyrics.Lines.Count > 0));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Tr("显示翻译", "Show translations"), () => model.SetLyricLook(look with { Translation = !look.Translation }), look.Translation));
        menu.Items.Add(Item(Tr("显示音译", "Show transliterations"), () => model.SetLyricLook(look with { Roman = !look.Roman }), look.Roman));
        menu.Items.Add(Item(Tr("居中", "Centred"), () => model.SetLyricLook(look with { Centered = !look.Centered }), look.Centered));
        menu.Items.Add(Sub(Tr("字号", "Text size"), [.. Sizes.Select(s => Item($"{s * 100:0}%", () => model.SetLyricLook(look with { Scale = s }), Math.Abs(look.Scale - s) < 0.01))]));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Tr("桌面歌词", "Desktop lyrics"), () => { settings.DesktopLyrics = !settings.DesktopLyrics; settings.Save(); DesktopLyrics.Update(model); }, settings.DesktopLyrics));
        menu.Items.Add(Item(Tr("任务栏歌词", "Taskbar lyrics"), () => model.SetTaskbarLyrics(!settings.TaskbarLyrics), settings.TaskbarLyrics));
        menu.Items.Add(Item(Tr("更多歌词设置…", "More lyric settings…"), () => new SettingsDialog { Owner = owner, StartPage = 4 }.ShowDialog()));
        return menu;
    }

    public static readonly double[] Sizes = [0.7, 0.8, 0.9, 1, 1.15, 1.3, 1.5, 1.75, 2];
}
