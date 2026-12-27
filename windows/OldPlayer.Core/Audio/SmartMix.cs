namespace OldPlayer.Core.Audio;

/// <summary>Where the item that is heard stands when frame <paramref name="At"/> of a transition sounds.</summary>
public readonly record struct MixPlace(int At, bool Second, long ItemFrame);

/// <summary>
/// The way from one song into the next, worked out in full before it is heard: play the first song up to frame
/// <paramref name="Cut"/>, then <paramref name="Samples"/> (stereo), then the second song from frame <paramref name="Resume"/> on.
/// At both seams the samples are those of the song itself, so nothing can be heard there.
/// </summary>
public sealed record Transition(long Cut, float[] Samples, long Resume, IReadOnlyList<MixPlace> Places, MixReport Report);

/// <summary>What was decided, for tests and the curious.</summary>
public sealed record MixReport(bool OnBeat, double Seconds, int Beats, double FirstBpm, double SecondBpm, double Cost, double Dropped, double VoiceClash, double FirstSings, double SecondSings);

/// <summary>A piece of a song: stereo samples and the frame of the song they begin with.</summary>
public sealed record MixPiece(float[] Samples, long From)
{
    public int Frames => Samples.Length / 2;
}

/// <summary>
/// Joins two songs so that the ear follows. Beats and bars of both are found, and the second song comes in on a bar of the first,
/// while the tempo glides from one to the other; the bass changes hands at a bar line instead of doubling; the voices are taken out
/// of the music (see <see cref="VoiceSeparator"/>), so that the first singer finishes and never sings over the second. How long it
/// takes and where it begins is chosen by what it would cost: music left out, voices or harmonies that rub, a hole in the sound.
/// Songs without a clear beat, or too far apart in tempo, are blended without stretching. The C++ port for Android and iOS is
/// shared/mix/smartmix.h; both must agree with shared/testdata/mix.json.
/// </summary>
public static class SmartMix
{
    /// <summary>How much of the end of the first and the beginning of the second song is looked at.</summary>
    public const double TailSeconds = 45, HeadSeconds = 45;
    private const double LongestSeconds = 20, MostDropped = 16, MostStretch = 0.085;
    private const double StepSeconds = 0.01; // of the envelopes

    /// <param name="voices">Takes the voice out of a stereo piece; null, or returning null, leaves the songs whole.</param>
    /// <param name="joined">The songs follow each other on an album: when the music runs through, nothing is done.</param>
    /// <returns>Null when the songs are best played one after the other.</returns>
    public static Transition? Make(MixPiece first, MixPiece second, int rate, Func<float[], float[]?>? voices, bool joined, CancellationToken cancel = default)
    {
        if (first.Frames < rate * 6 || second.Frames < rate * 6) return null;
        var a = new Side(first, rate, end: true);
        var b = new Side(second, rate, end: false);
        if (a.Loudness < 1e-4 || b.Loudness < 1e-4) return null;
        if (joined && a.RunsOut && b.RunsIn) return null;
        cancel.ThrowIfCancellationRequested();
        a.Listen(voices);
        cancel.ThrowIfCancellationRequested();
        b.Listen(voices);
        cancel.ThrowIfCancellationRequested();

        var plan = Choose(a, b);
        return plan is null ? null : Render(a, b, plan, rate);
    }

    // ---- listening -----------------------------------------------------------------------------

    /// <summary>One of the two songs with everything known about it. Times are seconds from the start of its piece.</summary>
    private sealed class Side
    {
        private const int Bands = 24;
        public readonly MixPiece Piece;
        public readonly int Rate;
        public readonly double Seconds, Begin, End; // where there is music
        public readonly double Loudness;            // of its louder parts, as an amplitude
        public readonly bool RunsOut, RunsIn;       // still going when the file ends; going when it begins
        public readonly float[] Level;              // amplitude, every StepSeconds
        public float[] Voice = [];                  // samples like Piece, empty when unknown
        public readonly float[] VoiceLevel;
        private readonly float[] _onset, _bass;
        private readonly bool _end;
        private readonly double _usual;             // onset strength
        private readonly float[][] _chroma;         // every ChromaSteps steps
        private const int ChromaSteps = 10;
        public double Period;                       // of a beat, 0 when there is none
        public double Beat0;                        // time of beat 0
        public double Sureness;
        public int Bar;                             // which of four beats begins a bar

        public Side(MixPiece piece, int rate, bool end)
        {
            (Piece, Rate, Seconds, _end) = (piece, rate, piece.Frames / (double)rate, end);
            var steps = (int)(Seconds / StepSeconds);
            Level = new float[steps];
            VoiceLevel = new float[steps];
            Envelope(piece.Samples, rate, Level);
            var sorted = Level.ToArray();
            Array.Sort(sorted);
            Loudness = sorted[(int)(steps * 0.8)];
            var floor = Math.Max(Loudness * 0.02, 0.0015);
            int from = 0, to = steps - 1;
            while (from < steps - 1 && Level[from] < floor) from++;
            while (to > from && Level[to] < floor) to--;
            (Begin, End) = (from * StepSeconds, (to + 1) * StepSeconds);
            RunsOut = Seconds - End < 0.05 && Mean(Level, Seconds - 0.3, Seconds) > Loudness * 0.2;
            RunsIn = Begin < 0.05 && Mean(Level, 0, 0.3) > Loudness * 0.1;
            (_onset, _bass, _chroma) = Spectrum(piece.Samples, rate, steps);
            _usual = Mean(_onset, Begin, End);
            FindBeats(end);
        }

        public void Listen(Func<float[], float[]?>? voices)
        {
            // Only where a transition can be: this is by far the most work of all.
            var (from, to) = _end ? (End - LongestSeconds - MostDropped, End + 0.5) : (Begin - 0.5, Begin + LongestSeconds + 6);
            int first = Math.Max(0, (int)(from * Rate)), last = Math.Min(Piece.Frames, (int)(to * Rate));
            if (voices?.Invoke(Piece.Samples[(2 * first)..(2 * last)]) is not { } voice || voice.Length != 2 * (last - first)) return;
            Voice = new float[Piece.Samples.Length];
            voice.CopyTo(Voice, 2 * first);
            voice = Voice;
            Envelope(voice, Rate, VoiceLevel);
            // What the network leaves behind where nobody sings is not a voice.
            for (var i = 0; i < VoiceLevel.Length; i++) if (VoiceLevel[i] < Math.Max(Loudness * 0.12, Level[i] * 0.2)) VoiceLevel[i] = 0;
        }

        private static void Envelope(float[] stereo, int rate, float[] level)
        {
            for (var i = 0; i < level.Length; i++)
            {
                // Half a window to each side, so that the level belongs to its moment.
                int from = Math.Max(0, (int)((i - 1) * StepSeconds * rate)), to = Math.Min(stereo.Length / 2, (int)((i + 2) * StepSeconds * rate));
                double sum = 0;
                for (var k = 2 * from; k < 2 * to; k++) sum += stereo[k] * stereo[k];
                level[i] = (float)Math.Sqrt(sum / Math.Max(1, 2 * (to - from)));
            }
        }

        /// <summary>How suddenly sound begins, in all and in the bass, and which notes sound.</summary>
        private static (float[], float[], float[][]) Spectrum(float[] stereo, int rate, int steps)
        {
            const int size = 2048;
            var skip = Math.Max(1, (int)Math.Round(rate / 22050.0));
            var low = rate / (double)skip;
            var count = stereo.Length / 2 / skip;
            var mono = new float[count];
            for (var i = 0; i < count; i++)
            {
                float sum = 0;
                for (var k = 0; k < skip; k++) sum += stereo[2 * (i * skip + k)] + stereo[2 * (i * skip + k) + 1];
                mono[i] = sum / (2 * skip);
            }
            var window = Enumerable.Range(0, size).Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size))).ToArray();
            // Bands a third of an octave wide or so, and the note every bin belongs to.
            var band = new int[size / 2];
            var note = new int[size / 2];
            for (var k = 0; k < size / 2; k++)
            {
                var hz = k * low / size;
                band[k] = hz < 30 ? -1 : Math.Min(Bands - 1, (int)(Math.Log2(hz / 30) * Bands / Math.Log2(low / 2 / 30)));
                note[k] = hz is > 110 and < 2000 ? ((int)Math.Round(12 * Math.Log2(hz / 440)) % 12 + 12) % 12 : -1;
            }
            var (onset, bass, chroma) = (new float[steps], new float[steps], new float[steps / ChromaSteps + 1][]);
            for (var i = 0; i < chroma.Length; i++) chroma[i] = new float[12];
            var (re, im, now, before) = (new float[size], new float[size], new float[Bands], new float[Bands]);
            for (var i = 0; i < steps; i++)
            {
                var from = (int)(i * StepSeconds * low) - size / 2;
                for (var k = 0; k < size; k++) (re[k], im[k]) = (from + k >= 0 && from + k < count ? mono[from + k] * window[k] : 0, 0);
                Transform(re, im);
                Array.Clear(now);
                var notes = chroma[i / ChromaSteps];
                for (var k = 1; k < size / 2; k++)
                {
                    var power = re[k] * re[k] + im[k] * im[k];
                    if (band[k] >= 0) now[band[k]] += power;
                    if (note[k] >= 0) notes[note[k]] += MathF.Sqrt(power);
                }
                float sum = 0, deep = 0;
                for (var b = 0; b < Bands; b++)
                {
                    now[b] = MathF.Log(1 + 100 * now[b] / size);
                    var rise = Math.Max(0, now[b] - before[b]);
                    sum += rise;
                    if (b < 5) deep += rise;
                }
                (now, before) = (before, now);
                (onset[i], bass[i]) = i == 0 ? (0, 0) : (sum, deep);
            }
            // Only what stands out from its surroundings is a beat.
            var clear = new float[steps];
            double around = 0;
            const int reach = 40;
            for (var i = -reach; i < steps; i++)
            {
                if (i + reach < steps) around += onset[i + reach];
                if (i - reach - 1 >= 0) around -= onset[i - reach - 1];
                if (i >= 0) clear[i] = (float)Math.Max(0, onset[i] - around / (Math.Min(steps - 1, i + reach) - Math.Max(0, i - reach) + 1));
            }
            return (clear, bass, chroma);
        }

        // ---- beats ---------------------------------------------------------------------------------

        /// <summary>Finds an even grid of beats near the seam: the last 24 seconds of the first song, the first 24 of the second.</summary>
        private void FindBeats(bool end)
        {
            var span = Math.Min(24, End - Begin);
            if (span < 6) return;
            int from = (int)((end ? End - span : Begin) / StepSeconds), count = (int)(span / StepSeconds);
            var part = _onset.AsSpan(from, Math.Min(count, _onset.Length - from)).ToArray();
            count = part.Length;
            double mean = 0, square = 0;
            foreach (var v in part) (mean, square) = (mean + v, square + v * v);
            mean /= count;
            if (square <= 0 || mean <= 0) return;

            // The period: what the onsets have in common with themselves a beat, two and four beats later.
            double Same(double lag)
            {
                double sum = 0;
                var whole = (int)lag;
                var rest = lag - whole;
                for (var i = 0; i + whole + 1 < count; i++) sum += part[i] * (part[i + whole] * (1 - rest) + part[i + whole + 1] * rest);
                return sum / (count - whole);
            }
            double best = 0, period = 0;
            for (var bpm = 62.0; bpm < 190; bpm *= 1.004)
            {
                var lag = 60 / bpm / StepSeconds;
                var taste = Math.Exp(-0.5 * Math.Pow(Math.Log2(bpm / 118) / 0.75, 2)); // tempi people tap to
                var score = (Same(lag) + 0.7 * Same(2 * lag) + 0.7 * Same(4 * lag)) * taste;
                if (score > best) (best, period) = (score, lag);
            }
            if (period == 0) return;

            // Period and place together, ever finer: the grid that meets the most onsets.
            double Grid(double p, double at)
            {
                double sum = 0;
                var n = 0;
                for (var t = at; t < count - 1; t += p, n++)
                {
                    var i = (int)t;
                    sum += part[i] + (part[i + 1] - part[i]) * (t - i);
                }
                return n == 0 ? 0 : sum / n;
            }
            double place = 0;
            best = -1;
            for (var p = period * 0.975; p <= period * 1.025; p += period * 0.0008)
                for (double at = 0; at < p; at += 1)
                    if (Grid(p, at) is var s && s > best) (best, Period, place) = (s, p, at);
            for (var width = 0.0008; width > 0.00002; width /= 2)
            {
                var (p0, at0) = (Period, place);
                for (var i = -2; i <= 2; i++)
                    for (var k = -2; k <= 2; k++)
                        if (p0 * (1 + i * width / 2) is var p && at0 + k * width * 300 is var at && at >= 0 && Grid(p, at) is var s && s > best) (best, Period, place) = (s, p, at);
            }
            Sureness = best / mean;
            Period *= StepSeconds;
            Beat0 = (from + place) * StepSeconds;

            // Where bars begin: the bass strikes and the harmony changes there.
            var scores = new double[4];
            for (var k = (int)Math.Ceiling((from * StepSeconds - Beat0) / Period); Time(k) < (from + count) * StepSeconds - Period; k++)
            {
                if (Time(k) < Period) continue;
                scores[(k % 4 + 4) % 4] += Peak(_bass, Time(k)) * 0.4 + 6 * (1 - Alike(Notes(Time(k) - 2 * Period, Time(k)), Notes(Time(k), Time(k) + 2 * Period)));
            }
            Bar = Array.IndexOf(scores, scores.Max());
        }

        private static float Peak(float[] of, double time)
        {
            float best = 0;
            for (var i = (int)(time / StepSeconds) - 2; i <= (int)(time / StepSeconds) + 3; i++) if (i >= 0 && i < of.Length) best = Math.Max(best, of[i]);
            return best;
        }

        public double Time(double beat) => Beat0 + beat * Period;
        public double BeatAt(double time) => (time - Beat0) / Period;
        /// <summary>The first beat that begins a bar, at or after a time.</summary>
        public int BarAfter(double time)
        {
            var k = (int)Math.Ceiling(BeatAt(time) - 1e-6);
            while ((k % 4 + 4) % 4 != Bar) k++;
            return k;
        }

        // ---- questions -----------------------------------------------------------------------------

        public static double Mean(float[] of, double from, double to)
        {
            int a = Math.Max(0, (int)(from / StepSeconds)), b = Math.Min(of.Length, (int)Math.Ceiling(to / StepSeconds));
            double sum = 0;
            for (var i = a; i < b; i++) sum += of[i] * of[i];
            return b > a ? Math.Sqrt(sum / (b - a)) : 0;
        }

        /// <summary>Seconds of singing between two times.</summary>
        public double Sings(double from, double to)
        {
            int a = Math.Max(0, (int)(from / StepSeconds)), b = Math.Min(VoiceLevel.Length, (int)(to / StepSeconds)), n = 0;
            for (var i = a; i < b; i++) if (VoiceLevel[i] > 0) n++;
            return n * StepSeconds;
        }

        /// <summary>How much of a beat there is between two times, 0 for held notes, 1 for what is usual in this song.</summary>
        public double Drums(double from, double to) => _usual > 0 ? Math.Min(1, Mean(_onset, from, to) / _usual) : 0;

        public bool Swings => Sureness > 2.2;

        public bool SingsAt(double time) => (int)(time / StepSeconds) is var i && i >= 0 && i < VoiceLevel.Length && VoiceLevel[i] > 0;

        public double[] Notes(double from, double to)
        {
            var sum = new double[12];
            int a = Math.Max(0, (int)(from / StepSeconds / ChromaSteps)), b = Math.Min(_chroma.Length, Math.Max(a + 1, (int)(to / StepSeconds / ChromaSteps)));
            for (var i = a; i < b; i++) for (var n = 0; n < 12; n++) sum[n] += _chroma[i][n];
            return sum;
        }

        /// <summary>1 when the same notes sound in the same measure, about 0 when none does.</summary>
        public static double Alike(double[] x, double[] y)
        {
            double mx = x.Average(), my = y.Average(), xy = 0, xx = 1e-12, yy = 1e-12;
            for (var n = 0; n < 12; n++) (xy, xx, yy) = (xy + (x[n] - mx) * (y[n] - my), xx + (x[n] - mx) * (x[n] - mx), yy + (y[n] - my) * (y[n] - my));
            return Math.Max(0, xy / Math.Sqrt(xx * yy));
        }
    }

    // ---- deciding ------------------------------------------------------------------------------

    /// <param name="Fold">Beats of the second song to one of the first: 1, 2 or a half.</param>
    /// <param name="Start">Where the overlap begins in the first song; with a beat, a bar line.</param>
    /// <param name="Meet">What of the second song sounds there. All that comes before it already sounds under the first song.</param>
    private sealed record Plan(bool OnBeat, double Start, double Meet, double Length, int Beats, double Fold, double Cost, double Dropped, double Clash);

    private static Plan? Choose(Side a, Side b)
    {
        Plan? best = null;
        // Tempo of the second as the first counts it.
        double fold = 1, stretch = double.MaxValue;
        if (a.Period > 0 && b.Period > 0)
            foreach (var f in new[] { 1, 2, 0.5 })
                if (Math.Abs(Math.Log(b.Period * f / a.Period)) is var s && s < Math.Abs(stretch)) (fold, stretch) = (f, s);
        var together = a.Swings && b.Swings && stretch < MostStretch;

        if (together)
        {
            var bar = b.BarAfter(b.Begin - 0.05);
            foreach (var beats in new[] { 4, 8, 16, 32 })
            {
                var length = beats * a.Period;
                if (length is < 1.9 or > LongestSeconds) continue;
                // A quiet beginning may lie under the first song for some bars before that starts to leave.
                for (var meet = bar; meet <= bar + 24 && b.Time(meet) - b.Begin < 14 && b.Time(meet) + beats * b.Period * fold <= b.Seconds - 2; meet += fold == 0.5 ? 8 : 4)
                    for (var k = a.BarAfter(Math.Max(a.Begin + 2, a.End - MostDropped - length)); a.Time(k) + length <= a.End + a.Period * 0.6; k += 4)
                        Try(new Plan(true, a.Time(k), b.Time(meet), length, beats, fold, 0.35 * stretch / MostStretch, 0, 0));
            }
        }
        foreach (var length in new[] { 1.2, 2.5, 4, 6, 9 })
        {
            if (b.Begin + length > b.Seconds - 2) continue;
            var from = Math.Max(a.Begin + 2, a.End - MostDropped - length);
            // The first beat of the second song falls on a beat of the first, even though they go on at different speeds.
            var lead = a.Swings && b.Swings ? b.Time(Math.Ceiling(b.BeatAt(b.Begin - 0.05))) - b.Begin : 0;
            for (var t = a.Swings ? a.Time(Math.Ceiling(a.BeatAt(from + lead))) - lead : from; t + length <= a.End + 0.3; t += a.Swings ? a.Period : 0.5)
                for (var under = 0.0; under <= 9; under += 1.5)
                    Try(new Plan(false, t, b.Begin + under, length, 0, 1, together ? 1.1 : 0.4, 0, 0)); // a beat that breaks off is heard
        }
        return best;

        void Try(Plan p)
        {
            double over = p.Start + p.Length, cost = p.Cost, clash = 0, rough = 0, hole = 0, fight = 0;
            // Music of the first song nobody will hear, by how loud it is; a voice counts more.
            double dropped = 0;
            for (var t = over; t < a.End; t += 0.1) dropped += 0.1 * Math.Min(1, Side.Mean(a.Level, t, t + 0.1) / a.Loudness);
            var unheard = a.Sings(over, a.End);
            cost += 0.12 * dropped + 1.2 * unheard;
            if (dropped > MostDropped) return;
            // The first voice should be done by the middle; what comes later is faded out in mid-word.
            cost += 0.7 * a.Sings(p.Start + p.Length * 0.6, over);
            // Listen in on it, from the first sound of the second song to the last of the first.
            var pace = p.OnBeat ? b.Period * p.Fold / a.Period : 1;
            var ahead = (p.Meet - b.Begin) / pace;
            if (p.Start - ahead < a.Begin + 2 || ahead + p.Length > LongestSeconds) return;
            var parts = Math.Clamp((int)((ahead + p.Length) / 0.9), 6, 24);
            var wide = (ahead + p.Length) / parts / 2;
            for (var i = 0; i < parts; i++)
            {
                double time = -ahead + (2 * i + 1) * wide, ta = p.Start + time, tb = p.Meet + time * pace;
                var (ga, gb) = Curves(p.OnBeat, time / p.Length, ahead / p.Length);
                double la = Side.Mean(a.Level, ta - wide, ta + wide) * ga / a.Loudness, lb = Side.Mean(b.Level, tb - wide, tb + wide) * gb / b.Loudness;
                if (a.SingsAt(ta) && b.SingsAt(tb)) clash += 2 * wide;
                // Notes that do not belong together, as far as both are heard.
                var both = Math.Min(1, 2 * Math.Min(la, lb));
                rough += both * (1 - Side.Alike(a.Notes(ta - wide, ta + wide), b.Notes(tb - wide, tb + wide))) * 2 * wide;
                // Two sets of drums at different speeds.
                if (!p.OnBeat && a.Period > 0 && b.Period > 0) fight += both * a.Drums(ta - wide, ta + wide) * b.Drums(tb - wide, tb + wide) * 2 * wide;
                // Too little of both leaves a hole.
                hole += Math.Max(0, 0.6 - Math.Sqrt(la * la + lb * lb)) * 2 * wide;
            }
            // Right after it the second song stands alone.
            hole += 0.5 * Math.Max(0, 0.5 - Side.Mean(b.Level, p.Meet + p.Length * pace, p.Meet + p.Length * pace + 3) / b.Loudness) * 3;
            cost += 0.45 * clash + 0.09 * rough + 0.6 * hole + 0.5 * Math.Max(0, fight - 0.5);
            // Longer is smoother, as long as nothing speaks against it.
            cost -= 0.38 * Math.Log2(1 + p.Length / 2);
            // A song that has not begun to end yet is not interrupted without need.
            cost += 0.035 * Math.Max(0, a.End - over);
            if (best is null || cost < best.Cost) best = p with { Cost = cost, Dropped = dropped, Clash = clash };
        }
    }

    // ---- mixing --------------------------------------------------------------------------------

    /// <summary>How loud either song is at a point of the overlap, 0 to 1. The second is there early and the first leaves late; what is too much is evened out.</summary>
    /// <param name="before">How long the second song has been under the first when the overlap begins, in overlaps.</param>
    private static (double Out, double In) Curves(bool onBeat, double at, double before)
    {
        if (at >= 1) return (0, 1);
        double leave = Smooth(onBeat || before > 0 ? (at - 0.25) / 0.75 : at), come = Smooth(onBeat || before > 0 ? (at + before) / (0.7 + before) : at);
        // Under the first song only as loud as a beginning should be.
        return (Math.Cos(leave * Math.PI / 2), Math.Sin(come * Math.PI / 2));
    }

    private static double Smooth(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    private static Transition Render(Side a, Side b, Plan p, int rate)
    {
        // What of the second song lies before the meeting point sounds under the first.
        var ahead = p.Meet - b.Begin;
        double slow = p.OnBeat ? a.Period : 1, fast = p.OnBeat ? b.Period * p.Fold : 1; // length of a beat at either end
        var before = ahead / fast;                                      // in beats
        var beats = p.OnBeat ? p.Beats : p.Length;

        // Time runs in the tempo of the first song, then glides over to that of the second, and has arrived half a beat before the end.
        double Beat(double x) => slow * Math.Pow(fast / slow, Smooth(x / Math.Max(0.5, beats - 0.5)));
        const int grain = 64;
        // When the first song has to stop in full swing, the room goes on sounding for a moment.
        var echo = !p.OnBeat && Side.Mean(a.Level, p.Start + p.Length * 0.5, p.Start + p.Length) > a.Loudness * 0.3;
        var after = p.OnBeat ? 0.5 / fast : echo ? 1.8 : 0.12; // a little more of the second song alone, so that it runs evenly at the seam
        var places = new List<(double A, double B, double X)>();
        double x = -before, sum = 0;
        while (x < beats + after)
        {
            places.Add((p.Start + x * slow, p.Meet + x * fast, x));
            var pace = Beat(x);
            x += grain / (double)rate / pace;
            sum += grain;
        }
        var frames = places.Count * grain;
        double At(int frame, bool second)
        {
            var i = Math.Min(places.Count - 1, frame / grain);
            var j = Math.Min(places.Count - 1, i + 1);
            var part = frame % grain / (double)grain;
            return second ? places[i].B + (places[j].B - places[i].B) * part : places[i].A + (places[j].A - places[i].A) * part;
        }
        double Phase(int frame) => places[Math.Min(places.Count - 1, frame / grain)].X;

        var cut = (long)Math.Round(places[0].A * rate);
        var headFrom = (long)Math.Round(places[0].B * rate);
        var one = Stretch(a, rate, frames, cut, f => At(f, false) * rate, out _);
        var two = Stretch(b, rate, frames, headFrom, f => At(f, true) * rate, out var resume);

        // The bass is handed over at the bar line in the middle, or where the second song's own bass begins.
        var swap = p.OnBeat ? (p.Beats >= 8 ? Math.Round(p.Beats / 8.0) * 4 : 2) : beats / 2;
        var hand = p.OnBeat ? 1.0 : Math.Min(0.5, beats / 3);
        // The first voice may finish its phrase; the second gets its turn after that.
        var turn = beats * 0.6;
        if (a.Voice.Length > 0)
        {
            for (var k = 0; k < places.Count; k++)
                if (places[k].X > beats * 0.25 && places[k].X < turn && !a.SingsAt(places[k].A) && b.SingsAt(places[k].B)) { turn = places[k].X; break; }
        }

        var lowA = Bass(one.Band, rate);
        var lowB = Bass(two.Band, rate);
        // The second song begins as loud as the first was and ends up as loud as it is.
        double wasA = Side.Mean(a.Level, places[0].A - 4, places[0].A), isB = Side.Mean(b.Level, places[^1].B, places[^1].B + 4);
        var level = Math.Clamp(wasA > 0 && isB > 0 ? wasA / isB : 1, 0.55, 1.8);

        var mix = new float[frames * 2];
        var room = echo ? new float[frames * 2] : [];
        for (var f = 0; f < frames; f++)
        {
            var t = Phase(f) + f % grain / (double)grain * (places.Count > 1 ? (places[^1].X - places[0].X) / (places.Count - 1) : 0);
            var (outA, inB) = Curves(p.OnBeat, t / beats, before / beats);
            var h = Smooth((t - swap) / hand + 0.5) * Math.PI / 2;
            double lowOut = Math.Cos(h) * Math.Min(1, outA * 1.6), lowIn = Math.Sin(h);
            if (t >= beats) (lowOut, lowIn) = (0, 1);
            var voiceOut = t >= beats ? 0 : Math.Min(1, 1 - Smooth((t - turn) / (p.OnBeat ? 1.5 : 0.6) + 0.2));
            var voiceIn = Math.Max(Smooth((t - turn) / (p.OnBeat ? 1 : 0.5) + 0.6), t >= beats ? 1 : 0) * Math.Max(inB, 0.9);
            if (a.Voice.Length == 0) voiceOut = outA;
            if (b.Voice.Length == 0) voiceIn = inB;
            var even = Math.Exp(Math.Log(level) * (1 - Smooth(t / beats)));
            for (var c = 0; c < 2; c++)
            {
                var i = 2 * f + c;
                if (echo) room[i] = (float)((one.Band[i] - lowA[i] + one.Voice[i]) * outA * Smooth(t / beats * 1.5));
                mix[i] = (float)((one.Band[i] - lowA[i]) * outA + lowA[i] * lowOut + one.Voice[i] * voiceOut
                                 + even * ((two.Band[i] - lowB[i]) * inB + lowB[i] * lowIn + two.Voice[i] * voiceIn));
            }
        }
        if (echo)
        {
            Reverberate(room, rate);
            var fadeFrom = frames - (int)(1.2 * rate);
            for (var f = 0; f < frames; f++)
            {
                var g = (float)(0.22 * (1 - Smooth((f - fadeFrom) / (double)(frames - fadeFrom - 256))));
                (mix[2 * f], mix[2 * f + 1]) = (mix[2 * f] + g * room[2 * f], mix[2 * f + 1] + g * room[2 * f + 1]);
            }
        }
        Level(mix, rate, wasA, isB);

        // Where the listener is: with the first song until the second is the louder one.
        var list = new List<MixPlace>();
        for (var f = 0; f < frames; f += 2048)
        {
            var second = Phase(f) >= Math.Min(turn, beats * 0.5);
            list.Add(new MixPlace(f, second, second ? b.Piece.From + (long)(At(f, true) * rate) : a.Piece.From + (long)(At(f, false) * rate)));
        }
        return new Transition(a.Piece.From + cut, mix, b.Piece.From + resume, list,
            new MixReport(p.OnBeat, frames / (double)rate, p.Beats, a.Period > 0 ? 60 / a.Period : 0, b.Period > 0 ? 60 / b.Period / p.Fold : 0, p.Cost, p.Dropped, p.Clash, a.Sings(0, a.Seconds), b.Sings(0, b.Seconds)));
    }

    /// <summary>
    /// Lays a song out along a line of places. While its own pace will do, its samples are simply copied; once it is off by more
    /// than a hundredth of a second, it is spliced over to where it should be, where the waves fit together best.
    /// </summary>
    private static (float[] Band, float[] Voice) Stretch(Side s, int rate, int frames, long from, Func<int, double> place, out long next)
    {
        var (band, voice) = (new float[frames * 2], new float[frames * 2]);
        var source = s.Piece.Samples;
        var total = s.Piece.Frames;
        int splice = rate / 50, search = rate / 90, off = rate / 110; // 20 ms, 11 ms, 9 ms
        var at = from;     // source frame of output frame `done`
        var old = long.MinValue;
        var fade = 0;      // frames of the splice still to come
        for (var f = 0; f < frames; f++)
        {
            if (fade == 0 && f % 256 == 0 && Math.Abs(place(f) - at) > off)
            {
                // Over the next splice frames both should look alike.
                var want = (long)Math.Round(place(f));
                double best = double.MinValue;
                var to = want;
                for (var d = -search; d <= search; d += 2)
                {
                    var c = want + d;
                    if (c < 0 || c + splice >= total || at + splice >= total || at < 0) continue;
                    double xy = 0, xx = 1e-9, yy = 1e-9;
                    for (var i = 0; i < splice; i += 4)
                    {
                        double x = source[2 * (at + i)] + source[2 * (at + i) + 1], y = source[2 * (c + i)] + source[2 * (c + i) + 1];
                        (xy, xx, yy) = (xy + x * y, xx + x * x, yy + y * y);
                    }
                    var fit = xy / Math.Sqrt(xx * yy) - 0.15 * Math.Abs(d) / search;
                    if (fit > best) (best, to) = (fit, c);
                }
                (old, at, fade) = (at, to, splice);
            }
            var up = fade > 0 ? 0.5f - 0.5f * MathF.Cos(MathF.PI * (splice - fade) / splice) : 1;
            for (var c = 0; c < 2; c++)
            {
                float whole = 0, sung = 0;
                Add(at, up);
                if (fade > 0) Add(old, 1 - up);
                (band[2 * f + c], voice[2 * f + c]) = (whole - sung, sung);

                void Add(long i, float gain)
                {
                    if (i < 0 || i >= total) return;
                    whole += gain * source[2 * i + c];
                    if (s.Voice.Length > 0) sung += gain * s.Voice[2 * i + c];
                }
            }
            at++;
            if (fade > 0) { old++; fade--; }
        }
        next = at;
        return (band, voice);
    }

    /// <summary>What lies below 160 Hz. Forwards and backwards, so that taking it out leaves the rest where it was.</summary>
    private static float[] Bass(float[] stereo, int rate)
    {
        var low = stereo.ToArray();
        double w = Math.Tan(Math.PI * 160 / rate), n = 1 / (1 + Math.Sqrt(2) * w + w * w), b0 = w * w * n, a1 = 2 * (w * w - 1) * n, a2 = (1 - Math.Sqrt(2) * w + w * w) * n;
        for (var c = 0; c < 2; c++)
        {
            double z1 = 0, z2 = 0;
            for (var i = c; i < low.Length; i += 2) Step(ref low[i]);
            (z1, z2) = (0, 0);
            for (var i = low.Length - 2 + c; i >= 0; i -= 2) Step(ref low[i]);

            void Step(ref float s)
            {
                double y = b0 * s + z1;
                z1 = 2 * b0 * s - a1 * y + z2;
                z2 = b0 * s - a2 * y;
                s = (float)y;
            }
        }
        return low;
    }

    /// <summary>A room: eight delays that feed each other, two seconds long.</summary>
    private static void Reverberate(float[] stereo, int rate)
    {
        double[] ms = [29.7, 37.1, 41.1, 43.7, 53.3, 59.9, 67.7, 73.1];
        var lines = ms.Select(m => new float[(int)(m * rate / 1000)]).ToArray();
        var keep = ms.Select(m => (float)Math.Pow(10, -3 * m / 1000 / 1.9)).ToArray();
        var (at, soft, now) = (new int[8], new float[8], new float[8]);
        for (var i = 0; i < stereo.Length; i += 2)
        {
            float sum = 0;
            for (var k = 0; k < 8; k++)
            {
                soft[k] += 0.55f * (lines[k][at[k]] - soft[k]); // high notes die away first
                now[k] = soft[k];
                sum += now[k];
            }
            sum *= 0.25f; // a Householder matrix: nothing is lost or gained
            for (var k = 0; k < 8; k++)
            {
                lines[k][at[k]] = (now[k] - sum) * keep[k] + stereo[i + (k & 1)] * 0.5f;
                if (++at[k] == lines[k].Length) at[k] = 0;
            }
            (stereo[i], stereo[i + 1]) = (now[0] + now[2] - now[4] + now[6], now[1] - now[3] + now[5] + now[7]);
        }
    }

    /// <summary>Evens out dips and bumps: the loudness goes straight from that of the first song to that of the second.</summary>
    private static void Level(float[] mix, int rate, double from, double to)
    {
        if (from <= 0 || to <= 0) return;
        var step = rate / 20;
        var count = mix.Length / 2 / step;
        if (count < 8) return;
        var level = new double[count];
        for (var i = 0; i < count; i++)
        {
            double sum = 0;
            for (var k = 2 * i * step; k < 2 * (i + 1) * step; k++) sum += mix[k] * mix[k];
            level[i] = sum / (2 * step);
        }
        var gain = new double[count + 1];
        for (var i = 0; i < count; i++)
        {
            double sum = 0;
            var n = 0;
            for (var k = Math.Max(0, i - 8); k <= Math.Min(count - 1, i + 8); k++, n++) sum += level[k];
            var want = Math.Log(from) + (Math.Log(to) - Math.Log(from)) * i / (count - 1);
            var db = Math.Clamp((want - 0.5 * Math.Log(sum / n + 1e-12)) * 8.686, -5, 4);
            // Not at the ends, where the songs are themselves.
            gain[i] = db * 0.8 * Smooth(Math.Min(i, count - 1 - i) / 12.0);
        }
        for (var pass = 0; pass < 3; pass++)
            for (int i = 1; i < count - 1; i++) gain[i] = (gain[i - 1] + 2 * gain[i] + gain[i + 1]) / 4;
        gain[count] = 0;
        for (var f = 0; f < mix.Length / 2; f++)
        {
            var i = Math.Min(count - 1, f / step);
            var g = (float)Math.Pow(10, (gain[i] + (gain[i + 1] - gain[i]) * (f % step) / step) / 20);
            (mix[2 * f], mix[2 * f + 1]) = (mix[2 * f] * g, mix[2 * f + 1] * g);
        }
    }

    /// <summary>In place, a power of two long.</summary>
    private static void Transform(float[] re, float[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (re[i], re[j], im[i], im[j]) = (re[j], re[i], im[j], im[i]);
        }
        for (var size = 2; size <= n; size *= 2)
        {
            var angle = -2 * Math.PI / size;
            for (var k = 0; k < size / 2; k++)
            {
                float c = (float)Math.Cos(angle * k), s = (float)Math.Sin(angle * k);
                for (var i = k; i < n; i += size)
                {
                    var j = i + size / 2;
                    float x = re[j] * c - im[j] * s, y = re[j] * s + im[j] * c;
                    (re[j], im[j], re[i], im[i]) = (re[i] - x, im[i] - y, re[i] + x, im[i] + y);
                }
            }
        }
    }
}
