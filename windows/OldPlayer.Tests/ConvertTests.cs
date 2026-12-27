using System.Buffers.Binary;
using System.Security.Cryptography;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;

namespace OldPlayer.Tests;

/// <summary>Converting, checking, comparing, moving files, writing tags and reading CDs, on real files.</summary>
public sealed class ConvertTests : IDisposable
{
    private static readonly string Tools = Environment.GetEnvironmentVariable("OP_TOOLS_WIN") ?? "F:/oldplayer-tools";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"op-conv-{Guid.NewGuid():N}");
    private static readonly ConvertScene Scene = new(t => new FFmpegDecoder(t.Uri), t => TagService.ReadCover(t.Uri), t => TagService.ReadLyrics(t.Uri));

    public ConvertTests()
    {
        FFmpegDecoder.Initialize(Path.Combine(Tools, "ffmpeg-win", "bin"));
        Directory.CreateDirectory(_dir);
    }
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
    private static string Sample(string name) => Path.Combine(Tools, "samples", name);

    /// <summary>A made-up song: two tones and noise in every bit, so nothing about it is easy to get right by accident.</summary>
    private string Song(string name, int bits, int rate = 44100, int channels = 2, double seconds = 1.7, int seed = 1)
    {
        var path = Path.Combine(_dir, name);
        var random = new Random(seed);
        var frames = (int)(seconds * rate);
        var width = bits / 8;
        var data = new byte[frames * channels * width];
        for (var i = 0; i < frames * channels; i++)
        {
            var v = Math.Sin(i / channels * 0.05) * 0.4 + Math.Sin(i / channels * 0.31) * 0.2 + (random.NextDouble() - 0.5) * 0.1;
            if (bits == 32) { BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 4), (float)v); continue; }
            var n = (int)(v * (1 << (bits - 1)));
            for (var b = 0; b < width; b++) data[i * width + b] = (byte)(n >> (8 * b));
        }
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + data.Length); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)(bits == 32 ? 3 : 1)); w.Write((short)channels); w.Write(rate);
        w.Write(rate * channels * width); w.Write((short)(channels * width)); w.Write((short)bits); w.Write("data"u8); w.Write(data.Length); w.Write(data);
        return path;
    }

    private static FFmpegDecoder Open(string path) => new(path);
    private static CompareResult Compare(string a, string b) => BitCompare.Run(() => Open(a), () => Open(b));

    [Theory]
    [InlineData(AudioFormat.Flac, 16, 44100, 2)] [InlineData(AudioFormat.Flac, 24, 96000, 2)] [InlineData(AudioFormat.Flac, 24, 48000, 6)] [InlineData(AudioFormat.Alac, 16, 44100, 2)]
    [InlineData(AudioFormat.Alac, 24, 88200, 1)] [InlineData(AudioFormat.Wav, 16, 44100, 1)] [InlineData(AudioFormat.Wav, 24, 192000, 2)] [InlineData(AudioFormat.Wav, 32, 48000, 2)]
    [InlineData(AudioFormat.WavPack, 16, 44100, 2)] [InlineData(AudioFormat.WavPack, 24, 96000, 2)] [InlineData(AudioFormat.WavPack, 32, 44100, 2)]
    public void Lossless_formats_keep_every_bit(AudioFormat format, int bits, int rate, int channels)
    {
        var from = Song("in.wav", bits, rate, channels);
        var preset = new ConvertPreset("x") { Format = format };
        foreach (var quality in AudioFormats.QualitiesOf(format))
        {
            var to = Path.Combine(_dir, $"out{quality}{AudioFormats.EndingOf(format)}");
            Assert.True(Converter.One(new ConvertItem(TagService.Read(from), to), preset with { Quality = quality }, Scene).Exact);
            var r = Compare(from, to);
            Assert.True(r.Same, $"{quality}: {r}");
            Assert.Equal(CheckVerdict.Good, FileCheck.Run(() => new FFmpegDecoder(to, false, true)).Verdict);
        }
        Assert.Empty(Directory.GetFiles(_dir, ".*"));
    }

    [Theory]
    [InlineData(AudioFormat.Mp3)] [InlineData(AudioFormat.Aac)] [InlineData(AudioFormat.Opus)] [InlineData(AudioFormat.Vorbis)]
    public void Lossy_formats_keep_length_and_loudness(AudioFormat format)
    {
        var from = Song("in.wav", 16, 44100, 2, 3);
        double Loud(string path) { using var d = Open(path); return LoudnessMeter.Integrated(LoudnessMeter.Measure(d, TimeSpan.Zero, null, default))!.Value; }
        foreach (var quality in AudioFormats.QualitiesOf(format))
        {
            var to = Path.Combine(_dir, $"out{quality}{AudioFormats.EndingOf(format)}");
            Assert.False(Converter.One(new ConvertItem(TagService.Read(from), to), new ConvertPreset("x") { Format = format, Quality = quality }, Scene).Exact);
            using var d = Open(to);
            long n = 0;
            for (int got; (got = d.Read(new float[8192])) > 0;) n += got;
            Assert.InRange(n / (double)d.OutputRate, 2.99, 3.03);
            Assert.InRange(Loud(to) - Loud(from), -1.5, 1.5);
        }
    }

    [Fact]
    public void Tags_lyrics_and_cover_come_along()
    {
        var from = Path.Combine(_dir, "in.flac");
        File.Copy(Sample("s.flac"), from);
        byte[] cover = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 0xFF, 0xD9];
        var tags = new Dictionary<string, string> { ["TITLE"] = "标题", ["ARTIST"] = "A / B", ["ALBUM"] = "Album", ["ALBUMARTIST"] = "AA", ["GENRE"] = "Rock", ["COMPOSER"] = "C", ["DATE"] = "1999-05-06", ["TRACKNUMBER"] = "3", ["TOTALTRACKS"] = "12",
            ["DISCNUMBER"] = "2", ["COMMENT"] = "note", ["MOOD"] = "calm", ["MY OWN"] = "x / y", ["BPM"] = "120", ["LABEL"] = "EMI", ["MUSICBRAINZ_ALBUMID"] = "abc", ["LYRICS"] = "[00:01.00]la\n[00:02.00]la", ["REPLAYGAIN_TRACK_GAIN"] = "-3.25 dB", ["REPLAYGAIN_TRACK_PEAK"] = "0.900000" };
        TagService.Write(from, TagEdit.From(tags) with { Cover = cover });
        var source = TagService.Read(from);
        Assert.Equal(-3.25, source.TrackGain);
        foreach (var format in Enum.GetValues<AudioFormat>())
        {
            var to = Path.Combine(_dir, "o" + AudioFormats.EndingOf(format));
            Converter.One(new ConvertItem(source, to), new ConvertPreset("x") { Format = format, Exists = WhenExists.Replace }, Scene);
            var t = TagService.Read(to);
            var got = TagFields.Of(t);
            foreach (var (name, value) in tags.Where(p => p.Key is not "LYRICS" && !p.Key.StartsWith("REPLAY")))
                Assert.True(got.GetValueOrDefault(name) == value, $"{format} {name}: {got.GetValueOrDefault(name)}");
            Assert.Equal(tags["LYRICS"], TagService.ReadLyrics(to)!.ReplaceLineEndings("\n"));
            Assert.Equal(cover, TagService.ReadCover(to));
            Assert.Equal(-3.25, t.TrackGain!.Value, 2);
            // And away again, name by name.
            TagService.Write(to, TagEdit.From(new Dictionary<string, string> { ["MOOD"] = "", ["COMMENT"] = "", ["MUSICBRAINZ_ALBUMID"] = "", ["MY OWN"] = "z", ["DATE"] = "2001", ["REPLAYGAIN_TRACK_GAIN"] = "" }));
            t = TagService.Read(to);
            got = TagFields.Of(t);
            Assert.Equal(("z", "2001", 2001), (got["MY OWN"], got["DATE"], t.Year));
            Assert.True(!got.ContainsKey("MOOD") && !got.ContainsKey("COMMENT") && !got.ContainsKey("MUSICBRAINZ_ALBUMID") && t.TrackGain is null, $"{format}: {string.Join(", ", got.Keys)} {t.TrackGain}");
        }
    }

    [Fact]
    public void Parts_of_a_file_and_one_file_of_parts()
    {
        var whole = Song("whole.wav", 16, 44100, 2, 6);
        var all = TagService.Read(whole);
        Track Part(int no, long from, long? to) => all with { Title = $"Part {no}", Album = "Whole", TrackNo = no, CueStartMs = from, CueEndMs = to };
        Track[] parts = [Part(1, 0, 2000), Part(2, 2000, 4000), Part(3, 4000, null)];
        var flac = new ConvertPreset("x") { Pattern = "%tracknumber% %title%" };
        var plan = Converter.Plan(parts, flac, _dir);
        Assert.Equal(["01 Part 1.flac", "02 Part 2.flac", "03 Part 3.flac"], plan.Select(p => Path.GetFileName(p.To)));
        foreach (var p in plan) Assert.True(Converter.One(p, flac, Scene).Exact);
        Assert.Equal(2000, TagService.Read(plan[1].To).DurationMs);
        // Put together again they are what they were.
        var pieces = plan.Select(p => TagService.Read(p.To)).ToList();
        var merge = flac with { Merge = true };
        var joined = Converter.Plan(pieces, merge, Path.Combine(_dir, "joined")).Single();
        Assert.Equal("Whole.flac", Path.GetFileName(joined.To));
        Assert.True(Converter.Merge(joined.To, pieces, merge, Scene).Exact);
        Assert.True(Compare(whole, joined.To).Same);
        var cue = CueSheet.Parse(File.ReadAllText(Path.ChangeExtension(joined.To, ".cue")));
        Assert.Equal([0, 2, 4], cue.Tracks.Select(t => t.Start.TotalSeconds));
        Assert.Equal("Whole.flac", cue.Tracks[0].File);
    }

    [Fact]
    public void Comparison_respects_both_cue_ranges()
    {
        var path = Song("whole.wav", 16, seconds: 6);
        var first = new Track { Uri = path, CueEndMs = 1000 };
        var second = first with { CueStartMs = 1000, CueEndMs = 2000 };
        CompareResult Parts(Track a, Track b) => BitCompare.Run(() => Open(path), () => Open(path), songA: a, songB: b);
        var identical = Parts(second, second);
        Assert.True(identical.Same);
        Assert.Equal(44100, identical.FramesA);
        Assert.False(Parts(first, second).Same);
        Assert.Throws<InvalidDataException>(() => Parts(first, second with { CueEndMs = 10000 }));
    }

    [Fact]
    public void Merge_keeps_existing_audio_and_cue_on_failure()
    {
        var song = TagService.Read(Song("song.wav", 16)) with { Album = "Whole" };
        var preset = new ConvertPreset("x") { Merge = true, Exists = WhenExists.Replace };
        var dest = Path.Combine(_dir, "Whole.flac");
        var cue = Path.ChangeExtension(dest, ".cue");
        File.WriteAllText(dest, "audio");
        Assert.Throws<IOException>(() => Converter.Merge(dest, [song], preset with { Exists = WhenExists.Skip }, Scene));
        Assert.False(File.Exists(cue));
        File.WriteAllText(cue, "existing");
        Assert.Throws<IOException>(() => Converter.Merge(dest, [song], preset, Scene));
        Assert.NotNull(Converter.Plan([song], preset, _dir).Single().Problem);
        Assert.Equal(Path.Combine(_dir, "Whole (2).flac"), Converter.Plan([song], preset with { Exists = WhenExists.Number }, _dir).Single().To);
        Assert.Equal("existing", File.ReadAllText(cue));
        Assert.Equal("audio", File.ReadAllText(dest));
        Assert.Throws<IOException>(() => Converter.Merge(Path.Combine(_dir, "sub", "..", "song.wav"), [song], preset, Scene));
        Assert.Empty(Directory.GetFiles(_dir, ".*"));
    }

    [Fact]
    public void Plans_never_touch_what_is_there()
    {
        var a = TagService.Read(Song("a.wav", 16)) with { Title = "same" };
        var b = TagService.Read(Song("b.wav", 16)) with { Title = "same" };
        var wav = new ConvertPreset("x") { Format = AudioFormat.Wav, Pattern = "%title%" };
        Assert.Equal([false, true], Converter.Plan([a, b], wav, _dir).Select(p => p.Problem != null));
        Assert.Equal(["same.wav", "same (2).wav"], Converter.Plan([a, b], wav with { Exists = WhenExists.Number }, _dir).Select(p => Path.GetFileName(p.To)));
        // Not even when told to replace.
        Assert.NotNull(Converter.Plan([a with { Title = "a" }], wav with { Exists = WhenExists.Replace }, _dir).Single().Problem);
        Assert.NotNull(Converter.Plan([a with { Title = "b" }], wav, _dir).Single().Problem);
    }

    [Fact]
    public void Fewer_bits_effects_and_loudness_change_the_music()
    {
        var from = Song("in.wav", 24, 96000);
        var song = TagService.Read(from) with { TrackGain = -6.0206, TrackPeak = 0.7 };
        var to = Path.Combine(_dir, "o.flac");
        Assert.False(Converter.One(new ConvertItem(song, to), new ConvertPreset("x") { Bits = 16, Rate = 48000, Exists = WhenExists.Replace }, Scene).Exact);
        var info = TagService.Read(to);
        Assert.Equal((16, 48000), (info.BitDepth, info.SampleRate));
        Converter.One(new ConvertItem(song, to), new ConvertPreset("x") { Gain = ReplayGainMode.Track, Exists = WhenExists.Replace }, Scene);
        var half = Compare(from, to);
        Assert.InRange(half.Peak, 0.2, 0.4);
        Assert.Null(TagService.Read(to).TrackGain);
        var quiet = SoundPreset.Plain("q") with { EqOn = true, EqPreamp = -12 };
        Assert.False(Converter.One(new ConvertItem(song, to), new ConvertPreset("x") { Effects = true, Exists = WhenExists.Replace }, Scene with { Sound = quiet }).Exact);
        Assert.InRange(Compare(from, to).Peak, 0.35, 0.6);
    }

    [Fact]
    public void Damage_is_found()
    {
        var song = TagService.Read(Song("in.wav", 16, 44100, 2, 4));
        string Make(AudioFormat f) { var to = Path.Combine(_dir, "d" + AudioFormats.EndingOf(f)); Converter.One(new ConvertItem(song, to), new ConvertPreset("x") { Format = f }, Scene); return to; }
        CheckResult Look(string path) => FileCheck.Run(() => new FFmpegDecoder(path, false, true));
        var flac = Make(AudioFormat.Flac);
        Assert.Equal((CheckVerdict.Good, true), (Look(flac).Verdict, Look(flac).Proven));
        var bytes = File.ReadAllBytes(flac);
        var hurt = Path.Combine(_dir, "hurt.flac");
        var broken = (byte[])bytes.Clone();
        for (var i = 0; i < 40; i++) broken[bytes.Length / 2 + i] ^= 0x5A;
        File.WriteAllBytes(hurt, broken);
        Assert.Equal(CheckVerdict.Damaged, Look(hurt).Verdict);
        File.WriteAllBytes(hurt, bytes[..(bytes.Length / 2)]);
        Assert.NotEqual(CheckVerdict.Good, Look(hurt).Verdict);
        File.WriteAllBytes(hurt, new byte[5000]);
        Assert.Equal(CheckVerdict.Unreadable, Look(hurt).Verdict);
        // One wrong bit in the checksum: every frame is fine, but it is not the music that was put in.
        broken = (byte[])bytes.Clone();
        broken[4 + 4 + 18] ^= 1;
        File.WriteAllBytes(hurt, broken);
        Assert.Equal(CheckVerdict.Damaged, Look(hurt).Verdict);
        Assert.Throws<InvalidDataException>(() => Compare(hurt, hurt));
        var output = Path.Combine(_dir, "reject.wav");
        Assert.Throws<InvalidDataException>(() => Converter.One(new ConvertItem(TagService.Read(hurt), output), new ConvertPreset("x") { Format = AudioFormat.Wav }, Scene));
        Assert.False(File.Exists(output));
        Assert.Throws<InvalidDataException>(() => TagService.Write(hurt, new TagEdit { Title = "bad checksum" }));
        Assert.Equal(broken, File.ReadAllBytes(hurt));
        Assert.Equal(CheckVerdict.Good, Look(Make(AudioFormat.Mp3)).Verdict);
    }

    [Fact]
    public void Comparing_finds_one_sample_and_a_shift()
    {
        var a = Song("a.wav", 16, 44100, 2, 2);
        var bytes = File.ReadAllBytes(a);
        var b = Path.Combine(_dir, "b.wav");
        var changed = (byte[])bytes.Clone();
        changed[44 + 44100 * 4] ^= 1; // the lowest bit, one second in
        File.WriteAllBytes(b, changed);
        var r = Compare(a, b);
        Assert.Equal((1, 0), (r.Different, r.Offset));
        Assert.Equal(1.0, r.FirstAt!.Value, 5);
        Assert.Equal(1 / 32768.0, r.Peak, 9);
        // The same music 100 frames later.
        var late = new byte[bytes.Length + 400];
        bytes.AsSpan(0, 44).CopyTo(late);
        BinaryPrimitives.WriteInt32LittleEndian(late.AsSpan(4), late.Length - 8);
        BinaryPrimitives.WriteInt32LittleEndian(late.AsSpan(40), late.Length - 44);
        bytes.AsSpan(44).CopyTo(late.AsSpan(444));
        File.WriteAllBytes(b, late);
        r = Compare(a, b);
        Assert.Equal((100, 0, false, true), (r.Offset, r.Different, r.Same, r.SameMusic));
        Assert.Equal(-100, Compare(b, a).Offset);
        Assert.NotNull(Compare(a, Song("c.wav", 16, 48000)).Problem);
    }

    [Fact]
    public void Blind_test_counts_right_answers()
    {
        var turns = new Queue<bool>([true, false, false, true, true]);
        var test = new AbxTest(turns.Dequeue);
        foreach (var says in new[] { true, true, false, true }) test.Answer(says);
        Assert.Equal((4, 3), (test.Rounds, test.Right));
        Assert.Equal(5 / 16.0, test.Chance, 9);
    }

    [Fact]
    public void Moves_and_copies_affect_only_the_preview_and_undo_checks_contents()
    {
        var source = Song("x.wav", 16);
        var original = File.ReadAllBytes(source);
        foreach (var extra in new[] { "x.lrc", "x.txt", "cover.jpg" }) File.WriteAllText(Path.Combine(_dir, extra), "keep");
        var t = TagService.Read(source) with { Title = "T/1", Artist = "Art", Album = "Alb" };
        var plan = FileJobs.Plan([t, t with { Uri = Path.Combine(_dir, "y.wav") }], "%artist%/%album%/%title%", _dir);
        var target = Path.Combine(_dir, "Art", "Alb", "T_1.wav");
        Assert.Equal(target, plan[0].To);
        Assert.NotNull(plan[1].Problem);
        foreach (var copy in new[] { false, true })
        {
            var done = Assert.Single(FileJobs.Apply(plan[0], copy));
            Assert.Equal(copy, File.Exists(source));
            Assert.Equal(original, File.ReadAllBytes(target));
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(target)!));
            foreach (var extra in new[] { "x.lrc", "x.txt", "cover.jpg" }) Assert.Equal("keep", File.ReadAllText(Path.Combine(_dir, extra)));
            var stamp = File.GetLastWriteTimeUtc(target);
            var edited = (byte[])original.Clone();
            edited[^1] ^= 1;
            File.WriteAllBytes(target, edited);
            File.SetLastWriteTimeUtc(target, stamp);
            Assert.Throws<IOException>(() => FileJobs.Undo(done, File.Delete));
            Assert.Equal(edited, File.ReadAllBytes(target));
            File.WriteAllBytes(target, original);
            FileJobs.Undo(done, File.Delete);
            Assert.Equal(original, File.ReadAllBytes(source));
            Assert.False(File.Exists(target));
            Assert.True(Directory.Exists(Path.GetDirectoryName(target)));
        }
        Assert.Throws<OperationCanceledException>(() => FileJobs.Apply(plan[0], false, new CancellationToken(true)));
        Assert.Equal(original, File.ReadAllBytes(source));
    }

    [Fact]
    public void Cross_volume_transfer_keeps_the_source_until_verified()
    {
        var source = Song("transfer.wav", 16);
        var target = Path.Combine(_dir, "target.wav");
        var before = File.ReadAllBytes(source);
        var digest = Convert.ToHexString(SHA256.HashData(before));
        Assert.Throws<IOException>(() => FileJobs.CopyVerified(source, target, false, default, "stale"));
        Assert.Equal(before, File.ReadAllBytes(source));
        Assert.False(File.Exists(target));
        Assert.Throws<OperationCanceledException>(() => FileJobs.CopyVerified(source, target, false, new CancellationToken(true), digest));
        Assert.Single(Directory.GetFiles(_dir));
        var done = FileJobs.CopyVerified(source, target, false, default, digest);
        Assert.Equal(digest, done.Digest);
        Assert.False(File.Exists(source));
        Assert.Equal(before, File.ReadAllBytes(target));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Last_cue_part_keeps_fractional_milliseconds()
    {
        var source = Song("tail.wav", 16, seconds: 2.0005);
        var part = new Track { Uri = source, CueStartMs = 1000, CueEndMs = 2000 };
        var result = BitCompare.Run(() => Open(source), () => Open(source), songA: part, songB: part);
        Assert.True(result.Same);
        Assert.Equal((new FileInfo(source).Length - 44) / 4 - 44100, result.FramesA);
    }

    [Fact]
    public void Veto_permanent_deletion()
    {
        Assert.True(FileJobs.HasRecycleBin(@"C:\x"));
        Assert.False(FileJobs.HasRecycleBin(@"\\server\share\x"));
        Assert.Throws<IOException>(() => FileJobs.Recycle(@"\\server\share\x"));
        var guard = new RecycleBin.RecycleOnly();
        var pointer = System.Runtime.InteropServices.Marshal.GetComInterfaceForObject(guard, typeof(RecycleBin.IFileOperationProgressSink));
        System.Runtime.InteropServices.Marshal.Release(pointer);
        Assert.True(guard.PreDeleteItem(0, 0) < 0);
        Assert.True(guard.PreDeleteItem(0x80, 0) == 0);
    }

    [Fact]
    public void Stale_previews_cannot_overwrite_later_edits()
    {
        var path = Song("changed.wav", 16);
        var preview = TagService.Read(path);
        TagService.Write(path, new TagEdit { Artist = "another editor" }, preview);
        var after = File.ReadAllBytes(path);
        Assert.Throws<IOException>(() => TagService.Write(path, new TagEdit { Artist = "stale" }, preview));
        Assert.Equal(after, File.ReadAllBytes(path));
        var destination = Path.Combine(_dir, "target.flac");
        File.WriteAllText(destination, "old");
        var scene = Scene with { Cover = _ => { File.WriteAllText(destination, "another editor"); return null; } };
        Assert.Throws<IOException>(() => Converter.One(new ConvertItem(TagService.Read(path), destination), new ConvertPreset("x") { Exists = WhenExists.Replace }, scene));
        Assert.Equal("another editor", File.ReadAllText(destination));
        Assert.Empty(Directory.GetFiles(_dir, ".*"));
    }

    [Fact]
    public void A_song_stays_whole_when_writing_is_cut_short()
    {
        var path = Path.Combine(_dir, "s.flac");
        File.Copy(Sample("s.flac"), path);
        var before = File.ReadAllBytes(path);
        // Held open the way another program would: the edit is made, but cannot be put in place.
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<Exception>(() => TagService.Write(path, TagEdit.From(new Dictionary<string, string> { ["MOOD"] = "x" })));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Fingerprints_are_the_same_whatever_the_format()
    {
        var wav = Song("in.wav", 16, 44100, 2, 20);
        var mp3 = Path.Combine(_dir, "o.mp3");
        Converter.One(new ConvertItem(TagService.Read(wav), mp3), new ConvertPreset("x") { Format = AudioFormat.Mp3 }, Scene);
        string Of(string path) { using var d = Open(path); return Fingerprint.Of(d, TimeSpan.Zero); }
        var print = Of(wav);
        Assert.StartsWith("AQAA", print);
        Assert.True(print.Length > 40, print);
        Assert.Equal(print[..12], Of(mp3)[..12]);
    }

    // ---- CD ------------------------------------------------------------------------------------

    /// <summary>A disc in memory. Reads go wrong as often as asked, differently each time.</summary>
    private sealed class PretendDisc(CdContents contents, int seed) : ICdReader
    {
        private readonly Random _random = new(seed);
        public int Bad;
        public bool AlwaysBad;
        public CdContents Contents => contents;
        public static byte At(long i) => (byte)(i * 31 + (i >> 9));
        public void Read(int sector, int count, Span<byte> target)
        {
            Assert.True(sector >= 0 && sector + count <= contents.LeadOut && count <= 27);
            for (var i = 0; i < count * CdDrive.SectorSize; i++) target[i] = At(sector * (long)CdDrive.SectorSize + i);
            if (AlwaysBad || Bad > 0 && _random.Next(3) == 0) { Bad--; target[_random.Next(target.Length)] ^= (byte)_random.Next(1, 255); }
        }
    }

    [Fact]
    public void Disc_ids_and_contents()
    {
        // The example in MusicBrainz's description of the disc id.
        int[] starts = [150, 15363, 32314, 46592, 63414, 80489];
        const int end = 95462;
        var disc = new CdContents([.. starts.Select((s, i) => new CdTrack(i + 1, s - 150, (i < 5 ? starts[i + 1] : end) - s, true))], end - 150);
        Assert.Equal("49HHV7Eb8UKF3aQiNmu1GR8vKTY-", disc.DiscId);
        var toc = new byte[804];
        (toc[2], toc[3]) = (1, 2);
        void Put(int i, int control, int no, int m, int s, int f) => new[] { 0, 0x10 | control, no, 0, 0, m, s, f }.Select(b => (byte)b).ToArray().CopyTo(toc, 4 + i * 8);
        Put(0, 0, 1, 0, 2, 0);
        Put(1, 4, 2, 3, 0, 10);
        Put(2, 0, 0xAA, 5, 0, 0);
        var c = CdDrive.ReadContents(toc);
        Assert.Equal([new CdTrack(1, 0, 178 * 75 + 10, true), new CdTrack(2, 178 * 75 + 10, 119 * 75 + 65, false)], c.Tracks);
        Assert.Single(CdDrive.Songs('D', c));
    }

    [Fact]
    public void Careful_reading_gets_past_errors()
    {
        var contents = new CdContents([new CdTrack(1, 0, 200, true), new CdTrack(2, 200, 333, true)], 533);
        byte[] Rip(ICdReader disc, RipReport? report, int offset = 0) { using var s = new CdStream(disc, contents.Tracks[1], report, offset); var m = new MemoryStream(); s.CopyTo(m); return m.ToArray()[44..]; }
        var right = Enumerable.Range(0, 333 * CdDrive.SectorSize).Select(i => PretendDisc.At(200L * CdDrive.SectorSize + i)).ToArray();
        Assert.Equal(right, Rip(new PretendDisc(contents, 1), null));
        var report = new RipReport();
        Assert.Equal(right, Rip(new PretendDisc(contents, 1) { Bad = 40 }, report));
        Assert.True(report is { Repeated: > 0, Doubtful: 0 }, $"{report.Repeated} {report.Doubtful}");
        report = new RipReport();
        Assert.Throws<IOException>(() => Rip(new PretendDisc(contents, 1) { AlwaysBad = true }, report));
        Assert.Equal(1, report.Doubtful);
        // A drive that is 30 samples off; the end of the disc is silence.
        var shifted = Rip(new PretendDisc(contents, 1), new RipReport(), 30);
        Assert.Equal(right[120..], shifted[..^120]);
        Assert.All(shifted[^120..], b => Assert.Equal(0, b));

        using var decoder = new FFmpegDecoder(new CdStream(new PretendDisc(contents, 1), contents.Tracks[1]), "track.wav");
        Assert.Equal((44100, 2, 16), (decoder.Info.SampleRate, decoder.Info.Channels, decoder.Info.BitDepth));
        Assert.Equal(333 / 75.0, decoder.Info.Duration.TotalSeconds, 3);
    }
}
