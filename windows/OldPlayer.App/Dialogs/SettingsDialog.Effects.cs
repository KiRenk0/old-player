using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using OldPlayer.App.Controls;
using OldPlayer.Core.Audio;

namespace OldPlayer.App.Dialogs;

/// <summary>The chain of effects and its presets, and the path of the sound.</summary>
public partial class SettingsDialog
{
    private List<EffectSpec> _chain = [];
    private string _soundDevice = "";

    private void LoadEffects()
    {
        ShowEffects();
        _model.SoundSwitched += OnSoundSwitched;
        var clock = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => ShowPath(), Dispatcher);
        ShowPath();
        Closed += (_, _) => { clock.Stop(); _model.SoundSwitched -= OnSoundSwitched; Settings.Save(); };
    }

    private void ShowPath()
    {
        var text = string.Join('\n', _model.SoundPath());
        if (PathText.Text != text) PathText.Text = text;
    }

    /// <summary>A preset may have come with a device while this window is open.</summary>
    private void OnSoundSwitched()
    {
        var before = _loading;
        _loading = true;
        EqOn.IsChecked = Settings.EqEnabled;
        _faders[0].Value = ToLevel(Settings.EqPreamp);
        for (var i = 0; i < Settings.EqGains.Length; i++) _faders[i + 1].Value = ToLevel(Settings.EqGains[i]);
        PeqOn.IsChecked = Settings.ParametricEqEnabled;
        UpdatePeqStatus();
        ShowEqPresets();
        _loading = before;
        ShowEffects();
    }

    private void ShowEffects()
    {
        _chain = [.. _model.Effects];
        EffectRows.Children.Clear();
        for (var i = 0; i < _chain.Count; i++) EffectRows.Children.Add(EffectRow(i));
        AddEffect.IsEnabled = _chain.Count < EffectBook.Most;
        ShowSoundPresets();
    }

    private void Change(int at, EffectSpec to)
    {
        _chain[at] = to;
        _model.SetEffects(_chain);
        ShowSoundPresets();
    }

    /// <summary>Order and number of effects change the page as well.</summary>
    private void Rearrange(Action change)
    {
        change();
        _model.SetEffects(_chain);
        Settings.Save();
        ShowEffects();
    }

    private UIElement EffectRow(int at)
    {
        var spec = _chain[at];
        var name = spec.Kind == EffectKind.Vst3 && spec.File.Length > 0
            ? $"{EffectBook.NameOf(spec.Kind)}: {Path.GetFileNameWithoutExtension(spec.File)}"
            : EffectBook.NameOf(spec.Kind);
        var fixedKind = EffectBook.IsFixed(spec.Kind);
        var body = new StackPanel { Margin = new Thickness(22, 4, 0, 0) };

        Button Small(string text, string what, Action act, bool enabled = true)
        {
            var b = new Button { Content = text, IsEnabled = enabled, MinWidth = 30, Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(4, 0, 0, 0), ToolTip = what };
            b.SetResourceReference(StyleProperty, "GlossButton");
            AutomationProperties.SetName(b, $"{name}: {what}");
            b.Click += (_, _) => act();
            return b;
        }
        void Move(int by) => Rearrange(() => (_chain[at], _chain[at + by]) = (_chain[at + by], _chain[at]));

        var on = new CheckBox { Content = name, VerticalAlignment = VerticalAlignment.Center, IsChecked = spec.Kind switch { EffectKind.Equalizer => Settings.EqEnabled, EffectKind.Parametric => Settings.ParametricEqEnabled, _ => spec.On } };
        on.Click += (_, _) =>
        {
            var now = on.IsChecked == true;
            // The equalisers are switched where they always were.
            if (spec.Kind == EffectKind.Equalizer) EqOn.IsChecked = now;
            else if (spec.Kind == EffectKind.Parametric) PeqOn.IsChecked = now;
            else { Change(at, _chain[at] with { On = now }); body.Visibility = now ? Visibility.Visible : Visibility.Collapsed; Settings.Save(); }
            ShowSoundPresets();
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { Small("▲", Tr("上移", "Move up"), () => Move(-1), at > 0), Small("▼", Tr("下移", "Move down"), () => Move(1), at < _chain.Count - 1) },
        };
        buttons.Children.Add(fixedKind
            ? Small("…", Tr("在“均衡器”页调节", "Set it on the equaliser page"), () => Pages.SelectedIndex = 1)
            : Small("✕", Tr("移除", "Remove"), () => Rearrange(() => _chain.RemoveAt(at))));
        DockPanel.SetDock(buttons, Dock.Right);
        var rows = new StackPanel { Children = { new DockPanel { Children = { buttons, on } } } };

        if (!fixedKind)
        {
            if (spec.Kind == EffectKind.Convolution) body.Children.Add(ImpulseRow(at));
            foreach (var v in EffectBook.ValuesOf(spec.Kind)) body.Children.Add(ValueRow(at, v));
            if (spec.Kind == EffectKind.Channels) body.Children.Add(Small("L + R", Tr("合成单声道", "Make it mono"), () => Rearrange(() => _chain[at] = _chain[at].With("width", 0))));
            if (body.Children[^1] is Button mono) (mono.HorizontalAlignment, mono.Margin, mono.Content) = (HorizontalAlignment.Left, new Thickness(0, 4, 0, 2), mono.ToolTip);
            body.Visibility = spec.On ? Visibility.Visible : Visibility.Collapsed;
            rows.Children.Add(body);
        }
        var frame = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 7, 6, 7), Child = rows };
        frame.SetResourceReference(Border.BorderBrushProperty, "Pane.Line");
        return frame;
    }

    private UIElement ValueRow(int at, EffectValue v)
    {
        if (v.IsSwitch)
        {
            var box = new CheckBox { Content = v.Label, IsChecked = _chain[at][v.Name] >= 0.5, Margin = new Thickness(0, 4, 0, 4) };
            box.Click += (_, _) => { Change(at, _chain[at].With(v.Name, box.IsChecked == true ? 1 : 0)); Settings.Save(); };
            return box;
        }
        double Share(double value) => (value - v.Least) / (v.Most - v.Least);
        double Value(double share) => Math.Clamp(Math.Round((v.Least + share * (v.Most - v.Least)) / v.Step) * v.Step, v.Least, v.Most);
        string Text(double value) => $"{value:0.##} {v.Unit}".Replace(" :1", ":1").Replace(" %", "%");
        var label = new TextBlock { Text = v.Label, Width = 118, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = v.Label };
        var number = new TextBlock { Text = Text(_chain[at][v.Name]), Width = 70, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var slider = new DragSlider { Style = (Style)FindResource("SeekLine"), Value = Share(_chain[at][v.Name]), ToolTip = Tr("双击恢复默认值", "Double-click for the usual value") };
        AutomationProperties.SetName(slider, v.Label);
        slider.ValueChanged += (_, _) =>
        {
            var value = Value(slider.Value);
            number.Text = Text(value);
            Change(at, _chain[at].With(v.Name, value));
        };
        slider.MouseDoubleClick += (_, _) => slider.Value = Share(v.Usual);
        DockPanel.SetDock(number, Dock.Right);
        return new DockPanel { Height = 24, Children = { label, number, slider } };
    }

    private UIElement ImpulseRow(int at)
    {
        var file = _chain[at].File;
        var name = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = file.Length > 0 ? file : null,
            Text = file.Length == 0 ? Tr("还没有选择脉冲响应，现在不起作用", "No impulse response chosen, so it does nothing yet")
                : File.Exists(file) ? Path.GetFileName(file) : Tr($"找不到 {Path.GetFileName(file)}", $"{Path.GetFileName(file)} is missing"),
        };
        var pick = new Button { Content = Tr("选择文件…", "Choose a file…"), Margin = new Thickness(0, 0, 10, 0) };
        pick.SetResourceReference(StyleProperty, "GlossButton");
        pick.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog { Title = Tr("选择脉冲响应", "Choose an impulse response"), Filter = Tr("声音文件|*.wav;*.flac;*.aiff;*.aif|所有文件|*.*", "Sound files|*.wav;*.flac;*.aiff;*.aif|All files|*.*") };
            if (dialog.ShowDialog(this) != true) return;
            if (ImpulseFile.Read(dialog.FileName, 48000) is not { Length: > 0 }) { MessageBox.Show(this, Tr("无法读取这个文件", "This file cannot be read"), "Old Player", MessageBoxButton.OK); return; }
            Rearrange(() => _chain[at] = _chain[at] with { File = dialog.FileName });
        };
        DockPanel.SetDock(pick, Dock.Left);
        return new DockPanel { Margin = new Thickness(0, 2, 0, 6), Children = { pick, name } };
    }

    private void OnAddEffect(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = AddEffect, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        foreach (var kind in Enum.GetValues<EffectKind>().Where(k => !EffectBook.IsFixed(k)))
        {
            var item = new MenuItem { Header = EffectBook.NameOf(kind) };
            item.Click += (_, _) => Rearrange(() => _chain.Add(new EffectSpec(kind)));
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void OnManageVst3(object sender, RoutedEventArgs e)
    {
        new Vst3Dialog(_model) { Owner = this }.ShowDialog();
        ShowEffects();
    }

    // ---- presets -------------------------------------------------------------------------------

    private void ShowSoundPresets()
    {
        var before = _loading;
        _loading = true;
        var (now, all) = (_model.Sound(), _model.SoundPresets);
        var names = all.Select(p => new Choice(p.Name, p.Name)).ToList();
        SoundPresetBox.ItemsSource = names;
        SoundPresetBox.SelectedItem = names.FirstOrDefault(c => all.First(p => p.Name == (string)c.Value!).Matches(now));
        DeleteSoundPreset.IsEnabled = SoundPresetBox.SelectedItem != null;
        if (_soundDevice.Length == 0)
        {
            (_soundDevice, var device) = _model.SoundDevice();
            DeviceSoundLabel.Text = Tr($"用“{device}”播放时换用", $"When playing on “{device}”, use");
        }
        Fill(DeviceSoundBox, names.Prepend(new Choice(Tr("不自动切换", "No change"), null)), Settings.DeviceSounds.GetValueOrDefault(_soundDevice));
        DeviceSoundBox.IsEnabled = _soundDevice.Length > 0;
        _loading = before;
    }

    private void OnSoundPreset(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || SoundPresetBox.SelectedItem is not Choice { Value: string name } || _model.SoundPresets.Find(p => p.Name == name) is not { } preset) return;
        _model.UseSound(preset);
    }

    private void OnKeepSound(object sender, RoutedEventArgs e)
    {
        if (Prompt.Ask(this, Tr("音效预设的名称", "Name of the sound preset"), (SoundPresetBox.SelectedItem as Choice)?.Label ?? "") is not { } name) return;
        if (_model.SoundPresets.Any(p => p.Name == name)
            && MessageBox.Show(this, Tr($"替换已有的预设“{name}”？", $"Replace the preset “{name}”?"), "Old Player", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        _model.KeepSound(name);
        ShowSoundPresets();
    }

    private void OnDeleteSound(object sender, RoutedEventArgs e)
    {
        if (SoundPresetBox.SelectedItem is not Choice { Value: string name }) return;
        _model.DeleteSound(name);
        ShowSoundPresets();
    }

    private void OnDeviceSound(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) _model.UseSoundFor(_soundDevice, Picked<string?>(DeviceSoundBox));
    }
}
