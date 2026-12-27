using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace OldPlayer.Core.Audio;

public enum AudioFormat { Flac, Alac, Wav, WavPack, Mp3, Aac, Opus, Vorbis }

/// <summary>What each format can hold and how good it can be. The same on all ports; shared/testdata/tools.json checks it.</summary>
public static class AudioFormats
{
    public static string NameOf(AudioFormat f) => f switch { AudioFormat.Flac => "FLAC", AudioFormat.Alac => "ALAC", AudioFormat.Wav => "WAV", AudioFormat.Mp3 => "MP3", AudioFormat.Aac => "AAC", AudioFormat.Vorbis => "Ogg Vorbis", _ => f.ToString() };
    public static string EndingOf(AudioFormat f) => f switch { AudioFormat.Flac => ".flac", AudioFormat.Alac or AudioFormat.Aac => ".m4a", AudioFormat.Wav => ".wav", AudioFormat.WavPack => ".wv", AudioFormat.Mp3 => ".mp3", AudioFormat.Opus => ".opus", _ => ".ogg" };
    public static bool IsLossless(AudioFormat f) => f is AudioFormat.Flac or AudioFormat.Alac or AudioFormat.Wav or AudioFormat.WavPack;

    /// <summary>The first is the usual one. Numbers are kbit/s, V and Q the encoder's own scales, L how hard it tries to save space.</summary>
    public static IReadOnlyList<string> QualitiesOf(AudioFormat f) => f switch
    {
        AudioFormat.Flac => ["L8", "L0", "L5", "L12"],
        AudioFormat.WavPack => ["L1", "L0", "L3", "L6"],
        AudioFormat.Mp3 => ["V0", "V2", "V4", "320", "256", "192", "128"],
        AudioFormat.Aac => ["256", "320", "192", "160", "128", "96"],
        AudioFormat.Opus => ["160", "256", "192", "128", "96", "64"],
        AudioFormat.Vorbis => ["Q6", "Q10", "Q8", "Q5", "Q3", "Q0"],
        _ => [""],
    };
    public static string QualityOf(AudioFormat f, string wanted) => QualitiesOf(f).Contains(wanted) ? wanted : QualitiesOf(f)[0];

    /// <summary>Bit depths a lossless format takes; 32 is floating point.</summary>
    public static IReadOnlyList<int> BitsOf(AudioFormat f) => f switch { AudioFormat.Wav or AudioFormat.WavPack => [16, 24, 32], AudioFormat.Flac or AudioFormat.Alac => [16, 24], _ => [] };

    public static int MostChannels(AudioFormat f) => f == AudioFormat.Mp3 ? 2 : 8;

    private static IReadOnlyList<int> RatesOf(AudioFormat f) => f switch
    {
        AudioFormat.Mp3 => [8000, 11025, 12000, 16000, 22050, 24000, 32000, 44100, 48000],
        AudioFormat.Aac => [8000, 11025, 12000, 16000, 22050, 24000, 32000, 44100, 48000, 64000, 88200, 96000],
        AudioFormat.Opus => [48000],
        _ => [],
    };

    /// <summary>The rate itself if the format has it, or else one that divides it evenly, or else the nearest above, or the highest.</summary>
    public static int FitRate(AudioFormat f, int rate)
    {
        if (f == AudioFormat.Vorbis) return rate > 192000 ? (rate % 44100 == 0 ? 176400 : 192000) : rate;
        if (f is AudioFormat.Flac or AudioFormat.Alac) return Math.Min(rate, rate % 44100 == 0 ? 352800 : 384000);
        var rates = RatesOf(f);
        if (rates.Count == 0 || rates.Contains(rate)) return rate;
        if (rate > 32000 && rates.LastOrDefault(r => r >= 32000 && rate % r == 0) is > 0 and var even) return even;
        return rates.FirstOrDefault(r => r >= rate) is > 0 and var above ? above : rates[^1];
    }
}

/// <summary>What to write. The music must already have this rate and number of channels.</summary>
public sealed record EncodeSpec(AudioFormat Format, int Rate, int Channels, int Bits, string Quality);

/// <summary>Writes interleaved float into a music file through FFmpeg. Not thread safe.</summary>
public sealed unsafe class AudioEncoder : IDisposable
{
    private AVFormatContext* _fmt;
    private AVCodecContext* _codec;
    private AVFrame* _frame;
    private AVPacket* _packet;
    private AVStream* _stream;
    private readonly float[] _waiting;
    private readonly int _block, _shift;
    private readonly double _scale;
    private int _count; // floats waiting
    private long _sent;
    private bool _finished;

    public EncodeSpec Spec { get; }
    /// <summary>Taken so far, whether they are in the file yet or not.</summary>
    public long Frames => _sent + _count / Spec.Channels;

    public AudioEncoder(string path, EncodeSpec spec)
    {
        Spec = spec;
        try
        {
            var (muxer, name) = spec.Format switch
            {
                AudioFormat.Flac => ("flac", "flac"), AudioFormat.Alac => ("ipod", "alac"), AudioFormat.WavPack => ("wv", "wavpack"), AudioFormat.Mp3 => ("mp3", "libmp3lame"),
                AudioFormat.Aac => ("ipod", "aac"), AudioFormat.Opus => ("opus", "libopus"), AudioFormat.Vorbis => ("ogg", "libvorbis"),
                _ => ("wav", spec.Bits switch { 16 => "pcm_s16le", 32 => "pcm_f32le", _ => "pcm_s24le" }),
            };
            fixed (AVFormatContext** fmt = &_fmt) Check(ffmpeg.avformat_alloc_output_context2(fmt, null, muxer, path));
            var encoder = ffmpeg.avcodec_find_encoder_by_name(name);
            if (encoder == null) throw new DecoderException(Tr($"没有 {AudioFormats.NameOf(spec.Format)} 的编码器", $"There is no encoder for {AudioFormats.NameOf(spec.Format)}"));
            _codec = ffmpeg.avcodec_alloc_context3(encoder);
            _codec->sample_rate = spec.Rate;
            _codec->time_base = new AVRational { num = 1, den = spec.Rate };
            ffmpeg.av_channel_layout_default(&_codec->ch_layout, spec.Channels);
            _codec->sample_fmt = spec.Format switch
            {
                AudioFormat.Flac => spec.Bits <= 16 ? AVSampleFormat.AV_SAMPLE_FMT_S16 : AVSampleFormat.AV_SAMPLE_FMT_S32,
                AudioFormat.Alac => spec.Bits <= 16 ? AVSampleFormat.AV_SAMPLE_FMT_S16P : AVSampleFormat.AV_SAMPLE_FMT_S32P,
                AudioFormat.WavPack => spec.Bits <= 16 ? AVSampleFormat.AV_SAMPLE_FMT_S16P : spec.Bits <= 24 ? AVSampleFormat.AV_SAMPLE_FMT_S32P : AVSampleFormat.AV_SAMPLE_FMT_FLTP,
                AudioFormat.Wav => spec.Bits <= 16 ? AVSampleFormat.AV_SAMPLE_FMT_S16 : spec.Bits <= 24 ? AVSampleFormat.AV_SAMPLE_FMT_S32 : AVSampleFormat.AV_SAMPLE_FMT_FLT,
                AudioFormat.Opus => AVSampleFormat.AV_SAMPLE_FMT_FLT,
                _ => AVSampleFormat.AV_SAMPLE_FMT_FLTP,
            };
            if (AudioFormats.IsLossless(spec.Format) && spec.Bits is > 16 and <= 24) _codec->bits_per_raw_sample = 24;
            var number = spec.Quality.Length > 0 && int.TryParse(spec.Quality.TrimStart('L', 'V', 'Q'), out var n) ? n : -1;
            if (number >= 0)
                switch (spec.Quality[0])
                {
                    case 'L': _codec->compression_level = number; break;
                    case 'V' or 'Q': _codec->flags |= ffmpeg.AV_CODEC_FLAG_QSCALE; _codec->global_quality = number * ffmpeg.FF_QP2LAMBDA; break;
                    default: _codec->bit_rate = number * 1000L; break;
                }
            if ((_fmt->oformat->flags & ffmpeg.AVFMT_GLOBALHEADER) != 0) _codec->flags |= ffmpeg.AV_CODEC_FLAG_GLOBAL_HEADER;
            Check(ffmpeg.avcodec_open2(_codec, encoder, null));

            _stream = ffmpeg.avformat_new_stream(_fmt, null);
            _stream->time_base = _codec->time_base;
            Check(ffmpeg.avcodec_parameters_from_context(_stream->codecpar, _codec));
            // Without this the file would carry the encoder's name twice, and nothing else reads it.
            _fmt->flags |= ffmpeg.AVFMT_FLAG_BITEXACT;
            Check(ffmpeg.avio_open(&_fmt->pb, path, ffmpeg.AVIO_FLAG_WRITE));
            Check(ffmpeg.avformat_write_header(_fmt, null));

            _block = _codec->frame_size > 0 ? _codec->frame_size : 4096;
            _waiting = new float[_block * spec.Channels];
            _packet = ffmpeg.av_packet_alloc();
            _frame = ffmpeg.av_frame_alloc();
            _frame->format = (int)_codec->sample_fmt;
            _frame->nb_samples = _block;
            _frame->sample_rate = spec.Rate;
            ffmpeg.av_channel_layout_copy(&_frame->ch_layout, &_codec->ch_layout);
            Check(ffmpeg.av_frame_get_buffer(_frame, 0));
            var room = ffmpeg.av_get_bytes_per_sample(_codec->sample_fmt) * 8;
            var bits = spec.Bits <= 16 ? 16 : 24;
            (_scale, _shift) = (1L << (bits - 1), room - bits);
        }
        catch { Dispose(); throw; }
    }

    public void Write(ReadOnlySpan<float> samples)
    {
        while (samples.Length > 0)
        {
            var n = Math.Min(samples.Length, _waiting.Length - _count);
            samples[..n].CopyTo(_waiting.AsSpan(_count));
            _count += n;
            samples = samples[n..];
            if (_count == _waiting.Length) Encode();
        }
    }

    /// <summary>Writes what is left and closes the file. Without this the file is not usable.</summary>
    public void Finish()
    {
        if (_finished) return;
        if (_count > 0) Encode();
        Send(null);
        Check(ffmpeg.av_write_trailer(_fmt));
        _finished = true;
        Check(ffmpeg.avio_closep(&_fmt->pb));
    }

    private void Encode()
    {
        var channels = Spec.Channels;
        var frames = _count / channels;
        Check(ffmpeg.av_frame_make_writable(_frame));
        _frame->nb_samples = frames;
        _frame->pts = _sent;
        var planar = ffmpeg.av_sample_fmt_is_planar(_codec->sample_fmt) != 0;
        for (var c = 0; c < channels; c++)
        {
            var plane = _frame->extended_data[planar ? c : 0];
            var (step, first) = planar ? (1, 0) : (channels, c);
            switch (_codec->sample_fmt)
            {
                case AVSampleFormat.AV_SAMPLE_FMT_FLT or AVSampleFormat.AV_SAMPLE_FMT_FLTP:
                    for (var i = 0; i < frames; i++) ((float*)plane)[i * step + first] = _waiting[i * channels + c];
                    break;
                case AVSampleFormat.AV_SAMPLE_FMT_S16 or AVSampleFormat.AV_SAMPLE_FMT_S16P:
                    for (var i = 0; i < frames; i++) ((short*)plane)[i * step + first] = (short)Whole(_waiting[i * channels + c]);
                    break;
                default:
                    for (var i = 0; i < frames; i++) ((int*)plane)[i * step + first] = Whole(_waiting[i * channels + c]) << _shift;
                    break;
            }
        }
        Send(_frame);
        _sent += frames;
        _count = 0;
    }

    // Scaling by a power of two is exact, so whole numbers of this depth come out as they went in.
    private int Whole(float v) => (int)Math.Clamp(Math.Round(v * _scale), -_scale, _scale - 1);

    private void Send(AVFrame* frame)
    {
        Check(ffmpeg.avcodec_send_frame(_codec, frame));
        while (true)
        {
            var r = ffmpeg.avcodec_receive_packet(_codec, _packet);
            if (r == ffmpeg.AVERROR(ffmpeg.EAGAIN) || r == ffmpeg.AVERROR_EOF) return;
            Check(r);
            ffmpeg.av_packet_rescale_ts(_packet, _codec->time_base, _stream->time_base);
            _packet->stream_index = 0;
            Check(ffmpeg.av_interleaved_write_frame(_fmt, _packet));
        }
    }

    private static void Check(int result)
    {
        if (result >= 0) return;
        var buffer = stackalloc byte[256];
        ffmpeg.av_strerror(result, buffer, 256);
        var why = Marshal.PtrToStringUTF8((nint)buffer);
        // A full disk is not a fault of the music.
        throw result == ffmpeg.AVERROR(28) ? new IOException(Tr("磁盘空间不足", "The disk is full")) : new DecoderException(Tr($"无法写入音频：{why}", $"The audio could not be written: {why}"));
    }

    public void Dispose()
    {
        if (_frame != null) fixed (AVFrame** p = &_frame) ffmpeg.av_frame_free(p);
        if (_packet != null) fixed (AVPacket** p = &_packet) ffmpeg.av_packet_free(p);
        if (_codec != null) fixed (AVCodecContext** p = &_codec) ffmpeg.avcodec_free_context(p);
        if (_fmt == null) return;
        if (_fmt->pb != null) ffmpeg.avio_closep(&_fmt->pb);
        ffmpeg.avformat_free_context(_fmt);
        _fmt = null;
    }
}
