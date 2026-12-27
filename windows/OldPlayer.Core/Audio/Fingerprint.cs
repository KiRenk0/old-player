using System.Text;
using FFmpeg.AutoGen;

namespace OldPlayer.Core.Audio;

/// <summary>What a song sounds like, in a form AcoustID knows. Made by Chromaprint, which FFmpeg has built in.</summary>
public static unsafe class Fingerprint
{
    private const int Rate = 11025, Seconds = 120;

    /// <summary>Of the first two minutes, as is usual. Throws a DecoderException when it cannot be made.</summary>
    public static string Of(FFmpegDecoder decoder, TimeSpan start, CancellationToken cancel = default)
    {
        AVFormatContext* fmt = null;
        AVPacket* packet = null;
        try
        {
            if (ffmpeg.avformat_alloc_output_context2(&fmt, null, "chromaprint", null) < 0) throw Failed();
            var stream = ffmpeg.avformat_new_stream(fmt, null);
            var par = stream->codecpar;
            (par->codec_type, par->codec_id, par->sample_rate, par->bits_per_coded_sample) = (AVMediaType.AVMEDIA_TYPE_AUDIO, AVCodecID.AV_CODEC_ID_PCM_S16LE, Rate, 16);
            ffmpeg.av_channel_layout_default(&par->ch_layout, 1);
            stream->time_base = new AVRational { num = 1, den = Rate };
            if (ffmpeg.avio_open_dyn_buf(&fmt->pb) < 0 || ffmpeg.avformat_write_header(fmt, null) < 0) throw Failed();

            decoder.ConfigureOutput(Rate, 1);
            if (start > TimeSpan.Zero) decoder.Seek(start);
            packet = ffmpeg.av_packet_alloc();
            var buffer = new float[4096];
            var left = Rate * Seconds;
            while (left > 0 && decoder.Read(buffer.AsSpan(0, Math.Min(left, 4096))) is > 0 and var n)
            {
                cancel.ThrowIfCancellationRequested();
                if (ffmpeg.av_new_packet(packet, n * 2) < 0) throw Failed();
                for (var i = 0; i < n; i++) ((short*)packet->data)[i] = (short)Math.Clamp(Math.Round(buffer[i] * 32768), -32768, 32767);
                packet->pts = packet->dts = Rate * Seconds - left;
                packet->duration = n;
                var written = ffmpeg.av_write_frame(fmt, packet);
                ffmpeg.av_packet_unref(packet);
                if (written < 0) throw Failed();
                left -= n;
            }
            if (left == Rate * Seconds || ffmpeg.av_write_trailer(fmt) < 0) throw Failed();
            byte* text;
            var size = ffmpeg.avio_close_dyn_buf(fmt->pb, &text);
            fmt->pb = null;
            try { return Encoding.ASCII.GetString(text, size).Trim(); }
            finally { ffmpeg.av_free(text); }
        }
        finally
        {
            if (packet != null) ffmpeg.av_packet_free(&packet);
            if (fmt != null)
            {
                if (fmt->pb != null) { byte* rest; ffmpeg.avio_close_dyn_buf(fmt->pb, &rest); ffmpeg.av_free(rest); fmt->pb = null; }
                ffmpeg.avformat_free_context(fmt);
            }
        }
    }

    private static DecoderException Failed() => new(Tr("无法计算声纹", "The fingerprint could not be made"));
}
