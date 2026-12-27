using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace OldPlayer.Core.Audio;

public sealed class DecoderException(string message) : Exception(message);

/// <summary>What the file itself contains, before any conversion.</summary>
public sealed record SourceInfo(
    string Codec, string Container, int SampleRate, int Channels, int BitDepth,
    long BitRate, TimeSpan Duration, bool IsDsd, bool IsLossless)
{
    // WavPack can hold either 32-bit integers or IEEE floats. Only the latter survive a float pipeline unchanged.
    public bool Float32 { get; init; }
    public bool FitsFloat => !IsDsd && (BitDepth <= 24 || BitDepth == 32 && (Float32 || Codec.StartsWith("pcm_f32", StringComparison.Ordinal)));
}

/// <summary>
/// Demuxes and decodes one audio stream to interleaved float. Float carries 24-bit integers exactly,
/// so 16/24-bit sources survive the trip unchanged when the output format matches the source.
/// Not thread safe: one owner thread at a time.
/// </summary>
public sealed unsafe class FFmpegDecoder : IDisposable
{
    private const int AvioBufferSize = 64 * 1024;
    private const int Eio = 5; // same value on every platform; the bindings leave it out
    private static readonly Lock InitLock = new();
    private static bool _initialized;

    private AVFormatContext* _fmt;
    private AVCodecContext* _codec;
    private SwrContext* _swr;
    private AVPacket* _packet;
    private AVFrame* _frame;
    private AVIOContext* _avio;
    private AVStream* _stream;

    // Kept as fields: native code calls these after the constructor returns.
    private readonly Stream? _input;
    private Exception? _inputError; // why the stream stopped giving data; a lost connection is not the end of the song
    private avio_alloc_context_read_packet? _readCallback;
    private avio_alloc_context_seek? _seekCallback;

    private float[] _pending = [];
    private int _pendingOffset, _pendingCount; // in floats
    private bool _inputEof, _codecEof;
    private double _dropBefore = double.NaN;    // seconds; set after a seek
    private readonly double _startTime;
    private readonly bool _dop;
    private byte _dopMarker = 0x05;

    public SourceInfo Info { get; }
    public int OutputRate { get; private set; }
    public int OutputChannels { get; private set; }
    public bool IsDop => _dop;
    /// <summary>Uses the SoX resampler at its highest quality. Set before <see cref="ConfigureOutput"/>.</summary>
    public bool BestResampling { get; set; }

    public static void Initialize(string nativeFolder)
    {
        lock (InitLock)
        {
            if (_initialized) return;
            ffmpeg.RootPath = nativeFolder;
            ffmpeg.av_log_set_level(ffmpeg.AV_LOG_FATAL);
            _initialized = true;
        }
    }

    /// <summary>Looks at every checksum there is, to find damage rather than to play over it.</summary>
    private bool _strict;
    /// <summary>Pieces that did not decode.</summary>
    public int Damage => _damage + _unread;

    public FFmpegDecoder(string path, bool dop = false, bool strict = false) : this(path, null, dop, strict) { }

    public FFmpegDecoder(Stream input, string nameHint, bool dop = false, bool strict = false) : this(nameHint, input, dop, strict) { }

    private FFmpegDecoder(string name, Stream? input, bool dop, bool strict)
    {
        _input = input;
        _strict = strict;
        try
        {
            Open(name);

            var par = _stream->codecpar;
            var isDsd = IsDsdCodec(par->codec_id);
            _dop = dop && isDsd;
            _startTime = _stream->start_time != ffmpeg.AV_NOPTS_VALUE
                ? _stream->start_time * ffmpeg.av_q2d(_stream->time_base) : 0;

            // FFmpeg reports DSD as bytes per second per channel; show the bit rate people know (2.8224 MHz).
            var rate = isDsd ? par->sample_rate * 8 : par->sample_rate;
            var bits = isDsd ? 1
                : par->bits_per_raw_sample > 0 ? par->bits_per_raw_sample
                : par->bits_per_coded_sample > 0 && IsLosslessCodec(par->codec_id) ? par->bits_per_coded_sample
                : 0;
            var seconds = _fmt->duration > 0 ? _fmt->duration / (double)ffmpeg.AV_TIME_BASE
                : _stream->duration > 0 ? _stream->duration * ffmpeg.av_q2d(_stream->time_base) : 0;
            // Headerless streams only get a guess from the bit rate, which can be far off. Local files are cheap to measure.
            if (_input is null && (seconds <= 0 || _fmt->duration_estimation_method == AVDurationEstimationMethod.AVFMT_DURATION_FROM_BITRATE))
                seconds = MeasureDuration(name) ?? seconds;

            Info = new SourceInfo(
                ffmpeg.avcodec_get_name(par->codec_id),
                Marshal.PtrToStringUTF8((nint)_fmt->iformat->name) ?? "",
                rate, par->ch_layout.nb_channels, bits,
                par->bit_rate > 0 ? par->bit_rate : _fmt->bit_rate,
                TimeSpan.FromSeconds(seconds), isDsd, isDsd || IsLosslessCodec(par->codec_id))
            {
                Float32 = ffmpeg.av_get_packed_sample_fmt(_codec->sample_fmt) == AVSampleFormat.AV_SAMPLE_FMT_FLT,
            };

            if (_dop) (OutputRate, OutputChannels) = (rate / 16, par->ch_layout.nb_channels);
            else ConfigureOutput(isDsd ? 176400 : rate, par->ch_layout.nb_channels);
        }
        catch
        {
            Dispose();
            ThrowInputError();
            throw;
        }
    }

    private void ThrowInputError()
    {
        if (_inputError is { } e) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e);
    }

    private void Open(string name)
    {
        _fmt = ffmpeg.avformat_alloc_context();
        if (_input != null)
        {
            _readCallback = ReadInput;
            _seekCallback = SeekInput;
            var buffer = (byte*)ffmpeg.av_malloc(AvioBufferSize);
            _avio = ffmpeg.avio_alloc_context(buffer, AvioBufferSize, 0, null,
                _readCallback, null, _input.CanSeek ? _seekCallback : null);
            _fmt->pb = _avio;
            _fmt->flags |= ffmpeg.AVFMT_FLAG_CUSTOM_IO;
        }

        // On failure avformat_open_input frees the context and nulls the pointer.
        fixed (AVFormatContext** fmt = &_fmt)
            Check(ffmpeg.avformat_open_input(fmt, name, null, null), Tr("无法打开文件", "Cannot open the file"));
        Check(ffmpeg.avformat_find_stream_info(_fmt, null), Tr("无法读取流信息", "Cannot read the stream information"));

        AVCodec* decoder = null;
        var index = ffmpeg.av_find_best_stream(_fmt, AVMediaType.AVMEDIA_TYPE_AUDIO, -1, -1, &decoder, 0);
        Check(index, Tr("没有可播放的音轨", "There is no audio track to play"));
        _stream = _fmt->streams[index];
        for (var i = 0; i < _fmt->nb_streams; i++)
            if (i != index) _fmt->streams[i]->discard = AVDiscard.AVDISCARD_ALL;

        _codec = ffmpeg.avcodec_alloc_context3(decoder);
        Check(ffmpeg.avcodec_parameters_to_context(_codec, _stream->codecpar), Tr("解码参数无效", "Invalid decoder parameters"));
        // Needed for the decoder to trim encoder delay and padding, which is what makes MP3/AAC gapless.
        _codec->pkt_timebase = _stream->time_base;
        if (_strict) RequireCleanInput();
        Check(ffmpeg.avcodec_open2(_codec, decoder, null), Tr("解码器打开失败", "Cannot open the decoder"));

        _packet = ffmpeg.av_packet_alloc();
        _frame = ffmpeg.av_frame_alloc();
    }

    /// <summary>Tags as FFmpeg sees them, for files the tag library cannot read. Names are lower case.</summary>
    public Dictionary<string, string> ReadTags()
    {
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var set in new[] { (nint)_fmt->metadata, (nint)_stream->metadata })
        {
            AVDictionaryEntry* e = null;
            while ((e = ffmpeg.av_dict_iterate((AVDictionary*)set, e)) != null)
                if (Marshal.PtrToStringUTF8((nint)e->key) is { } key && Marshal.PtrToStringUTF8((nint)e->value) is { Length: > 0 } value) tags.TryAdd(key, value);
        }
        return tags;
    }

    public byte[]? ReadPicture()
    {
        for (var i = 0; i < _fmt->nb_streams; i++)
        {
            var s = _fmt->streams[i];
            if ((s->disposition & ffmpeg.AV_DISPOSITION_ATTACHED_PIC) != 0 && s->attached_pic.size > 0)
                return new Span<byte>(s->attached_pic.data, s->attached_pic.size).ToArray();
        }
        return null;
    }

    /// <summary>Adds up packet durations through a second handle, leaving the main one at the start.</summary>
    private double? MeasureDuration(string path)
    {
        AVFormatContext* fmt = null;
        if (ffmpeg.avformat_open_input(&fmt, path, null, null) < 0) return null;
        var packet = ffmpeg.av_packet_alloc();
        try
        {
            if (ffmpeg.avformat_find_stream_info(fmt, null) < 0 || _stream->index >= fmt->nb_streams) return null;
            var stream = fmt->streams[_stream->index];
            long ticks = 0, first = long.MaxValue, last = long.MinValue;
            while (ffmpeg.av_read_frame(fmt, packet) >= 0)
            {
                if (packet->stream_index == stream->index)
                {
                    ticks += packet->duration;
                    if (packet->pts != ffmpeg.AV_NOPTS_VALUE)
                    {
                        first = Math.Min(first, packet->pts);
                        last = Math.Max(last, packet->pts + packet->duration);
                    }
                }
                ffmpeg.av_packet_unref(packet);
            }
            if (last > first) ticks = Math.Max(ticks, last - first);
            return ticks > 0 ? ticks * ffmpeg.av_q2d(stream->time_base) : null;
        }
        finally
        {
            ffmpeg.av_packet_free(&packet);
            ffmpeg.avformat_close_input(&fmt);
        }
    }

    /// <summary>Selects the output rate and channel count. Drops anything already converted.</summary>
    public void ConfigureOutput(int sampleRate, int channels)
    {
        if (_dop) return;
        OutputRate = sampleRate;
        OutputChannels = channels;
        FreeSwr();
        _pendingOffset = _pendingCount = 0;
    }

    /// <summary>Fills <paramref name="destination"/> with whole frames; returns frames written, 0 at the end.</summary>
    public int Read(Span<float> destination)
    {
        var channels = OutputChannels;
        var wanted = destination.Length / channels * channels;
        var written = 0;
        while (written < wanted)
        {
            if (_pendingCount == 0 && !(_dop ? FillDop() : FillDecoded())) break;
            var n = Math.Min(_pendingCount, wanted - written);
            _pending.AsSpan(_pendingOffset, n).CopyTo(destination[written..]);
            _pendingOffset += n;
            _pendingCount -= n;
            written += n;
        }
        return written / channels;
    }

    /// <summary>Sample-accurate where the container has usable timestamps.</summary>
    public void Seek(TimeSpan position)
    {
        var target = Math.Max(0, position.TotalSeconds) + _startTime;
        var ts = (long)(target / ffmpeg.av_q2d(_stream->time_base));
        var r = ffmpeg.avformat_seek_file(_fmt, _stream->index, long.MinValue, ts, ts, 0);
        if (r < 0) r = ffmpeg.av_seek_frame(_fmt, _stream->index, ts, ffmpeg.AVSEEK_FLAG_BACKWARD | ffmpeg.AVSEEK_FLAG_ANY);
        Check(r, Tr("无法跳转", "Cannot seek"));
        ffmpeg.avcodec_flush_buffers(_codec);
        FreeSwr();
        _pendingOffset = _pendingCount = 0;
        _inputEof = _codecEof = false;
        _dropBefore = target;
    }

    internal void RequireCleanInput()
    {
        _strict = true;
        _codec->err_recognition = ffmpeg.AV_EF_CRCCHECK | ffmpeg.AV_EF_BITSTREAM | ffmpeg.AV_EF_BUFFER | ffmpeg.AV_EF_EXPLODE;
    }

    private bool FillDecoded()
    {
        while (true)
        {
            if (_codecEof) return FlushResampler();

            var r = ffmpeg.avcodec_receive_frame(_codec, _frame);
            if (r == 0)
            {
                if (_strict && ((_frame->flags & ffmpeg.AV_FRAME_FLAG_CORRUPT) != 0 || _frame->decode_error_flags != 0)) _unread++;
                var got = Convert(_frame);
                ffmpeg.av_frame_unref(_frame);
                if (got) return true;
                continue;
            }
            if (r == ffmpeg.AVERROR_EOF) { _codecEof = true; continue; }
            if (r != ffmpeg.AVERROR(ffmpeg.EAGAIN)) { SkipDamage(r); continue; }
            if (_inputEof) { _codecEof = true; continue; }

            r = ReadPacket();
            if (r < 0)
            {
                _inputEof = true;
                if (ffmpeg.avcodec_send_packet(_codec, null) is < 0 and var flush && flush != ffmpeg.AVERROR_EOF) _unread++;
                continue;
            }
            // A damaged packet is dropped so one bad frame does not end the song.
            if (ffmpeg.avcodec_send_packet(_codec, _packet) is < 0 and var sent && sent != ffmpeg.AVERROR(ffmpeg.EAGAIN)) _unread++;
            ffmpeg.av_packet_unref(_packet);
        }
    }

    /// <summary>What a FLAC file says about itself, the checksum of its music at the end; empty for other formats.</summary>
    public byte[] StreamInfo => _stream->codecpar is var par && par->codec_id == AVCodecID.AV_CODEC_ID_FLAC && par->extradata_size >= 34 ? new Span<byte>(par->extradata, 34).ToArray() : [];

    private int _damage, _unread;

    private void SkipDamage(int error)
    {
        if (++_damage > 500) throw new DecoderException(Tr($"文件损坏：{ErrorText(error)}", $"The file is damaged: {ErrorText(error)}"));
    }

    private int ReadPacket()
    {
        while (true)
        {
            var r = ffmpeg.av_read_frame(_fmt, _packet);
            if (r < 0)
            {
                ThrowInputError();
                if (_strict && (r != ffmpeg.AVERROR_EOF || _fmt->pb != null && _fmt->pb->error < 0 && _fmt->pb->error != ffmpeg.AVERROR_EOF)) _unread++;
                return r;
            }
            if (_packet->stream_index == _stream->index)
            {
                if (_strict && (_packet->flags & ffmpeg.AV_PKT_FLAG_CORRUPT) != 0) _unread++;
                return 0;
            }
            ffmpeg.av_packet_unref(_packet);
        }
    }

    private bool Convert(AVFrame* frame)
    {
        if (frame->nb_samples <= 0) return false;
        EnsureSwr(frame);

        var skip = 0;
        if (!double.IsNaN(_dropBefore))
        {
            var pts = frame->best_effort_timestamp;
            if (pts != ffmpeg.AV_NOPTS_VALUE)
            {
                var start = pts * ffmpeg.av_q2d(_stream->time_base);
                skip = (int)Math.Clamp(Math.Round((_dropBefore - start) * frame->sample_rate), 0, int.MaxValue);
                if (skip >= frame->nb_samples) return false;
            }
            _dropBefore = double.NaN;
        }

        var planar = ffmpeg.av_sample_fmt_is_planar((AVSampleFormat)frame->format) != 0;
        var channels = frame->ch_layout.nb_channels;
        var step = ffmpeg.av_get_bytes_per_sample((AVSampleFormat)frame->format) * (planar ? 1 : channels);
        var planes = planar ? channels : 1;
        var input = stackalloc byte*[planes];
        for (var i = 0; i < planes; i++) input[i] = frame->extended_data[i] + skip * step;
        return Resample(input, frame->nb_samples - skip);
    }

    private bool FlushResampler() => _swr != null && Resample(null, 0);

    private bool Resample(byte** input, int inputFrames)
    {
        var capacity = ffmpeg.swr_get_out_samples(_swr, inputFrames);
        if (capacity <= 0) return false;
        EnsurePending(capacity * OutputChannels);
        int got;
        fixed (float* output = _pending)
        {
            var planes = stackalloc byte*[1];
            planes[0] = (byte*)output;
            got = ffmpeg.swr_convert(_swr, planes, capacity, input, inputFrames);
        }
        Check(got, Tr("重采样失败", "Resampling failed"));
        _pendingOffset = 0;
        _pendingCount = got * OutputChannels;
        return got > 0;
    }

    private int _swrRate, _swrFormat, _swrChannels;

    private void EnsureSwr(AVFrame* frame)
    {
        if (_swr != null && _swrRate == frame->sample_rate && _swrFormat == frame->format
            && _swrChannels == frame->ch_layout.nb_channels) return;
        FreeSwr();
        AVChannelLayout output;
        ffmpeg.av_channel_layout_default(&output, OutputChannels);
        fixed (SwrContext** swr = &_swr)
            Check(ffmpeg.swr_alloc_set_opts2(swr, &output, AVSampleFormat.AV_SAMPLE_FMT_FLT, OutputRate,
                &frame->ch_layout, (AVSampleFormat)frame->format, frame->sample_rate, 0, null), Tr("重采样器创建失败", "Cannot create the resampler"));
        if (BestResampling)
        {
            ffmpeg.av_opt_set_int(_swr, "resampler", (long)SwrEngine.SWR_ENGINE_SOXR, 0);
            ffmpeg.av_opt_set_double(_swr, "precision", 28, 0);
        }
        else
        {
            ffmpeg.av_opt_set_int(_swr, "filter_size", 64, 0);
            ffmpeg.av_opt_set_double(_swr, "cutoff", 0.97, 0);
        }
        Check(ffmpeg.swr_init(_swr), Tr("重采样器初始化失败", "Cannot start the resampler"));
        (_swrRate, _swrFormat, _swrChannels) = (frame->sample_rate, frame->format, frame->ch_layout.nb_channels);
    }

    private void FreeSwr()
    {
        if (_swr == null) return;
        fixed (SwrContext** swr = &_swr) ffmpeg.swr_free(swr);
    }

    /// <summary>Packs raw DSD into 24-bit "PCM" frames: a marker byte plus 16 DSD bits (DoP v1.1).</summary>
    private bool FillDop()
    {
        if (_inputEof || ReadPacket() < 0) { _inputEof = true; return false; }
        var id = _stream->codecpar->codec_id;
        var planar = id is AVCodecID.AV_CODEC_ID_DSD_LSBF_PLANAR or AVCodecID.AV_CODEC_ID_DSD_MSBF_PLANAR;
        var lsbFirst = id is AVCodecID.AV_CODEC_ID_DSD_LSBF or AVCodecID.AV_CODEC_ID_DSD_LSBF_PLANAR;
        var channels = OutputChannels;
        var bytesPerChannel = _packet->size / channels;
        var frames = bytesPerChannel / 2;
        EnsurePending(frames * channels);
        for (var f = 0; f < frames; f++)
        {
            for (var c = 0; c < channels; c++)
            {
                byte a, b;
                if (planar)
                {
                    a = _packet->data[c * bytesPerChannel + f * 2];
                    b = _packet->data[c * bytesPerChannel + f * 2 + 1];
                }
                else
                {
                    a = _packet->data[(f * 2) * channels + c];
                    b = _packet->data[(f * 2 + 1) * channels + c];
                }
                if (lsbFirst) (a, b) = (ReverseBits(a), ReverseBits(b));
                var sample = (_dopMarker << 24 | a << 16 | b << 8) >> 8; // sign-extended 24-bit
                _pending[f * channels + c] = sample / 8388608f;
            }
            _dopMarker = _dopMarker == 0x05 ? (byte)0xFA : (byte)0x05;
        }
        ffmpeg.av_packet_unref(_packet);
        _pendingOffset = 0;
        _pendingCount = frames * channels;
        return frames > 0;
    }

    private static byte ReverseBits(byte b) => (byte)((b * 0x0202020202UL & 0x010884422010UL) % 1023);

    private void EnsurePending(int floats)
    {
        if (_pending.Length < floats) _pending = new float[floats];
    }

    private int ReadInput(void* opaque, byte* buffer, int size)
    {
        try
        {
            var n = _input!.Read(new Span<byte>(buffer, size));
            return n > 0 ? n : ffmpeg.AVERROR_EOF;
        }
        catch (Exception e) { _inputError = e; return ffmpeg.AVERROR(Eio); } // must not cross into native code
    }

    private long SeekInput(void* opaque, long offset, int whence)
    {
        try
        {
            if ((whence & ffmpeg.AVSEEK_SIZE) != 0) return _input!.Length;
            return _input!.Seek(offset, (whence & 3) switch
            {
                0 => SeekOrigin.Begin, 1 => SeekOrigin.Current, _ => SeekOrigin.End,
            });
        }
        catch (Exception e) { _inputError = e; return ffmpeg.AVERROR(Eio); }
    }

    private static bool IsDsdCodec(AVCodecID id) => id is AVCodecID.AV_CODEC_ID_DSD_LSBF or AVCodecID.AV_CODEC_ID_DSD_MSBF
        or AVCodecID.AV_CODEC_ID_DSD_LSBF_PLANAR or AVCodecID.AV_CODEC_ID_DSD_MSBF_PLANAR;

    private static bool IsLosslessCodec(AVCodecID id)
    {
        var d = ffmpeg.avcodec_descriptor_get(id);
        return d != null && (d->props & ffmpeg.AV_CODEC_PROP_LOSSLESS) != 0 && (d->props & ffmpeg.AV_CODEC_PROP_LOSSY) == 0;
    }

    private static string ErrorText(int error)
    {
        var buffer = stackalloc byte[256];
        ffmpeg.av_strerror(error, buffer, 256);
        return Marshal.PtrToStringUTF8((nint)buffer) ?? error.ToString();
    }

    private static void Check(int result, string what)
    {
        if (result < 0) throw new DecoderException($"{what}: {ErrorText(result)}");
    }

    public void Dispose()
    {
        FreeSwr();
        if (_frame != null) fixed (AVFrame** p = &_frame) ffmpeg.av_frame_free(p);
        if (_packet != null) fixed (AVPacket** p = &_packet) ffmpeg.av_packet_free(p);
        if (_codec != null) fixed (AVCodecContext** p = &_codec) ffmpeg.avcodec_free_context(p);
        if (_fmt != null) fixed (AVFormatContext** p = &_fmt) ffmpeg.avformat_close_input(p);
        if (_avio != null)
        {
            ffmpeg.av_freep(&_avio->buffer);
            fixed (AVIOContext** p = &_avio) ffmpeg.avio_context_free(p);
        }
        _input?.Dispose();
    }
}
