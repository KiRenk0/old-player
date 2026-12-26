using System.Runtime.InteropServices;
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
/// Never opens the microphone, so WASAPI playback is completely unaffected.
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

    public bool Mirror { get; set; } = true;
    public bool Monochrome { get; set; }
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

            // Pick smallest format >= 320px wide and <= 1280px wide, preferring ~640x480 for minimal CPU.
            var bestFormat = colorSource.SupportedFormats
                .Where(f => f.VideoFormat != null && f.VideoFormat.Width >= 320 && f.VideoFormat.Width <= 1280)
                .OrderBy(f => Math.Abs((int)f.VideoFormat.Width - 640) + Math.Abs((int)f.VideoFormat.Height - 480))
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

                if (Monochrome) ApplyNoir(_pixelScratch, w * h);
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

    private static void ApplyNoir(byte[] bgra, int pixels)
    {
        for (var i = 0; i < pixels * 4; i += 4)
        {
            var luma = (byte)((bgra[i + 2] * 77 + bgra[i + 1] * 150 + bgra[i] * 29) >> 8);
            // Gentle contrast curve
            var c = Math.Clamp((int)((luma - 128) * 1.18 + 128), 0, 255);
            bgra[i] = bgra[i + 1] = bgra[i + 2] = (byte)c;
        }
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
