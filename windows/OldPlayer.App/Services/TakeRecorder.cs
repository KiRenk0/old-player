using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using OldPlayer.Core.Audio;
using PlaybackState = OldPlayer.Core.Audio.PlaybackState;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;

namespace OldPlayer.App.Services;

/// <summary>
/// Records Selfie Sing into an MP4: the camera picture with the lyrics on it, the song as it is heard, and the microphone.
/// Everything stays on this computer.
/// </summary>
public sealed class TakeRecorder : IDisposable
{
    public const int Width = 1280, Height = 720, FramesPerSecond = 30;
    private const int AudioFrames = 1024;

    private readonly PlaybackEngine _engine;
    private readonly Func<byte[], bool> _picture;
    private readonly TakeMixer _mixer;
    private readonly Stopwatch _clock = new();
    private readonly CancellationTokenSource _ended = new();
    private readonly byte[] _bgra = new byte[Width * Height * 4];
    private WasapiCapture? _microphone;
    private Thread? _listener;
    private Task? _writing;
    private long _pictures, _sounds;
    private double _length = double.MaxValue;

    public string Path { get; }
    public bool HasMicrophone => _microphone != null;
    public TimeSpan Elapsed => _clock.Elapsed;

    /// <param name="picture">Fills a frame of <see cref="Width"/> x <see cref="Height"/> BGRA; called on a thread of its own.</param>
    public TakeRecorder(PlaybackEngine engine, string path, Func<byte[], bool> picture)
    {
        (_engine, Path, _picture) = (engine, path, picture);
        var rate = engine.Tap.SampleRate;
        _mixer = new TakeMixer(rate is 44100 or 48000 ? rate : 48000);
    }

    public async Task StartAsync(bool microphone, bool echoCancellation = true)
    {
        _mixer.EchoCancellation = echoCancellation;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var video = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Nv12, Width, Height);
        (video.FrameRate.Numerator, video.FrameRate.Denominator) = (FramesPerSecond, 1);
        var source = new MediaStreamSource(new VideoStreamDescriptor(video), new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm((uint)_mixer.SampleRate, 2, 16)))
        {
            BufferTime = TimeSpan.Zero,
        };
        source.Starting += (_, e) => e.Request.SetActualStartPosition(TimeSpan.Zero);
        source.SampleRequested += OnRequest;

        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
        (profile.Video.Width, profile.Video.Height, profile.Video.Bitrate) = (Width, Height, 6_000_000);
        (profile.Video.FrameRate.Numerator, profile.Video.FrameRate.Denominator) = (FramesPerSecond, 1);
        profile.Audio = AudioEncodingProperties.CreateAac((uint)_mixer.SampleRate, 2, 192_000);

        var file = new FileStream(Path, FileMode.Create, FileAccess.ReadWrite);
        try
        {
            var prepared = await new MediaTranscoder { HardwareAccelerationEnabled = true }.PrepareMediaStreamSourceTranscodeAsync(source, file.AsRandomAccessStream(), profile);
            if (!prepared.CanTranscode) throw new InvalidOperationException($"MP4: {prepared.FailureReason}");
            if (microphone) OpenMicrophone();
            _clock.Start();
            _listener = new Thread(Listen) { IsBackground = true, Name = "take" };
            _listener.Start();
            _writing = Finish(prepared.TranscodeAsync().AsTask(), file);
        }
        catch
        {
            _microphone?.Dispose();
            _microphone = null;
            await file.DisposeAsync();
            throw;
        }
    }

    private static async Task Finish(Task writing, FileStream file)
    {
        await using (file) await writing;
    }

    private void OpenMicrophone()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            var m = new WasapiCapture(devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications), true, 40) { WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(_mixer.SampleRate, 2) };
            m.DataAvailable += (_, e) =>
            {
                if (_clock.IsRunning && e.BytesRecorded > 0)
                    _mixer.AddVoice(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded)), _clock.Elapsed.TotalSeconds - 0.01);
            };
            m.StartRecording();
            _microphone = m;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ErrorLog.Write("take", $"microphone: {e.Message}", e); // the song alone is still worth something
            _microphone = null;
        }
    }

    /// <summary>Follows what is heard.</summary>
    private void Listen()
    {
        long from = -1;
        var piece = new float[48000];
        while (!_ended.IsCancellationRequested)
        {
            // Any other rate would need converting; the engine mixes at the device's, which is one of the two in nearly every case.
            var frames = _engine.State == PlaybackState.Playing ? _engine.Heard(ref from, piece) : 0;
            if (_engine.State != PlaybackState.Playing) from = -1;
            if (frames > 0) _mixer.AddMusic(Converted(piece.AsSpan(0, frames * 2)), _clock.Elapsed.TotalSeconds);
            Thread.Sleep(10);
        }
    }

    private double _phase;
    private ReadOnlySpan<float> Converted(ReadOnlySpan<float> stereo)
    {
        var step = _engine.Tap.SampleRate / (double)_mixer.SampleRate;
        if (step == 1) return stereo;
        var result = new List<float>((int)(stereo.Length / step) + 2);
        for (; _phase < stereo.Length / 2 - 1; _phase += step)
        {
            var i = (int)_phase;
            var part = (float)(_phase - i);
            for (var c = 0; c < 2; c++) result.Add(stereo[2 * i + c] + (stereo[2 * i + 2 + c] - stereo[2 * i + c]) * part);
        }
        _phase = Math.Max(0, _phase - stereo.Length / 2);
        return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(result);
    }

    private async void OnRequest(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs args)
    {
        var request = args.Request;
        var deferral = request.GetDeferral();
        try
        {
            if (request.StreamDescriptor is VideoStreamDescriptor)
            {
                var at = _pictures / (double)FramesPerSecond;
                while (_clock.Elapsed.TotalSeconds < at && at < _length) await Task.Delay(4);
                if (at >= _length) return; // no sample: the end
                // Behind: leave pictures out rather than fall further back.
                _pictures = Math.Max(_pictures, Math.Min((long)(_clock.Elapsed.TotalSeconds * FramesPerSecond) - 2, _length > 1e9 ? long.MaxValue : (long)(_length * FramesPerSecond)));
                at = _pictures++ / (double)FramesPerSecond;
                _picture(_bgra);
                var nv12 = new byte[Width * Height * 3 / 2];
                ToNv12(_bgra, nv12);
                var sample = MediaStreamSample.CreateFromBuffer(nv12.AsBuffer(), TimeSpan.FromSeconds(at));
                sample.Duration = TimeSpan.FromSeconds(1.0 / FramesPerSecond);
                sample.KeyFrame = true;
                request.Sample = sample;
            }
            else
            {
                var at = _sounds * AudioFrames / (double)_mixer.SampleRate;
                if (at >= _length) return;
                var stereo = new float[AudioFrames * 2];
                while (!_mixer.Take(stereo, _clock.Elapsed.TotalSeconds)) await Task.Delay(5);
                _sounds++;
                var pcm = new byte[stereo.Length * 2];
                var into = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(pcm.AsSpan());
                for (var i = 0; i < stereo.Length; i++) into[i] = (short)Math.Round(Math.Clamp(stereo[i], -1, 1) * 32767);
                var sample = MediaStreamSample.CreateFromBuffer(pcm.AsBuffer(), TimeSpan.FromSeconds(at));
                sample.Duration = TimeSpan.FromSeconds(AudioFrames / (double)_mixer.SampleRate);
                request.Sample = sample;
            }
        }
        catch (Exception e)
        {
            ErrorLog.Write("take", e.Message, e);
            sender.NotifyError(MediaStreamSourceErrorStatus.Other);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private static void ToNv12(byte[] bgra, byte[] nv12) => Parallel.For(0, Height / 2, new ParallelOptions { MaxDegreeOfParallelism = 4 }, pair =>
    {
        // BT.709, the limited range every player expects of a small HD video.
        for (var y = pair * 2; y < pair * 2 + 2; y++)
        {
            var from = bgra.AsSpan(y * Width * 4, Width * 4);
            var to = nv12.AsSpan(y * Width, Width);
            for (var x = 0; x < Width; x++) to[x] = (byte)(16 + ((47 * from[4 * x + 2] + 157 * from[4 * x + 1] + 16 * from[4 * x] + 128) >> 8));
        }
        var a = bgra.AsSpan(pair * 2 * Width * 4, Width * 4);
        var b = bgra.AsSpan((pair * 2 + 1) * Width * 4, Width * 4);
        var uv = nv12.AsSpan(Width * Height + pair * Width, Width);
        for (var x = 0; x < Width; x += 2)
        {
            int blue = (a[4 * x] + a[4 * x + 4] + b[4 * x] + b[4 * x + 4] + 2) >> 2, green = (a[4 * x + 1] + a[4 * x + 5] + b[4 * x + 1] + b[4 * x + 5] + 2) >> 2, red = (a[4 * x + 2] + a[4 * x + 6] + b[4 * x + 2] + b[4 * x + 6] + 2) >> 2;
            uv[x] = (byte)(128 + ((-26 * red - 86 * green + 112 * blue + 128) >> 8));
            uv[x + 1] = (byte)(128 + ((112 * red - 102 * green - 10 * blue + 128) >> 8));
        }
    });

    /// <summary>Ends the recording and waits until the file is complete.</summary>
    public async Task StopAsync()
    {
        if (_writing is not { } writing) return;
        _length = _clock.Elapsed.TotalSeconds;
        try { await writing; }
        finally { Release(); }
    }

    private void Release()
    {
        _ended.Cancel();
        _writing = null;
        _microphone?.Dispose();
        _microphone = null;
    }

    public void Dispose() => Release();
}
