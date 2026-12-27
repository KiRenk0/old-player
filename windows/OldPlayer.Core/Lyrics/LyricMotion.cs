namespace OldPlayer.Core.Lyrics;

/// <summary>Where a word stands: visual row, distance from the left, width without the space after it.</summary>
public readonly record struct PlacedWord(int Row, double X, double Width);

/// <summary>Up to where a line is sung. Everything in rows above is; in this row the light fades out around <paramref name="X"/>.</summary>
public readonly record struct SungEdge(int Row, double X);

/// <summary>How a letter of a word moves while it is sung, in parts of the letter size.</summary>
public readonly record struct LetterPose(double Rise, double Scale, double Glow);

/// <summary>Lays words out in rows. The views measure and draw them; the rest is the same everywhere.</summary>
public static class LyricFlow
{
    public static PlacedWord[] Place(IReadOnlyList<double> full, IReadOnlyList<double> bare, double width, bool right) => Place(full, bare, width, right ? 1.0 : 0.0);

    /// <param name="full">Widths with the spaces after the words.</param>
    /// <param name="bare">Widths without.</param>
    /// <param name="align">Where the rows stand: 0 at the left, 0.5 in the middle, 1 at the right.</param>
    public static PlacedWord[] Place(IReadOnlyList<double> full, IReadOnlyList<double> bare, double width, double align)
    {
        var placed = new PlacedWord[full.Count];
        double x = 0;
        int row = 0, begin = 0;
        for (var i = 0; i <= full.Count; i++)
        {
            if (i == full.Count || i > begin && x + bare[i] > width)
            {
                if (align > 0 && i > begin)
                {
                    var shift = (width - placed[i - 1].X - placed[i - 1].Width) * align;
                    for (var k = begin; k < i; k++) placed[k] = placed[k] with { X = placed[k].X + shift };
                }
                if (i == full.Count) break;
                (x, begin) = (0, i);
                row++;
            }
            placed[i] = new PlacedWord(row, x, bare[i]);
            x += full[i];
        }
        return placed;
    }

    /// <param name="soft">Half the width of the fade.</param>
    public static SungEdge Edge(IReadOnlyList<KaraokeToken> words, PlacedWord[] placed, double ms, double soft)
    {
        var i = -1;
        while (i + 1 < words.Count && words[i + 1].StartMs <= ms) i++;
        if (i < 0) return new SungEdge(0, double.NegativeInfinity);
        int from = i, to = i;
        while (from > 0 && placed[from - 1].Row == placed[i].Row) from--;
        while (to + 1 < words.Count && placed[to + 1].Row == placed[i].Row) to++;
        double left = placed[from].X, right = placed[to].X + placed[to].Width;
        var x = placed[i].X + placed[i].Width * Math.Clamp((ms - words[i].StartMs) / Math.Max(1.0, words[i].EndMs - words[i].StartMs), 0, 1);
        // Begins quite dark and ends quite light, without a jump on the way.
        return new SungEdge(placed[i].Row, x + soft * (2 * (x - left) / Math.Max(1, right - left) - 1));
    }

    /// <summary>Every word rises a little as it is sung and stays there. One that is held for long also swells and glows, letter after letter.</summary>
    public static LetterPose Pose(KaraokeToken word, bool last, int letter, int letters, double ms)
    {
        if (ms <= word.StartMs) return new LetterPose(0, 1, 0);
        double length = word.EndMs - word.StartMs;
        var rise = 1 - Math.Pow(1 - Math.Min(1, (ms - word.StartMs) / Math.Max(700, length)), 3);
        if (length < 1000 || letters > 7) return new LetterPose(0.05 * rise, 1, 0);
        var d = length / 2000;
        var amount = Math.Min(1.2, (d > 1 ? Math.Sqrt(d) : d * d * d) * (last ? 0.96 : 0.6));
        if (last) length *= 1.2;
        var t = Math.Clamp((ms - word.StartMs - length / 2.5 / letters * letter) / length, 0, 1);
        var bell = 1 - Math.Abs(2 * t - 1);
        bell = bell * bell * (3 - 2 * bell);
        return new LetterPose(0.05 * rise + 0.025 * bell * amount, 1 + 0.1 * bell * amount, Math.Min(0.8, bell * amount));
    }
}

/// <summary>
/// Moves the lines the way Apple Music does: the line being sung glides to its place on a spring and the lines below follow one
/// after the other; the further a line is from being sung, the dimmer and more blurred it is; a long rest shows three dots.
/// The same class is in the Kotlin and Swift cores.
/// </summary>
public sealed class LyricMotion
{
    private const double Stiffness = 100, Damping = 16.7, StaggerSeconds = 0.05, AnchorPart = 0.3;
    public const double SmallScale = 0.97;

    private struct Row
    {
        public double Top, Height, Y, Speed, Target, Wait, Active, Opacity, Blur;
    }

    private Row[] _rows = [];
    private LyricDocument _document = LyricDocument.Empty;
    private bool _fresh = true;
    private int _focus = int.MinValue;
    private double _browse, _slot, _clock = double.NaN;

    public int Count => _rows.Length;
    /// <summary>The line being sung, -1 before the first.</summary>
    public int Current { get; private set; } = -1;
    /// <summary>The position smoothed to the frame, in ms.</summary>
    public double Now => double.IsNaN(_clock) ? 0 : _clock;
    public double Y(int i) => _rows[i].Y;
    public double Height(int i) => _rows[i].Height;
    /// <summary>1 while the line is sung, 0 otherwise, with a short way in between.</summary>
    public double Active(int i) => _rows[i].Active;
    public double Opacity(int i) => _rows[i].Opacity;
    /// <summary>Radius in parts of the letter size.</summary>
    public double Blur(int i) => _rows[i].Blur;
    public double Scale(int i) => SmallScale + (1 - SmallScale) * _rows[i].Active;

    /// <summary>The three dots: where they are, how large (0: none), and how far the rest is over.</summary>
    public (double Y, double Scale, double Progress) Dots { get; private set; }

    public void Lay(LyricDocument document, IReadOnlyList<double> heights)
    {
        var same = ReferenceEquals(document, _document) && heights.Count == _rows.Length;
        _document = document;
        if (!same) (_rows, _browse, _clock, _slot) = (new Row[heights.Count], 0, double.NaN, 0);
        double y = 0;
        for (var i = 0; i < _rows.Length; i++)
        {
            (_rows[i].Top, _rows[i].Height) = (y, heights[i]);
            y += heights[i];
        }
        _fresh = true;
    }

    /// <summary>Scrolls by hand. Call before <see cref="Step"/> with browsing.</summary>
    public void Browse(double by) => _browse += by;

    /// <param name="ms">Where the song is.</param>
    /// <param name="speed">How fast it goes on, 0 when paused.</param>
    /// <param name="em">Letter size.</param>
    /// <returns>True while anything still moves.</returns>
    public bool Step(double dt, double ms, double speed, double view, double em, bool browsing)
    {
        // The sound card reports the position in steps; the eye would see them.
        if (double.IsNaN(_clock) || Math.Abs(ms - _clock) > 150) _clock = ms;
        else _clock += dt * 1000 * speed + (ms - _clock) * Math.Min(1, dt * (speed > 0 ? 4 : 20));

        var count = _rows.Length;
        if (count == 0) return false;
        if (!_document.Synced)
        {
            var most = Math.Max(0, _rows[^1].Top + _rows[^1].Height - view + em);
            _browse = Math.Clamp(_browse, 0, most);
            for (var i = 0; i < count; i++) (_rows[i].Y, _rows[i].Opacity, _rows[i].Active, _rows[i].Blur) = (_rows[i].Top - _browse + em * 0.5, 1, 1, 0);
            Dots = default;
            return false;
        }

        var now = _clock;
        Current = _document.IndexAt((int)now);
        var rest = _document.CountdownState((int)now);
        var focus = rest.Active ? rest.NextLineIndex : Math.Max(0, Current);
        // The dots leave shortly before the next line comes.
        var dots = rest.Active && rest.RemainingMs > 350;
        var goal = dots ? em * 1.5 : 0;
        _slot = _fresh ? goal : _slot + (goal - _slot) * (1 - Math.Exp(-dt * 9));
        var anchor = view * AnchorPart;

        if (!browsing) _browse = 0;
        else
        {
            var lowest = _rows[focus].Top - _rows[^1].Top;
            _browse = Math.Clamp(_browse, -_rows[focus].Top, -lowest);
        }

        // Lines on screen set out one after the other, from the top.
        var key = focus * 2 + (dots ? 1 : 0);
        if (key != _focus)
        {
            _focus = key;
            double wait = 0, by = StaggerSeconds;
            for (var i = 0; i < count; i++)
            {
                _rows[i].Wait = wait;
                if (_rows[i].Y + _rows[i].Height < 0) continue;
                wait = Math.Min(0.6, wait + by);
                if (i >= focus) by /= 1.05;
            }
        }

        var moving = Math.Abs(goal - _slot) > 0.2;
        var ease = _fresh ? 1 : 1 - Math.Exp(-dt * 7);
        var steps = Math.Max(1, (int)Math.Ceiling(dt * 120));
        for (var i = 0; i < count; i++)
        {
            ref var r = ref _rows[i];
            var target = anchor + r.Top - _rows[focus].Top + (i >= focus ? _slot : 0) - _browse;
            if (_fresh) (r.Y, r.Speed, r.Target, r.Wait) = (target, 0, target, 0);
            else if (browsing)
            {
                r.Y += (target - r.Y) * (1 - Math.Exp(-dt * 22));
                (r.Speed, r.Target, r.Wait) = (0, target, 0);
            }
            else
            {
                r.Wait -= dt;
                if (r.Wait <= 0) r.Target = target;
                for (var k = 0; k < steps; k++)
                {
                    r.Speed += (Stiffness * (r.Target - r.Y) - Damping * r.Speed) * dt / steps;
                    r.Y += r.Speed * dt / steps;
                }
            }
            var sung = i == Current && !rest.Active;
            var far = Math.Abs(i - focus);
            var opacity = browsing ? 0.55 : Math.Max(0.12, 0.4 - 0.05 * Math.Max(0, far - 1));
            var blur = browsing || sung ? 0 : Math.Min(0.16, 0.03 * Math.Max(far, 1));
            r.Active += ((sung ? 1 : 0) - r.Active) * ease;
            r.Opacity += (opacity - r.Opacity) * ease;
            r.Blur += (blur - r.Blur) * ease;
            moving |= r.Wait > 0 || Math.Abs(target - r.Y) > 0.2 || Math.Abs(r.Speed) > 1 || Math.Abs((sung ? 1 : 0) - r.Active) > 0.01 || Math.Abs(opacity - r.Opacity) > 0.005;
        }

        if (rest.Active && _slot > 0.5)
        {
            // Breathing, then a last breath before the voice comes in.
            var gone = _document.Lines[rest.NextLineIndex].StartMs - now;
            var been = gone * rest.Progress / Math.Max(0.001, 1 - rest.Progress);
            var scale = Math.Min(1, been / 500) * (1 + 0.08 * Math.Sin(been / 1000 * Math.PI * 0.7));
            if (gone < 1000) scale *= gone > 600 ? 1 + 0.2 * (1000 - gone) / 400 : 1.2 * Math.Max(0, (gone - 200) / 400);
            Dots = (_rows[rest.NextLineIndex].Y - _slot + em * 0.75, Math.Max(0, scale), rest.Progress);
            moving = true;
        }
        else Dots = default;
        _fresh = false;
        return moving;
    }
}
