namespace OldPlayer.Core.Lyrics;

/// <summary>How lyrics are shown. As it stands here they look as they always did.</summary>
public sealed record LyricLook
{
    /// <summary>Times the size a skin gives them.</summary>
    public double Scale { get; init; } = 1;
    /// <summary>A family the system knows; empty for the usual one.</summary>
    public string Font { get; init; } = "";
    public bool Centered { get; init; }
    /// <summary>Times the usual distance between lines.</summary>
    public double Spacing { get; init; } = 1;
    public bool Blur { get; init; } = true;
    public bool Glow { get; init; } = true;
    public bool Translation { get; init; } = true;
    public bool Roman { get; init; } = true;

    /// <summary>What stands under a line where there is room for one more: its translation, how it is spoken, or nothing.</summary>
    public string? Under(LyricLine line) => Translation && line.Translation is { Length: > 0 } t ? t.Split('\n')[0] : Roman ? line.Reading?.Text ?? line.Roman : null;
}
