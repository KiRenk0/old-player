using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using OldPlayer.Core;

namespace OldPlayer.App.Dialogs;

public partial class SettingsDialog
{
    private void LoadAppearance()
    {
        if (MeterModeBox is null) return;
        Fill(MeterModeBox, [
            new(Tr("关闭", "Off"), MeterMode.Off),
            new(Tr("VU 与峰值表", "VU & Peak"), MeterMode.VuPeak),
            new(Tr("频谱", "Spectrum"), MeterMode.Spectrum),
            new(Tr("声谱图", "Spectrogram"), MeterMode.Spectrogram),
            new(Tr("全部显示", "All meters"), MeterMode.All),
        ], _model.MeterMode);
        WaveformSeekCheck.IsChecked = _model.WaveformSeek;
        var look = _model.Look;
        CoverColorCheck.IsChecked = look.CoverColor;
        DarkModeCheck.IsChecked = look.DarkMode;
        ImmersiveCheck.IsChecked = look.ImmersiveMode;
        LowSpecCheck.IsChecked = look.LowSpecMode;
        BgPathText.Text = string.IsNullOrEmpty(look.BackgroundPath) ? Tr("未设置", "None") : System.IO.Path.GetFileName(look.BackgroundPath);
        BgOpacitySlider.Value = look.BackgroundOpacity;
        BgBlurSlider.Value = look.BackgroundBlur;
        TaskbarPlayerCheck.IsChecked = Settings.TaskbarPlayer;
        TaskbarPlayerRightCheck.IsChecked = Settings.TaskbarPlayerRight;

        var fonts = new List<Choice> { new(Tr("默认（随皮肤）", "Default (skin)"), "") };
        foreach (var ff in Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
            fonts.Add(new Choice(ff, ff));
        Fill(CustomFontBox, fonts, look.CustomFont);
    }

    private void OnAppearanceChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || MeterModeBox?.SelectedItem == null || CustomFontBox?.SelectedItem == null) return;
        _model.SetMeterMode(Picked<MeterMode>(MeterModeBox));
        _model.SetWaveformSeek(WaveformSeekCheck.IsChecked == true);
        _model.UpdateLook(_model.Look with
        {
            CoverColor = CoverColorCheck.IsChecked == true,
            DarkMode = DarkModeCheck.IsChecked == true,
            ImmersiveMode = ImmersiveCheck.IsChecked == true,
            LowSpecMode = LowSpecCheck.IsChecked == true,
            CustomFont = Picked<string>(CustomFontBox),
            BackgroundOpacity = BgOpacitySlider.Value,
            BackgroundBlur = BgBlurSlider.Value,
        });
        _model.SetTaskbarPlayer(TaskbarPlayerCheck.IsChecked == true, TaskbarPlayerRightCheck.IsChecked == true);
    }

    private void OnPickBackground(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = Tr("图片|*.png;*.jpg;*.jpeg;*.webp;*.bmp|所有文件|*.*", "Images|*.png;*.jpg;*.jpeg;*.webp;*.bmp|All files|*.*") };
        if (dlg.ShowDialog(this) != true) return;
        _model.UpdateLook(_model.Look with { BackgroundPath = dlg.FileName });
        BgPathText.Text = System.IO.Path.GetFileName(dlg.FileName);
    }

    private void OnClearBackground(object sender, RoutedEventArgs e)
    {
        _model.UpdateLook(_model.Look with { BackgroundPath = "" });
        BgPathText.Text = Tr("未设置", "None");
    }

    private void OnEditWmpLayout(object sender, RoutedEventArgs e) => new WmpLayoutDialog(_model) { Owner = this }.ShowDialog();
    private void OnOpenPalette(object sender, RoutedEventArgs e) => new CommandPaletteDialog(_model, Owner).ShowDialog();
}
