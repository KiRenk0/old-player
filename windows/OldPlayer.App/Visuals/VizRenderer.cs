using System.IO;
using OldPlayer.Core.Visuals;
using OpenTK.Graphics.OpenGL4;

namespace OldPlayer.App.Visuals;

/// <summary>
/// Draws one frame of a preset with the shaders in shared/shaders. Needs a current OpenGL 3.3 context.
/// android/.../VizRenderer.kt is the same sequence on OpenGL ES 3.
/// </summary>
public sealed class VizRenderer : IDisposable
{
    private const int RibbonPoints = 480;
    private const double MorphSeconds = 18;

    private sealed class Program
    {
        public required int Id;
        private readonly Dictionary<string, int> _locations = [];
        public int this[string name] => _locations.TryGetValue(name, out var l) ? l : _locations[name] = GL.GetUniformLocation(Id, name);
        public void Set(string name, float[] v) => GL.Uniform4(this[name], v[0], v[1], v[2], v[3]);
    }

    private readonly Dictionary<string, Program> _programs = [];
    private readonly IReadOnlyList<VizPreset> _presets;
    private readonly int _vao, _audio;
    private readonly int[] _fbo = new int[2], _texture = new int[2];
    private int _front, _width, _height;
    private double _time;

    public VizRenderer(string shaderFolder, IReadOnlyList<VizPreset> presets)
    {
        _presets = presets;
        var common = File.ReadAllText(Path.Combine(shaderFolder, "common.glsl"));
        string Read(string name) => $"#version 330 core\n{common}\n{File.ReadAllText(Path.Combine(shaderFolder, name))}";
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
        return new Program { Id = p };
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

    public void Render(VizPreset preset, AudioAnalyzer audio, int target, int width, int height, double dt)
    {
        if (width < 2 || height < 2) return;
        dt = Math.Clamp(dt, 0.0005, 0.1);
        _time += dt;
        if (preset.Morph.Length > 0)
        {
            var id = preset.Morph[(int)(_time / MorphSeconds) % preset.Morph.Length];
            preset = _presets.First(p => p.Id == id);
        }

        Resize(width, height);
        GL.Viewport(0, 0, width, height);
        GL.Disable(EnableCap.DepthTest);
        GL.Disable(EnableCap.CullFace);
        GL.Disable(EnableCap.ScissorTest);
        GL.Disable(EnableCap.Blend);
        GL.BindVertexArray(_vao);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, _audio);
        GL.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, AudioAnalyzer.Points, 2, PixelFormat.Rgba, PixelType.Float, audio.Texture);

        if (preset.Kind == "bars")
        {
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, target);
            Use("bars", preset, audio, dt).Set("uBars", preset.Bars);
            GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
            Finish();
            return;
        }

        var back = 1 - _front;
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo[back]);
        GL.ActiveTexture(TextureUnit.Texture1);
        GL.BindTexture(TextureTarget.Texture2D, _texture[_front]);
        if (preset.Kind == "mist")
        {
            var p = Use("mist", preset, audio, dt);
            p.Set("uBars", preset.Bars);
            p.Set("uFade", preset.Fade);
            GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
        }
        else
        {
            var p = Use("warp", preset, audio, dt);
            p.Set("uWarpA", preset.WarpA);
            p.Set("uWarpB", preset.WarpB);
            p.Set("uFade", preset.Fade);
            GL.Uniform2(p["uDrift"], preset.Drift[0], preset.Drift[1]);
            GL.DrawArrays(PrimitiveType.Triangles, 0, 3);

            GL.Enable(EnableCap.Blend);
            GL.BlendFunc(BlendingFactor.One, BlendingFactor.One);
            GL.BlendEquation(preset.Max ? BlendEquationMode.Max : BlendEquationMode.FuncAdd);
            p = Use("ribbon", preset, audio, dt);
            GL.Uniform1(p["uPoints"], (float)RibbonPoints);
            foreach (var line in preset.Lines)
            {
                p.Set("uLineA", line.A);
                p.Set("uLineB", line.B);
                p.Set("uInk", line.Ink);
                GL.DrawArraysInstanced(PrimitiveType.Triangles, 0, RibbonPoints * 6, Math.Max(1, (int)line.A[1]));
            }
            GL.BlendEquation(BlendEquationMode.FuncAdd);
            GL.Disable(EnableCap.Blend);
        }
        _front = back;

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, target);
        GL.ActiveTexture(TextureUnit.Texture1);
        GL.BindTexture(TextureTarget.Texture2D, _texture[_front]);
        Use("present", preset, audio, dt).Set("uLook", preset.Look);
        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
        Finish();
    }

    private Program Use(string name, VizPreset preset, AudioAnalyzer audio, double dt)
    {
        var p = _programs[name];
        GL.UseProgram(p.Id);
        GL.Uniform1(p["uAudio"], 0);
        GL.Uniform1(p["uPrev"], 1);
        GL.Uniform2(p["uRes"], (float)_width, (float)_height);
        GL.Uniform1(p["uTime"], (float)(_time % 3600));
        GL.Uniform1(p["uStep"], (float)(dt * 60));
        GL.Uniform4(p["uBand"], audio.Bass, audio.Mid, audio.Treble, audio.Level);
        GL.Uniform1(p["uBeat"], audio.Beat);
        for (var i = 0; i < 4; i++)
        {
            var (r, g, b) = preset.Color(i);
            GL.Uniform3(p[$"uPal{i}"], r, g, b);
        }
        return p;
    }

    private static void Finish()
    {
        GL.BindVertexArray(0);
        GL.UseProgram(0);
        GL.ActiveTexture(TextureUnit.Texture0);
    }

    public void Dispose()
    {
        foreach (var p in _programs.Values) GL.DeleteProgram(p.Id);
        GL.DeleteVertexArray(_vao);
        GL.DeleteTexture(_audio);
        GL.DeleteFramebuffers(2, _fbo);
        GL.DeleteTextures(2, _texture);
    }
}
