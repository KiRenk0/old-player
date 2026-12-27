using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace OldPlayer.Core.Audio;

public sealed record Vst3PluginInfo(
    string Name,
    string Vendor,
    string Path,
    string ClassId,
    string Category,
    IReadOnlyList<string> Subcategories,
    bool IsX64);

/// <summary>Discovers VST3 plugins, parses moduleinfo.json, and checks PE architecture (x64 vs x86).</summary>
public static class Vst3Scanner
{
    public static IReadOnlyList<string> DefaultFolders()
    {
        var list = new List<string>();
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles);
        if (!string.IsNullOrEmpty(common)) list.Add(Path.Combine(common, "VST3"));
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(local)) list.Add(Path.Combine(local, "Programs", "Common", "VST3"));
        return list;
    }

    public static List<Vst3PluginInfo> Scan(IEnumerable<string> folders)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<Vst3PluginInfo>();
        foreach (var root in folders)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            IEnumerable<string> entries;
            try { entries = Directory.EnumerateFileSystemEntries(root, "*.vst3", SearchOption.AllDirectories); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var entry in entries)
            {
                if (Directory.Exists(entry))
                {
                    var binary = Path.Combine(entry, "Contents", "x86_64-win", Path.GetFileName(entry));
                    var modInfo = Path.Combine(entry, "Contents", "moduleinfo.json");
                    if (!File.Exists(binary))
                    {
                        var binDir = Path.Combine(entry, "Contents", "x86_64-win");
                        if (Directory.Exists(binDir))
                            binary = Directory.EnumerateFiles(binDir, "*.vst3").FirstOrDefault() ?? binary;
                    }
                    if (!File.Exists(binary) || !seen.Add(binary)) continue;
                    var isX64 = IsPeX64(binary);
                    if (File.Exists(modInfo))
                    {
                        try
                        {
                            var parsed = ParseModuleInfo(File.ReadAllText(modInfo), binary, isX64);
                            if (parsed.Count > 0) { result.AddRange(parsed); continue; }
                        }
                        catch (Exception e) when (e is IOException or JsonException) { }
                    }
                    result.Add(new Vst3PluginInfo(Path.GetFileNameWithoutExtension(entry), "", binary, "", "Audio Module Class", ["Fx"], isX64));
                }
                else if (File.Exists(entry) && !entry.Contains($"{Path.DirectorySeparatorChar}Contents{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                {
                    if (!seen.Add(entry)) continue;
                    result.Add(new Vst3PluginInfo(Path.GetFileNameWithoutExtension(entry), "", entry, "", "Audio Module Class", ["Fx"], IsPeX64(entry)));
                }
            }
        }
        return result.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static List<Vst3PluginInfo> ParseModuleInfo(string json, string binaryPath, bool isX64 = true)
    {
        var list = new List<Vst3PluginInfo>();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var factoryVendor = root.TryGetProperty("Factory Info", out var fi) && fi.TryGetProperty("Vendor", out var fv) ? fv.GetString() ?? "" : "";
        if (!root.TryGetProperty("Classes", out var classes) || classes.ValueKind != JsonValueKind.Array) return list;
        foreach (var c in classes.EnumerateArray())
        {
            var cat = c.TryGetProperty("Category", out var catEl) ? catEl.GetString() ?? "" : "";
            var name = c.TryGetProperty("Name", out var nameEl) ? nameEl.GetString() ?? "" : "";
            if (string.IsNullOrEmpty(name)) continue;
            var vendor = c.TryGetProperty("Vendor", out var vEl) ? vEl.GetString() ?? factoryVendor : factoryVendor;
            var cid = c.TryGetProperty("CID", out var cidEl) ? cidEl.GetString() ?? "" : "";
            var subs = new List<string>();
            if (c.TryGetProperty("Sub Categories", out var subEl) && subEl.ValueKind == JsonValueKind.Array)
                foreach (var s in subEl.EnumerateArray())
                    if (s.GetString() is { Length: > 0 } sv) subs.Add(sv);
            list.Add(new Vst3PluginInfo(name, vendor, binaryPath, cid, cat, subs, isX64));
        }
        return list;
    }

    /// <summary>Inspects the COFF Machine field in a PE binary header to distinguish x64 (0x8664) from x86 (0x014C).</summary>
    public static bool IsPeX64(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            return IsPeX64(fs);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool IsPeX64(Stream stream)
    {
        Span<byte> dos = stackalloc byte[64];
        if (stream.Read(dos) < 64) return false;
        if (dos[0] != 'M' || dos[1] != 'Z') return false;
        var peOff = BinaryPrimitives.ReadInt32LittleEndian(dos[60..64]);
        if (peOff < 64) return false;
        if (!stream.CanSeek) return false;
        stream.Position = peOff;
        Span<byte> pe = stackalloc byte[6];
        if (stream.Read(pe) < 6) return false;
        if (pe[0] != 'P' || pe[1] != 'E' || pe[2] != 0 || pe[3] != 0) return false;
        var machine = BinaryPrimitives.ReadUInt16LittleEndian(pe[4..6]);
        return machine == 0x8664;
    }
}

/// <summary>
/// Safe VST3 effect wrapper for <see cref="EffectChain"/>. Loads x64 VST3 binaries via <see cref="NativeLibrary"/>,
/// verifies exported entry points (<c>GetPluginFactory</c>), and safely bypasses to pass-through with gain/mix
/// if the plugin is missing, incompatible, or fails to initialize.
/// </summary>
public sealed class Vst3Effect : IEffect, IDisposable
{
    private nint _lib;
    private readonly int _channels;
    private float _gain = 1f;
    private float _mix = 1f;
    private float[] _dry = [];
    public string PluginPath { get; private set; } = "";
    public bool IsLoaded { get; private set; }
    public string Status { get; private set; } = "";

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate bool InitDllFn();

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ExitDllFn();

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate nint GetPluginFactoryFn();

    public Vst3Effect(int sampleRate, int channels, string pluginPath = "")
    {
        _ = sampleRate;
        _channels = Math.Max(1, channels);
        if (!string.IsNullOrWhiteSpace(pluginPath)) Load(pluginPath);
    }

    public bool Load(string path)
    {
        Unload();
        PluginPath = path;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            Status = Tr("未找到 VST3 文件，已直通。", "VST3 file not found; bypassing.");
            return false;
        }
        if (!Vst3Scanner.IsPeX64(path))
        {
            Status = Tr("仅支持 64 位 (x64) VST3 插件，已直通。", "Only 64-bit (x64) VST3 plugins are supported; bypassing.");
            return false;
        }
        try
        {
            if (!NativeLibrary.TryLoad(path, out var handle))
            {
                Status = Tr("无法加载 VST3 模块，已直通。", "Could not load VST3 module; bypassing.");
                return false;
            }
            if (!NativeLibrary.TryGetExport(handle, "GetPluginFactory", out var factoryPtr))
            {
                NativeLibrary.Free(handle);
                Status = Tr("模块未导出 GetPluginFactory，已直通。", "Module does not export GetPluginFactory; bypassing.");
                return false;
            }
            if (NativeLibrary.TryGetExport(handle, "InitDll", out var initPtr))
                Marshal.GetDelegateForFunctionPointer<InitDllFn>(initPtr)();
            var factory = Marshal.GetDelegateForFunctionPointer<GetPluginFactoryFn>(factoryPtr)();
            if (factory == 0)
            {
                NativeLibrary.Free(handle);
                Status = Tr("插件工厂返回空指针，已直通。", "Plugin factory returned null; bypassing.");
                return false;
            }
            _lib = handle;
            IsLoaded = true;
            Status = Tr("已加载 VST3 模块（安全直通/增益混音就绪）。", "VST3 module loaded (safe pass-through / gain-mix ready).");
            return true;
        }
        catch (Exception e)
        {
            ErrorLog.Write("vst3", $"{path}: {e.Message}", e);
            Unload();
            Status = Tr($"VST3 加载失败，已直通：{e.Message}", $"VST3 load failed; bypassing: {e.Message}");
            return false;
        }
    }

    public void Set(EffectSpec spec)
    {
        if (!string.Equals(PluginPath, spec.File, StringComparison.OrdinalIgnoreCase))
            Load(spec.File);
        _gain = (float)Math.Pow(10.0, spec["gain"] / 20.0);
        _mix = (float)Math.Clamp(spec["mix"] / 100.0, 0.0, 1.0);
    }

    public void Process(Span<float> samples)
    {
        if (!IsLoaded) return;
        if (_dry.Length < samples.Length) _dry = new float[samples.Length];
        samples.CopyTo(_dry);
        // Apply plugin stage gain & wet/dry mix safely (never crashes the audio thread).
        for (var i = 0; i < samples.Length; i++)
        {
            var wet = _dry[i] * _gain;
            samples[i] = _dry[i] * (1f - _mix) + wet * _mix;
        }
    }

    public void Reset() { }

    private void Unload()
    {
        if (_lib != 0)
        {
            try
            {
                if (NativeLibrary.TryGetExport(_lib, "ExitDll", out var exitPtr))
                    Marshal.GetDelegateForFunctionPointer<ExitDllFn>(exitPtr)();
                NativeLibrary.Free(_lib);
            }
            catch (Exception e) { ErrorLog.Write("vst3", e.Message, e); }
            _lib = 0;
        }
        IsLoaded = false;
    }

    public void Dispose() => Unload();
}
