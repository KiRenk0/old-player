using OldPlayer.Core.Audio;

namespace OldPlayer.Tests;

public class LoudnessTests
{
    private static LoudnessMeter Tone(int rate, double db, double seconds)
    {
        var meter = new LoudnessMeter(rate, 2);
        var samples = new float[(int)(rate * seconds) * 2];
        for (var i = 0; i < samples.Length; i++) samples[i] = (float)(Math.Pow(10, db / 20) * Math.Sin(2 * Math.PI * 1000 * (i / 2) / rate));
        meter.Add(samples);
        return meter;
    }

    // EBU Tech 3341, cases 1 and 2: a stereo 1 kHz tone at -23 dBFS reads -23 LUFS.
    [Theory]
    [InlineData(44100, -23)]
    [InlineData(48000, -33)]
    [InlineData(96000, -23)]
    public void Tone_reads_its_level(int rate, double db) => Assert.Equal(db, LoudnessMeter.Integrated(Tone(rate, db, 20))!.Value, 0.1);

    // Case 3: quiet passages fall below the relative gate.
    [Fact]
    public void Quiet_parts_are_gated() =>
        Assert.Equal(-23, LoudnessMeter.Integrated(Tone(48000, -36, 10), Tone(48000, -23, 60), Tone(48000, -36, 10))!.Value, 0.1);

    [Fact]
    public void Silence_has_no_loudness() => Assert.Null(LoudnessMeter.Integrated(Tone(48000, -200, 5)));
}
