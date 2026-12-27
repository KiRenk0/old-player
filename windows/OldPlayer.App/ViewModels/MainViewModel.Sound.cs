using OldPlayer.Core;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;

namespace OldPlayer.App.ViewModels;

/// <summary>Effects and their presets, repeated passages, bookmarks and where the sound goes.</summary>
public sealed partial class MainViewModel
{
    private void StartSound()
    {
        Player.Remember = Settings.RememberPlaces;
        Player.FollowCursor = Settings.FollowCursor;
        Player.SetEffects(EffectBook.Read(Settings.Effects));
        Player.Engine.DeviceOpened += id => _ui.BeginInvoke(() => OnDevice(id));
        Player.TrackChanged += _ => _loopFrom = null;
    }

    // ---- effects and presets -------------------------------------------------------------------

    public IReadOnlyList<EffectSpec> Effects => EffectBook.Read(Settings.Effects);

    /// <summary>Heard at once. Saving is left to the caller, which may be a slider on the move.</summary>
    public void SetEffects(IReadOnlyList<EffectSpec> effects)
    {
        Settings.Effects = EffectBook.Write(effects);
        Player.SetEffects(effects);
    }

    public List<SoundPreset> SoundPresets => SoundPreset.Read(Settings.SoundPresets);

    public SoundPreset Sound(string name = "") => new(name, Effects, Settings.EqEnabled, Settings.EqPreamp, Settings.EqGains,
        Settings.ParametricEqEnabled, Settings.ParametricEqName, Settings.ParametricEqPreamp, Settings.ParametricEqBands);

    public void KeepSound(string name)
    {
        var all = SoundPresets;
        var at = all.FindIndex(p => p.Name == name);
        if (at >= 0) all[at] = Sound(name); else all.Add(Sound(name));
        Settings.SoundPresets = SoundPreset.Write(all);
        Settings.Save();
    }

    public void DeleteSound(string name)
    {
        Settings.SoundPresets = SoundPreset.Write(SoundPresets.Where(p => p.Name != name));
        foreach (var d in Settings.DeviceSounds.Where(d => d.Value == name).Select(d => d.Key).ToList()) Settings.DeviceSounds.Remove(d);
        Settings.Save();
    }

    public void UseSound(SoundPreset p)
    {
        (Settings.EqEnabled, Settings.EqPreamp, Settings.EqGains) = (p.EqOn, p.EqPreamp, [.. p.EqGains]);
        Player.Engine.SetEqualizer(p.EqOn, p.EqPreamp, Settings.EqGains);
        SetEffects(p.Effects);
        ApplyParametricEq(p.PeqOn, p.PeqName, p.PeqPreamp, [.. p.PeqBands]); // saves
        SoundSwitched?.Invoke();
    }

    /// <summary>A preset replaced what was set, so pages that show it have to look again.</summary>
    public event Action? SoundSwitched;

    /// <summary>The device in use, or the one that would be.</summary>
    public (string Id, string Name) SoundDevice()
    {
        try
        {
            var all = OutputFactory.ListDevices();
            var id = Player.Engine.State != PlaybackState.Stopped && Settings.SoundDevice.Length > 0 ? Settings.SoundDevice : Settings.Engine.DeviceId ?? all.FirstOrDefault(d => d.IsDefault)?.Id ?? "";
            return (id, all.FirstOrDefault(d => d.Id == id)?.Name ?? id);
        }
        catch (System.Runtime.InteropServices.COMException) { return ("", ""); } // the audio service is stopped
    }

    public void UseSoundFor(string device, string? preset)
    {
        if (device.Length == 0) return;
        if (preset is null) Settings.DeviceSounds.Remove(device); else Settings.DeviceSounds[device] = preset;
        Settings.Save();
        if (SoundPresets.Find(p => p.Name == preset) is { } sound) UseSound(sound);
    }

    /// <summary>Only a change of device brings its preset, so that what is changed by hand afterwards stays.</summary>
    private void OnDevice(string id)
    {
        if (id.Length == 0 || id == Settings.SoundDevice) return;
        Settings.SoundDevice = id;
        if (!Settings.DeviceSounds.TryGetValue(id, out var name) || SoundPresets.Find(p => p.Name == name) is not { } sound || sound.Matches(Sound())) return;
        UseSound(sound);
        ShowMessage(Tr($"已换用这个设备的音效预设“{name}”", $"Using “{name}”, the sound preset of this device"));
    }

    public void SetPitch(double semitones)
    {
        ApplyEngine(Settings.Engine with { PitchSemitones = Math.Clamp(semitones, -12, 12) });
        Settings.Save();
        ShowMessage(PitchText(Settings.Engine.PitchSemitones));
    }

    public static string PitchText(double semitones) => semitones == 0 ? Tr("原来的音高", "Original pitch") : Tr($"音高 {semitones:+0.#;-0.#} 半音", $"Pitch {semitones:+0.#;-0.#} semitones");

    /// <summary>From the file to the device, one line each.</summary>
    public IReadOnlyList<string> SoundPath()
    {
        if (Player.Engine.Path is not { } p) return [Tr("现在没有播放", "Nothing is playing")];
        var s = p.Source;
        var source = string.Join(" · ", new[] { s.Codec.ToUpperInvariant(), $"{s.SampleRate / 1000.0:0.#} kHz", s.BitDepth > 0 ? $"{s.BitDepth} bit" : "", Tr($"{s.Channels} 声道", s.Channels == 1 ? "1 channel" : $"{s.Channels} channels") }.Where(x => x.Length > 0));
        return
        [
            Tr("文件：", "File: ") + source, .. p.Steps,
            p.Untouched ? Tr("未经任何处理", "Not changed in any way") : p.Resampled ? Tr("采样率有变化", "The sample rate is changed") : Tr("采样率不变", "The sample rate is kept"),
            Tr("输出：", "Output: ") + p.Output,
        ];
    }

    // ---- a passage again and again -------------------------------------------------------------

    private TimeSpan? _loopFrom;

    public string LoopText => Player.Engine.LoopRange is { } l ? $"{Track.Format(l.From)} – {Track.Format(l.To)}" : _loopFrom is { } from ? $"{Track.Format(from)} – …" : "";

    public void MarkLoopStart()
    {
        if (Player.Engine.State == PlaybackState.Stopped) return;
        Player.ClearLoop();
        _loopFrom = Player.Position;
        ShowMessage(Tr($"循环从 {Track.Format(_loopFrom.Value)} 开始，到结尾处再设终点", $"Repeats from {Track.Format(_loopFrom.Value)}; now set the end"));
    }

    public void MarkLoopEnd()
    {
        if (Player.Engine.State == PlaybackState.Stopped) return;
        var (from, to) = (_loopFrom ?? Player.Engine.LoopRange?.From ?? TimeSpan.Zero, Player.Position);
        if (to - from < TimeSpan.FromSeconds(0.5)) { ShowMessage(Tr("终点要在起点之后至少半秒", "The end must be at least half a second after the start")); return; }
        _loopFrom = null;
        Player.SetLoop(from, to);
        ShowMessage(Tr($"循环播放 {Track.Format(from)} – {Track.Format(to)}", $"Repeating {Track.Format(from)} – {Track.Format(to)}"));
    }

    public void ClearLoop()
    {
        if (LoopText.Length == 0) return;
        _loopFrom = null;
        Player.ClearLoop();
        ShowMessage(Tr("已取消片段循环", "No longer repeating the passage"));
    }

    // ---- bookmarks -----------------------------------------------------------------------------

    public void AddBookmark(string name = "")
    {
        if (Current is not { Id: > 0 } t) return;
        var at = Player.Position;
        Library.AddBookmark(t.Id, (long)at.TotalMilliseconds, name);
        ShowMessage(Tr($"已在 {Track.Format(at)} 加书签", $"Bookmark at {Track.Format(at)}"));
    }

    public void OpenBookmark(Bookmark b)
    {
        var at = TimeSpan.FromMilliseconds(b.PositionMs);
        if (Current?.Id == b.TrackId && Player.Engine.State != PlaybackState.Stopped) Player.Seek(at);
        else if (_all.Find(t => t.Id == b.TrackId) is { } track) Player.PlayAll([track], 0, at);
    }

    /// <summary>The one song marked in a list; see <see cref="Player.FollowCursor"/>.</summary>
    public void Marked(System.Collections.IList chosen) => Player.SetCursor(chosen is [Track t] ? t : null);

    public void SetPlaying(PlaceMemory places, bool followCursor)
    {
        (Settings.RememberPlaces, Settings.FollowCursor) = (places, followCursor);
        Player.Remember = places;
        if (Player.FollowCursor != followCursor) Player.FollowCursor = followCursor;
        Settings.Save();
    }
}
