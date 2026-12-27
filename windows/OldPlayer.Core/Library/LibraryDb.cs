using Microsoft.Data.Sqlite;

namespace OldPlayer.Core.Library;

/// <summary>SQLite store for tracks, playlists and history. All calls are serialised on one connection.</summary>
public sealed class LibraryDb : IDisposable
{
    private const string TrackColumns =
        "uri,title,artist,album,album_artist,genre,composer,year,track_no,disc_no,duration_ms,codec,sample_rate,bit_depth," +
        "channels,bit_rate,cue_start_ms,cue_end_ms,track_gain,track_peak,album_gain,album_peak,size,modified_at";

    private readonly SqliteConnection _db;
    private readonly Lock _lock = new();

    public LibraryDb(string path)
    {
        if (path != ":memory:") Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        _db.Open();
        Execute("""
            PRAGMA journal_mode=WAL;
            PRAGMA synchronous=NORMAL;
            PRAGMA foreign_keys=ON;
            PRAGMA temp_store=MEMORY;
            PRAGMA cache_size=-16000;
            PRAGMA mmap_size=67108864;
            CREATE TABLE IF NOT EXISTS tracks(
              id INTEGER PRIMARY KEY, uri TEXT NOT NULL, title TEXT NOT NULL, artist TEXT NOT NULL, album TEXT NOT NULL,
              album_artist TEXT NOT NULL, genre TEXT NOT NULL, composer TEXT NOT NULL, year INTEGER NOT NULL,
              track_no INTEGER NOT NULL, disc_no INTEGER NOT NULL, duration_ms INTEGER NOT NULL, codec TEXT NOT NULL,
              sample_rate INTEGER NOT NULL, bit_depth INTEGER NOT NULL, channels INTEGER NOT NULL, bit_rate INTEGER NOT NULL,
              cue_start_ms INTEGER NOT NULL, cue_end_ms INTEGER, track_gain REAL, track_peak REAL, album_gain REAL,
              album_peak REAL, size INTEGER NOT NULL, modified_at INTEGER NOT NULL, added_at INTEGER NOT NULL,
              play_count INTEGER NOT NULL DEFAULT 0, last_played_at INTEGER, rating INTEGER NOT NULL DEFAULT 0,
              lyric_offset_ms INTEGER NOT NULL DEFAULT 0, first_played_at INTEGER, skip_count INTEGER NOT NULL DEFAULT 0,
              resume_ms INTEGER NOT NULL DEFAULT 0,
              UNIQUE(uri, cue_start_ms));
            CREATE TABLE IF NOT EXISTS track_tags(
              track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE, name TEXT NOT NULL, value TEXT NOT NULL,
              PRIMARY KEY(track_id, name)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS playlist_folders(id INTEGER PRIMARY KEY, name TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, created_at INTEGER NOT NULL,
              folder_id INTEGER REFERENCES playlist_folders(id) ON DELETE SET NULL);
            CREATE TABLE IF NOT EXISTS smart_playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, rules_json TEXT NOT NULL, created_at INTEGER NOT NULL,
              folder_id INTEGER REFERENCES playlist_folders(id) ON DELETE SET NULL);
            CREATE TABLE IF NOT EXISTS bookmarks(
              id INTEGER PRIMARY KEY, track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE,
              position_ms INTEGER NOT NULL, name TEXT NOT NULL, created_at INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS own_lyrics(track_id INTEGER PRIMARY KEY REFERENCES tracks(id) ON DELETE CASCADE, text TEXT NOT NULL, saved_at INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS queues(
              id INTEGER PRIMARY KEY, name TEXT NOT NULL, track_ids TEXT NOT NULL, current_index INTEGER NOT NULL,
              position_ms INTEGER NOT NULL, updated_at INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS playlist_items(
              playlist_id INTEGER NOT NULL REFERENCES playlists(id) ON DELETE CASCADE,
              position INTEGER NOT NULL,
              track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE,
              PRIMARY KEY(playlist_id, position));
            CREATE TABLE IF NOT EXISTS history(
              id INTEGER PRIMARY KEY, track_id INTEGER NOT NULL REFERENCES tracks(id) ON DELETE CASCADE,
              played_at INTEGER NOT NULL, listened_ms INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS history_time ON history(played_at);
            CREATE INDEX IF NOT EXISTS history_track_time ON history(track_id, played_at);
            CREATE INDEX IF NOT EXISTS playlist_items_track ON playlist_items(track_id);
            CREATE INDEX IF NOT EXISTS bookmarks_track ON bookmarks(track_id, position_ms);
            """);
        Migrate();
    }

    private void Migrate()
    {
        lock (_lock)
        {
            using var read = Command("PRAGMA user_version");
            var version = Convert.ToInt32(read.ExecuteScalar());
            if (version < 2)
            {
                var hasOffset = false;
                using (var info = Command("PRAGMA table_info(tracks)"))
                using (var r = info.ExecuteReader())
                    while (r.Read()) if (r.GetString(1) == "lyric_offset_ms") hasOffset = true;
                if (!hasOffset)
                {
                    using var alter = Command("ALTER TABLE tracks ADD COLUMN lyric_offset_ms INTEGER NOT NULL DEFAULT 0");
                    alter.ExecuteNonQuery();
                }
                using var bump = Command("PRAGMA user_version = 2");
                bump.ExecuteNonQuery();
            }
            if (version < 3)
            {
                using var create = Command("CREATE TABLE IF NOT EXISTS smart_playlists(id INTEGER PRIMARY KEY, name TEXT NOT NULL, rules_json TEXT NOT NULL, created_at INTEGER NOT NULL)");
                create.ExecuteNonQuery();
                using var bump = Command("PRAGMA user_version = 3");
                bump.ExecuteNonQuery();
            }
            if (version < 4) ToVersion4(fresh: version == 0 && !Any("SELECT 1 FROM tracks"));
            if (version < 5) // the lyrics the listener edited; their table is made above
            {
                using var bump = Command("PRAGMA user_version = 5");
                bump.ExecuteNonQuery();
            }
        }
    }

    /// <summary>All or nothing: a half-made version 4 would not be tried again.</summary>
    private void ToVersion4(bool fresh)
    {
        using var tx = _db.BeginTransaction();
        void Do(string sql) { using var c = Command(sql); c.Transaction = tx; c.ExecuteNonQuery(); }
        void Column(string table, string name, string type)
        {
            using (var info = Command($"PRAGMA table_info({table})"))
            {
                info.Transaction = tx;
                using var r = info.ExecuteReader();
                while (r.Read()) if (r.GetString(1) == name) return;
            }
            Do($"ALTER TABLE {table} ADD COLUMN {name} {type}");
        }
        Column("tracks", "first_played_at", "INTEGER");
        Column("tracks", "skip_count", "INTEGER NOT NULL DEFAULT 0");
        Column("tracks", "resume_ms", "INTEGER NOT NULL DEFAULT 0");
        foreach (var table in new[] { "playlists", "smart_playlists" }) Column(table, "folder_id", "INTEGER REFERENCES playlist_folders(id) ON DELETE SET NULL");
        if (!fresh)
        {
            Do("UPDATE tracks SET first_played_at=(SELECT MIN(played_at) FROM history WHERE track_id=tracks.id)");
            // Files on this device are read once more at the next scan, for the tags that had no place until now.
            Do("UPDATE tracks SET size=0, modified_at=0 WHERE uri NOT LIKE 'src://%'");
        }
        Do("PRAGMA user_version = 4");
        tx.Commit();
    }

    private bool Any(string sql) { using var c = Command(sql); return c.ExecuteScalar() != null; }

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private SqliteCommand Command(string sql, params (string Name, object? Value)[] args)
    {
        var c = _db.CreateCommand();
        c.CommandText = sql;
        foreach (var (name, value) in args) c.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return c;
    }

    private int Execute(string sql, params (string, object?)[] args)
    {
        lock (_lock) { using var c = Command(sql, args); return c.ExecuteNonQuery(); }
    }

    public List<Track> AllTracks() => QueryTracks("SELECT * FROM tracks");

    private readonly record struct TrackOrdinals(
        int Id, int Uri, int Title, int Artist, int Album, int AlbumArtist, int Genre, int Composer,
        int Year, int TrackNo, int DiscNo, int DurationMs, int Codec, int SampleRate, int BitDepth,
        int Channels, int BitRate, int CueStartMs, int CueEndMs, int TrackGain, int TrackPeak,
        int AlbumGain, int AlbumPeak, int Size, int ModifiedAt, int AddedAt, int PlayCount,
        int LastPlayedAt, int Rating, int LyricOffsetMs, int FirstPlayedAt, int SkipCount, int ResumeMs)
    {
        public static TrackOrdinals From(SqliteDataReader r) => new(
            r.GetOrdinal("id"), r.GetOrdinal("uri"), r.GetOrdinal("title"), r.GetOrdinal("artist"),
            r.GetOrdinal("album"), r.GetOrdinal("album_artist"), r.GetOrdinal("genre"), r.GetOrdinal("composer"),
            r.GetOrdinal("year"), r.GetOrdinal("track_no"), r.GetOrdinal("disc_no"), r.GetOrdinal("duration_ms"),
            r.GetOrdinal("codec"), r.GetOrdinal("sample_rate"), r.GetOrdinal("bit_depth"), r.GetOrdinal("channels"),
            r.GetOrdinal("bit_rate"), r.GetOrdinal("cue_start_ms"), r.GetOrdinal("cue_end_ms"),
            r.GetOrdinal("track_gain"), r.GetOrdinal("track_peak"), r.GetOrdinal("album_gain"), r.GetOrdinal("album_peak"),
            r.GetOrdinal("size"), r.GetOrdinal("modified_at"), r.GetOrdinal("added_at"), r.GetOrdinal("play_count"),
            r.GetOrdinal("last_played_at"), r.GetOrdinal("rating"), r.GetOrdinal("lyric_offset_ms"),
            r.GetOrdinal("first_played_at"), r.GetOrdinal("skip_count"), r.GetOrdinal("resume_ms"));
    }

    private static Track ReadTrackRow(SqliteDataReader r, in TrackOrdinals o) => new()
    {
        Id = r.GetInt64(o.Id), Uri = r.GetString(o.Uri), Title = r.GetString(o.Title),
        Artist = r.GetString(o.Artist), Album = r.GetString(o.Album), AlbumArtist = r.GetString(o.AlbumArtist),
        Genre = r.GetString(o.Genre), Composer = r.GetString(o.Composer), Year = r.GetInt32(o.Year),
        TrackNo = r.GetInt32(o.TrackNo), DiscNo = r.GetInt32(o.DiscNo), DurationMs = r.GetInt64(o.DurationMs),
        Codec = r.GetString(o.Codec), SampleRate = r.GetInt32(o.SampleRate), BitDepth = r.GetInt32(o.BitDepth),
        Channels = r.GetInt32(o.Channels), BitRate = r.GetInt32(o.BitRate), CueStartMs = r.GetInt64(o.CueStartMs),
        CueEndMs = r.IsDBNull(o.CueEndMs) ? null : r.GetInt64(o.CueEndMs),
        TrackGain = r.IsDBNull(o.TrackGain) ? null : r.GetDouble(o.TrackGain),
        TrackPeak = r.IsDBNull(o.TrackPeak) ? null : r.GetDouble(o.TrackPeak),
        AlbumGain = r.IsDBNull(o.AlbumGain) ? null : r.GetDouble(o.AlbumGain),
        AlbumPeak = r.IsDBNull(o.AlbumPeak) ? null : r.GetDouble(o.AlbumPeak),
        Size = r.GetInt64(o.Size), ModifiedAt = r.GetInt64(o.ModifiedAt), AddedAt = r.GetInt64(o.AddedAt),
        PlayCount = r.GetInt32(o.PlayCount),
        LastPlayedAt = r.IsDBNull(o.LastPlayedAt) ? null : r.GetInt64(o.LastPlayedAt),
        Rating = r.GetInt32(o.Rating), LyricOffsetMs = r.GetInt32(o.LyricOffsetMs),
        FirstPlayedAt = r.IsDBNull(o.FirstPlayedAt) ? null : r.GetInt64(o.FirstPlayedAt),
        SkipCount = r.GetInt32(o.SkipCount), ResumeMs = r.GetInt64(o.ResumeMs),
    };

    private Dictionary<long, TagSet> ReadTags(IReadOnlyCollection<long> ids)
    {
        var map = new Dictionary<long, TagSet>();
        if (ids.Count == 0) return map;
        // A short list does not need everybody's tags.
        using var c = Command($"SELECT track_id, name, value FROM track_tags {(ids.Count <= 500 ? $"WHERE track_id IN ({string.Join(',', ids)})" : "")} ORDER BY track_id");
        using var r = c.ExecuteReader();
        var (id, rows) = (0L, new List<KeyValuePair<string, string>>());
        while (r.Read())
        {
            var tid = r.GetInt64(0);
            if (tid != id && rows.Count > 0) { map[id] = TagSet.Stored(rows); rows.Clear(); }
            id = tid;
            rows.Add(new(r.GetString(1), r.GetString(2)));
        }
        if (rows.Count > 0) map[id] = TagSet.Stored(rows);
        return map;
    }

    private List<Track> QueryTracks(string sql, params (string, object?)[] args)
    {
        lock (_lock)
        {
            using var c = Command(sql, args);
            using var r = c.ExecuteReader();
            var list = new List<Track>();
            if (!r.HasRows) return list;
            var o = TrackOrdinals.From(r);
            var ids = new HashSet<long>();
            while (r.Read())
            {
                var track = ReadTrackRow(r, in o);
                list.Add(track);
                ids.Add(track.Id);
            }
            var tags = ReadTags(ids);
            if (tags.Count > 0)
                for (var i = 0; i < list.Count; i++)
                    if (tags.TryGetValue(list[i].Id, out var own)) list[i] = list[i] with { Tags = own };
            return list;
        }
    }

    /// <summary>uri -> (size, modified time) so a rescan can skip files that have not changed.</summary>
    public Dictionary<string, (long Size, long Modified)> Fingerprints()
    {
        lock (_lock)
        {
            using var c = Command("SELECT uri, size, modified_at FROM tracks GROUP BY uri");
            using var r = c.ExecuteReader();
            var map = new Dictionary<string, (long, long)>(StringComparer.OrdinalIgnoreCase);
            while (r.Read()) map[r.GetString(0)] = (r.GetInt64(1), r.GetInt64(2));
            return map;
        }
    }

    /// <summary>
    /// Replaces what is known about the given files. Existing rows keep their id, play count and rating;
    /// rows for CUE positions that no longer exist are removed.
    /// </summary>
    public void Upsert(IReadOnlyCollection<Track> tracks)
    {
        if (tracks.Count == 0) return;
        var names = TrackColumns.Split(',');
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            using var pruneSingle = _db.CreateCommand();
            pruneSingle.Transaction = tx;
            pruneSingle.CommandText = "DELETE FROM tracks WHERE uri=$u AND cue_start_ms <> 0";
            var pruneUri = pruneSingle.Parameters.Add(new SqliteParameter("$u", null));

            foreach (var file in tracks.GroupBy(t => t.Uri))
            {
                using var enumerator = file.GetEnumerator();
                if (!enumerator.MoveNext()) continue;
                var first = enumerator.Current;
                if (!enumerator.MoveNext() && first.CueStartMs == 0)
                {
                    pruneUri.Value = file.Key;
                    pruneSingle.ExecuteNonQuery();
                }
                else
                {
                    var starts = string.Join(',', file.Select(t => t.CueStartMs));
                    using var prune = Command($"DELETE FROM tracks WHERE uri=$u AND cue_start_ms NOT IN ({starts})", ("$u", file.Key));
                    prune.Transaction = tx;
                    prune.ExecuteNonQuery();
                }
            }
            using var c = _db.CreateCommand();
            c.Transaction = tx;
            c.CommandText = $"""
                INSERT INTO tracks({TrackColumns},added_at) VALUES({string.Join(',', names.Select(n => "$" + n))},$added_at)
                ON CONFLICT(uri,cue_start_ms) DO UPDATE SET {string.Join(',', names.Select(n => n.EndsWith("_gain") || n.EndsWith("_peak") ? $"{n}=COALESCE(excluded.{n},{n})" : $"{n}=excluded.{n}"))}
                RETURNING id
                """;
            SqliteParameter Param(string name) => c.Parameters.Add(new SqliteParameter(name, null));
            var pUri = Param("$uri"); var pTitle = Param("$title"); var pArtist = Param("$artist"); var pAlbum = Param("$album");
            var pAlbumArtist = Param("$album_artist"); var pGenre = Param("$genre"); var pComposer = Param("$composer");
            var pYear = Param("$year"); var pTrackNo = Param("$track_no"); var pDiscNo = Param("$disc_no");
            var pDurationMs = Param("$duration_ms"); var pCodec = Param("$codec"); var pSampleRate = Param("$sample_rate");
            var pBitDepth = Param("$bit_depth"); var pChannels = Param("$channels"); var pBitRate = Param("$bit_rate");
            var pCueStart = Param("$cue_start_ms"); var pCueEnd = Param("$cue_end_ms");
            var pTrackGain = Param("$track_gain"); var pTrackPeak = Param("$track_peak");
            var pAlbumGain = Param("$album_gain"); var pAlbumPeak = Param("$album_peak");
            var pSize = Param("$size"); var pModified = Param("$modified_at"); var pAdded = Param("$added_at");

            using var clearTags = _db.CreateCommand();
            clearTags.Transaction = tx;
            clearTags.CommandText = "DELETE FROM track_tags WHERE track_id=$i";
            var clearTagId = clearTags.Parameters.Add(new SqliteParameter("$i", null));

            using var addTag = _db.CreateCommand();
            addTag.Transaction = tx;
            addTag.CommandText = "INSERT INTO track_tags VALUES($i,$n,$v)";
            var addTagId = addTag.Parameters.Add(new SqliteParameter("$i", null));
            var addTagName = addTag.Parameters.Add(new SqliteParameter("$n", null));
            var addTagValue = addTag.Parameters.Add(new SqliteParameter("$v", null));

            var now = Now;
            foreach (var t in tracks)
            {
                pUri.Value = t.Uri; pTitle.Value = t.Title; pArtist.Value = t.Artist; pAlbum.Value = t.Album;
                pAlbumArtist.Value = t.AlbumArtist; pGenre.Value = t.Genre; pComposer.Value = t.Composer;
                pYear.Value = t.Year; pTrackNo.Value = t.TrackNo; pDiscNo.Value = t.DiscNo;
                pDurationMs.Value = t.DurationMs; pCodec.Value = t.Codec; pSampleRate.Value = t.SampleRate;
                pBitDepth.Value = t.BitDepth; pChannels.Value = t.Channels; pBitRate.Value = t.BitRate;
                pCueStart.Value = t.CueStartMs; pCueEnd.Value = (object?)t.CueEndMs ?? DBNull.Value;
                pTrackGain.Value = (object?)t.TrackGain ?? DBNull.Value; pTrackPeak.Value = (object?)t.TrackPeak ?? DBNull.Value;
                pAlbumGain.Value = (object?)t.AlbumGain ?? DBNull.Value; pAlbumPeak.Value = (object?)t.AlbumPeak ?? DBNull.Value;
                pSize.Value = t.Size; pModified.Value = t.ModifiedAt; pAdded.Value = now;
                var id = (long)c.ExecuteScalar()!;
                clearTagId.Value = id;
                clearTags.ExecuteNonQuery();
                var tagIdSet = false;
                foreach (var (name, value) in t.Tags.Items)
                {
                    if (!tagIdSet) { addTagId.Value = id; tagIdSet = true; }
                    addTagName.Value = name;
                    addTagValue.Value = value;
                    addTag.ExecuteNonQuery();
                }
            }
            tx.Commit();
        }
    }

    public void Remove(IEnumerable<string> uris)
    {
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            using var c = _db.CreateCommand();
            c.Transaction = tx;
            c.CommandText = "DELETE FROM tracks WHERE uri=$u";
            var p = c.Parameters.Add(new SqliteParameter("$u", null));
            foreach (var uri in uris)
            {
                p.Value = uri;
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public void SetGain(long id, double gain, double peak) =>
        Execute("UPDATE tracks SET track_gain=$g, track_peak=$p WHERE id=$i", ("$g", gain), ("$p", peak), ("$i", id));

    public void SetAlbumGain(IEnumerable<long> ids, double gain, double peak)
    {
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            using var c = _db.CreateCommand();
            c.Transaction = tx;
            c.CommandText = "UPDATE tracks SET album_gain=$g, album_peak=$p WHERE id=$i";
            c.Parameters.AddWithValue("$g", gain);
            c.Parameters.AddWithValue("$p", peak);
            var pId = c.Parameters.Add(new SqliteParameter("$i", null));
            foreach (var id in ids)
            {
                pId.Value = id;
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>A file moved on disk; its history, rating and playlists stay with it.</summary>
    public void Rename(string from, string to) => Execute("UPDATE OR REPLACE tracks SET uri=$t WHERE uri=$f", ("$t", to), ("$f", from));

    public void SetRating(long id, int rating) =>
        Execute("UPDATE tracks SET rating=$r WHERE id=$i", ("$r", Math.Clamp(rating, 0, 5)), ("$i", id));

    public void SetLyricOffset(long id, int offsetMs) =>
        Execute("UPDATE tracks SET lyric_offset_ms=$o WHERE id=$i", ("$o", offsetMs), ("$i", id));

    /// <summary>Where a song was left, 0 for its beginning.</summary>
    public long ResumeOf(long id) { lock (_lock) { using var c = Command("SELECT resume_ms FROM tracks WHERE id=$i", ("$i", id)); return c.ExecuteScalar() is long ms ? ms : 0; } }

    public void SetResume(long id, long positionMs) =>
        Execute("UPDATE tracks SET resume_ms=$p WHERE id=$i", ("$p", Math.Max(0, positionMs)), ("$i", id));

    public void RecordSkip(long id) => Execute("UPDATE tracks SET skip_count=skip_count+1 WHERE id=$i", ("$i", id));

    public void RestoreTrackMeta(long id, int? rating, int? playCount, long? lastPlayedAt, int? lyricOffsetMs,
        long? firstPlayedAt = null, int? skipCount = null, long? resumeMs = null)
    {
        lock (_lock)
        {
            using var c = Command("""
                UPDATE tracks SET
                  rating = CASE WHEN $r > 0 THEN $r ELSE rating END,
                  play_count = MAX(play_count, $pc),
                  last_played_at = CASE WHEN $lp IS NULL THEN last_played_at WHEN last_played_at IS NULL THEN $lp ELSE MAX(last_played_at, $lp) END,
                  lyric_offset_ms = CASE WHEN $lo <> 0 THEN $lo ELSE lyric_offset_ms END,
                  first_played_at = CASE WHEN $fp IS NULL THEN first_played_at WHEN first_played_at IS NULL THEN $fp ELSE MIN(first_played_at, $fp) END,
                  skip_count = MAX(skip_count, $sc),
                  resume_ms = CASE WHEN resume_ms = 0 THEN $rm ELSE resume_ms END
                WHERE id = $i
                """,
                ("$r", rating ?? 0), ("$pc", playCount ?? 0), ("$lp", lastPlayedAt), ("$lo", lyricOffsetMs ?? 0),
                ("$fp", firstPlayedAt), ("$sc", skipCount ?? 0), ("$rm", resumeMs ?? 0), ("$i", id));
            c.ExecuteNonQuery();
        }
    }

    // ---- history -------------------------------------------------------------------------------

    /// <summary>Counts as a play once half the track, or four minutes, has been heard.</summary>
    public static bool CountsAsPlay(long listenedMs, long durationMs) =>
        listenedMs >= 4 * 60_000 || (durationMs > 0 && listenedMs * 2 >= durationMs);

    /// <summary>Passed over soon after it began. Less than two seconds is only looking for another song.</summary>
    public static bool CountsAsSkip(long listenedMs, long durationMs) => listenedMs is >= 2000 and <= 30_000 && !CountsAsPlay(listenedMs, durationMs);

    public void RecordPlay(long trackId, long listenedMs)
    {
        Execute("INSERT INTO history(track_id,played_at,listened_ms) SELECT $t,$n,$l WHERE EXISTS(SELECT 1 FROM tracks WHERE id=$t)",
            ("$t", trackId), ("$n", Now), ("$l", listenedMs));
        Execute("UPDATE tracks SET play_count=play_count+1, last_played_at=$n, first_played_at=COALESCE(first_played_at,$n) WHERE id=$t", ("$n", Now), ("$t", trackId));
    }

    public List<(Track Track, long PlayedAt)> RecentHistory(int limit)
    {
        lock (_lock)
        {
            using var c = Command(
                "SELECT t.*, h.played_at AS _h_played_at FROM history h JOIN tracks t ON t.id=h.track_id ORDER BY h.played_at DESC LIMIT $l",
                ("$l", limit));
            using var r = c.ExecuteReader();
            var list = new List<(Track Track, long PlayedAt)>();
            if (!r.HasRows) return list;
            var o = TrackOrdinals.From(r);
            var hPlayedAt = r.GetOrdinal("_h_played_at");
            var ids = new HashSet<long>();
            while (r.Read())
            {
                var track = ReadTrackRow(r, in o);
                list.Add((track, r.GetInt64(hPlayedAt)));
                ids.Add(track.Id);
            }
            var tags = ReadTags(ids);
            if (tags.Count > 0)
                for (var i = 0; i < list.Count; i++)
                    if (tags.TryGetValue(list[i].Track.Id, out var own)) list[i] = (list[i].Track with { Tags = own }, list[i].PlayedAt);
            return list;
        }
    }

    /// <summary>Top artists, albums or titles since a moment in time.</summary>
    public List<PlayStat> TopPlayed(string column, DateTimeOffset since, int limit)
    {
        if (column is not ("artist" or "album" or "title" or "genre")) throw new ArgumentException("unknown column", nameof(column));
        lock (_lock)
        {
            using var c = Command($"""
                SELECT t.{column}, COUNT(*), SUM(h.listened_ms) FROM history h JOIN tracks t ON t.id=h.track_id
                WHERE h.played_at >= $s AND t.{column} <> '' GROUP BY t.{column} ORDER BY 2 DESC, 3 DESC LIMIT $l
                """, ("$s", since.ToUnixTimeMilliseconds()), ("$l", limit));
            using var r = c.ExecuteReader();
            var list = new List<PlayStat>();
            while (r.Read()) list.Add(new PlayStat(r.GetString(0), r.GetInt32(1), r.GetInt64(2)));
            return list;
        }
    }

    public (int Plays, long ListenedMs) Totals(DateTimeOffset since)
    {
        lock (_lock)
        {
            using var c = Command("SELECT COUNT(*), COALESCE(SUM(listened_ms),0) FROM history WHERE played_at >= $s",
                ("$s", since.ToUnixTimeMilliseconds()));
            using var r = c.ExecuteReader();
            r.Read();
            return (r.GetInt32(0), r.GetInt64(1));
        }
    }

    public List<HistoryRow> AllHistory()
    {
        lock (_lock)
        {
            using var c = Command("SELECT track_id, played_at, listened_ms FROM history ORDER BY played_at ASC");
            using var r = c.ExecuteReader();
            var list = new List<HistoryRow>();
            while (r.Read()) list.Add(new HistoryRow(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2)));
            return list;
        }
    }

    public List<HistoryRow> HistoryBetween(long fromMs, long toMs)
    {
        lock (_lock)
        {
            using var c = Command("SELECT track_id, played_at, listened_ms FROM history WHERE played_at >= $a AND played_at < $b ORDER BY played_at ASC",
                ("$a", fromMs), ("$b", toMs));
            using var r = c.ExecuteReader();
            var list = new List<HistoryRow>();
            while (r.Read()) list.Add(new HistoryRow(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2)));
            return list;
        }
    }

    public List<int> AvailableYears()
    {
        lock (_lock)
        {
            var years = new List<int>();
            using var first = Command("SELECT MAX(played_at) FROM history");
            var raw = first.ExecuteScalar();
            if (raw is null or DBNull) return years;

            using var next = Command("SELECT MAX(played_at) FROM history WHERE played_at < $before");
            var pBefore = next.Parameters.Add(new SqliteParameter("$before", null));
            while (raw is not (null or DBNull))
            {
                var ms = Convert.ToInt64(raw);
                var year = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().Year;
                years.Add(year);
                var cutoff = new DateTimeOffset(new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Local)).ToUnixTimeMilliseconds();
                if (cutoff >= ms) cutoff = ms - 1;
                pBefore.Value = cutoff;
                raw = next.ExecuteScalar();
            }
            return years;
        }
    }

    public int ImportHistory(IEnumerable<HistoryRow> rows)
    {
        var added = 0;
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            using var c = _db.CreateCommand();
            c.Transaction = tx;
            c.CommandText = """
                INSERT INTO history(track_id, played_at, listened_ms)
                SELECT $t, $p, $l WHERE EXISTS(SELECT 1 FROM tracks WHERE id=$t)
                  AND NOT EXISTS(SELECT 1 FROM history WHERE track_id=$t AND played_at=$p)
                """;
            var pT = c.Parameters.Add(new SqliteParameter("$t", null));
            var pP = c.Parameters.Add(new SqliteParameter("$p", null));
            var pL = c.Parameters.Add(new SqliteParameter("$l", null));
            foreach (var h in rows)
            {
                pT.Value = h.TrackId;
                pP.Value = h.PlayedAt;
                pL.Value = h.ListenedMs;
                added += c.ExecuteNonQuery();
            }
            tx.Commit();
        }
        return added;
    }

    // ---- smart playlists -----------------------------------------------------------------------

    public List<SmartPlaylist> SmartPlaylists()
    {
        lock (_lock)
        {
            using var c = Command("SELECT id, name, rules_json, created_at, folder_id FROM smart_playlists ORDER BY name");
            using var r = c.ExecuteReader();
            var list = new List<SmartPlaylist>();
            while (r.Read()) list.Add(new SmartPlaylist(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.IsDBNull(4) ? null : r.GetInt64(4)));
            return list;
        }
    }

    public long CreateSmartPlaylist(string name, string rulesJson, long? createdAt = null)
    {
        lock (_lock)
        {
            using var c = Command("INSERT INTO smart_playlists(name,rules_json,created_at) VALUES($n,$r,$t) RETURNING id",
                ("$n", name), ("$r", rulesJson), ("$t", createdAt ?? Now));
            return (long)c.ExecuteScalar()!;
        }
    }

    public void UpdateSmartPlaylist(long id, string name, string rulesJson) =>
        Execute("UPDATE smart_playlists SET name=$n, rules_json=$r WHERE id=$i", ("$n", name), ("$r", rulesJson), ("$i", id));

    public void DeleteSmartPlaylist(long id) => Execute("DELETE FROM smart_playlists WHERE id=$i", ("$i", id));

    // ---- playlists -----------------------------------------------------------------------------

    public List<Playlist> Playlists()
    {
        lock (_lock)
        {
            using var c = Command("""
                SELECT p.id, p.name, COUNT(i.track_id), p.folder_id FROM playlists p LEFT JOIN playlist_items i ON i.playlist_id=p.id
                GROUP BY p.id ORDER BY p.name
                """);
            using var r = c.ExecuteReader();
            var list = new List<Playlist>();
            while (r.Read()) list.Add(new Playlist(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.IsDBNull(3) ? null : r.GetInt64(3)));
            return list;
        }
    }

    public long CreatePlaylist(string name)
    {
        lock (_lock)
        {
            using var c = Command("INSERT INTO playlists(name,created_at) VALUES($n,$t) RETURNING id", ("$n", name), ("$t", Now));
            return (long)c.ExecuteScalar()!;
        }
    }

    public void RenamePlaylist(long id, string name) => Execute("UPDATE playlists SET name=$n WHERE id=$i", ("$n", name), ("$i", id));
    public void DeletePlaylist(long id) => Execute("DELETE FROM playlists WHERE id=$i", ("$i", id));

    public List<Track> PlaylistTracks(long id) => QueryTracks(
        "SELECT t.* FROM playlist_items i JOIN tracks t ON t.id=i.track_id WHERE i.playlist_id=$p ORDER BY i.position", ("$p", id));

    public Dictionary<long, List<long>> AllPlaylistItemIds()
    {
        lock (_lock)
        {
            using var c = Command("SELECT playlist_id, track_id FROM playlist_items ORDER BY playlist_id, position");
            using var r = c.ExecuteReader();
            var map = new Dictionary<long, List<long>>();
            while (r.Read())
            {
                var pid = r.GetInt64(0);
                if (!map.TryGetValue(pid, out var list)) map[pid] = list = [];
                list.Add(r.GetInt64(1));
            }
            return map;
        }
    }

    public void SetPlaylist(long id, IEnumerable<long> trackIds)
    {
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            using (var clear = Command("DELETE FROM playlist_items WHERE playlist_id=$p", ("$p", id)))
            {
                clear.Transaction = tx;
                clear.ExecuteNonQuery();
            }
            using var c = _db.CreateCommand();
            c.Transaction = tx;
            c.CommandText = "INSERT INTO playlist_items VALUES($p,$o,$t)";
            c.Parameters.AddWithValue("$p", id);
            var pPos = c.Parameters.Add(new SqliteParameter("$o", null));
            var pTrack = c.Parameters.Add(new SqliteParameter("$t", null));
            var position = 0;
            foreach (var track in trackIds)
            {
                pPos.Value = position++;
                pTrack.Value = track;
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public void AddToPlaylist(long id, IEnumerable<long> trackIds)
    {
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            int position;
            using (var max = Command("SELECT COALESCE(MAX(position) + 1, 0) FROM playlist_items WHERE playlist_id=$p", ("$p", id)))
            {
                max.Transaction = tx;
                position = Convert.ToInt32(max.ExecuteScalar());
            }
            using var c = _db.CreateCommand();
            c.Transaction = tx;
            c.CommandText = "INSERT INTO playlist_items VALUES($p,$o,$t)";
            c.Parameters.AddWithValue("$p", id);
            var pPos = c.Parameters.Add(new SqliteParameter("$o", null));
            var pTrack = c.Parameters.Add(new SqliteParameter("$t", null));
            foreach (var track in trackIds)
            {
                pPos.Value = position++;
                pTrack.Value = track;
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    // ---- playlist folders ----------------------------------------------------------------------

    public List<PlaylistFolder> PlaylistFolders()
    {
        lock (_lock)
        {
            using var c = Command("SELECT id, name FROM playlist_folders ORDER BY name");
            using var r = c.ExecuteReader();
            var list = new List<PlaylistFolder>();
            while (r.Read()) list.Add(new PlaylistFolder(r.GetInt64(0), r.GetString(1)));
            return list;
        }
    }

    public long CreatePlaylistFolder(string name)
    {
        lock (_lock) { using var c = Command("INSERT INTO playlist_folders(name) VALUES($n) RETURNING id", ("$n", name)); return (long)c.ExecuteScalar()!; }
    }

    public void RenamePlaylistFolder(long id, string name) => Execute("UPDATE playlist_folders SET name=$n WHERE id=$i", ("$n", name), ("$i", id));
    /// <summary>The playlists in it stay, outside any folder.</summary>
    public void DeletePlaylistFolder(long id) => Execute("DELETE FROM playlist_folders WHERE id=$i", ("$i", id));
    public void MovePlaylist(long id, bool smart, long? folder) =>
        Execute($"UPDATE {(smart ? "smart_playlists" : "playlists")} SET folder_id=$f WHERE id=$i", ("$f", folder), ("$i", id));

    // ---- bookmarks -----------------------------------------------------------------------------

    public List<Bookmark> Bookmarks(long? trackId = null)
    {
        lock (_lock)
        {
            using var c = Command("SELECT id, track_id, position_ms, name, created_at FROM bookmarks WHERE $t IS NULL OR track_id=$t ORDER BY track_id, position_ms", ("$t", trackId));
            using var r = c.ExecuteReader();
            var list = new List<Bookmark>();
            while (r.Read()) list.Add(new Bookmark(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetString(3), r.GetInt64(4)));
            return list;
        }
    }

    /// <summary>One mark for each place in a song; adding it again renames it.</summary>
    public void AddBookmark(long trackId, long positionMs, string name, long? createdAt = null)
    {
        Execute("DELETE FROM bookmarks WHERE track_id=$t AND position_ms=$p", ("$t", trackId), ("$p", positionMs));
        Execute("INSERT INTO bookmarks(track_id,position_ms,name,created_at) SELECT $t,$p,$n,$c WHERE EXISTS(SELECT 1 FROM tracks WHERE id=$t)",
            ("$t", trackId), ("$p", positionMs), ("$n", name), ("$c", createdAt ?? Now));
    }

    public void DeleteBookmark(long id) => Execute("DELETE FROM bookmarks WHERE id=$i", ("$i", id));

    // ---- lyrics the listener edited ------------------------------------------------------------

    public string? OwnLyrics(long trackId) { lock (_lock) { using var c = Command("SELECT text FROM own_lyrics WHERE track_id=$t", ("$t", trackId)); return c.ExecuteScalar() as string; } }

    public Dictionary<long, (string Text, long SavedAt)> AllOwnLyrics()
    {
        lock (_lock)
        {
            using var c = Command("SELECT track_id, text, saved_at FROM own_lyrics");
            using var r = c.ExecuteReader();
            var all = new Dictionary<long, (string, long)>();
            while (r.Read()) all[r.GetInt64(0)] = (r.GetString(1), r.GetInt64(2));
            return all;
        }
    }

    /// <summary>Lyrics that were saved later stay.</summary>
    public void SetOwnLyrics(long trackId, string text, long? savedAt = null) => Execute("""
        INSERT INTO own_lyrics(track_id,text,saved_at) SELECT $t,$x,$a WHERE EXISTS(SELECT 1 FROM tracks WHERE id=$t)
        ON CONFLICT(track_id) DO UPDATE SET text=excluded.text, saved_at=excluded.saved_at WHERE excluded.saved_at>=saved_at
        """, ("$t", trackId), ("$x", text), ("$a", savedAt ?? Now));

    public void DeleteOwnLyrics(long trackId) => Execute("DELETE FROM own_lyrics WHERE track_id=$t", ("$t", trackId));

    // ---- queues set aside ----------------------------------------------------------------------

    public List<SavedQueue> SavedQueues()
    {
        lock (_lock)
        {
            using var c = Command("SELECT id, name, track_ids, current_index, position_ms, updated_at FROM queues ORDER BY id");
            using var r = c.ExecuteReader();
            var list = new List<SavedQueue>();
            while (r.Read())
                list.Add(new SavedQueue(r.GetInt64(0), r.GetString(1), [.. r.GetString(2).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse)],
                    r.GetInt32(3), r.GetInt64(4), r.GetInt64(5)));
            return list;
        }
    }

    public long CreateQueue(string name)
    {
        lock (_lock) { using var c = Command("INSERT INTO queues(name,track_ids,current_index,position_ms,updated_at) VALUES($n,'',-1,0,$t) RETURNING id", ("$n", name), ("$t", Now)); return (long)c.ExecuteScalar()!; }
    }

    public void SaveQueue(long id, IEnumerable<long> trackIds, int index, long positionMs) =>
        Execute("UPDATE queues SET track_ids=$l, current_index=$x, position_ms=$p, updated_at=$t WHERE id=$i",
            ("$l", string.Join(',', trackIds)), ("$x", index), ("$p", positionMs), ("$t", Now), ("$i", id));

    public void RenameQueue(long id, string name) => Execute("UPDATE queues SET name=$n WHERE id=$i", ("$n", name), ("$i", id));
    public void DeleteQueue(long id) => Execute("DELETE FROM queues WHERE id=$i", ("$i", id));

    public void Dispose() => _db.Dispose();
}
