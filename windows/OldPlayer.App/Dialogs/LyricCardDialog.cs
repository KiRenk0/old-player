using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using OldPlayer.App.Services;
using OldPlayer.App.ViewModels;
using OldPlayer.Core.Library;
using OldPlayer.Core.Lyrics;

namespace OldPlayer.App.Dialogs;

/// <summary>Makes a picture of some lines to save or to paste elsewhere.</summary>
public sealed class LyricCardDialog : DialogWindow
{
    private const int Most = 12;
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Extended, Width = 290 };
    private readonly ComboBox _style = new() { Width = 130, SelectedIndex = 0 };
    private readonly CheckBox _extras = new() { Content = Tr("带翻译和音译", "With translation and transliteration"), IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly Image _preview = new() { Stretch = Stretch.Uniform };
    private readonly MainViewModel _model;
    private readonly Track _track;
    private readonly LyricDocument _lyrics;
    private BitmapSource? _image;

    public LyricCardDialog(MainViewModel model, Track track)
    {
        (_model, _track, _lyrics) = (model, track, model.Lyrics);
        (Title, Width, Height, MinWidth, MinHeight) = (Tr("歌词分享图", "Lyrics as a picture"), 860, 620, 660, 420);
        _list.SetResourceReference(StyleProperty, "PlainList");
        _list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "GlassRow");
        foreach (var l in _lyrics.Lines) _list.Items.Add(new TextBlock { Text = l.Text, TextTrimming = TextTrimming.CharacterEllipsis });
        // From the line being sung on.
        var first = _lyrics.Synced ? Math.Max(0, _lyrics.IndexAt(model.LyricMs)) : 0;
        for (var i = first; i < Math.Min(first + 4, _list.Items.Count); i++) _list.SelectedItems.Add(_list.Items[i]);
        _style.ItemsSource = new[] { Tr("封面", "Cover"), Tr("深色", "Dark"), Tr("浅色", "Light") };

        Button Make(string text, Action act)
        {
            var b = new Button { Content = text, Margin = new Thickness(8, 0, 0, 0) };
            b.SetResourceReference(StyleProperty, "GlossButton");
            b.Click += (_, _) => act();
            return b;
        }
        var hint = new TextBlock { Text = Tr($"按住 Ctrl 或 Shift 选几行，最多 {Most} 行", $"Hold Ctrl or Shift to choose lines, {Most} at the most"), Margin = new Thickness(0, 0, 0, 8), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Width = 290 };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Pane.Dim");
        DockPanel.SetDock(hint, Dock.Top);
        var left = new DockPanel { Children = { hint, _list } };
        var bar = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        _extras.Margin = new Thickness(14, 0, 0, 0);
        foreach (var x in new UIElement[] { _style, _extras }) { DockPanel.SetDock(x, Dock.Left); bar.Children.Add(x); }
        foreach (var b in new[] { Make(Tr("保存…", "Save…"), Save), Make(Tr("复制", "Copy"), () => { if (_image != null) Clipboard.SetImage(_image); }) }) { DockPanel.SetDock(b, Dock.Right); bar.Children.Add(b); }
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(left, Dock.Left);
        _preview.Margin = new Thickness(16, 0, 0, 0);
        Content = new DockPanel { Margin = new Thickness(18), Children = { bar, left, _preview } };

        _list.SelectionChanged += (_, _) => Draw();
        _style.SelectionChanged += (_, _) => Draw();
        _extras.Click += (_, _) => Draw();
        Draw();
    }

    private void Draw()
    {
        var chosen = _lyrics.Lines.Where((_, i) => _list.SelectedItems.Contains(_list.Items[i])).Where(l => l.Text.Length > 0).Take(Most).ToList();
        if (chosen.Count == 0) { _preview.Source = _image = null; return; }
        var look = _extras.IsChecked == true ? _model.LyricLook with { Translation = true, Roman = true } : _model.LyricLook with { Translation = false, Roman = false };
        _preview.Source = _image = LyricCardRenderer.Render(_track, _model.Cover, _model.Backdrop, chosen, (CardStyle)_style.SelectedIndex, look);
    }

    private void Save()
    {
        if (_image is null) return;
        var name = string.Concat($"{_track.DisplayTitle} - {_track.DisplayArtist}".Split(System.IO.Path.GetInvalidFileNameChars()));
        var dialog = new SaveFileDialog { Title = Tr("保存图片", "Save the picture"), Filter = "PNG (*.png)|*.png", FileName = name + ".png" };
        if (dialog.ShowDialog(this) == true) YearReportRenderer.SavePng(_image, dialog.FileName);
    }
}
