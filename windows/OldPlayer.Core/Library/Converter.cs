using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using OldPlayer.Core.Audio;

namespace OldPlayer.Core.Library;

public enum WhenExists { Skip, Number, Replace }

/// <summary>How to convert, under a name. Zeros and empty text mean "as in the source" or "the usual".</summary>
public sealed record ConvertPreset(string Name)
{
    public AudioFormat Format { get; init; } = AudioFormat.Flac;
    public string Quality { get; init; } = "";
    public int Bits { get; init; }
    public int Rate { get; init; }
    public int Channels { get; init; }
    public string Pattern { get; init; } = "[%tracknumber% - ]%title%";
    /// <summary>Tags and lyrics.</summary>
    public bool Tags { get; init; } = true;
    public bool Cover { get; init; } = true;
    /// <summary>Applies the effects and equalisers in use.</summary>
    public bool Effects { get; init; }
    /// <summary>Applies the measured loudness to the music itself.</summary>
    public ReplayGainMode Gain { get; init; } = ReplayGainMode.Off;
    /// <summary>One file for all, with a CUE sheet.</summary>
    public bool Merge { get; init; }
    public WhenExists Exists { get; init; } = WhenExists.Skip;

    public static IReadOnlyList<ConvertPreset> Usual =>
    [
        new("FLAC"), new("ALAC") { Format = AudioFormat.Alac }, new("MP3 V0") { Format = AudioFormat.Mp3, Quality = "V0" }, new("MP3 320") { Format = AudioFormat.Mp3, Quality = "320" },
        new("AAC 256") { Format = AudioFormat.Aac, Quality = "256" }, new("Opus 160") { Format = AudioFormat.Opus, Quality = "160" }, new("WAV") { Format = AudioFormat.Wav },
    ];

    /// <summary>The same text on all ports; shared/testdata/tools.json checks it.</summary>
    public static string Write(IEnumerable<ConvertPreset> presets) => new JsonArray([.. presets.Select(p => (JsonNode)new JsonObject
    {
        ["name"] = p.Name, ["format"] = p.Format.ToString(), ["quality"] = p.Quality, ["bits"] = p.Bits, ["rate"] = p.Rate, ["channels"] = p.Channels, ["pattern"] = p.Pattern,
        ["tags"] = p.Tags, ["cover"] = p.Cover, ["effects"] = p.Effects, ["gain"] = p.Gain.ToString(), ["merge"] = p.Merge, ["exists"] = p.Exists.ToString(),
    })]).ToJsonString();

    /// <summary>What cannot be read has its usual value. Presets without a name or of an unknown format are left out.</summary>
    public static List<ConvertPreset> Read(string json)
    {
        JsonArray? all;
        try { all = JsonNode.Parse(json) as JsonArray; } catch (System.Text.Json.JsonException) { return []; }
        static string Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
        static bool Switch(JsonNode? n, bool usual) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : usual;
        static int Number(JsonNode? n, int most) => n is JsonValue v && v.TryGetValue<double>(out var d) && d >= 0 && d <= most ? (int)d : 0;
        static T Name<T>(JsonNode? n, T usual) where T : struct, Enum => Enum.GetNames<T>().Contains(Text(n)) ? Enum.Parse<T>(Text(n)) : usual;
        var list = new List<ConvertPreset>();
        foreach (var o in (all ?? []).OfType<JsonObject>())
        {
            if (Text(o["name"]).Trim() is not { Length: > 0 } name || list.Any(p => p.Name == name) || !Enum.GetNames<AudioFormat>().Contains(Text(o["format"]))) continue;
            var usual = new ConvertPreset(name);
            var format = Name(o["format"], AudioFormat.Flac);
            list.Add(usual with
            {
                Format = format, Quality = AudioFormats.QualityOf(format, Text(o["quality"])), Bits = Number(o["bits"], 32) is var bits && AudioFormats.BitsOf(format).Contains(bits) ? bits : 0,
                Rate = Number(o["rate"], 384000), Channels = Number(o["channels"], 8), Pattern = Text(o["pattern"]) is { Length: > 0 } pattern ? pattern : usual.Pattern,
                Tags = Switch(o["tags"], true), Cover = Switch(o["cover"], true), Effects = Switch(o["effects"], false), Gain = Name(o["gain"], ReplayGainMode.Off),
                Merge = Switch(o["merge"], false), Exists = Name(o["exists"], WhenExists.Skip),
            });
        }
        return list;
    }

    /// <summary>What a source becomes. Lossy music has no bit depth of its own and gets 16.</summary>
    public EncodeSpec SpecFor(SourceInfo source)
    {
        var rate = AudioFormats.FitRate(Format, Rate > 0 ? Rate : source.IsDsd ? 176400 : source.SampleRate);
        var channels = Math.Clamp(Channels > 0 ? Channels : source.Channels, 1, AudioFormats.MostChannels(Format));
        var bits = !AudioFormats.IsLossless(Format) ? 0 : Bits > 0 ? Bits : source.IsDsd ? 24 : source.BitDepth <= 16 ? 16 : source.BitDepth <= 24 || !AudioFormats.BitsOf(Format).Contains(32) ? 24 : 32;
        return new EncodeSpec(Format, rate, channels, bits, AudioFormats.QualityOf(Format, Quality));
    }

    /// <summary>Whether the music comes out exactly as it went in.</summary>
    public bool IsExact(SourceInfo source, bool changesSound) => !changesSound && Gain == ReplayGainMode.Off && source.IsLossless && !source.IsDsd && SpecFor(source) is var s
        && AudioFormats.IsLossless(Format) && s.Rate == source.SampleRate && s.Channels == source.Channels && s.Bits >= source.BitDepth
        && (source.BitDepth <= 24 || source.Codec.StartsWith("pcm_f32", StringComparison.Ordinal)); // whole numbers of 32 bits do not fit into the floats everything passes through
}

public sealed record ConvertItem(Track Track, string To, string? Problem = null);
public sealed record ConvertResult(string To, bool Exact);

/// <summary>What a conversion needs from around it.</summary>
/// <param name="Open">Opens a song, wherever it is.</param>
/// <param name="Sound">Effects to apply; null for none.</param>
public sealed record ConvertScene(Func<Track, FFmpegDecoder> Open, Func<Track, byte[]?> Cover, Func<Track, string?> Lyrics, SoundPreset? Sound = null);

/// <summary>
/// Turns songs into other formats. A file is written under a passing name, tagged, read back and compared with what went in,
/// and only then gets its real name, so a file that is there is a file that is right.
/// </summary>
public static class Converter
{
    public static IReadOnlyList<ConvertItem> Plan(IReadOnlyList<Track> songs, ConvertPreset preset, string folder, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        var format = TitleFormat.Parse(preset.Merge ? "$if3([%album artist% - ]%album%,%title%)" : preset.Pattern);
        var sources = songs.Select(t => t.Uri).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<ConvertItem>();
        for (var i = 0; i < (preset.Merge ? Math.Min(1, songs.Count) : songs.Count); i++)
        {
            var name = FileNames.Build(songs[i], format, new Dictionary<string, string> { ["list_index"] = (i + 1).ToString(songs.Count > 99 ? "000" : "00") });
            var to = Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar)) + AudioFormats.EndingOf(preset.Format);
            string? problem = null;
            if (name.Length == 0) problem = Tr("文件名为空", "The name is empty");
            else if (preset.Exists == WhenExists.Number) to = FileNames.Free(to, p => taken.Contains(p) || exists(p));
            else if (taken.Contains(to)) problem = Tr("与另一首重名", "Same name as another song");
            else if (sources.Contains(to)) problem = Tr("会覆盖原来的歌曲", "Would replace one of the songs themselves");
            else if (preset.Exists == WhenExists.Skip && exists(to)) problem = Tr("目标已存在", "The file already exists");
            if (problem is null) taken.Add(to);
            items.Add(new ConvertItem(songs[i], to, problem));
        }
        return items;
    }

    /// <param name="progress">From 0 to 1.</param>
    public static ConvertResult One(ConvertItem item, ConvertPreset preset, ConvertScene scene, IProgress<double>? progress = null, CancellationToken cancel = default) =>
        Make(item.To, [item.Track], preset, scene, progress, cancel);

    /// <summary>All songs one after the other in one file, with a CUE sheet next to it.</summary>
    public static ConvertResult Merge(string to, IReadOnlyList<Track> songs, ConvertPreset preset, ConvertScene scene, IProgress<double>? progress = null, CancellationToken cancel = default) =>
        Make(to, songs, preset, scene, progress, cancel);

    private static ConvertResult Make(string to, IReadOnlyList<Track> songs, ConvertPreset preset, ConvertScene scene, IProgress<double>? progress, CancellationToken cancel)
    {
        var folder = Path.GetDirectoryName(to)!;
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, $".{Guid.NewGuid():N}{AudioFormats.EndingOf(preset.Format)}");
        var sound = preset.Effects ? scene.Sound : null;
        AudioEncoder? encoder = null;
        var starts = new List<TimeSpan>();
        var exact = true;
        long frames;
        byte[] sent;
        try
        {
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5))
            {
                for (var i = 0; i < songs.Count; i++)
                {
                    using var decoder = scene.Open(songs[i]);
                    // The first song decides what the file is like.
                    encoder ??= new AudioEncoder(temp, preset.SpecFor(decoder.Info));
                    exact &= preset.IsExact(decoder.Info, sound != null) && decoder.Info.SampleRate == encoder.Spec.Rate && decoder.Info.Channels == encoder.Spec.Channels && encoder.Spec.Bits >= decoder.Info.BitDepth;
                    starts.Add(TimeSpan.FromSeconds(encoder.Frames / (double)encoder.Spec.Rate));
                    var at = i;
                    Pour(songs[i], decoder, encoder, preset, sound, exact, hash, p => progress?.Report((at + p) / songs.Count * 0.9), cancel);
                }
                encoder!.Finish();
                frames = encoder.Frames;
                sent = hash.GetHashAndReset();
            }
            var spec = encoder.Spec;
            encoder.Dispose();
            encoder = null;

            TagService.WriteNew(temp, TagsFor(songs, preset, scene, sound != null || preset.Gain != ReplayGainMode.Off));
            Check(temp, spec, frames, sent, cancel);
            if (songs.Count > 1 || preset.Merge) WriteCue(to, songs, starts, preset.Exists == WhenExists.Replace);
            File.Move(temp, to, preset.Exists == WhenExists.Replace);
            progress?.Report(1);
            return new ConvertResult(to, exact);
        }
        finally
        {
            encoder?.Dispose();
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static void Pour(Track song, FFmpegDecoder decoder, AudioEncoder encoder, ConvertPreset preset, SoundPreset? sound, bool exact, IncrementalHash hash, Action<double> progress, CancellationToken cancel)
    {
        var (rate, channels) = (encoder.Spec.Rate, encoder.Spec.Channels);
        decoder.BestResampling = true;
        if (decoder.OutputRate != rate || decoder.OutputChannels != channels) decoder.ConfigureOutput(rate, channels);
        var start = TimeSpan.FromMilliseconds(song.CueStartMs);
        if (start > TimeSpan.Zero) decoder.Seek(start);
        var length = (song.CueEndMs is { } end ? TimeSpan.FromMilliseconds(end) : decoder.Info.Duration) - start;
        var left = song.CueEndMs is null ? long.MaxValue : (long)Math.Round(length.TotalSeconds * rate);
        var total = Math.Max(1, length.TotalSeconds * rate);

        var gain = song.Gain.LinearGain(preset.Gain, 0);
        EffectChain? chain = null;
        if (sound != null)
        {
            var (eq, peq) = (new Equalizer(rate, channels), new ParametricEqualizer(rate, channels));
            eq.Set(sound.EqOn, sound.EqPreamp, sound.EqGains);
            peq.Set(sound.PeqOn, sound.PeqPreamp, sound.PeqBands);
            chain = new EffectChain(rate, channels, eq, peq, ImpulseFile.Read);
            chain.Set(sound.Effects);
        }
        var limiter = chain != null || gain > 1 ? new Limiter(rate, channels) : null;
        var bits = encoder.Spec.Bits;
        var scale = bits is > 0 and <= 24 ? 1L << (bits - 1) : 0.0;
        // Fewer bits than the music had: a trace of noise lets quiet passages fade away instead of crumbling.
        var dither = !exact && bits == 16;
        var noise = new Noise();

        var buffer = new float[8192 * channels];
        long done = 0;
        while (left > 0)
        {
            cancel.ThrowIfCancellationRequested();
            var got = decoder.Read(buffer.AsSpan(0, (int)Math.Min(left, 8192) * channels));
            if (got <= 0) break;
            var piece = buffer.AsSpan(0, got * channels);
            if (gain != 1) for (var i = 0; i < piece.Length; i++) piece[i] *= gain;
            chain?.Process(piece);
            limiter?.Process(piece);
            for (var i = 0; i < piece.Length; i++)
                piece[i] = (scale > 0 ? (float)(Math.Clamp(Math.Round(piece[i] * scale + (dither ? noise.Next() - noise.Next() : 0)), -scale, scale - 1) / scale) : piece[i]) + 0f; // never minus zero
            encoder.Write(piece);
            hash.AppendData(MemoryMarshal.AsBytes(piece));
            left -= got;
            done += got;
            progress(Math.Min(1, done / total));
        }
        if (done == 0) throw new DecoderException(Tr("没有解码出声音", "No sound came out of this song"));
    }

    private struct Noise
    {
        private uint _state;
        public double Next() { _state = unchecked(_state * 1664525 + 1013904223); return _state / 4294967296.0; }
    }

    /// <summary>Reads the finished file. Lossless ones have to hold every sample that went in.</summary>
    private static void Check(string path, EncodeSpec spec, long frames, byte[] sent, CancellationToken cancel)
    {
        using var decoder = new FFmpegDecoder(path, false, true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        var buffer = new float[8192 * decoder.OutputChannels];
        long got = 0;
        for (int n; (n = decoder.Read(buffer)) > 0; got += n)
        {
            cancel.ThrowIfCancellationRequested();
            var piece = buffer.AsSpan(0, n * decoder.OutputChannels);
            for (var i = 0; i < piece.Length; i++) piece[i] += 0f;
            hash.AppendData(MemoryMarshal.AsBytes(piece));
        }
        var good = AudioFormats.IsLossless(spec.Format) ? got == frames && hash.GetHashAndReset().AsSpan().SequenceEqual(sent)
            : decoder.Damage == 0 && Math.Abs(got / (double)decoder.OutputRate - frames / (double)spec.Rate) < 0.2;
        if (!good) throw new InvalidDataException(Tr("转换后的文件没有通过校验，已删除", "The converted file did not verify and was removed"));
    }

    private static TagEdit TagsFor(IReadOnlyList<Track> songs, ConvertPreset preset, ConvertScene scene, bool changed)
    {
        var first = songs[0];
        var tags = new Dictionary<string, string>();
        if (preset.Tags)
        {
            foreach (var (name, value) in TagService.ReadAll(first)) if (name is not ("ENCODING" or "ENCODEDBY" or "ENCODER OPTIONS" or "CUESHEET")) tags[name] = value;
            if (preset.Merge)
            {
                var all = songs.Select(TagFields.Of).ToList();
                foreach (var name in tags.Keys.ToArray()) if (all.Any(t => t.GetValueOrDefault(name) != tags[name])) tags.Remove(name);
                foreach (var name in new[] { TagFields.TrackNo, "TOTALTRACKS" }) tags.Remove(name);
                tags[TagFields.Title] = first.DisplayAlbum;
            }
            else
            {
                if (scene.Lyrics(first) is { Length: > 0 } lyrics) tags["LYRICS"] = lyrics;
                // Measured on music that sounds different now.
                if (!changed) foreach (var (name, value) in TagEdit.GainTags(first.Gain)) tags[name] = value;
            }
        }
        return TagEdit.From(tags) with { Cover = preset.Cover && scene.Cover(first) is { Length: > 0 } cover ? cover : null };
    }

    private static void WriteCue(string to, IReadOnlyList<Track> songs, IReadOnlyList<TimeSpan> starts, bool replace)
    {
        var first = songs[0];
        var text = CueSheet.Write(Path.GetFileName(to), first.Album, first.GroupArtist, first.Genre, first.Year, [.. songs.Select((t, i) => (t.DisplayTitle, t.Artist, starts[i]))]);
        File.WriteAllText(FileNames.Free(Path.ChangeExtension(to, ".cue"), p => !replace && File.Exists(p)), text, new System.Text.UTF8Encoding(true));
    }
}
