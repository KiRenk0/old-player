namespace OldPlayer.Core.Visuals;

/// <summary>Wraps user/plugin GLSL fragment shader bodies into safe desktop GLSL 330 or ES 300 programs.</summary>
public static class CustomShader
{
    public const int MaxLength = 32_768;

    private const string CommonHeader = """
        in vec2 vUv;
        out vec4 fragColor;
        uniform sampler2D uAudio;
        uniform vec2 uRes;
        uniform float uTime;
        uniform vec4 uBand;
        uniform float uBeat;
        """;

    public static string WrapDesktop(string body) => Wrap("#version 330 core", body);
    public static string WrapEs(string body) => Wrap("#version 300 es\nprecision highp float;\nprecision highp sampler2D;", body);

    private static string Wrap(string version, string body)
    {
        var src = body.Trim();
        if (src.Contains("void main(", StringComparison.Ordinal))
            return $"{version}\n{CommonHeader}\n{src}\n";
        return $"{version}\n{CommonHeader}\n{src}\nvoid main() {{ mainImage(fragColor, vUv); }}\n";
    }
}
