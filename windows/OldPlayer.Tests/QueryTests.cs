using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using OldPlayer.Core.Library;

namespace OldPlayer.Tests;

/// <summary>Patterns and searches. shared/testdata/query.json holds the answers all three ports must give.</summary>
public class QueryTests
{
    private const long Now = 1_780_000_000_000; // 2026-05-29 04:26:40 at +08:00
    private const long Day = 86_400_000;
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(8), "test", "test");
    private static readonly FormatScene Scene = new(Zone, new Dictionary<string, string> { ["list_index"] = "07" });

    private static TagSet Tags(params (string, string)[] raw) => TagSet.From(raw.Select(r => KeyValuePair.Create(r.Item1, r.Item2)));

    internal static readonly Track[] Songs =
    [
        new() { Id = 1, Uri = "/music/Queen/A Night at the Opera/11 Bohemian Rhapsody.flac", Title = "Bohemian Rhapsody", Artist = "Queen", Album = "A Night at the Opera", AlbumArtist = "Queen",
            Genre = "Rock / Progressive Rock", Composer = "Freddie Mercury", Year = 1975, TrackNo = 11, DiscNo = 1, DurationMs = 354_320, Codec = "FLAC", SampleRate = 96000, BitDepth = 24, Channels = 2,
            BitRate = 2900, Size = 128_450_560, AddedAt = Now - 400 * Day, ModifiedAt = Now - 500 * Day, PlayCount = 42, FirstPlayedAt = Now - 399 * Day, LastPlayedAt = Now - 3 * Day, Rating = 5,
            TrackGain = -7.254, AlbumGain = -6.5, TrackPeak = 0.98, Tags = Tags(("DATE", "1975-11-21"), ("MOOD", "Epic"), ("BPM", "72"), ("LABEL", "EMI"), ("LABEL", "Elektra")) },
        new() { Id = 2, Uri = @"D:\Music\周杰伦\叶惠美\03 晴天.mp3", Title = "晴天", Artist = "周杰伦", Album = "叶惠美", Genre = "Pop", Year = 2003, TrackNo = 3, DurationMs = 269_000, Codec = "MP3",
            SampleRate = 44100, Channels = 2, BitRate = 320, Size = 10_760_000, AddedAt = Now - 10 * Day, PlayCount = 7, LastPlayedAt = Now - 40 * Day, FirstPlayedAt = Now - 41 * Day, Rating = 4, SkipCount = 2 },
        new() { Id = 3, Uri = "/music/loose/no tags (live).ogg", Codec = "OGG", DurationMs = 61_500, SampleRate = 48000, Channels = 1, Size = 900, AddedAt = Now - Day },
        new() { Id = 4, Uri = "src://nas/The Beatles/Help!/13.m4a", Title = "Yesterday", Artist = "The Beatles", Album = "Help!", AlbumArtist = "The Beatles", Year = 1965, TrackNo = 13, DurationMs = 125_000,
            Codec = "AAC", SampleRate = 44100, Channels = 2, BitRate = 256, AddedAt = Now - 60 * Day, Rating = 3, Tags = Tags(("mood", "calm"), ("COMMENT", "50% off, 'quoted'")) },
        new() { Id = 5, Uri = "/music/mix/Under Pressure.flac", Title = "under pressure (AND more)", Artist = "Queen / David Bowie", Album = "Hot Space", AlbumArtist = "Queen", Genre = "Rock", Year = 1982,
            DurationMs = 3_725_000, Codec = "FLAC", SampleRate = 44100, BitDepth = 16, Channels = 6, AddedAt = Now - 60 * Day, PlayCount = 1, LastPlayedAt = Now - 1000, FirstPlayedAt = Now - 1000 },
    ];

    private static readonly string[] Patterns =
    [
        "%artist% - %title%", "[%album artist% - ][%date% - ]%album%", "%tracknumber%. %title%", "[%discnumber%.]%tracknumber%[ - %track artist%]", "%nothing%|[%nothing%]|[x]|[%title%x]",
        "''|'%title%'|'[x]'", "%length% %length_seconds% %samplerate% %bitspersample% %channels% %bitrate%", "%added%|%last_played%|%first_played%|%last_modified%",
        "%filename%|%filename_ext%|%directoryname%|%path%", "%filesize% %filesize_natural%", "%replaygain_track_gain% %replaygain_album_gain% %replaygain_track_peak%", "%mood% %BPM% %label%", "%list_index%",
        "$if(%rating%,$repeat(*,%rating%),none)", "$if2(%genre%,no genre)", "$if3(%nothing%,%composer%,%codec%)", "$ifequal(%year%,2003,then,else)$ifgreater(%play_count%,5,many)", "$iflonger(%title%,5,long,short)",
        "$select(%rating%,a,b,c,d,e)", "$if($and(%genre%,%rating%),both)$if($or(%genre%,%rating%),any)$if($not(%genre%),neither)$if($xor(%genre%,%rating%),one)",
        "$if($greater(%year%,1980),new,old)$if($stricmp(%artist%,QUEEN),!)$if($strcmp(%artist%,QUEEN),?)$if($longer(%title%,%album%),>)",
        "$add(1,2,3) $sub(10,3) $mul(4,-5) $div(7,2) $div(1,0) $mod(7,4) $max(3,9,4) $min(3,9,4) $muldiv(10,3,4) $div(-7,2)",
        "$len(%title%) $upper(%title%) $lower(%title%)", "$caps(%title%)|$caps2(%title%)|$caps(don''t STOP me-now)", "$left(%title%,3)|$right(%title%,3)|$cut(%title%,0)|$left(%title%,-1)|$right(%title%,99)",
        "$substr(%title%,2,4)|$substr(abcdef,0,2)|$substr(abcdef,5,99)|$substr(abcdef,4,2)", "$pad(ab,5,.)|$pad_right(ab,5)|$padcut(%title%,6,_)", "$num(%play_count%,4) $num(-5,3) $num(abc,2)",
        "$replace(%title%,a,4,e,3)|$replace(aaa,a,aa)|$trim('  x ')|$insert(abcd,-,2)", "$abbr(%album%)|$abbr(%album%,12)|$abbr('Now 42 (deluxe) [x]')", "$longest(a,bbb,cc)$shortest(aa,b,ccc)",
        "$stripprefix(%artist%)|$swapprefix(%artist%)|$swapprefix(Los Lobos,Los)", "$roman(1994) $roman(0) $char(26228)$char(0)", "$strstr(%title%,e)|$strchr(%title%,e)|$strrchr(%title%,e)|$if($strstr(%title%,Bo),yes,no)",
        "$filename(%path%)|$ext(%path%)|$directory(%path%)|$directory(%path%,2)|$directory(%path%,9)|$directory_path(%path%)", "$year(%date%) $month(%date%) $day_of_month(%date%) $date(%added%) $time(%added%)",
        "$meta(genre)|$meta(genre,1)|$meta_num(artist)|$meta_sep(artist,'; ')|$meta_sep(artist,'; ',' & ')|$if($meta_test(genre,composer),yes,no)", "$info(samplerate)", "$puts(x,%title%)$get(x)$get(y)$put(z,1)$get(z)",
        "(%title%, x)", "$if(%title%,(a,b),c)", "$if(%title%,',',c)", "%title%\n// a remark\n!", "$upper([%nothing%]x)[$upper(x)][$upper(%codec%)]", "$tab()$crlf()$tab(2)",
        "%title", "$nosuch(1)", "$left(a)", "$left(a,1", "[%title%", "a]", "'open", "$left", "$if(a,b,c,d)",
    ];

    private static readonly string[] Searches =
    [
        "", "queen", "Queen AND more", "WHAT IS LOVE", "100% HAS", "LOVE", "NOT ALONE", "SORT", "HAS x", "nofield IS x", // ordinary searches
        "artist IS queen", "artist HAS QUEEN", "artist HAS ueen", "%artist% IS 周杰伦", "\"artist\" IS queen", "album artist IS queen", "%album artist% IS 周杰伦", "album artist IS 周杰伦",
        "genre IS Rock", "genre IS progressive rock", "genre MISSING", "genre PRESENT", "NOT genre PRESENT", "title MISSING", "%title% MISSING", "%title% HAS live", "* HAS bowie", "* HAS epic",
        "%rating% GREATER 3", "rating LESS 1", "rating EQUAL 4", "rating MISSING", "play_count LESS 5", "%length% GREATER 5:00", "%length_seconds% LESS 126", "%bpm% GREATER 70", "mood IS CALM", "MOOD PRESENT", "%label% IS elektra", "label HAS emi",
        "year GREATER 1970 AND year LESS 2000", "artist IS queen AND rating IS 5 OR title HAS yesterday", "artist IS queen AND (rating IS 5 OR title HAS under)", "NOT (genre PRESENT OR rating PRESENT)", "artist HAS queen AND NOT album HAS hot",
        "%added% DURING LAST 2 WEEKS", "%added% DURING LAST WEEK", "%last_played% DURING LAST 5 DAYS", "%last_played% DURING LAST 1.5 HOURS", "%added% DURING 2026", "%added% DURING 2026-05", "%added% BEFORE 2026-01-01", "%added% AFTER 2026-03", "%added% SINCE 2026-03-30",
        "%date% DURING 1975-11", "date BEFORE 1970", "%date% AFTER 1975", "NOT %last_played% DURING LAST 30 DAYS",
        "genre PRESENT SORT BY %date%", "genre PRESENT SORT DESCENDING BY %date%", "ALL SORT BY rating", "ALL SORT DESCENDING BY rating", "SORT BY %length%", "SORT ASCENDING BY play_count", "NOT artist IS 周杰伦 SORT DESCENDING BY album artist", "SORT BY \"$right(%path%,4)\"",
        "\"$left(%title%,3)\" IS boh", "\"$if($greater(%year%,1980),new,old)\" IS new", "\"$meta(mood)\" MISSING", "title IS \"under pressure (AND more)\"", "title HAS \"(AND\"", "rock AND rating PRESENT", "nofield IS x OR rating IS 5",
        "artist IS", "artist IS queen AND", "(artist IS queen", "artist IS queen)", "rating GREATER lots", "%added% DURING soon", "%added% DURING LAST 2 FORTNIGHTS", "%added% DURING 2026-02-30", "\"$nosuch(%title%)\" IS x", "artist IS queen NOT rating IS 5", "SORT BY %title% extra $x(",
    ];

    private static object Compute()
    {
        var names = TrackQuery.NamesIn(Songs);
        return new
        {
            now = Now, zoneMinutes = 480, extra = Scene.Extra,
            tracks = Songs.Select(t => new
            {
                id = t.Id, uri = t.Uri, title = t.Title, artist = t.Artist, album = t.Album, albumArtist = t.AlbumArtist, genre = t.Genre, composer = t.Composer, year = t.Year, trackNo = t.TrackNo, discNo = t.DiscNo,
                durationMs = t.DurationMs, codec = t.Codec, sampleRate = t.SampleRate, bitDepth = t.BitDepth, channels = t.Channels, bitRate = t.BitRate, size = t.Size, addedAt = t.AddedAt, modifiedAt = t.ModifiedAt,
                playCount = t.PlayCount, skipCount = t.SkipCount, firstPlayedAt = t.FirstPlayedAt, lastPlayedAt = t.LastPlayedAt, rating = t.Rating, trackGain = t.TrackGain, albumGain = t.AlbumGain, trackPeak = t.TrackPeak,
                tags = t.Tags.Items.ToDictionary(i => i.Key, i => i.Value),
            }),
            formats = Patterns.Select(p =>
            {
                TitleFormat? f = null;
                try { f = TitleFormat.Parse(p); } catch (FormatException) { }
                return new { pattern = p, error = f is null, results = f is null ? [] : Songs.Select(t => f.Apply(t, Scene)).ToArray(), found = f is null ? [] : Songs.Select(t => f.Find(t, Scene) != null).ToArray() };
            }),
            searches = Searches.Select(s =>
            {
                var q = TrackQuery.Parse(s, names, out var error, Scene);
                return new { text = s, kind = q != null ? "query" : error != null ? "error" : "plain", ids = q is null ? [] : q.Apply(Songs, Now).Select(t => t.Id).ToArray() };
            }),
            tags = new { raw = RawTags.Select(r => new[] { r.Item1, r.Item2 }), kept = Tags(RawTags).Items.ToDictionary(i => i.Key, i => i.Value) },
        };
    }

    private static readonly (string, string)[] RawTags =
    [
        ("title", "x"), ("Mood", " happy "), ("MOOD", "happy"), ("mood", "loud"), ("DATE", "2001"), ("LYRICS-eng", "la la"), ("replaygain_track_gain", "-3 dB"), ("Comment", ""), ("BPM", "120\0"),
        ("iTunNORM", "0000"), ("broken", "\uFFFD"), ("", "nameless"), ("Catalog Number", "ABC-1"), ("TRACK", "03/012"), ("disc", "2"), ("Publisher", "EMI"), ("LABEL", "EMI"), ("WM/Mood", "loud"), ("TMPO", "121"), ("major_brand", "M4A"),
    ];

    [Fact]
    public void Answers_match_the_shared_file()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(folder!.FullName, "shared", "testdata"))) folder = folder.Parent;
        var file = Path.Combine(folder.FullName, "shared", "testdata", "query.json");
        var json = JsonSerializer.Serialize(Compute(), new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).ReplaceLineEndings("\n") + "\n";
        if (Environment.GetEnvironmentVariable("OP_WRITE_TESTDATA") == "1") File.WriteAllText(file, json);
        Assert.Equal(File.ReadAllText(file).ReplaceLineEndings("\n"), json);
    }

    [Fact]
    public void Smart_lists_combine_rules_with_a_search()
    {
        var spec = new SmartSpec(true, [new("rating", ">=", "3")], Query: "NOT artist IS queen SORT BY %year%");
        Assert.Equal([4L, 2L], SmartPlaylistEngine.Evaluate(Songs, spec, Now).Select(t => t.Id));
        Assert.Equal(spec.Query, SmartSpec.Parse(spec.ToJson()).Query);
        Assert.Equal("", SmartSpec.Parse("""{"matchAll":true,"rules":[]}""").Query);
        Assert.Empty(SmartPlaylistEngine.Evaluate(Songs, new SmartSpec(true, [], Query: "artist IS"), Now)); // unfinished: nothing, not everything
        Assert.Equal([1L], SmartPlaylistEngine.Evaluate(Songs, new SmartSpec(true, [], Query: "epic"), Now).Select(t => t.Id));
    }

    [Fact]
    public void Renaming_takes_both_kinds_of_pattern()
    {
        Assert.Equal("11 - Queen.flac", Path.GetFileName(BatchRename.Plan([Songs[0]], "{track} - {artist}")[0].To));
        Assert.Equal("Queen - 1975-11-21 - $5.flac", Path.GetFileName(BatchRename.Plan([Songs[0]], "%artist% - [%date% - ]'$5'")[0].To));
        Assert.Equal("a_b.flac", Path.GetFileName(BatchRename.Plan([Songs[0]], "$left(a/b,9)")[0].To));
    }

    // ---- database version 4 --------------------------------------------------------------------

    /// <summary>The tables exactly as version 3 made them.</summary>
    private const string Version3 = """
        CREATE TABLE tracks(
          id INTEGER PRIMARY KEY, uri TEXT NOT NULL, title TEXT NOT NULL, artist TEXT NOT NULL, album TEXT NOT NULL,
          album_artist TEXT NOT NULL, genre TEXT NOT NULL, composer TEXT NOT NULL, year INTEGER NOT NULL,
          track_no INTEGER NOT NULL, disc_no INTEGER NOT NULL, duration_ms INTEGER NOT NULL, codec TEXT NOT NULL,
          sample_rate INTEGER NOT NULL, bit_depth INTEGER NOT NULL, channels INTEGER NOT NULL, bit_rate INTEGER NOT NULL,
          cue_start_ms INTEGER NOT NULL, cue_end_ms INTEGER, track_gain REAL, track_peak REAL, album_gain REAL,
          album_peak REAL, size INTEGER NOT NULL, modified_at INTEGER NOT NULL, added_at INTEGER NOT NULL,
          play_count INTEGER NOT NULL DEFAULT 0, last_played_at INTEGER, rating INTEGER NOT NULL DEFAULT 0,
          lyric_offset_ms INTEGER NOT NULL DEFAULT 0, UNIQUE(uri, cue_start_ms));
        CREATE TABLE playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, created_at INTEGER NOT NULL);
        CREATE TABLE smart_playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, rules_json TEXT NOT NULL, created_at INTEGER NOT NULL);
        CREATE TABLE playlist_items(playlist_id INTEGER NOT NULL REFERENCES playlists(id) ON DELETE CASCADE, position INTEGER NOT NULL,
          track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE, PRIMARY KEY(playlist_id, position));
        CREATE TABLE history(id INTEGER PRIMARY KEY, track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE, played_at INTEGER NOT NULL, listened_ms INTEGER NOT NULL);
        INSERT INTO tracks VALUES(7,'C:\a.mp3','A','B','C','','','',1999,1,1,1000,'MP3',44100,0,2,320,0,NULL,-3.5,0.9,NULL,NULL,55,66,77,12,2000,4,-250);
        INSERT INTO tracks VALUES(8,'src://nas/b.mp3','N','B','C','','','',1999,1,1,1000,'MP3',44100,0,2,320,0,NULL,NULL,NULL,NULL,NULL,55,66,77,0,NULL,0,0);
        INSERT INTO playlists VALUES(3,'Mine',1);
        INSERT INTO playlist_items VALUES(3,0,8),(3,1,7);
        INSERT INTO smart_playlists VALUES(5,'Old','{"matchAll":true,"rules":[]}',1);
        INSERT INTO history VALUES(1,7,1500,900),(2,7,2000,900);
        PRAGMA user_version=3;
        """;

    [Fact]
    public void Version_3_databases_keep_everything_the_listener_made()
    {
        var file = Path.Combine(Path.GetTempPath(), $"op-{Guid.NewGuid():N}.db");
        try
        {
            using (var old = new SqliteConnection($"Data Source={file};Pooling=False"))
            {
                old.Open();
                using var c = old.CreateCommand();
                c.CommandText = Version3;
                c.ExecuteNonQuery();
            }
            for (var opening = 0; opening < 2; opening++) // the second time nothing is left to do
                using (var db = new LibraryDb(file))
                {
                    var all = db.AllTracks().ToDictionary(t => t.Id);
                    Assert.Equal((12, 4, -250, 2000L, 1500L), (all[7].PlayCount, all[7].Rating, all[7].LyricOffsetMs, all[7].LastPlayedAt!.Value, all[7].FirstPlayedAt!.Value));
                    Assert.Equal((-3.5, 77L, 0L), (all[7].TrackGain!.Value, all[7].AddedAt, all[7].Size)); // size 0: read again
                    Assert.Equal((55L, 66L), (all[8].Size, all[8].ModifiedAt)); // servers are not asked again
                    Assert.Equal([8L, 7L], db.PlaylistTracks(3).Select(t => t.Id));
                    Assert.Equal("Old", Assert.Single(db.SmartPlaylists()).Name);
                    Assert.Equal(2, db.AllHistory().Count);
                }
            using (var db = new LibraryDb(file))
            {
                db.Upsert([db.AllTracks().First(t => t.Id == 7) with { Size = 99, Tags = Tags(("MOOD", "calm")), SkipCount = 50, ResumeMs = 50 }]);
                var t = db.AllTracks().First(t => t.Id == 7);
                Assert.Equal((99L, "calm", 0, 0L, 12, -3.5), (t.Size, t.Tags["mood"], t.SkipCount, t.ResumeMs, t.PlayCount, t.TrackGain!.Value));
            }
        }
        finally { SqliteConnection.ClearAllPools(); foreach (var f in new[] { "", "-wal", "-shm" }) File.Delete(file + f); }
    }

    [Fact]
    public void What_version_4_adds_survives_a_backup()
    {
        using var a = new LibraryDb(":memory:");
        using var b = new LibraryDb(":memory:");
        foreach (var db in new[] { a, b }) db.Upsert(Songs);
        long Id(LibraryDb db, string title) => db.AllTracks().First(t => t.Title == title).Id;
        var id = Id(a, "Yesterday");
        a.SetResume(id, 5000);
        a.RecordSkip(id);
        a.AddBookmark(id, 1000, "solo");
        a.AddBookmark(id, 1000, "bridge");
        a.SetOwnLyrics(id, "[00:01.00]mine", 200);
        a.SetOwnLyrics(id, "older", 100);
        a.SetOwnLyrics(999, "nobody's");
        var folder = a.CreatePlaylistFolder("Trips");
        a.MovePlaylist(a.CreatePlaylist("Car"), false, folder);
        a.MovePlaylist(a.CreateSmartPlaylist("Loud", "{}"), true, folder);

        Backup.Restore(b, Backup.Parse(Backup.ExportJson(a, new BackupSettings())));
        var got = b.AllTracks().First(t => t.Title == "Yesterday");
        Assert.Equal((5000L, 1, "bridge"), (got.ResumeMs, got.SkipCount, Assert.Single(b.Bookmarks(got.Id)).Name));
        Assert.Equal("[00:01.00]mine", b.OwnLyrics(got.Id));
        Assert.Single(b.AllOwnLyrics());
        var there = Assert.Single(b.PlaylistFolders());
        Assert.Equal(("Trips", there.Id, there.Id), (there.Name, Assert.Single(b.Playlists()).FolderId!.Value, Assert.Single(b.SmartPlaylists()).FolderId!.Value));
        b.DeletePlaylistFolder(there.Id);
        Assert.Null(Assert.Single(b.Playlists()).FolderId);

        var queue = a.CreateQueue("Later");
        a.SaveQueue(queue, [3, 1, 3], 2, 777);
        var saved = Assert.Single(a.SavedQueues());
        Assert.Equal(("Later", 2, 777L), (saved.Name, saved.Index, saved.PositionMs));
        Assert.Equal([3L, 1L, 3L], saved.TrackIds);
        a.Remove([Songs[3].Uri]);
        Assert.Empty(a.Bookmarks());
        Assert.Empty(a.AllOwnLyrics());
        b.DeleteOwnLyrics(got.Id);
        Assert.Null(b.OwnLyrics(got.Id));
    }

    /// <summary>Of two edits the later one goes to all devices.</summary>
    [Fact]
    public void Edited_lyrics_are_synced()
    {
        using var a = new LibraryDb(":memory:");
        using var b = new LibraryDb(":memory:");
        foreach (var db in new[] { a, b }) db.Upsert(Songs);
        var id = a.AllTracks()[0].Id;
        a.SetOwnLyrics(id, "first", 100);
        b.SetOwnLyrics(id, "second", 200);
        foreach (var (x, y) in new[] { (a, b), (b, a) })
        {
            var one = Assert.Single(OldPlayer.Core.Sources.WebDavSync.Merge(OldPlayer.Core.Sources.WebDavSync.ExportLocal(x), OldPlayer.Core.Sources.WebDavSync.ExportLocal(y)).Tracks);
            Assert.Equal(("second", 200L), (one.OwnLyrics, one.OwnLyricsAt));
        }
    }
}
