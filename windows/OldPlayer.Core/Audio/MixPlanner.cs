namespace OldPlayer.Core.Audio;

/// <summary>What a transition has to know about an item: whose album it is on and its place there.</summary>
public sealed record MixInfo(string Album, int Number)
{
    /// <summary>Whether <paramref name="next"/> comes right after this one on the same album.</summary>
    public bool RunsInto(MixInfo next) => Album.Length > 0 && Album == next.Album && next.Number == Number + 1;
}

/// <summary>Works out the way from one item into the next while the first is playing. Reads both files itself, on a thread of its own.</summary>
internal sealed class MixPlanner : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Task<Transition?> _work;

    /// <param name="from">Where the first item was started: reading it the same way gives the very same samples.</param>
    public MixPlanner(PlayItem first, TimeSpan from, float firstGain, PlayItem second, float secondGain, int rate, bool best = false)
    {
        var stop = _stop.Token;
        _work = Task.Factory.StartNew(() =>
        {
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            try
            {
                var tail = Read(first, from, firstGain, rate, SmartMix.TailSeconds, true, stop, best);
                var head = Read(second, TimeSpan.Zero, secondGain, rate, SmartMix.HeadSeconds, false, stop, best);
                return SmartMix.Make(tail, head, rate, stereo => Voices(stereo, rate, stop), first.Mix!.RunsInto(second.Mix!), stop);
            }
            catch (Exception e) when (e is OperationCanceledException or DecoderException or IOException or UnauthorizedAccessException or OutOfMemoryException)
            {
                if (e is not OperationCanceledException) ErrorLog.Write("mix", e.Message, e);
                return null;
            }
        }, stop, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public bool Done => _work.IsCompleted;
    public Transition? Result => _work.IsCompletedSuccessfully ? _work.Result : null;

    private static float[]? Voices(float[] stereo, int rate, CancellationToken stop)
    {
        try { return VoiceSplit.Run(new VoiceNet(), rate, stereo, stop); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return null; } // songs can be joined without it
    }

    /// <summary>The first or the last seconds of an item, counted as the engine counts them.</summary>
    internal static MixPiece Read(PlayItem item, TimeSpan from, float gain, int rate, double seconds, bool last, CancellationToken stop, bool best = false)
    {
        using var decoder = item.Open(false);
        decoder.BestResampling = best; // as the engine does, or the samples would not be the same
        decoder.ConfigureOutput(rate, 2);
        if (item.Start + from is var start && start > TimeSpan.Zero) decoder.Seek(start);
        var at = (long)(from.TotalSeconds * rate);
        var limit = item.End is { } end ? (long)Math.Round((end - item.Start).TotalSeconds * rate) : long.MaxValue;
        var keep = (int)(seconds * rate);
        var ring = new float[keep * 2];
        var block = new float[8192 * 2];
        long got = 0;
        while (at + got < limit && (last || got < keep))
        {
            stop.ThrowIfCancellationRequested();
            var frames = decoder.Read(block.AsSpan(0, 2 * (int)Math.Min(8192, Math.Min(limit - at - got, last ? long.MaxValue : keep - got))));
            if (frames <= 0) break;
            var to = (int)(got % keep);
            var part = Math.Min(frames, keep - to);
            block.AsSpan(0, 2 * part).CopyTo(ring.AsSpan(2 * to));
            block.AsSpan(2 * part, 2 * (frames - part)).CopyTo(ring);
            got += frames;
        }
        var count = (int)Math.Min(got, keep);
        var samples = new float[count * 2];
        var first = (int)((got - count) % keep);
        var head = Math.Min(count, keep - first);
        ring.AsSpan(2 * first, 2 * head).CopyTo(samples);
        ring.AsSpan(0, 2 * (count - head)).CopyTo(samples.AsSpan(2 * head));
        if (gain != 1) for (var i = 0; i < samples.Length; i++) samples[i] *= gain;
        return new MixPiece(samples, at + got - count);
    }

    public void Dispose() => _stop.Cancel();
}
