using System.Text.Encodings.Web;
using System.Text.Json;
using OldPlayer.Core.Library;

namespace OldPlayer.Tests;

/// <summary>Grouping, folders and hiding. shared/testdata/views.json holds the answers; its songs are those of query.json.</summary>
public class ViewsTests
{
    private static readonly LibraryRules Rules = new()
    {
        ArtistSeparators = [" / ", ";", "、", "&", "feat.", "ft", "vs."], ArtistExceptions = ["Simon & Garfunkel", "AC;DC"], SplitGenres = true,
        ExcludedFolders = [@"D:\Music\周杰伦\", "/music/loo"], ShortestSeconds = 100,
    };

    private static readonly string[] Names =
    [
        "", "Queen", "Queen / David Bowie", "A & B&C", "simon & garfunkel & Paul", "Simon & Garfunkels", "Daft Punk ft Pharrell", "Daft Punk", "A (feat. B)", "A [Feat. B & C] (live)",
        "周杰伦、方文山", "AC;DC;Queen", "Queen; queen", " & ", "Vs. X", "A vs. B", "Avs.B", "A feat.B",
    ];

    private static object Compute()
    {
        var songs = QueryTests.Songs;
        object Grouped(LibraryRules rules) => Enum.GetValues<Facet>().ToDictionary(f => f.ToString(),
            f => LibraryViews.Group(songs, f, rules).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Tracks.Select(t => t.Id)));
        object Flat(FolderNode f) => new { name = f.Name, path = f.Path, ids = f.Tracks.Select(t => t.Id), folders = f.Folders.OrderBy(x => x.Name, StringComparer.Ordinal).Select(Flat) };
        object Narrowed(params (Facet, string[])[] chosen) => new
        {
            chosen = chosen.ToDictionary(c => c.Item1.ToString(), c => c.Item2),
            ids = LibraryViews.Narrow(songs, chosen.ToDictionary(c => c.Item1, c => (IReadOnlyCollection<string>)c.Item2), Rules).Select(t => t.Id),
        };
        return new
        {
            separators = Rules.ArtistSeparators, exceptions = Rules.ArtistExceptions, excluded = Rules.ExcludedFolders, shortestSeconds = Rules.ShortestSeconds,
            split = Names.Select(n => new { text = n, parts = Rules.Split(n) }),
            shown = songs.Where(Rules.Shows).Select(t => t.Id),
            plain = Grouped(LibraryRules.None), ruled = Grouped(Rules),
            narrow = new[] { Narrowed(), Narrowed((Facet.Artist, ["queen"])), Narrowed((Facet.Artist, ["queen", "The Beatles"]), (Facet.Format, ["flac", "AAC"]), (Facet.Year, [])), Narrowed((Facet.Genre, [""]), (Facet.Decade, ["1960"])) },
            folders = Flat(FolderNode.Tree(songs)),
        };
    }

    [Fact]
    public void Answers_match_the_shared_file()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(folder!.FullName, "shared", "testdata"))) folder = folder.Parent;
        var file = Path.Combine(folder.FullName, "shared", "testdata", "views.json");
        var json = JsonSerializer.Serialize(Compute(), new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).ReplaceLineEndings("\n") + "\n";
        if (Environment.GetEnvironmentVariable("OP_WRITE_TESTDATA") == "1") File.WriteAllText(file, json);
        Assert.Equal(File.ReadAllText(file).ReplaceLineEndings("\n"), json);
    }
}
