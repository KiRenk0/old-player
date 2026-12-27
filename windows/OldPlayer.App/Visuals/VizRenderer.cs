using System.IO;
using OldPlayer.Core;
using OldPlayer.Core.Visuals;
using OpenTK.Graphics.OpenGL4;

namespace OldPlayer.App.Visuals;

/// <summary>
/// Draws one frame of a preset with the shaders in shared/shaders. Needs a current OpenGL 3.3 context.
/// android/.../VizRenderer.kt is the same sequence on OpenGL ES 3.
/// </summary>
public sealed class VizRenderer : IDisposable
{
    /// <summary>Trails are laid down this often. The gap between neighbouring lines is part of the look.</summary>
    private const double CommitSeconds = 1 / 30.0;

    private sealed class Program
    {
        public readonly int Id;
        public readonly int UAudio, UPrev, URes, UTime, UStep, UBand, UBeat;
        public readonly int UPal0, UPal1, UPal2, UPal3;
        public readonly int ULook, UBars, UFade, UWarpA, UWarpB, UWarpC, UPlace, UBack;
        public readonly int UAnchor, UPoints, ULineA, ULineB, UInk;

        public Program(int id)
        {
            Id = id;
            UAudio = GL.GetUniformLocation(id, "uAudio");
            UPrev = GL.GetUniformLocation(id, "uPrev");
            URes = GL.GetUniformLocation(id, "uRes");
            UTime = GL.GetUniformLocation(id, "uTime");
            UStep = GL.GetUniformLocation(id, "uStep");
            UBand = GL.GetUniformLocation(id, "uBand");
            UBeat = GL.GetUniformLocation(id, "uBeat");
            UPal0 = GL.GetUniformLocation(id, "uPal0");
            UPal1 = GL.GetUniformLocation(id, "uPal1");
            UPal2 = GL.GetUniformLocation(id, "uPal2");
            UPal3 = GL.GetUniformLocation(id, "uPal3");
            ULook = GL.GetUniformLocation(id, "uLook");
            UBars = GL.GetUniformLocation(id, "uBars");
            UFade = GL.GetUniformLocation(id, "uFade");
            UWarpA = GL.GetUniformLocation(id, "uWarpA");
            UWarpB = GL.GetUniformLocation(id, "uWarpB");
            UWarpC = GL.GetUniformLocation(id, "uWarpC");
            UPlace = GL.GetUniformLocation(id, "uPlace");
            UBack = GL.GetUniformLocation(id, "uBack");
            UAnchor = GL.GetUniformLocation(id, "uAnchor");
            UPoints = GL.GetUniformLocation(id, "uPoints");
            ULineA = GL.GetUniformLocation(id, "uLineA");
            ULineB = GL.GetUniformLocation(id, "uLineB");
            UInk = GL.GetUniformLocation(id, "uInk");
        }

        public static void Set4(int loc, float[] v) => GL.Uniform4(loc, v[0], v[1], v[2], v[3]);
    }

    private static readonly float[] ZeroLook = [0, 0, 0, 0];

    private readonly Dictionary<string, Program> _programs = [];
    private readonly Dictionary<string, Program> _customPrograms = [];
    private readonly HashSet<string> _failedShaders = [];
    private readonly string _quadVert;
    private readonly AlchemyDirector _alchemy;
    private VizPreset? _preset;
    private VizFrame _frame = new();
    private readonly int _vao, _audio;
    private readonly int[] _fbo = new int[2], _texture = new int[2];
    private int _front, _width, _height;
    private double _time, _sinceCommit;
    private bool _dirtyFeedback, _audioUploaded;

    public VizRenderer(string shaderFolder, VizBook book, int seed)
    {
        _alchemy = new AlchemyDirector(book.Alchemy, seed);
        var common = File.ReadAllText(Path.Combine(shaderFolder, "common.glsl"));
        string Read(string name) => $"#version 330 core\n{common}\n{File.ReadAllText(Path.Combine(shaderFolder, name))}";
        _quadVert = Read("quad.vert");
        foreach (var (name, vert, frag) in new[]
                 {
                     ("warp", "quad.vert", "warp.frag"), ("ribbon", "ribbon.vert", "ribbon.frag"), ("bars", "quad.vert", "bars.frag"),
                     ("mist", "quad.vert", "mist.frag"), ("present", "quad.vert", "present.frag"),
                 })
            _programs[name] = Link(name, Read(vert), Read(frag));

        _vao = GL.GenVertexArray();
        _audio = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, _audio);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba16f, AudioAnalyzer.Points, 2, 0,
            PixelFormat.Rgba, PixelType.Float, nint.Zero);
        Sampling(TextureMinFilter.Linear);
    }

    private static void Sampling(TextureMinFilter filter)
    {
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)filter);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)filter);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
    }

    private static Program Link(string name, string vertex, string fragment)
    {
        int Compile(ShaderType type, string source)
        {
            var s = GL.CreateShader(type);
            GL.ShaderSource(s, source);
            GL.CompileShader(s);
            GL.GetShader(s, ShaderParameter.CompileStatus, out var ok);
            return ok != 0 ? s : throw new InvalidOperationException($"{name} {type}: {GL.GetShaderInfoLog(s)}");
        }
        int v = Compile(ShaderType.VertexShader, vertex), f = Compile(ShaderType.FragmentShader, fragment);
        var p = GL.CreateProgram();
        GL.AttachShader(p, v);
        GL.AttachShader(p, f);
        GL.LinkProgram(p);
        GL.GetProgram(p, GetProgramParameterName.LinkStatus, out var linked);
        if (linked == 0) throw new InvalidOperationException($"{name}: {GL.GetProgramInfoLog(p)}");
        GL.DeleteShader(v);
        GL.DeleteShader(f);
        return new Program(p);
    }

    private void Resize(int width, int height)
    {
        if (width == _width && height == _height) return;
        (_width, _height) = (width, height);
        for (var i = 0; i < 2; i++)
        {
            if (_fbo[i] == 0) (_fbo[i], _texture[i]) = (GL.GenFramebuffer(), GL.GenTexture());
            GL.BindTexture(TextureTarget.Texture2D, _texture[i]);
            // Ten bits per channel: with eight, slow fades stall and leave grey ghosts.
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgb10A2, width, height, 0,
                PixelFormat.Rgba, PixelType.UnsignedInt2101010Reversed, nint.Zero);
            Sampling(TextureMinFilter.Linear);
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo[i]);
            GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2D, _texture[i], 0);
            GL.ClearColor(0, 0, 0, 1);
            GL.Clear(ClearBufferMask.ColorBufferBit);
        }
    }

    private void ClearFeedback()
    {
        for (var i = 0; i < 2; i++)
        {
            if (_fbo[i] == 0) continue;
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo[i]);
            GL.ClearColor(0, 0, 0, 1);
            GL.Clear(ClearBufferMask.ColorBufferBit);
        }
    }

    private void BlitFboToTarget(int texIndex, int target, int width, int height, AudioAnalyzer audio, double dt, float[] look)
    {
        GL.Viewport(0, 0, width, height);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, target);
        GL.ActiveTexture(TextureUnit.Texture1);
        GL.BindTexture(TextureTarget.Texture2D, _texture[texIndex]);
        var pres = Use("present", audio, dt);
        Program.Set4(pres.ULook, look);
        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
    }

    public void Render(VizPreset preset, AudioAnalyzer audio, int target, int width, int height, double dt, bool lowRes = false)
    {
        if (width < 2 || height < 2) return;
        var uploadAudio = !_audioUploaded || dt > 0;
        dt = Math.Clamp(dt, 0.0005, 0.1);
        _time += dt;
        if (preset.Kind == "alchemy") _frame = _alchemy.Next(dt, audio.Beat);
        else if (!ReferenceEquals(preset, _preset)) _frame = VizFrame.From(preset);
        _preset = preset;
        var frame = _frame;

        var (rw, rh) = VizQuality.RenderSize(width, height, lowRes);
        var scaled = rw != width || rh != height;
        Resize(rw, rh);
        GL.Viewport(0, 0, rw, rh);
        GL.Disable(EnableCap.DepthTest);
        GL.Disable(EnableCap.CullFace);
        GL.Disable(EnableCap.ScissorTest);
        GL.Disable(EnableCap.Blend);
        GL.BindVertexArray(_vao);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, _audio);
        if (uploadAudio)
        {
            GL.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, AudioAnalyzer.Points, 2, PixelFormat.Rgba, PixelType.Float, audio.Texture);
            _audioUploaded = true;
        }

        if (preset.Kind == "shader" && preset.Shader is { Length: > 0 } shaderBody)
        {
            if (scaled) { GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo[0]); _dirtyFeedback = true; }
            else GL.BindFramebuffer(FramebufferTarget.Framebuffer, target);
            if (TryGetCustomProgram(preset.Id, shaderBody) is { } custom)
            {
                GL.UseProgram(custom.Id);
                GL.Uniform1(custom.UAudio, 0);
                GL.Uniform2(custom.URes, (float)_width, (float)_height);
                GL.Uniform1(custom.UTime, (float)(_time % 3600));
                GL.Uniform4(custom.UBand, audio.Bass, audio.Mid, audio.Treble, audio.Level);
                GL.Uniform1(custom.UBeat, audio.Beat);
                GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
            }
            else
            {
                // Broken shader safely falls back to built-in bars so the player never crashes.
                var bars = Use("bars", audio, dt);
                Program.Set4(bars.UBars, preset.Bars);
                GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
            }
            if (scaled) BlitFboToTarget(0, target, width, height, audio, dt, ZeroLook);
            Finish();
            return;
        }

        if (preset.Kind == "bars")
        {
            if (scaled) { GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo[0]); _dirtyFeedback = true; }
            else GL.BindFramebuffer(FramebufferTarget.Framebuffer, target);
            var bars = Use("bars", audio, dt);
            Program.Set4(bars.UBars, preset.Bars);
            GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
            if (scaled) BlitFboToTarget(0, target, width, height, audio, dt, ZeroLook);
            Finish();
            return;
        }

        if (_dirtyFeedback) { ClearFeedback(); _dirtyFeedback = false; }

        // Always redraw from the last committed frame; keep the result only when a commit is due.
        _sinceCommit += dt;
        var back = 1 - _front;
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo[back]);
        GL.ActiveTexture(TextureUnit.Texture1);
        GL.BindTexture(TextureTarget.Texture2D, _texture[_front]);
        if (preset.Kind == "mist")
        {
            var p = Use("mist", audio, _sinceCommit);
            Program.Set4(p.UBars, preset.Bars);
            Program.Set4(p.UFade, preset.Fade);
            GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
        }
        else
        {
            var p = Use("warp", audio, _sinceCommit);
            Program.Set4(p.UWarpA, frame.WarpA);
            Program.Set4(p.UWarpB, frame.WarpB);
            Program.Set4(p.UWarpC, frame.WarpC);
            Program.Set4(p.UFade, frame.Fade);
            Program.Set4(p.UPlace, frame.Place);
            GL.Uniform4(p.UBack, frame.Back.R, frame.Back.G, frame.Back.B, frame.Sink);
            GL.DrawArrays(PrimitiveType.Triangles, 0, 3);

            GL.Enable(EnableCap.Blend);
            GL.BlendFunc(BlendingFactor.One, frame.Max ? BlendingFactor.One : BlendingFactor.OneMinusSrcAlpha);
            GL.BlendEquation(frame.Max ? BlendEquationMode.Max : BlendEquationMode.FuncAdd);
            p = Use("ribbon", audio, dt);
            Program.Set4(p.UAnchor, frame.Anchor);
            foreach (var line in frame.Lines)
            {
                var points = (int)line.A[0] switch { 0 => 900, 8 => 26, 9 => 90, 10 => 28, 7 => 160, _ => 360 };
                GL.Uniform1(p.UPoints, (float)points);
                Program.Set4(p.ULineA, line.A);
                Program.Set4(p.ULineB, line.B);
                Program.Set4(p.UInk, line.Ink);
                GL.DrawArraysInstanced(PrimitiveType.Triangles, 0, points * 6, Math.Max(1, (int)line.A[1]));
            }
            GL.BlendEquation(BlendEquationMode.FuncAdd);
            GL.Disable(EnableCap.Blend);
        }
        if (_sinceCommit >= CommitSeconds - 0.001)
        {
            _front = back;
            _sinceCommit = 0;
        }

        BlitFboToTarget(back, target, width, height, audio, dt, preset.Look);
        Finish();
    }

    private Program Use(string name, AudioAnalyzer audio, double dt)
    {
        var p = _programs[name];
        GL.UseProgram(p.Id);
        GL.Uniform1(p.UAudio, 0);
        GL.Uniform1(p.UPrev, 1);
        GL.Uniform2(p.URes, (float)_width, (float)_height);
        GL.Uniform1(p.UTime, (float)(_time % 3600));
        GL.Uniform1(p.UStep, (float)(dt * 60));
        GL.Uniform4(p.UBand, audio.Bass, audio.Mid, audio.Treble, audio.Level);
        GL.Uniform1(p.UBeat, audio.Beat);
        var pal = _frame.Palette;
        GL.Uniform3(p.UPal0, pal[0].R, pal[0].G, pal[0].B);
        GL.Uniform3(p.UPal1, pal[1].R, pal[1].G, pal[1].B);
        GL.Uniform3(p.UPal2, pal[2].R, pal[2].G, pal[2].B);
        GL.Uniform3(p.UPal3, pal[3].R, pal[3].G, pal[3].B);
        return p;
    }

    private static void Finish()
    {
        GL.BindVertexArray(0);
        GL.UseProgram(0);
        GL.ActiveTexture(TextureUnit.Texture0);
    }

    private Program? TryGetCustomProgram(string id, string body)
    {
        if (_customPrograms.TryGetValue(id, out var existing)) return existing;
        if (_failedShaders.Contains(id)) return null;
        try
        {
            var prog = Link(id, _quadVert, CustomShader.WrapDesktop(body));
            _customPrograms[id] = prog;
            return prog;
        }
        catch (Exception e)
        {
            _failedShaders.Add(id);
            ErrorLog.Write("shader", $"Custom shader '{id}' failed to compile: {e.Message}");
            return null;
        }
    }

    public void Dispose()
    {
        foreach (var p in _programs.Values) GL.DeleteProgram(p.Id);
        foreach (var p in _customPrograms.Values) GL.DeleteProgram(p.Id);
        GL.DeleteVertexArray(_vao);
        GL.DeleteTexture(_audio);
        GL.DeleteFramebuffers(2, _fbo);
        GL.DeleteTextures(2, _texture);
    }
}
