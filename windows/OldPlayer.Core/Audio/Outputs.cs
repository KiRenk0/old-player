using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace OldPlayer.Core.Audio;

public enum OutputKind { WasapiShared, WasapiExclusive, Asio }

public sealed record OutputRequest(OutputKind Kind, string? DeviceId, int LatencyMs,
    int SampleRate, int Channels, int SourceBits, bool Dop, bool Exact = false, bool Dither = false);

public sealed record OutputDevice(OutputKind Kind, string Id, string Name, bool IsDefault);

/// <summary>Fills the span with interleaved float for the output's own rate and channel count.</summary>
public delegate void FillBuffer(Span<float> buffer);

public interface IOutput : IDisposable
{
    int SampleRate { get; }
    int Channels { get; }
    long LatencyFrames { get; }
    string Description { get; }
    /// <summary>The same for shared and exclusive use of one device.</summary>
    string DeviceId => "";
    bool IsDop { get; }
    /// <summary>True when the device is reopened to match each source instead of resampling.</summary>
    bool FollowsSource { get; }
    bool Satisfies(OutputRequest request);
    void Play();
    void Pause();
    /// <summary>Drops audio queued in the device.</summary>
    void Flush();
    event Action<Exception>? Broken;
}

public static class OutputFactory
{
    public static IOutput Create(OutputRequest request, FillBuffer fill) => request.Kind switch
    {
        OutputKind.Asio => new AsioOutput(request, fill),
        _ => new WasapiOutput(request, fill),
    };

    public static IReadOnlyList<OutputDevice> ListDevices()
    {
        var result = new List<OutputDevice>();
        using var devices = new MMDeviceEnumerator();
        string? defaultId = null;
        if (devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
        {
            using var d = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            defaultId = d.ID;
        }
        foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            using (device)
                foreach (var kind in new[] { OutputKind.WasapiShared, OutputKind.WasapiExclusive })
                    result.Add(new OutputDevice(kind, device.ID, device.FriendlyName, device.ID == defaultId));
        try
        {
            foreach (var name in AsioOut.GetDriverNames())
                result.Add(new OutputDevice(OutputKind.Asio, name, name, false));
        }
        catch (Exception) { /* no ASIO registry key: nothing to list */ }
        return result;
    }
}

/// <summary>Adapts the engine's float callback to whatever integer or float layout the device accepts.</summary>
/// <param name="dither">Adds a trace of noise before rounding to fewer bits, so that quiet passages fade away smoothly instead of crumbling.</param>
internal sealed class DeviceProvider(WaveFormat format, int validBits, bool isFloat, FillBuffer fill, bool dither = false) : IWaveProvider
{
    private uint _noise = 1;
    private double Noise() { _noise = unchecked(_noise * 1664525 + 1013904223); return _noise / 4294967296.0; }

    private float[] _scratch = [];
    public WaveFormat WaveFormat => format;

    public int Read(byte[] buffer, int offset, int count)
    {
        var bytes = format.BitsPerSample / 8;
        var samples = count / bytes;
        if (_scratch.Length < samples) _scratch = new float[samples];
        var audio = _scratch.AsSpan(0, samples);
        fill(audio);
        var output = buffer.AsSpan(offset, samples * bytes);

        if (isFloat)
        {
            MemoryMarshal.AsBytes(audio).CopyTo(output);
            return output.Length;
        }
        // Scaling by a power of two is exact, so matching bit depths reproduce the source integers.
        var scale = (double)(1L << (validBits - 1));
        var shift = format.BitsPerSample - validBits;
        for (var i = 0; i < samples; i++)
        {
            var v = (int)Math.Clamp(Math.Round(audio[i] * scale + (dither ? Noise() - Noise() : 0)), -scale, scale - 1) << shift;
            var at = i * bytes;
            switch (bytes)
            {
                case 2:
                    output[at] = (byte)v; output[at + 1] = (byte)(v >> 8);
                    break;
                case 3:
                    output[at] = (byte)v; output[at + 1] = (byte)(v >> 8); output[at + 2] = (byte)(v >> 16);
                    break;
                default:
                    MemoryMarshal.Write(output[at..], v);
                    break;
            }
        }
        return output.Length;
    }
}

internal sealed class WasapiOutput : IOutput
{
    private readonly MMDevice _device;
    private readonly WasapiOut _out;
    private readonly OutputRequest _request;
    private readonly bool _exclusive;
    private readonly string _defaultIdAtOpen;
    private bool _disposed;

    public int SampleRate { get; }
    public int Channels { get; }
    public long LatencyFrames { get; }
    public string Description { get; }
    public string DeviceId => _defaultIdAtOpen;
    public bool IsDop => _request.Dop;
    public bool FollowsSource => _exclusive;
    public event Action<Exception>? Broken;

    public WasapiOutput(OutputRequest request, FillBuffer fill)
    {
        _request = request;
        _exclusive = request.Kind == OutputKind.WasapiExclusive;
        using var devices = new MMDeviceEnumerator();
        _device = request.DeviceId is { } id
            ? devices.GetDevice(id) : devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        _defaultIdAtOpen = _device.ID;

        DeviceProvider provider;
        if (_exclusive)
        {
            var (format, valid) = Negotiate(_device, request);
            provider = new DeviceProvider(format, valid, false, fill, request.Dither && !request.Dop && !request.Exact && valid <= 24);
            var changed = format.SampleRate != request.SampleRate ? $"{request.SampleRate / 1000.0:0.#} → " : "";
            Description = request.Dop
                ? Tr($"WASAPI 独占 · DoP {format.SampleRate / 1000.0:0.#} kHz", $"WASAPI exclusive · DoP {format.SampleRate / 1000.0:0.#} kHz")
                : Tr($"WASAPI 独占 · {changed}{format.SampleRate / 1000.0:0.#} kHz / {valid} bit", $"WASAPI exclusive · {changed}{format.SampleRate / 1000.0:0.#} kHz / {valid} bit");
        }
        else
        {
            var mix = _device.AudioClient.MixFormat;
            var format = WaveFormat.CreateIeeeFloatWaveFormat(mix.SampleRate, 2);
            provider = new DeviceProvider(format, 32, true, fill);
            Description = Tr($"WASAPI 共享 · {mix.SampleRate / 1000.0:0.#} kHz", $"WASAPI shared · {mix.SampleRate / 1000.0:0.#} kHz");
        }
        SampleRate = provider.WaveFormat.SampleRate;
        Channels = provider.WaveFormat.Channels;
        LatencyFrames = (long)SampleRate * request.LatencyMs / 1000;

        _out = new WasapiOut(_device, _exclusive ? AudioClientShareMode.Exclusive : AudioClientShareMode.Shared,
            true, request.LatencyMs);
        _out.PlaybackStopped += (_, e) =>
        {
            if (e.Exception != null && !_disposed) Broken?.Invoke(e.Exception);
        };
        _out.Init(provider);
    }

    private static (WaveFormat, int ValidBits) Negotiate(MMDevice device, OutputRequest r)
    {
        // Best container first; DoP needs at least 24 bits to carry its markers.
        (int Container, int Valid)[] layouts = r.Dop ? [(24, 24), (32, 32)]
            : r.SourceBits is > 0 and <= 16 ? [(16, 16), (24, 24), (32, 32)]
            : [(24, 24), (32, 32), (16, 16)];
        // The song's own rate first. Unless told to be exact, fall back to a rate the device has: whole multiples, then the nearest above.
        int[] rates = [r.SampleRate, .. r.Exact || r.Dop ? Enumerable.Empty<int>() : new[] { 44100, 48000, 88200, 96000, 176400, 192000 }
            .Where(x => x != r.SampleRate).OrderBy(x => x % r.SampleRate == 0 ? 0 : x > r.SampleRate ? 1 : 2).ThenBy(x => Math.Abs(x - r.SampleRate))];
        foreach (var rate in rates)
            foreach (var channels in r.Channels == 2 ? [2] : new[] { r.Channels, 2 })
                foreach (var (container, valid) in layouts)
                {
                    var format = new WaveFormatExtensible(rate, container, channels);
                    if (device.AudioClient.IsFormatSupported(AudioClientShareMode.Exclusive, format)) return (format, valid);
                }
        throw new NotSupportedException(Tr($"设备“{device.FriendlyName}”不支持以独占模式播放 {r.SampleRate / 1000.0:0.#} kHz", $"“{device.FriendlyName}” cannot play {r.SampleRate / 1000.0:0.#} kHz in exclusive mode")
                                        + (r.Exact ? Tr("，可以关闭“比特完美”或改用共享模式", ". Turn off bit-perfect or use shared mode") : ""));
    }

    public bool Satisfies(OutputRequest r)
    {
        if (r.Kind != _request.Kind || r.DeviceId != _request.DeviceId || r.LatencyMs != _request.LatencyMs || r.Dither != _request.Dither) return false;
        if (r.DeviceId is null && CurrentDefaultId() != _defaultIdAtOpen) return false;
        return !_exclusive || (r.SampleRate == _request.SampleRate && r.Channels == _request.Channels && r.Dop == _request.Dop && r.Exact == _request.Exact
                               && (r.SourceBits <= 16) == (_request.SourceBits <= 16));
    }

    private static string? CurrentDefaultId()
    {
        using var devices = new MMDeviceEnumerator();
        if (!devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return null;
        using var d = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        return d.ID;
    }

    public void Play() => _out.Play();
    public void Pause() => _out.Pause();
    public void Flush() => _out.Stop();

    public void Dispose()
    {
        _disposed = true;
        _out.Dispose();
        _device.Dispose();
    }
}

internal sealed class AsioOutput : IOutput
{
    private readonly AsioOut _out;
    private readonly OutputRequest _request;
    private bool _disposed;

    public int SampleRate { get; }
    public int Channels { get; }
    public long LatencyFrames => _out.PlaybackLatency;
    public string Description { get; }
    public string DeviceId { get; }
    public bool IsDop => _request.Dop;
    public bool FollowsSource => true;
    public event Action<Exception>? Broken;

    public AsioOutput(OutputRequest request, FillBuffer fill)
    {
        _request = request;
        var driver = request.DeviceId ?? AsioOut.GetDriverNames().FirstOrDefault()
            ?? throw new NotSupportedException(Tr("没有找到 ASIO 驱动", "No ASIO driver found"));
        _out = new AsioOut(driver);
        DeviceId = driver;
        try
        {
            if (!_out.IsSampleRateSupported(request.SampleRate))
                throw new NotSupportedException(Tr($"ASIO 驱动“{driver}”不支持 {request.SampleRate / 1000.0:0.#} kHz", $"The ASIO driver “{driver}” does not support {request.SampleRate / 1000.0:0.#} kHz"));
            SampleRate = request.SampleRate;
            Channels = Math.Min(request.Channels, _out.DriverOutputChannelCount);
            var format = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels);
            _out.PlaybackStopped += (_, e) =>
            {
                if (e.Exception != null && !_disposed) Broken?.Invoke(e.Exception);
            };
            _out.Init(new DeviceProvider(format, 32, true, fill));
        }
        catch
        {
            _out.Dispose();
            throw;
        }
        Description = $"ASIO · {driver} · {SampleRate / 1000.0:0.#} kHz";
    }

    public bool Satisfies(OutputRequest r) => r.Kind == OutputKind.Asio && r.DeviceId == _request.DeviceId && r.Exact == _request.Exact
        && r.SampleRate == SampleRate && r.Channels == _request.Channels && r.Dop == _request.Dop;

    public void Play() => _out.Play();
    public void Pause() => _out.Pause();
    public void Flush() => _out.Stop();

    public void Dispose()
    {
        _disposed = true;
        _out.Dispose();
    }
}
