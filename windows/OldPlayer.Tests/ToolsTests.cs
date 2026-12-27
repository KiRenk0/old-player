using System.Text.Encodings.Web;
using System.Text.Json;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;
using OldPlayer.Core.Sources;

namespace OldPlayer.Tests;

/// <summary>File names, tag scripts, formats and lookups. shared/testdata/tools.json holds the answers for all ports; OP_WRITE_TESTDATA=1 writes it.</summary>
public class ToolsTests
{
    private static readonly string[] NamePatterns =
    [
        "%title%", "%album artist%/%album%/[%discnumber%-]%tracknumber% %title%", @"%artist%\%title%", "$meta_sep(artist,' & ')/%title%", "../..//./%title%", "%codec%: %title%?", "$directory(%path%)/%filename%", "%nothing%[%nothing%]", "", "/", "%list_index%. %title%",
    ];
    private static readonly string[] Names = ["AC/DC", "a:b*c?", " .hidden. ", "..", "con", "Con.txt", "console", "tab\there", "晴天", new('春', 100), new('x', 300), "a. . ", "\"<|>\"", "𝄞 clef"];

    private static readonly string[] Scripts =
    [
        """[{"do":"set","field":"comment","text":"%artist% (%date%)"},{"do":"set","field":"TITLE","text":"$upper(%title%)"},{"do":"set","field":"GROUPING","text":"%title%"}]""",
        """[{"do":"remove","field":"mood"},{"do":"remove","field":"Year"}]""", """[{"do":"keep","text":"title; artist, album"}]""", """[{"do":"replace","field":"*","text":"Queen","with":"King"}]""",
        """[{"do":"replace","field":"TITLE","text":"e","with":""}]""", """[{"do":"guess","text":"%dummy%/%artist%/%album%/%tracknumber% %title%"}]""", """[{"do":"guess","text":"%album%\\%title%"}]""",
        """[{"do":"number"},{"do":"number","field":"discnumber","text":"3","with":""}]""", """[{"do":"number","text":"5","with":"album"}]""", """[{"do":"set","field":"disc","text":"$add(%track number%,1)"},{"do":"number","with":"disc"}]""",
        """[{"do":"case","field":"title","with":"title"}]""", """[{"do":"case","field":"title","with":"first"}]""", """[{"do":"case","field":"*","with":"upper"}]""", """[{"do":"case","field":"artist","with":"lower"}]""",
        """[{"do":"set","field":"title","text":"'  a  　 b '"},{"do":"trim","field":"*"}]""", """[{"do":"set","field":"title","text":"  "}]""", """[{"do":"set","field":"date","text":"1999-12-31"},{"do":"set","field":"comment","text":"%date% %year%"}]""", """[{"do":"nosuch"},7,{"do":"remove","field":"GENRE"}]""",
    ];

    private static readonly (string Pattern, string Path)[] Guesses =
    [
        ("%artist% - %title%", "/m/Queen - Under Pressure - Live.flac"), ("%tracknumber%. %title%", @"D:\m\07. A.B.mp3"), ("%tracknumber%. %title%", "x. y.mp3"), ("%artist%/%album%/%title%", "/m/A/B/C.d.ogg"), ("%year% %album%/%dummy% %title%", "/1999 Best [of]/01 (x) y.wav"),
        ("%title% [%comment%]", "/a b [c+d].mp3"), ("%album%/%title%", "song.mp3"), ("%discnumber%-%tracknumber% %title%", "/2-011 t.mp3"), ("(%date%) %title%", "/(2003) 晴天.mp3"), ("%title%", "/.hidden"),
    ];

    private static readonly string[] Presets =
    [
        """[{"name":"a","format":"Mp3","quality":"V2","rate":44100,"channels":1,"pattern":"%title%","tags":false,"cover":false,"effects":true,"gain":"Album","merge":true,"exists":"Number"},{"name":"a","format":"Flac"},{"name":" ","format":"Flac"},{"name":"b","format":"Nope"},{"name":"c","format":"Wav","bits":32,"quality":"V9"},{"name":"d","format":"Alac","bits":32,"rate":-5,"exists":"x","gain":"x"},{"name":"e","format":"Opus","bits":16,"channels":99}]""",
        "{}", "nonsense", "[]",
    ];

    // Made up, in the form MusicBrainz and AcoustID answer.
    private const string Releases = """{"count":3,"releases":[{"id":"r1","score":100,"title":"Hot Space","artist-credit":[{"name":"Queen","artist":{"id":"q","name":"Queen"}}],"date":"1982-05-21","country":"GB","track-count":3,"media":[{"format":"12\" Vinyl","track-count":3}]},{"id":"r2","title":"Hot Space","artist-credit":[{"name":"","joinphrase":" & ","artist":{"name":"Queen"}},{"name":"Friends"}],"media":[{"format":"CD","track-count":2},{"track-count":4},{"format":"DVD"}]},{"title":"no id"}]}""";
    private const string Songs = """{"recordings":[{"id":"s1","score":98,"title":"Yesterday","artist-credit":[{"name":"The Beatles"}],"releases":[{"id":"r7","title":"Help!","date":"1965"},{"id":"r8","title":"1962–1966","artist-credit":[{"name":"Various"}]}]},{"id":"s2","score":50,"releases":[{"id":"r7","title":"Help! again"}]},{"id":"s3"}]}""";
    private const string Release = """{"id":"r1","title":"Hot Space","date":"1982-05-21","country":"GB","barcode":"0123","artist-credit":[{"name":"Queen","artist":{"id":"q"}}],"release-group":{"id":"g1","genres":[{"name":"pop","count":1},{"name":"funk rock","count":4}]},"label-info":[{"catalog-number":"EMA 797","label":{"name":"EMI"}}],"media":[{"position":1,"tracks":[{"id":"t1","position":1,"title":"Staying Power","length":250000,"recording":{"id":"c1","title":"x"}},{"id":"t2","position":2,"recording":{"id":"c2","title":"Bohemian Rhapsody","length":354000}}]},{"position":2,"tracks":[{"id":"t3","position":1,"title":"Under Pressure","length":null,"artist-credit":[{"name":"Queen","joinphrase":" & "},{"name":"David Bowie"}],"recording":{"id":"c3"}},{"id":"t4","position":3,"title":"晴天！","length":268000,"recording":{"id":"c4"}}]}]}""";
    private const string Sound = """{"status":"ok","results":[{"id":"f1","score":0.5,"recordings":[{"id":"c9","title":"Low","artists":[{"name":"A"}]}]},{"id":"f2","score":0.97,"recordings":[{"id":"c3","title":"Under Pressure","artists":[{"name":"Queen","joinphrase":" & "},{"name":"David Bowie"}],"releases":[{"id":"r1"},{"id":"r2"}]},{"id":"c0"}]},{"id":"f3","score":0.9}]}""";

    private static string Try(Func<string> run) { try { return run(); } catch (FormatException) { return "error"; } }
    private static string Hit(ReleaseHit h) => $"{h.Id}|{h.Title}|{h.Artist}|{h.Date}|{h.Country}|{h.Format}|{h.Tracks}|{h.Score}";

    private static object Compute()
    {
        var release = TagLookup.ReadRelease(Release)!;
        var formats = Enum.GetValues<AudioFormat>();
        int[] rates = [8000, 22050, 37800, 44100, 48000, 64000, 88200, 96000, 176400, 192000, 352800, 384000, 705600];
        SourceInfo Source(int rate, int channels, int bits, bool dsd, bool lossless) => new("x", "x", rate, channels, bits, 0, TimeSpan.Zero, dsd, lossless);
        SourceInfo[] sources = [Source(44100, 2, 16, false, true), Source(96000, 6, 24, false, true), Source(48000, 2, 0, false, false), Source(2822400, 2, 1, true, true), Source(192000, 1, 32, false, true), Source(44100, 2, 20, false, true)];
        return new
        {
            names = new { patterns = NamePatterns, answers = NamePatterns.Select(p => TitleFormat.Parse(p) is var f ? QueryTests.Songs.Select(t => FileNames.Build(t, f, new Dictionary<string, string> { ["list_index"] = "07" })) : []) },
            clean = Names.Select(n => new[] { n, FileNames.Clean(n) }),
            scripts = Scripts.Select(s => new { script = s, changes = TagScript.Run(QueryTests.Songs, TagScript.Read(s)).Select(c => $"{c.Track.Id} {c.Field}: {c.Old} -> {c.New}") }),
            guesses = Guesses.Select(g => new[] { g.Pattern, g.Path, NameGuess.Parse(g.Pattern).Read(g.Path) is { } found ? string.Join('|', found.Select(f => $"{f.Key}={f.Value}")) : "none" }),
            formats = formats.Select(f => new { name = f.ToString(), shown = AudioFormats.NameOf(f), ending = AudioFormats.EndingOf(f), qualities = AudioFormats.QualitiesOf(f), bits = AudioFormats.BitsOf(f), rates = rates.Select(r => AudioFormats.FitRate(f, r)) }),
            rates,
            specs = formats.SelectMany(f => sources.Select(s => (new ConvertPreset("x") { Format = f }) is var p && p.SpecFor(s) is var e ? $"{f} {s.SampleRate}/{s.Channels}/{s.BitDepth} -> {e.Rate}/{e.Channels}/{e.Bits}/{e.Quality} {(p.IsExact(s, false) ? "exact" : "changed")}" : "")),
            presets = Presets.Select(p => new[] { p, ConvertPreset.Write(ConvertPreset.Read(p)) }),
            cue = CueSheet.Write("a \"b\".flac", "Album", "Band", "Rock", 1999, [("One", "Band", TimeSpan.Zero), ("Two \"2\"", "", TimeSpan.FromSeconds(201.4)), ("", "Guest", TimeSpan.FromSeconds(6000.0133))]),
            chances = new[] { (0, 0), (5, 5), (8, 10), (12, 16), (0, 7), (50, 100) }.Select(c => new[] { c.Item1, c.Item2, Math.Round(AbxTest.ChanceOf(c.Item1, c.Item2), 9) }),
            queries = new[] { TagLookup.QueryFor("Queen", "Hot \"Space\"", 11), TagLookup.QueryFor(" ", "a\\b", 0), TagLookup.QueryFor("", "", 3), TagLookup.SongQueryFor("x", " y "), TagLookup.SongQueryFor("", "y") },
            replies = new { releases = Releases, songs = Songs, release = Release, sound = Sound },
            hits = TagLookup.Hits(Releases).Select(Hit), songHits = TagLookup.SongHits(Songs).Select(Hit),
            release = $"{release.Id}|{release.GroupId}|{release.Title}|{release.Artist}|{release.ArtistId}|{release.Date}|{release.Country}|{release.Label}|{release.CatalogNumber}|{release.Barcode}|{release.Genre}",
            tracks = release.Tracks.Select(t => $"{t.Disc}|{t.No}|{t.Title}|{t.Artist}|{t.LengthMs}|{t.RecordingId}|{t.TrackId}"),
            tags = release.Tracks.Select(t => string.Join('|', TagLookup.TagsOf(release, t).Select(p => $"{p.Key}={p.Value}"))),
            match = TagLookup.Match(QueryTests.Songs, release),
            likeness = QueryTests.Songs.Select(s => release.Tracks.Select(t => TagLookup.Likeness(s, t))),
            sound = TagLookup.ReadSound(Sound).Select(h => $"{h.Id}|{h.Score.ToString(System.Globalization.CultureInfo.InvariantCulture)}|{h.RecordingId}|{h.Title}|{h.Artist}|{string.Join(',', h.ReleaseIds)}"),
        };
    }

    [Fact]
    public void Answers_match_the_shared_ones()
    {
        var file = Path.Combine(EffectTests.Find("shared"), "testdata", "tools.json");
        var json = JsonSerializer.Serialize(Compute(), new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).ReplaceLineEndings("\n") + "\n";
        if (Environment.GetEnvironmentVariable("OP_WRITE_TESTDATA") == "1") File.WriteAllText(file, json);
        Assert.Equal(File.ReadAllText(file).ReplaceLineEndings("\n"), json);
    }

    [Fact]
    public void Free_names_and_what_is_wrong_with_scripts()
    {
        var taken = new HashSet<string> { "/a/x.flac", "/a/x (2).flac", "/a.b/c" };
        Assert.Equal("/a/x (3).flac", FileNames.Free("/a/x.flac", taken.Contains));
        Assert.Equal("/a.b/c (2)", FileNames.Free("/a.b/c", taken.Contains));
        Assert.Equal("/a/y.flac", FileNames.Free("/a/y.flac", taken.Contains));
        foreach (var bad in new TagStep[] { new(TagAction.Set, "", "x"), new(TagAction.Set, "*", "x"), new(TagAction.Set, "TITLE", "$nosuch()"), new(TagAction.Replace, "TITLE"), new(TagAction.Guess, "", "no fields"), new(TagAction.Guess, "", "%open") })
            Assert.Throws<FormatException>(() => TagScript.Run(QueryTests.Songs, [bad]));
        Assert.Throws<InvalidDataException>(() => TagLookup.ReadSound("""{"status":"error","error":{"message":"invalid API key"}}"""));
        Assert.Throws<InvalidDataException>(() => TagLookup.ReadSound("<html>"));
        Assert.Null(TagLookup.ReadRelease("{}"));
        Assert.Empty(TagLookup.Hits("[1]"));
    }
}
