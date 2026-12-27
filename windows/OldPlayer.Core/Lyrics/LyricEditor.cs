namespace OldPlayer.Core.Lyrics;

/// <summary>A line being edited. Times are null, and those of words negative, until they are set.</summary>
public sealed record EditLine(string Text, int? Start = null, int? End = null)
{
    public IReadOnlyList<LyricWord> Words { get; init; } = [];
    public string Translation { get; init; } = "";
    public string Roman { get; init; } = "";
    public bool Right { get; init; }
    public LyricLine? Background { get; init; }

    internal EditLine Moved(int by) => this with
    {
        Start = Start + by, End = End + by, Words = [.. Words.Select(w => new LyricWord(w.StartMs < 0 ? -1 : Math.Max(0, w.StartMs + by), w.EndMs < 0 ? -1 : Math.Max(0, w.EndMs + by), w.Text))],
        Background = Background is { } b ? b with { StartMs = Math.Max(0, b.StartMs + by), EndMs = Math.Max(0, b.EndMs + by), Words = [.. b.Words.Select(w => w with { StartMs = Math.Max(0, w.StartMs + by), EndMs = Math.Max(0, w.EndMs + by) })] } : null,
    };
}

/// <summary>
/// Times lyrics by tapping along with the song, line by line or word by word, and changes their text. Every change can be undone.
/// The same class is in the Kotlin and Swift cores; shared/testdata/lyric-edit.json checks all three.
/// </summary>
public sealed class LyricEditor
{
    private const int LastLineMs = 8000;

    private List<EditLine> _lines;
    private readonly Stack<(List<EditLine> Lines, int Line, int Word)> _before = new();

    public IReadOnlyList<EditLine> Lines => _lines;
    /// <summary>The line the next tap is for; as many as there are lines when all are done.</summary>
    public int Line { get; private set; }
    /// <summary>The word the next tap is for; 0 at the beginning of a line.</summary>
    public int Word { get; private set; }
    /// <summary>Whether each word is tapped, not only each line.</summary>
    public bool ByWord { get; private set; }
    public bool CanUndo => _before.Count > 0;
    public int Missing => _lines.Count(l => l.Start is null);
    /// <summary>Half-timed lyrics would lose the other half.</summary>
    public bool CanSave => _lines.Count > 0 && (Missing == 0 || Missing == _lines.Count) && Word == 0;

    public LyricEditor(LyricDocument d) => _lines = Read(d);

    private static List<EditLine> Read(LyricDocument d) => [.. d.Lines.Where(l => l.Text.Length > 0).Select(l => new EditLine(l.Text, d.Synced ? l.StartMs : null, d.Synced ? l.EndMs : null)
    {
        Words = l.Words, Translation = l.Translation ?? "", Roman = l.Roman ?? "", Right = l.Right, Background = l.Background,
    })];

    private void Remember() => _before.Push(([.. _lines], Line, Word));

    public bool Undo()
    {
        if (!_before.TryPop(out var was)) return false;
        (_lines, Line, Word) = was;
        return true;
    }

    public void SetByWord(bool on)
    {
        if (on == ByWord) return;
        ByWord = on;
        if (Word > 0) Select(Line);
    }

    /// <summary>Goes on from this line.</summary>
    public void Select(int line)
    {
        if (Word > 0) Remember(); // the line that was begun
        if (Word > 0 && Line < _lines.Count) _lines[Line] = _lines[Line] with { Words = [] };
        (Line, Word) = (Math.Clamp(line, 0, _lines.Count), 0);
    }

    /// <summary>The line or word begins now.</summary>
    public void Tap(int ms)
    {
        if (Line >= _lines.Count) return;
        ms = Math.Max(0, ms);
        Remember();
        var l = _lines[Line];
        if (!ByWord)
        {
            _lines[Line++] = l with { Start = ms, End = null, Words = [] };
            return;
        }
        var words = Word == 0 ? [.. new LyricLine(0, 0, l.Text, [], null).KaraokeWords().Select(t => new LyricWord(-1, -1, t.Text))] : l.Words.ToList();
        if (Word > 0) words[Word - 1] = words[Word - 1] with { EndMs = Math.Max(ms, words[Word - 1].StartMs) };
        words[Word] = words[Word] with { StartMs = Word > 0 ? Math.Max(ms, words[Word - 1].StartMs) : ms };
        _lines[Line] = l with { Start = Word == 0 ? ms : l.Start, End = null, Words = words };
        if (++Word == words.Count) (Line, Word) = (Line + 1, 0);
    }

    /// <summary>The line before the cursor ends now, when a rest follows.</summary>
    public void Stop(int ms)
    {
        if (Word > 0 || Line == 0 || _lines[Line - 1] is not { Start: { } start } l || ms <= start) return;
        Remember();
        var words = l.Words.ToList();
        if (words.Count > 0) words[^1] = words[^1] with { EndMs = Math.Max(ms, words[^1].StartMs) };
        _lines[Line - 1] = l with { End = ms, Words = words };
    }

    /// <summary>Moves one line with everything in it.</summary>
    public void Move(int line, int by)
    {
        if (line < 0 || line >= _lines.Count || _lines[line].Start is not { } start) return;
        Remember();
        _lines[line] = _lines[line].Moved(Math.Max(by, -start));
    }

    public void MoveAll(int by)
    {
        if (_lines.Min(l => l.Start) is not { } first || by == 0) return;
        Remember();
        _lines = [.. _lines.Select(l => l.Moved(Math.Max(by, -first)))];
    }

    /// <summary>Another text keeps the times of the line, but not those of its words.</summary>
    public void SetText(int line, string text)
    {
        text = text.ReplaceLineEndings(" ").Trim();
        if (text.Length == 0 || text == _lines[line].Text) return;
        Remember();
        _lines[line] = _lines[line] with { Text = text, Words = [] };
        if (line == Line) Word = 0;
    }

    public void SetExtras(int line, string translation, string roman, bool right)
    {
        Remember();
        _lines[line] = _lines[line] with { Translation = translation.ReplaceLineEndings("\n").Trim(), Roman = roman.ReplaceLineEndings("\n").Trim(), Right = right };
    }

    public void Insert(int at, string text)
    {
        text = text.ReplaceLineEndings(" ").Trim();
        if (text.Length == 0) return;
        Remember();
        at = Math.Clamp(at, 0, _lines.Count);
        _lines.Insert(at, new EditLine(text));
        if (at < Line) Line++;
    }

    public void Remove(int line)
    {
        Remember();
        _lines.RemoveAt(line);
        if (line < Line) Line--;
        else if (line == Line) Word = 0;
    }

    /// <summary>Begins anew with other lyrics in any format.</summary>
    public void Replace(string text)
    {
        Remember();
        _lines = Read(LyricParser.Parse(text));
        (Line, Word) = (0, 0);
    }

    /// <summary>Takes all times away.</summary>
    public void Clear()
    {
        Remember();
        _lines = [.. _lines.Select(l => l with { Start = null, End = null, Words = [], Background = null })];
        (Line, Word) = (0, 0);
    }

    /// <summary>The lines that have times, or the bare text when none has.</summary>
    public LyricDocument Document()
    {
        var timed = _lines.Where(l => l.Start != null).OrderBy(l => l.Start).ToList();
        if (timed.Count == 0) return new LyricDocument([.. _lines.Select(l => new LyricLine(0, 0, l.Text, [], null))], false);
        return new LyricDocument([.. timed.Select((l, i) =>
        {
            var end = l.End ?? (i + 1 < timed.Count ? timed[i + 1].Start!.Value : l.Start!.Value + LastLineMs);
            var whole = l.Words.Count > 0 && l.Words.All(w => w.StartMs >= 0) && (l.Words.Count > 1 || l.End != null);
            return new LyricLine(l.Start!.Value, end, l.Text, whole ? [.. l.Words.Select(w => w.EndMs < 0 ? w with { EndMs = Math.Max(w.StartMs, end) } : w)] : [],
                l.Translation.Length > 0 ? l.Translation : null, l.Right, l.Background, l.Roman.Length > 0 ? l.Roman : null);
        })], true);
    }
}
