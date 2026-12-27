using OldPlayer.Core.Audio;

namespace OldPlayer.Tests;

public class TakeTests
{
    private static float[] Stereo(int frames, Func<int, float> f) => Enumerable.Range(0, frames * 2).Select(i => f(i / 2)).ToArray();

    [Fact]
    public void Song_and_voice_stay_where_they_were_heard()
    {
        var m = new TakeMixer(48000) { VoiceGain = 1 };
        // The song from the start; the microphone wakes up after half a second; a pause of one second in the song.
        for (var i = 0; i < 300; i++)
        {
            var now = (i + 1) * 0.01;
            if (i is < 100 or >= 200) m.AddMusic(Stereo(480, _ => 0.25f), now);
            if (i >= 50) m.AddVoice(Stereo(480, _ => 0.5f), now);
        }
        var all = new List<float>();
        var piece = new float[2048];
        while (m.Take(piece, 3.4)) all.AddRange(piece);
        float At(double s) => all[(int)(s * 48000) * 2];
        Assert.Equal(0.25f, At(0.25), 3);
        Assert.Equal(0.75f, At(0.75), 3);
        Assert.Equal(0.5f, At(1.5), 3);
        Assert.Equal(0.75f, At(2.5), 3);
        Assert.InRange(all.Count / 2 / 48000.0, 2.9, 3.0);
    }

    [Fact]
    public void Nothing_comes_out_before_it_can_be_complete()
    {
        var m = new TakeMixer(48000);
        m.AddMusic(Stereo(4800, _ => 0.1f), 0.1);
        Assert.False(m.Take(new float[2048], 0.1));
        Assert.True(m.Take(new float[2048], 1));
    }
}
