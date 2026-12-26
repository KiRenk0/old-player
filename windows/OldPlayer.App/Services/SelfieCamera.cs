using OldPlayer.Core.Audio;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;

namespace OldPlayer.App.Services;

public sealed record CameraChoice(string Id, string Name);

/// <summary>
/// Low-overhead local video-only camera capture for Selfie Sing using built-in WinRT MediaCapture.
/// The microphone belongs to TakeRecorder and is only opened for a recording.
/// </summary>
public sealed class SelfieCamera : IDisposable
{
    private readonly Dispatcher _ui;
    private MediaCapture? _capture;
    private MediaFrameReader? _reader;
    private WriteableBitmap? _bitmap;
    private byte[]? _pixelScratch;
    private int _busy;
    private long _lastCopyTick;
    private bool _disposed;
    private readonly Lock _lastLock = new();
    private byte[]? _last;
    private int _lastWidth, _lastHeight;

    /// <summary>The newest picture, cut to the wanted shape and mirrored like the preview. Any thread. False when there is none.</summary>
    public bool CopyTo(byte[] bgra, int width, int height)
    {
        lock (_lastLock)
        {
            if (_last is not { } from) return false;
            var scale = Math.Min(_lastWidth / (double)width, _lastHeight / (double)height);
            double left = (_lastWidth - width * scale) / 2, top = (_lastHeight - height * scale) / 2;
            var columns = new int[width];
            for (var x = 0; x < width; x++) columns[x] = Math.Clamp((int)(left + (width - 1 - x + 0.5) * scale), 0, _lastWidth - 1);
            Parallel.For(0, height, new ParallelOptions { MaxDegreeOfParallelism = 4 }, y =>
            {
                var a = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, int>(from.AsSpan(Math.Clamp((int)(top + (y + 0.5) * scale), 0, _lastHeight - 1) * _lastWidth * 4, _lastWidth * 4));
                var b = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, int>(bgra.AsSpan(y * width * 4, width * 4));
                for (var x = 0; x < width; x++) b[x] = a[columns[x]];
            });
            return true;
        }
    }

    public SelfieEffect Effect { get; set; } = SelfieEffect.All[0];
    public event Action<ImageSource>? FrameReady;
    public event Action<string>? StatusChanged;

    public SelfieCamera(Dispatcher ui) => _ui = ui;

    public static async Task<List<CameraChoice>> ListCamerasAsync()
    {
        try
        {
            var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
            return devices.Select(d => new CameraChoice(d.Id, string.IsNullOrWhiteSpace(d.Name) ? "Camera" : d.Name)).ToList();
        }
        catch
        {
            return [];
        }
    }

    public async Task<bool> StartAsync(string? deviceId = null)
    {
        await StopAsync();
        if (_disposed) return false;
        try
        {
            var settings = new MediaCaptureInitializationSettings
            {
                StreamingCaptureMode = StreamingCaptureMode.Video,
                SharingMode = MediaCaptureSharingMode.ExclusiveControl,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu,
            };
            if (!string.IsNullOrEmpty(deviceId)) settings.VideoDeviceId = deviceId;

            var capture = new MediaCapture();
            try
            {
                await capture.InitializeAsync(settings);
            }
            catch
            {
                // Retry with shared read-only if another app holds exclusive control
                settings.SharingMode = MediaCaptureSharingMode.SharedReadOnly;
                capture.Dispose();
                capture = new MediaCapture();
                await capture.InitializeAsync(settings);
            }

            _capture = capture;
            var colorSource = capture.FrameSources.Values.FirstOrDefault(s => s.Info.SourceKind == MediaFrameSourceKind.Color);
            if (colorSource is null)
            {
                StatusChanged?.Invoke(Tr("未找到可用的视频画面源", "No usable video stream found"));
                await StopAsync();
                return false;
            }

            // 1280x720 or what comes closest, at 24 pictures a second or more where there is a choice.
            var bestFormat = colorSource.SupportedFormats
                .Where(f => f.VideoFormat != null && f.VideoFormat.Width >= 320 && f.VideoFormat.Width <= 1280)
                .OrderBy(f => f.FrameRate.Denominator > 0 && f.FrameRate.Numerator / (double)f.FrameRate.Denominator >= 24 ? 0 : 1)
                .ThenBy(f => Math.Abs((int)f.VideoFormat.Width - 1280) + Math.Abs((int)f.VideoFormat.Height - 720))
                .FirstOrDefault();
            if (bestFormat != null)
            {
                try { await colorSource.SetFormatAsync(bestFormat); } catch { }
            }

            var reader = await capture.CreateFrameReaderAsync(colorSource, MediaEncodingSubtypes.Bgra8);
            reader.FrameArrived += OnFrameArrived;
            _reader = reader;
            var status = await reader.StartAsync();
            if (status != MediaFrameReaderStartStatus.Success)
            {
                StatusChanged?.Invoke(Tr($"无法启动摄像头（{status}）", $"Could not start camera ({status})"));
                await StopAsync();
                return false;
            }

            StatusChanged?.Invoke("");
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            StatusChanged?.Invoke(Tr("摄像头权限未开启，请在系统设置中允许访问", "Camera permission denied. Enable it in Windows Settings."));
            await StopAsync();
            return false;
        }
        catch (Exception ex)
        {
            ErrorLog.Write("camera", ex.Message, ex);
            StatusChanged?.Invoke(Tr("未检测到可用摄像头，已切换为舞台封面背景", "No camera available; using stage artwork backdrop"));
            await StopAsync();
            return false;
        }
    }

    private void OnFrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        if (_disposed) return;
        // Throttle to <= 30 fps
        var now = Environment.TickCount64;
        if (now - _lastCopyTick < 32) return;
        if (Interlocked.Exchange(ref _busy, 1) != 0) return;

        try
        {
            using var frame = sender.TryAcquireLatestFrame();
            var bmp = frame?.VideoMediaFrame?.SoftwareBitmap;
            if (bmp is null) return;

            SoftwareBitmap? converted = null;
            var src = bmp;
            if (bmp.BitmapPixelFormat != BitmapPixelFormat.Bgra8 || bmp.BitmapAlphaMode != BitmapAlphaMode.Premultiplied)
            {
                converted = SoftwareBitmap.Convert(bmp, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
                src = converted;
            }
            try
            {
                var w = src.PixelWidth;
                var h = src.PixelHeight;
                var size = w * h * 4;
                if (_pixelScratch is null || _pixelScratch.Length != size)
                    _pixelScratch = new byte[size];
                src.CopyToBuffer(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(_pixelScratch));

                Paint(_pixelScratch, w, h, Effect);
                lock (_lastLock) { if (_last?.Length != size) _last = new byte[size]; _pixelScratch.CopyTo(_last, 0); (_lastWidth, _lastHeight) = (w, h); }
                _lastCopyTick = now;

                var buffer = _pixelScratch;
                _ui.BeginInvoke(DispatcherPriority.Render, () =>
                {
                    if (_disposed) return;
                    if (_bitmap is null || _bitmap.PixelWidth != w || _bitmap.PixelHeight != h)
                    {
                        _bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
                        FrameReady?.Invoke(_bitmap);
                    }
                    _bitmap.WritePixels(new Int32Rect(0, 0, w, h), buffer, w * 4, 0);
                });
            }
            finally
            {
                converted?.Dispose();
            }
        }
        catch
        {
            // Ignore transient frame errors
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private static void Paint(byte[] bgra, int width, int height, SelfieEffect effect)
    {
        if (effect == SelfieEffect.All[0]) return;
        var m = effect.Matrix.Select(v => (int)Math.Round(v * 1024)).ToArray();
        Parallel.For(0, height, new ParallelOptions { MaxDegreeOfParallelism = 4 }, y =>
        {
            var line = bgra.AsSpan(y * width * 4, width * 4);
            for (var i = 0; i < line.Length; i += 4)
            {
                int b = line[i], g = line[i + 1], r = line[i + 2];
                line[i + 2] = Byte(m[0] * r + m[1] * g + m[2] * b + m[3] * 255);
                line[i + 1] = Byte(m[4] * r + m[5] * g + m[6] * b + m[7] * 255);
                line[i] = Byte(m[8] * r + m[9] * g + m[10] * b + m[11] * 255);
            }
        });
        static byte Byte(int v) => (byte)Math.Clamp(v >> 10, 0, 255);
    }

    public async Task StopAsync()
    {
        if (_reader is { } r)
        {
            _reader = null;
            r.FrameArrived -= OnFrameArrived;
            try { await r.StopAsync(); } catch { }
            r.Dispose();
        }
        if (_capture is { } c)
        {
            _capture = null;
            c.Dispose();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _ = StopAsync();
    }
}
