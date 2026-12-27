namespace OldPlayer.Core.Audio;

/// <summary>Takes the voice out of a whole piece at once, for <see cref="SmartMix"/>.</summary>
public static class VoiceSplit
{
    /// <returns>As many samples as <paramref name="stereo"/>, the voice alone.</returns>
    public static float[] Run(VoiceNet net, int rate, float[] stereo, CancellationToken cancel = default)
    {
        const int keep = 40, before = 12; // of the 64 frames of a look
        var cutter = new VoiceSeparator(net, rate);
        int hop = cutter.Hop, frames = stereo.Length / 2;
        var (mix, piece, voice) = (new float[cutter.Span * 2], new float[(VoiceSeparator.Frames + 1) * hop * 2], new float[stereo.Length]);
        // The first three hops after a reset are incomplete, so it begins before the piece does.
        for (long next = -3; next * hop < frames; next += keep)
        {
            cancel.ThrowIfCancellationRequested();
            var from = (next - before) * hop;
            Array.Clear(mix);
            var start = Math.Max(0, from);
            var count = Math.Min(frames, from + cutter.Span) - start;
            if (count > 0) Array.Copy(stereo, 2 * start, mix, 2 * (start - from), 2 * count);
            cutter.Run(mix, before, keep, piece);
            var first = Math.Max(0, next * hop);
            var got = Math.Min(frames, (next + keep) * hop) - first;
            if (got > 0) Array.Copy(piece, 2 * (first - next * hop), voice, 2 * first, 2 * got);
        }
        return voice;
    }
}
