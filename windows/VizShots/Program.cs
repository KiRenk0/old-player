using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OldPlayer.App.Visuals;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Visuals;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using PixelFormat = OpenTK.Graphics.OpenGL4.PixelFormat;

// VizShots <shared folder> <ffmpeg folder> <song> <start seconds> <output folder> [--low] [preset id ...]
FFmpegDecoder.Initialize(args[1]);
var book = VizBook.Load(File.ReadAllText(Path.Combine(args[0], "viz-presets.json")));
var lowRes = args.Length > 5 && args[5..].Contains("--low");
var presetArgs = args.Length > 5 ? args[5..].Where(a => a != "--low").ToArray() : [];
var wanted = book.Presets.Where(p => presetArgs.Length == 0 || presetArgs.Contains(p.Id)).ToList();
var output = args[4];
Directory.CreateDirectory(output);

const int W = 480, H = 300, Fps = 60, Columns = 4;

using var decoder = new FFmpegDecoder(args[2]);
decoder.ConfigureOutput(48000, 2);
decoder.Seek(TimeSpan.FromSeconds(double.Parse(args[3])));
var song = new float[48000 * 2 * 100];
decoder.Read(song);

using var window = new NativeWindow(new NativeWindowSettings
{
    ClientSize = new Vector2i(64, 64), StartVisible = false, APIVersion = new Version(3, 3), Profile = ContextProfile.Core,
});
window.MakeCurrent();
Console.WriteLine(GL.GetString(StringName.Renderer));

int texture = GL.GenTexture(), target = GL.GenFramebuffer();
GL.BindTexture(TextureTarget.Texture2D, texture);
GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, W, H, 0, PixelFormat.Bgra, PixelType.UnsignedByte, nint.Zero);
GL.BindFramebuffer(FramebufferTarget.Framebuffer, target);
GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, texture, 0);

foreach (var preset in wanted)
{
    // Alchemy keeps changing, so follow it for a minute and a half; the others show themselves quickly.
    var shots = preset.Kind == "alchemy" ? Enumerable.Range(1, 20).Select(i => i * 4.5f).ToArray() : [2f, 4f, 6f, 8f];
    using var renderer = new VizRenderer(Path.Combine(args[0], "shaders"), book, 7);
    var audio = new AudioAnalyzer();
    var sheet = new byte[W * H * 4 * shots.Length];
    var taken = 0;
    for (var frame = 0; taken < shots.Length; frame++)
    {
        var at = (int)(frame / (double)Fps * 48000);
        audio.Update((l, r) =>
        {
            for (var i = 0; i < l.Length; i++) (l[i], r[i]) = (song[(at + i) * 2], song[(at + i) * 2 + 1]);
            return true;
        }, 48000, preset.BarCount, 1.0 / Fps);
        renderer.Render(preset, audio, target, W, H, 1.0 / Fps, lowRes);
        if (frame / (float)Fps < shots[taken]) continue;
        var pixels = new byte[W * H * 4];
        GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, target);
        GL.ReadPixels(0, 0, W, H, PixelFormat.Bgra, PixelType.UnsignedByte, pixels);
        for (var y = 0; y < H; y++)
            System.Buffer.BlockCopy(pixels, (H - 1 - y) * W * 4, sheet,
                ((taken / Columns * H + y) * W * Columns + taken % Columns * W) * 4, W * 4);
        taken++;
    }
    var error = GL.GetError();
    if (error != ErrorCode.NoError) Console.WriteLine($"{preset.Id}: GL {error}");
    var bitmap = BitmapSource.Create(W * Columns, H * (shots.Length / Columns), 96, 96, PixelFormats.Bgr32, null, sheet, W * Columns * 4);
    var png = new PngBitmapEncoder();
    png.Frames.Add(BitmapFrame.Create(bitmap));
    using var file = File.Create(Path.Combine(output, preset.Id + ".png"));
    png.Save(file);
    Console.WriteLine(preset.Id);
}
