using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace OldPlayer.App.Services;

public sealed record HotkeyActionInfo(string Id, string Zh, string En, string DefaultKeys);

public readonly record struct HotkeySpec(uint Modifiers, uint VirtualKey, string Text)
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint ModNoRepeat = 0x4000;

    public static bool TryParse(string? text, out HotkeySpec spec)
    {
        spec = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        uint mods = 0;
        Key? mainKey = null;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= ModControl; break;
                case "alt": mods |= ModAlt; break;
                case "shift": mods |= ModShift; break;
                case "win" or "windows": mods |= ModWin; break;
                default:
                    if (mainKey != null || !Enum.TryParse<Key>(raw, true, out var k) || k == Key.None) return false;
                    mainKey = k;
                    break;
            }
        }
        if (mainKey is not { } key || mods == 0) return false;
        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return false;
        spec = new HotkeySpec(mods | ModNoRepeat, vk, Format(mods, key));
        return true;
    }

    public static string Format(ModifierKeys modifiers, Key key)
    {
        uint mods = 0;
        if (modifiers.HasFlag(ModifierKeys.Control)) mods |= ModControl;
        if (modifiers.HasFlag(ModifierKeys.Alt)) mods |= ModAlt;
        if (modifiers.HasFlag(ModifierKeys.Shift)) mods |= ModShift;
        if (modifiers.HasFlag(ModifierKeys.Windows)) mods |= ModWin;
        return Format(mods, key);
    }

    public static string Format(uint mods, Key key)
    {
        var parts = new List<string>(5);
        if ((mods & ModControl) != 0) parts.Add("Ctrl");
        if ((mods & ModAlt) != 0) parts.Add("Alt");
        if ((mods & ModShift) != 0) parts.Add("Shift");
        if ((mods & ModWin) != 0) parts.Add("Win");
        parts.Add(key.ToString());
        return string.Join('+', parts);
    }
}

/// <summary>Message-only HWND hotkey listener that survives skin switches.</summary>
public sealed class GlobalHotkeyManager : IDisposable
{
    private const int WmHotkey = 0x0312;
    private static readonly IntPtr HwndMessage = new(-3);

    public static readonly IReadOnlyList<HotkeyActionInfo> Actions =
    [
        new("PlayPause", "播放 / 暂停", "Play / Pause", "Ctrl+Alt+Space"),
        new("Previous", "上一首", "Previous", "Ctrl+Alt+Left"),
        new("Next", "下一首", "Next", "Ctrl+Alt+Right"),
        new("VolumeUp", "增大音量", "Volume up", "Ctrl+Alt+Up"),
        new("VolumeDown", "减小音量", "Volume down", "Ctrl+Alt+Down"),
        new("Mute", "静音", "Mute", "Ctrl+Alt+M"),
        new("DesktopLyrics", "显示 / 隐藏桌面歌词", "Toggle desktop lyrics", "Ctrl+Alt+L"),
    ];

    public static Dictionary<string, string> DefaultMap() =>
        Actions.ToDictionary(a => a.Id, a => a.DefaultKeys);

    private readonly Action<string> _onAction;
    private readonly Dictionary<int, string> _ids = [];
    private HwndSource? _source;

    public GlobalHotkeyManager(Action<string> onAction)
    {
        _onAction = onAction;
        var p = new HwndSourceParameters("OldPlayerHotkeys")
        {
            ParentWindow = HwndMessage,
            Width = 0,
            Height = 0,
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    /// <summary>Registers configured hotkeys and returns human-readable conflict messages for any that failed.</summary>
    public List<string> Apply(bool enabled, IReadOnlyDictionary<string, string> map)
    {
        UnregisterAll();
        var failures = new List<string>();
        if (!enabled || _source is null) return failures;
        var nextId = 1;
        foreach (var info in Actions)
        {
            var raw = map.TryGetValue(info.Id, out var v) ? v : info.DefaultKeys;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            if (!HotkeySpec.TryParse(raw, out var spec))
            {
                failures.Add(Tr($"{info.Zh}：{raw}（格式无效）", $"{info.En}: {raw} (invalid)"));
                continue;
            }
            if (RegisterHotKey(_source.Handle, nextId, spec.Modifiers, spec.VirtualKey))
            {
                _ids[nextId] = info.Id;
                nextId++;
            }
            else
            {
                failures.Add(Tr($"{info.Zh}：{spec.Text}（已被占用）", $"{info.En}: {spec.Text} (in use)"));
            }
        }
        return failures;
    }

    private void UnregisterAll()
    {
        if (_source is null) return;
        foreach (var id in _ids.Keys) UnregisterHotKey(_source.Handle, id);
        _ids.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && _ids.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            _onAction(action);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source?.RemoveHook(WndProc);
        _source?.Dispose();
        _source = null;
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
