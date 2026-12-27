using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using OldPlayer.Core.Audio;
using OldPlayer.Core.Library;

namespace OldPlayer.Tests;

public class Stage7Tests
{
    private static JsonDocument LoadData()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "shared", "testdata", "stage7.json")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "shared", "testdata", "stage7.json")));
    }

    private static byte[] MakeSilentWav(int sampleRate, int frames)
    {
        var dataBytes = frames * 2 * 2;
        using var ms = new MemoryStream(44 + dataBytes);
        using var bw = new BinaryWriter(ms);
        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + dataBytes);
        bw.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)2);
        bw.Write(sampleRate);
        bw.Write(sampleRate * 4);
        bw.Write((short)4);
        bw.Write((short)16);
        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(dataBytes);
        for (var i = 0; i < frames; i++)
        {
            var s = (short)(Math.Sin(2 * Math.PI * 440 * i / sampleRate) * 12000);
            bw.Write(s);
            bw.Write(s);
        }
        return ms.ToArray();
    }

    private static byte[] MakeTar(string entryName, byte[] payload)
    {
        using var ms = new MemoryStream();
        var header = new byte[512];
        var nameBytes = Encoding.UTF8.GetBytes(entryName);
        Array.Copy(nameBytes, header, Math.Min(100, nameBytes.Length));
        var mode = Encoding.ASCII.GetBytes("0000644\0");
        Array.Copy(mode, 0, header, 100, mode.Length);
        var size = Encoding.ASCII.GetBytes(Convert.ToString(payload.Length, 8).PadLeft(11, '0') + "\0");
        Array.Copy(size, 0, header, 124, size.Length);
        header[156] = (byte)'0';
        Array.Copy(Encoding.ASCII.GetBytes("ustar\0"), 0, header, 257, 6);
        Array.Copy(Encoding.ASCII.GetBytes("        "), 0, header, 148, 8);
        var sum = header.Sum(b => b);
        var chk = Encoding.ASCII.GetBytes(Convert.ToString(sum, 8).PadLeft(6, '0') + "\0 ");
        Array.Copy(chk, 0, header, 148, chk.Length);
        ms.Write(header);
        ms.Write(payload);
        var pad = (512 - payload.Length % 512) % 512;
        if (pad > 0) ms.Write(new byte[pad]);
        ms.Write(new byte[1024]);
        return ms.ToArray();
    }

    [Fact]
    public void Echo_canceller_achieves_target_erle_on_shared_vector()
    {
        using var doc = LoadData();
        var cfg = doc.RootElement.GetProperty("aec");
        var taps = cfg.GetProperty("taps").GetInt32();
        var delay = cfg.GetProperty("delaySamples").GetInt32();
        var echoGain = (float)cfg.GetProperty("echoGain").GetDouble();
        var minErle = cfg.GetProperty("minErleDb").GetDouble();

        var rng = new Random(42);
        const int frames = 16000;
        var refBuf = new float[frames * 2];
        var micBuf = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var x = (float)(rng.NextDouble() * 0.8 - 0.4);
            refBuf[2 * i] = refBuf[2 * i + 1] = x;
            var echo = i >= delay ? refBuf[2 * (i - delay)] * echoGain : 0f;
            micBuf[2 * i] = micBuf[2 * i + 1] = echo;
        }

        double beforePow = 0, afterPow = 0;
        for (var i = frames / 2; i < frames; i++) beforePow += micBuf[2 * i] * micBuf[2 * i];

        var aec = new EchoCanceller(taps);
        aec.Process(micBuf, refBuf);

        for (var i = frames / 2; i < frames; i++) afterPow += micBuf[2 * i] * micBuf[2 * i];
        var erleDb = 10.0 * Math.Log10((beforePow + 1e-12) / (afterPow + 1e-12));
        Assert.True(erleDb >= minErle, $"Expected ERLE >= {minErle} dB, got {erleDb:F2} dB");
    }

    [Fact]
    public void Take_mixer_supports_echo_cancellation_toggle()
    {
        var mixerOff = new TakeMixer(16000) { EchoCancellation = false };
        var mixerOn = new TakeMixer(16000) { EchoCancellation = true };
        var music = new float[2048];
        var voice = new float[2048];
        var rng = new Random(7);
        for (var i = 0; i < 1024; i++)
        {
            var s = (float)(rng.NextDouble() * 0.5 - 0.25);
            music[2 * i] = music[2 * i + 1] = s;
            voice[2 * i] = voice[2 * i + 1] = s * 0.5f;
        }
        mixerOff.AddMusic(music, 0.064);
        mixerOff.AddVoice(voice, 0.064);
        mixerOn.AddMusic(music, 0.064);
        mixerOn.AddVoice(voice, 0.064);

        var outOff = new float[2048];
        var outOn = new float[2048];
        Assert.True(mixerOff.Take(outOff, 1.5));
        Assert.True(mixerOn.Take(outOn, 1.5));
        Assert.False(outOff.SequenceEqual(outOn));
    }

    [Fact]
    public void Archive_uri_and_zip_tar_gz_reader_work_and_block_zip_slip()
    {
        using var doc = LoadData();
        var uris = doc.RootElement.GetProperty("archiveUris");
        foreach (var v in uris.GetProperty("valid").EnumerateArray())
        {
            var arc = v.GetProperty("archivePath").GetString()!;
            var entry = v.GetProperty("entryPath").GetString()!;
            var made = ArchiveUri.Make(arc, entry);
            var (pa, pe) = ArchiveUri.Parse(made);
            Assert.Equal(arc, pa);
            Assert.Equal(entry, pe);
        }
        foreach (var bad in uris.GetProperty("invalidEntries").EnumerateArray())
            Assert.False(ArchiveUri.IsSafeEntry(bad.GetString()));

        var tmpDir = Path.Combine(Path.GetTempPath(), $"op-stage7-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            var wav = MakeSilentWav(16000, 1600);
            var zipPath = Path.Combine(tmpDir, "album.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var e = zip.CreateEntry("Disc 1/01 Tone.wav");
                using (var s = e.Open()) s.Write(wav);
                var c = zip.CreateEntry("Disc 1/cover.jpg");
                using (var cs = c.Open()) cs.Write([1, 2, 3, 4]);
            }
            var zipAudio = ArchiveReader.ListAudio(zipPath);
            Assert.Single(zipAudio);
            Assert.Equal("Disc 1/01 Tone.wav", zipAudio[0].Path);
            Assert.Equal([1, 2, 3, 4], ArchiveReader.FindBeside(zipPath, zipAudio[0].Path, ["cover.jpg"]));
            using (var stream = ArchiveReader.OpenSeekableStream(zipPath, zipAudio[0].Path))
                Assert.Equal(wav.Length, stream.Length);

            var tarPath = Path.Combine(tmpDir, "set.tar");
            File.WriteAllBytes(tarPath, MakeTar("live/02 Song.wav", wav));
            var tarAudio = ArchiveReader.ListAudio(tarPath);
            Assert.Single(tarAudio);
            using (var stream = ArchiveReader.OpenSeekableStream(tarPath, tarAudio[0].Path))
                Assert.Equal(wav.Length, stream.Length);

            var tgzPath = Path.Combine(tmpDir, "set.tar.gz");
            using (var fs = File.Create(tgzPath))
            using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
                gz.Write(MakeTar("live/03 Encore.wav", wav));
            var tgzAudio = ArchiveReader.ListAudio(tgzPath);
            Assert.Single(tgzAudio);
            using (var stream = ArchiveReader.OpenSeekableStream(tgzPath, tgzAudio[0].Path))
                Assert.Equal(wav.Length, stream.Length);
        }
        finally { Directory.Delete(tmpDir, true); }
    }

    [Fact]
    public void Vst3_scanner_pe_check_bypass_and_effect_book_round_trip()
    {
        using var doc = LoadData();
        var vi = doc.RootElement.GetProperty("vst3ModuleInfo");
        var parsed = Vst3Scanner.ParseModuleInfo(vi.GetProperty("json").GetString()!, "C:\\dummy.vst3", true);
        Assert.Single(parsed);
        Assert.Equal(vi.GetProperty("expected").GetProperty("name").GetString(), parsed[0].Name);
        Assert.Equal(vi.GetProperty("expected").GetProperty("vendor").GetString(), parsed[0].Vendor);
        Assert.Equal(vi.GetProperty("expected").GetProperty("cid").GetString(), parsed[0].ClassId);

        // Synthetic PE headers for x64 (0x8664) and x86 (0x014C).
        static byte[] MakePe(ushort machine)
        {
            var b = new byte[128];
            b[0] = (byte)'M'; b[1] = (byte)'Z';
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(60, 4), 64);
            b[64] = (byte)'P'; b[65] = (byte)'E';
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(68, 2), machine);
            return b;
        }
        Assert.True(Vst3Scanner.IsPeX64(new MemoryStream(MakePe(0x8664))));
        Assert.False(Vst3Scanner.IsPeX64(new MemoryStream(MakePe(0x014C))));

        // Missing VST3 file must safely bypass without throwing or altering audio.
        using var fx = new Vst3Effect(48000, 2, "Z:\\nonexistent\\missing.vst3");
        Assert.False(fx.IsLoaded);
        float[] samples = [0.2f, -0.3f, 0.4f, -0.1f];
        fx.Process(samples);
        Assert.Equal([0.2f, -0.3f, 0.4f, -0.1f], samples);

        // EffectBook serialization round-trip preserves EffectKind.Vst3 and plugin path.
        var json = EffectBook.Write([new EffectSpec(EffectKind.Equalizer), new EffectSpec(EffectKind.Parametric), new EffectSpec(EffectKind.Vst3, true, null, "C:\\VST3\\WarmTape.vst3")]);
        var round = EffectBook.Read(json);
        Assert.Contains(round, e => e.Kind == EffectKind.Vst3 && e.File == "C:\\VST3\\WarmTape.vst3");
    }
}
