using System.Text.Json;
using OldPlayer.Core.Library;

namespace OldPlayer.Tests;

/// <summary>StreamingTest.kt and StreamingTests.swift check the same shared/testdata/streaming.json.</summary>
public class StreamingTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("op-stream-").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private string Put(string name)
    {
        var path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }

    [Fact]
    public void Names_and_places_match_the_shared_file()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "shared", "testdata", "streaming.json"))) folder = folder.Parent;
        using var data = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder.FullName, "shared", "testdata", "streaming.json")));
        foreach (var c in data.RootElement.GetProperty("locked").EnumerateArray())
            Assert.Equal((c[0].GetString(), c[1].GetString()), (c[0].GetString(), StreamingDownloads.LockedBy(c[0].GetString()!)?.Id));
        foreach (var c in data.RootElement.GetProperty("places").EnumerateArray())
            Assert.Equal((c[0].GetString(), c[1].GetString()), (c[0].GetString(), StreamingDownloads.PlaceOf(c[0].GetString()!)?.Id));
    }

    [Fact]
    public void No_protected_format_is_also_an_audio_format() =>
        Assert.DoesNotContain(StreamingDownloads.Apps.SelectMany(a => a.Locked), e => AudioFiles.IsAudio("a." + e));

    [Fact]
    public void Only_folders_with_songs_are_offered()
    {
        Put(@"CloudMusic\cloudmusic.exe"); // the program itself, not its downloads
        Put(@"CloudMusic\resource\dialing.wav");
        Put(@"qqmusic\song\a.mp3");
        Put(@"qqmusic\song\b.mflac");
        Put(@"kugou\a.kgm");
        var apps = StreamingDownloads.Apps.ToDictionary(a => a.Id);
        var found = StreamingDownloads.Find([(apps["netease"], Path.Combine(_folder, "CloudMusic")), (apps["qq"], Path.Combine(_folder, "qqmusic")),
            (apps["qq"], Path.Combine(_folder, "QQMUSIC")), (apps["kugou"], Path.Combine(_folder, "kugou")), (apps["kuwo"], Path.Combine(_folder, "missing"))], default);
        Assert.Equal([("qq", 1, 1), ("kugou", 0, 1)], found.Select(f => (f.App.Id, f.Playable, f.Locked)));
    }

    [Fact]
    public void Scan_counts_protected_files_once_and_keeps_them_out()
    {
        Put(@"qqmusic\b.mflac");
        Put(@"qqmusic\c.mgg");
        Put("d.ncm");
        using var db = new LibraryDb(":memory:");
        var result = new LibraryScanner(db).Scan([_folder, Path.Combine(_folder, "qqmusic")], null, default);
        Assert.Equal((0, 0), (result.Added, result.Failed.Count));
        Assert.Equal((2, 1, 2), (result.Locked["qq"], result.Locked["netease"], result.Locked.Count));
        Assert.Empty(db.AllTracks());
    }

    [Fact]
    public void An_unplugged_drive_added_as_a_whole_keeps_its_songs()
    {
        var gone = Enumerable.Range('D', 23).Select(c => $@"{(char)c}:\").FirstOrDefault(d => !Directory.Exists(d));
        if (gone is null) return; // every letter is taken
        using var db = new LibraryDb(":memory:");
        db.Upsert([new Track { Uri = gone + @"Music\a.mp3", Title = "a" }]);
        Assert.Equal(0, new LibraryScanner(db).Scan([gone], null, default).Removed);
        Assert.Single(db.AllTracks());
    }

    [Fact]
    public void Covers_knows_folders_inside_folders()
    {
        Assert.True(StreamingDownloads.Covers([@"D:\Music"], @"d:\music\CloudMusic"));
        Assert.True(StreamingDownloads.Covers([@"D:\"], @"D:\KuGou"));
        Assert.True(StreamingDownloads.Covers([@"D:\KuGou\"], @"D:\KuGou"));
        Assert.False(StreamingDownloads.Covers([@"D:\Music"], @"D:\Music2"));
    }
}
