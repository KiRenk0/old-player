using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace OldPlayer.Core.Lyrics;

/// <summary>How a part of a line is read: the characters from <paramref name="Start"/> on, and their sound in Latin letters.</summary>
public readonly record struct ReadingPiece(int Start, int Length, string Text);

/// <summary>
/// Makes the line that tells how lyrics are read, on this computer and while they load: romaji for Japanese, pinyin for Chinese,
/// romanised Korean, and Latin letters for Cyrillic and Greek. Japanese goes through the IPA dictionary and the cheapest chain of
/// words; Chinese through phrases and neighbouring characters. The words come out of shared/readings/readings.dat, which
/// native/make-readings.py writes. The Kotlin and Swift ports must agree with shared/testdata/readings.json.
/// </summary>
public static class Readings
{
    /// <summary>Opens readings.dat. The app may point this elsewhere.</summary>
    public static Func<Stream> Open { get; set; } = () => File.OpenRead(Path.Combine(AppContext.BaseDirectory, "shared", "readings", "readings.dat"));

    private static readonly Lazy<Words?> Data = new(() =>
    {
        try
        {
            using var file = Open();
            using var all = new MemoryStream();
            file.CopyTo(all);
            return new Words(all.ToArray());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException or InvalidDataException)
        {
            ErrorLog.Write("readings", e.Message, e);
            return null;
        }
    });

    private const int Host = 1, AfterHost = 2, Always = 4, Prefix = 8; // how words are joined, see make-readings.py

    // ---- the whole song ------------------------------------------------------------------------

    /// <summary>
    /// Gives every line that needs one its reading. A reading that came with the lyrics, in TTML or as a second line in Latin
    /// letters, is used instead of a made one. <paramref name="chinese"/>: Chinese lines get pinyin too.
    /// </summary>
    public static LyricDocument Add(LyricDocument document, bool chinese)
    {
        int kana = 0, east = 0;
        foreach (var l in document.Lines)
        {
            var some = l.Text.Any(IsKana);
            if (some) kana++;
            if (some || l.Text.Any(IsHan)) east++;
        }
        var japanese = kana > 0 && kana >= east * 0.3;
        return document with { Lines = document.Lines.Select(l => Line(l, japanese, chinese)).ToList() };
    }

    private static LyricLine Line(LyricLine line, bool japanese, bool chinese)
    {
        japanese = japanese || line.Text.Count(IsKana) > 1;
        var background = line.Background is { } b ? Line(b, japanese, chinese) : null;
        var pieces = Of(line.Text, japanese);
        // Characters nobody writes in Japanese: a Chinese line among Japanese ones.
        if (japanese && !line.Text.Any(IsKana) && pieces.Any(p => p.Text.Any(IsHan))) (japanese, pieces) = (false, Of(line.Text, false));
        // A script that is not known here can still come with its reading.
        if (pieces.Count == 0) return line with { Background = background, Reading = line.Roman is { } all ? new LyricLine(line.StartMs, line.EndMs, all, [], null, line.Right) : null };

        // A line of romaji under the original is common in downloaded lyrics; the parser cannot tell it from a translation.
        var given = line.Roman;
        var translation = line.Translation;
        if (given is null && translation != null)
        {
            var parts = translation.Split('\n');
            var made = Letters(string.Concat(pieces.Select(p => p.Text)));
            var found = Array.FindIndex(parts, p => !p.Any(c => IsHan(c) || IsKana(c) || IsHangul(c)) && Alike(made, Letters(p)) >= 0.55);
            if (found >= 0)
            {
                given = parts[found].Trim();
                var rest = parts.Where((_, i) => i != found).ToArray();
                translation = rest.Length > 0 ? string.Join('\n', rest) : null;
            }
        }
        var pinyin = !japanese && !line.Text.Any(IsKana) && line.Text.Any(IsHan) && !line.Text.Any(IsHangul);
        if (given is null && pinyin && !chinese) return line with { Background = background, Translation = translation, Reading = null };
        if (given != null) pieces = Spread(given, pieces);
        return line with { Background = background, Translation = translation, Roman = given, Reading = Timed(line, pieces) };
    }

    /// <summary>The reading as a line of its own, whose words light up together with the characters they stand for.</summary>
    private static LyricLine Timed(LyricLine line, IReadOnlyList<ReadingPiece> pieces)
    {
        var tokens = line.KaraokeWords();
        int At(int place)
        {
            var last = line.StartMs;
            foreach (var t in tokens)
            {
                if (place <= t.CharStart) return Math.Max(last, t.StartMs);
                if (place < t.CharStart + t.CharLength) return t.StartMs + (int)Math.Round((t.EndMs - t.StartMs) * (place - t.CharStart) / (double)t.CharLength);
                last = t.EndMs;
            }
            return last;
        }
        var words = pieces.Select((p, i) => new LyricWord(At(p.Start), Math.Max(At(p.Start), At(p.Start + p.Length)), i + 1 < pieces.Count ? p.Text + " " : p.Text)).ToList();
        return new LyricLine(words[0].StartMs, words[^1].EndMs, string.Join(' ', pieces.Select(p => p.Text)), words, null, line.Right);
    }

    /// <summary>Lays a given reading over the made one, by how many letters have gone by.</summary>
    private static List<ReadingPiece> Spread(string given, IReadOnlyList<ReadingPiece> made)
    {
        var words = given.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        double all = words.Sum(w => w.Length), total = made.Sum(p => p.Text.Length), gone = 0;
        int Place(double share)
        {
            var letters = share * total;
            foreach (var p in made)
            {
                if (letters <= p.Text.Length) return p.Start + (int)Math.Round(p.Length * letters / p.Text.Length);
                letters -= p.Text.Length;
            }
            return made[^1].Start + made[^1].Length;
        }
        var result = new List<ReadingPiece>();
        foreach (var w in words)
        {
            var from = Place(gone / all);
            gone += w.Length;
            result.Add(new ReadingPiece(from, Math.Max(0, Place(gone / all) - from), w));
        }
        return result;
    }

    private static string Letters(string s)
    {
        var b = new StringBuilder();
        foreach (var c in s.Normalize(NormalizationForm.FormD)) if (char.IsAsciiLetter(c)) b.Append(char.ToLowerInvariant(c));
        return b.ToString();
    }

    /// <summary>The share of letter pairs two texts have in common.</summary>
    private static double Alike(string a, string b)
    {
        if (a.Length < 2 || b.Length < 2) return a == b && a.Length > 0 ? 1 : 0;
        var pairs = new Dictionary<int, int>();
        for (var i = 1; i < a.Length; i++) pairs[a[i - 1] << 8 | a[i]] = pairs.GetValueOrDefault(a[i - 1] << 8 | a[i]) + 1;
        var same = 0;
        for (var i = 1; i < b.Length; i++)
            if (pairs.TryGetValue(b[i - 1] << 8 | b[i], out var n) && n > 0) { same++; pairs[b[i - 1] << 8 | b[i]] = n - 1; }
        return 2.0 * same / (a.Length + b.Length - 2);
    }

    // ---- one line ------------------------------------------------------------------------------

    private static bool IsKana(char c) => c is >= 'ぁ' and <= 'ゖ' or >= 'ァ' and <= 'ヺ';
    private static bool IsHan(char c) => c is >= '\u4E00' and <= '\u9FFF' or >= '\u3400' and <= '\u4DBF' or '々' or '〆';
    private static bool IsHangul(char c) => c is >= '\uAC00' and <= '\uD7A3';
    private static bool IsCyrillic(char c) => c is >= '\u0400' and <= '\u045F' or 'ґ' or 'Ґ';
    private static bool IsGreek(char c) => c is >= '\u0386' and <= '\u03CE';
    private static bool IsWord(char c) => c < '\u0250' && char.IsLetterOrDigit(c) || c is '\'' or '’' or '-';

    /// <summary>How a line is read, piece by piece; nothing when it is in Latin letters anyway.</summary>
    public static IReadOnlyList<ReadingPiece> Of(string line, bool japanese)
    {
        if (!line.Any(c => IsKana(c) || IsHan(c) || IsHangul(c) || IsCyrillic(c) || IsGreek(c))) return [];
        var pieces = new List<ReadingPiece>();
        for (var i = 0; i < line.Length;)
        {
            var c = line[i];
            var from = i;
            int Run(Func<char, bool> of) { while (i < line.Length && of(line[i])) i++; return i; }
            if (IsKana(c) || japanese && IsHan(c))
            {
                Run(japanese ? x => IsKana(x) || IsHan(x) || x == 'ー' : x => IsKana(x) || x == 'ー');
                Japanese(line, from, i, pieces);
            }
            else if (IsHan(c)) { Run(IsHan); Chinese(line, from, i, pieces); }
            else if (IsHangul(c)) { Run(IsHangul); pieces.Add(new ReadingPiece(from, i - from, Korean(line.AsSpan(from, i - from)))); }
            else if (IsCyrillic(c)) { Run(IsCyrillic); pieces.Add(new ReadingPiece(from, i - from, Table(line.AsSpan(from, i - from), Cyrillic))); }
            else if (IsGreek(c)) { Run(IsGreek); pieces.Add(new ReadingPiece(from, i - from, Table(line.AsSpan(from, i - from), Greek))); }
            else if (IsWord(c)) { Run(IsWord); pieces.Add(new ReadingPiece(from, i - from, line[from..i])); }
            else
            {
                i++;
                var sign = c switch { '、' or '，' or ',' => ",", '。' or '．' or '.' => ".", '！' or '!' => "!", '？' or '?' => "?", '；' or ';' => ";", '：' or ':' => ":", '…' => "…", _ => "" };
                if (sign.Length > 0 && pieces.Count > 0 && !pieces[^1].Text.EndsWith(sign, StringComparison.Ordinal)) pieces[^1] = pieces[^1] with { Text = pieces[^1].Text + sign };
            }
        }
        return pieces;
    }

    // ---- Japanese ------------------------------------------------------------------------------

    private sealed class Node { public int Cost, Context, From; public Node? Before; public string Kana = ""; public int Flags; }

    private const int SignContext = 2, NounContext = 1277, LoanCost = 9461, KanjiCost = 11426, OddCost = 13069;

    private static void Japanese(string line, int from, int to, List<ReadingPiece> pieces)
    {
        if (Data.Value is not { } d) { pieces.Add(new ReadingPiece(from, to - from, Romaji(Katakana(line[from..to])))); return; }
        var n = to - from;
        var ends = new List<Node>[n + 1];
        ends[0] = [new Node()];
        void Put(int at, int length, int context, int cost, string kana, int flags)
        {
            Node? best = null;
            var least = int.MaxValue;
            foreach (var p in ends[at])
                if (p.Cost + d.Link(p.Context, context) is var total && total < least) (least, best) = (total, p);
            (ends[at + length] ??= []).Add(new Node { Cost = least + cost, Context = context, From = at, Before = best, Kana = kana, Flags = flags });
        }
        for (var i = 0; i < n; i++)
        {
            if (ends[i] is null) continue;
            var found = false;
            for (var length = 1; length <= Math.Min(d.Longest, n - i); length++)
            {
                var word = d.Find(line.AsSpan(from + i, length));
                if (word < 0) continue;
                found = true;
                for (var e = d.First[word]; e < d.First[word + 1]; e++)
                {
                    var (kana, flags) = (d.Kana(e), d.Flags[e]);
                    Put(i, length, d.Context[e], d.Cost[e], kana.Length > 0 ? kana : Katakana(line.Substring(from + i, length)), flags);
                }
            }
            var c = line[from + i];
            if (c is >= 'ァ' and <= 'ー')
            {
                var length = 1;
                while (i + length < n && line[from + i + length] is >= 'ァ' and <= 'ー') length++;
                Put(i, length, NounContext, LoanCost, line.Substring(from + i, length), 0);
            }
            else if (IsHan(c)) Put(i, 1, NounContext, KanjiCost, c == '々' && i > 0 ? "" : c.ToString(), 0);
            else if (!found) Put(i, 1, SignContext, OddCost, Katakana(c.ToString()), 0);
        }

        var chain = new List<(int From, int To, string Kana, int Flags)>();
        Node? last = null;
        foreach (var p in ends[n]) if (last is null || p.Cost + d.Link(p.Context, 0) < last.Cost + d.Link(last.Context, 0)) last = p;
        for (var end = n; last?.Before != null; (end, last) = (last.From, last.Before)) chain.Add((from + last.From, from + end, last.Kana, last.Flags));
        chain.Reverse();

        int start = 0, before = 0;
        var sound = new StringBuilder();
        for (var i = 0; i < chain.Count; i++)
        {
            var (a, b, kana, flags) = chain[i];
            // なに is なん before these, whatever the dictionary thinks.
            if (kana == "ナニ" && b < line.Length && (i + 1 < chain.Count && line[b] is 'で' or 'て' or 'の' or 'だ' or 'な' or 'と' or '年' or '回' or '度' or '人' or '時' or '枚' or '個' or '千' or '万' or '本' or '曲' or '番')) kana = "ナン";
            if (sound.Length > 0 && ((before & Prefix) != 0 || (flags & Always) != 0 || (flags & AfterHost) != 0 && (before & Host) != 0)) sound.Append(kana);
            else
            {
                Close(a);
                start = a;
                sound.Append(kana);
            }
            before = flags;
        }
        Close(to);

        void Close(int end)
        {
            if (sound.Length > 0) pieces.Add(new ReadingPiece(start, end - start, Romaji(sound.ToString())));
            sound.Clear();
        }
    }

    private static string Katakana(string s) => string.Create(s.Length, s, (to, from) => { for (var i = 0; i < to.Length; i++) to[i] = from[i] is >= 'ぁ' and <= 'ゖ' ? (char)(from[i] + 0x60) : from[i]; });

    // From ァ (30A1) to ヺ (30FA).
    private static readonly string[] Sounds = ("a a i i u u e e o o ka ga ki gi ku gu ke ge ko go sa za shi ji su zu se ze so zo ta da chi ji - tsu zu te de to do na ni nu ne no ha ba pa hi bi pi fu bu pu he be pe ho bo po " +
        "ma mi mu me mo ya ya yu yu yo yo ra ri ru re ro wa wa i e o n vu ka ke va vi ve vo").Split(' ');

    /// <summary>Hepburn, long vowels as they are written in kana.</summary>
    private static string Romaji(string kana)
    {
        var b = new StringBuilder();
        var twice = false;
        for (var i = 0; i < kana.Length; i++)
        {
            var c = kana[i];
            if (c == 'ッ') { twice = true; continue; }
            if (c == 'ー')
            {
                if (b.Length > 0 && "aiueo".IndexOf(b[^1]) is var v and >= 0) b[^1] = "āīūēō"[v];
                continue;
            }
            if (c is < 'ァ' or > 'ヺ') { b.Append(c); continue; }
            var s = Sounds[c - 'ァ'];
            var next = i + 1 < kana.Length ? kana[i + 1] : '\0';
            if (next is 'ャ' or 'ュ' or 'ョ' && s.Length > 1 && s[^1] == 'i')
            {
                var v = next == 'ャ' ? "a" : next == 'ュ' ? "u" : "o";
                s = s is "shi" or "chi" or "ji" ? s[..^1] + v : s[..^1] + "y" + v;
                i++;
            }
            else if (next is 'ァ' or 'ィ' or 'ゥ' or 'ェ' or 'ォ' or 'ュ' && Loan(c, next) is { } loan) { s = loan; i++; }
            if (twice && char.IsAsciiLetter(s[0]) && "aiueon".IndexOf(s[0]) < 0) b.Append(s.StartsWith("ch", StringComparison.Ordinal) ? 't' : s[0]);
            twice = false;
            if (b.Length > 0 && b[^1] == 'n' && i > 0 && kana[i - 1] == 'ン' && "aiueoy".IndexOf(s[0]) >= 0) b.Append('\'');
            b.Append(s);
        }
        return b.ToString();
    }

    private static string? Loan(char c, char small)
    {
        var v = small switch { 'ァ' => "a", 'ィ' => "i", 'ゥ' => "u", 'ェ' => "e", 'ォ' => "o", _ => "yu" };
        return c switch
        {
            'フ' => "f" + v, 'ヴ' => "v" + v, 'ツ' when v != "yu" => "ts" + v, 'シ' or 'チ' or 'ジ' when v == "e" => (c == 'シ' ? "sh" : c == 'チ' ? "ch" : "j") + v,
            'テ' or 'デ' when v is "i" or "yu" => (c == 'テ' ? "t" : "d") + v, 'ト' or 'ド' when v == "u" => (c == 'ト' ? "t" : "d") + v, 'ウ' when v is "i" or "e" or "o" => "w" + v, _ => null,
        };
    }

    // ---- Chinese -------------------------------------------------------------------------------

    private static void Chinese(string line, int from, int to, List<ReadingPiece> pieces)
    {
        if (Data.Value is not { } d) return;
        var n = to - from;
        var plain = new char[n];
        for (var i = 0; i < n; i++) plain[i] = d.Simple(line[from + i]);
        // As few words as possible, and rather one long word than two of middling length.
        var cost = new int[n + 1];
        var back = new int[n + 1];
        var word = new int[n + 1];
        Array.Fill(cost, int.MaxValue, 1, n);
        for (var i = 0; i < n; i++)
            for (var length = 1; length <= Math.Min(8, n - i); length++)
            {
                var found = length == 1 ? -1 : d.Phrase(plain.AsSpan(i, length));
                if (length > 1 && found < 0) continue;
                var total = cost[i] + 1000 - length * length;
                if (total < cost[i + length]) (cost[i + length], back[i + length], word[i + length]) = (total, i, found);
            }
        var sounds = new int[n];
        for (var end = n; end > 0; end = back[end])
            for (var i = back[end]; i < end; i++)
                sounds[i] = word[end] >= 0 ? d.PhraseSound(word[end], i - back[end]) : Single(i);
        for (var i = 0; i < n; i++) if (sounds[i] >= 0) pieces.Add(new ReadingPiece(from + i, 1, d.Syllables[sounds[i]]));

        int Single(int i)
        {
            char Near(int place) => place >= from && place < to ? plain[place - from] : place >= 0 && place < line.Length ? line[place] : '\0';
            if (plain[i] == '地' && i > 1 && plain[i - 1] == plain[i - 2]) return d.Light;
            var (after, sure) = d.Neighbour(plain[i], Near(from + i + 1), true);
            var (behind, surer) = d.Neighbour(plain[i], Near(from + i - 1), false);
            return Math.Max(sure, surer) == 0 ? d.Sound(line[from + i]) : surer > sure ? behind : after;
        }
    }

    // ---- Korean, Cyrillic, Greek ---------------------------------------------------------------

    private static readonly string[] Starts = "g kk n d tt r m b pp s ss - j jj ch k t p h".Split(' ');
    private static readonly string[] Vowels = "a ae ya yae eo e yeo ye o wa wae oe yo u wo we wi yu eu ui i".Split(' ');
    // What a final sounds like at the end, and what of it moves over to a following vowel.
    private static readonly string[] Finals = "- k k k n n n t l k m l l l p l m p p t t ng t t k t p t".Split(' ');
    private static readonly string[] Stays = "- - - k n n n - - l l l l l l - - - p - - ng - - - - - -".Split(' ');
    private static readonly string[] Moves = "- g kk s - j - d r g m b s t p r m b s s ss - j ch k t p -".Split(' ');

    /// <summary>The Revised Romanisation of a word, with the sounds that change where syllables meet.</summary>
    private static string Korean(ReadOnlySpan<char> word)
    {
        var b = new StringBuilder();
        var start = "";
        for (var i = 0; i < word.Length; i++)
        {
            var code = word[i] - 0xAC00;
            int vowel = code / 28 % 21, final = code % 28;
            if (i == 0) start = Starts[code / 588];
            b.Append(start == "-" ? "" : start).Append(Vowels[vowel]);
            if (i + 1 == word.Length) { b.Append(final == 0 ? "" : Finals[final]); break; }

            var following = (word[i + 1] - 0xAC00) / 588;
            start = Starts[following];
            if (final == 0) continue;
            var end = Finals[final];
            var breath = final is 6 or 15 or 27; // ㄶ ㅀ ㅎ
            if (start == "-")
            {
                end = Stays[final];
                start = Moves[final];
                if ((word[i + 1] - 0xAC00) / 28 % 21 == 20) start = final is 7 ? "j" : final is 25 or 13 ? "ch" : start; // 굳이, 같이
            }
            else if (breath && start is ("g" or "d" or "j")) (end, start) = (final == 27 ? "-" : end, start == "g" ? "k" : start == "d" ? "t" : "ch");
            else if (final == 27) end = start is "n" or "m" ? "n" : "-";
            else if (start is "n" or "m") end = end switch { "k" => "ng", "t" => "n", "p" => "m", _ => end };
            else if (start == "r")
            {
                if (end is "k" or "t" or "p") (end, start) = (end == "k" ? "ng" : end == "t" ? "n" : "m", "n");
                else if (end is "m" or "ng") start = "n";
                else if (end is "n" or "l") (end, start) = ("l", "l");
            }
            if (end == "l" && start == "n") start = "l";
            b.Append(end == "-" ? "" : end);
        }
        return b.ToString();
    }

    private static readonly Dictionary<string, string> Cyrillic = Pairs("а a б b в v г g д d е e ё yo ж zh з z и i й y к k л l м m н n о o п p р r с s т t у u ф f х kh ц ts ч ch ш sh щ shch ъ - ы y ь - э e ю yu я ya і i ї yi є ye ґ g ў w ђ đ ј j љ lj њ nj ћ ć џ dž");
    private static readonly Dictionary<string, string> Greek = Pairs("α a β v γ g δ d ε e ζ z η i θ th ι i κ k λ l μ m ν n ξ x ο o π p ρ r σ s ς s τ t υ y φ f χ ch ψ ps ω o ου ou αι ai ει ei οι oi αυ av ευ ev μπ b ντ d γκ g γγ ng τσ ts τζ tz");

    private static Dictionary<string, string> Pairs(string text)
    {
        var all = text.Split(' ');
        return Enumerable.Range(0, all.Length / 2).ToDictionary(i => all[2 * i], i => all[2 * i + 1] == "-" ? "" : all[2 * i + 1]);
    }

    private static string Table(ReadOnlySpan<char> word, Dictionary<string, string> table)
    {
        var lower = new string(word).ToLowerInvariant();
        if (ReferenceEquals(table, Greek)) lower = string.Concat(lower.Normalize(NormalizationForm.FormD).Where(c => c is >= 'α' and <= 'ω'));
        var b = new StringBuilder();
        for (var i = 0; i < lower.Length;)
        {
            var length = i + 1 < lower.Length && table.ContainsKey(lower.Substring(i, 2)) ? 2 : 1;
            b.Append(table.GetValueOrDefault(lower.Substring(i, length), lower.Substring(i, length)));
            i += length;
        }
        if (b.Length > 0 && char.IsUpper(word[0])) b[0] = char.ToUpper(b[0], CultureInfo.InvariantCulture);
        return b.ToString();
    }

    // ---- the file ------------------------------------------------------------------------------

    private sealed class Words
    {
        private readonly char[] _letters, _phraseLetters;
        private readonly int[] _word, _kana, _phrase;
        private readonly byte[] _kanaBytes;
        private readonly sbyte[] _links;
        private readonly int _contexts;
        private readonly ushort[] _characters, _simple, _sounds, _phraseSounds;
        private readonly (int Key, ushort Sound, byte Sure)[] _near;

        public int Longest { get; }
        public int[] First { get; }
        public ushort[] Context { get; }
        public short[] Cost { get; }
        public byte[] Flags { get; }
        public string[] Syllables { get; }
        /// <summary>The syllable de.</summary>
        public int Light { get; }

        public Words(byte[] file)
        {
            var at = 4;
            if (file.Length < 32 || !file.AsSpan(0, 4).SequenceEqual("RDG1"u8)) throw new InvalidDataException("readings.dat");
            int Number() { at += 4; return BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at - 4)); }
            T[] Take<T>(int count) where T : unmanaged
            {
                var a = MemoryMarshal.Cast<byte, T>(file.AsSpan(at, count * Marshal.SizeOf<T>())).ToArray();
                at += count * Marshal.SizeOf<T>();
                return a;
            }
            char[] Text(int count) => MemoryMarshal.Cast<ushort, char>(Take<ushort>(count)).ToArray();
            int[] Sums(byte[] lengths)
            {
                var sums = new int[lengths.Length + 1];
                for (var i = 0; i < lengths.Length; i++) sums[i + 1] = sums[i] + lengths[i];
                return sums;
            }

            int words = Number(), letters = Number(), entries = Number(), kana = Number();
            _contexts = Number();
            var lengths = Take<byte>(words);
            Longest = lengths.Max();
            _word = Sums(lengths);
            _letters = Text(letters);
            First = Sums(Take<byte>(words));
            Context = Take<ushort>(entries);
            Cost = Take<short>(entries);
            Flags = Take<byte>(entries);
            _kana = Sums(Take<byte>(entries));
            _kanaBytes = Take<byte>(kana);
            _links = Take<sbyte>(_contexts * _contexts);

            int syllables = Number(), bytes = Number();
            var ends = Sums(Take<byte>(syllables));
            Syllables = Enumerable.Range(0, syllables).Select(i => Encoding.UTF8.GetString(file, at + ends[i], ends[i + 1] - ends[i])).ToArray();
            at += bytes;
            Light = Array.IndexOf(Syllables, "de");
            var characters = Number();
            (_characters, _simple, _sounds) = (new ushort[characters], new ushort[characters], new ushort[characters]);
            var rows = Take<ushort>(characters * 3);
            for (var i = 0; i < characters; i++) (_characters[i], _simple[i], _sounds[i]) = (rows[3 * i], rows[3 * i + 1], rows[3 * i + 2]);
            int phrases = Number(), phraseLetters = Number();
            _phrase = Sums(Take<byte>(phrases));
            _phraseLetters = Text(phraseLetters);
            _phraseSounds = Take<ushort>(phraseLetters);
            _near = new (int, ushort, byte)[Number()];
            for (var i = 0; i < _near.Length; i++, at += 8)
            {
                var row = file.AsSpan(at, 8);
                _near[i] = (Key(BinaryPrimitives.ReadUInt16LittleEndian(row), BinaryPrimitives.ReadUInt16LittleEndian(row[2..]), row[6] == 1), BinaryPrimitives.ReadUInt16LittleEndian(row[4..]), row[7]);
            }
            Array.Sort(_near, (a, b) => a.Key.CompareTo(b.Key));
        }

        private static int Key(int character, int other, bool after) => (character - 0x3400) * 65536 * 2 + other * 2 + (after ? 1 : 0); // unique, though it may wrap round

        private static int Search(ReadOnlySpan<char> word, char[] letters, int[] starts)
        {
            int lo = 0, hi = starts.Length - 2;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                var order = word.SequenceCompareTo(letters.AsSpan(starts[mid], starts[mid + 1] - starts[mid]));
                if (order == 0) return mid;
                if (order < 0) hi = mid - 1; else lo = mid + 1;
            }
            return -1;
        }

        public int Find(ReadOnlySpan<char> word) => Search(word, _letters, _word);
        public int Phrase(ReadOnlySpan<char> word) => Search(word, _phraseLetters, _phrase);
        public int PhraseSound(int phrase, int place) => _phraseSounds[_phrase[phrase] + place];
        public int Link(int before, int after) => _links[before * _contexts + after] * 96;
        public string Kana(int entry) => string.Create(_kana[entry + 1] - _kana[entry], entry, (to, e) => { for (var i = 0; i < to.Length; i++) to[i] = (char)(_kanaBytes[_kana[e] + i] + 0x30A0); });
        public char Simple(char c) => Array.BinarySearch(_characters, c) is var i and >= 0 ? (char)_simple[i] : c;
        public int Sound(char c) => Array.BinarySearch(_characters, c) is var i and >= 0 ? _sounds[i] : -1;

        public (int Sound, int Sure) Neighbour(char c, char other, bool after)
        {
            var key = Key(c, other, after);
            int lo = 0, hi = _near.Length - 1;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                if (_near[mid].Key == key) return (_near[mid].Sound, _near[mid].Sure);
                if (_near[mid].Key < key) lo = mid + 1; else hi = mid - 1;
            }
            return (-1, 0);
        }
    }
}
