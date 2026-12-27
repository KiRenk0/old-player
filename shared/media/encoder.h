// FFmpeg encoding for Android and iOS: interleaved float in, a music file out. Header only, C++20.
// windows/OldPlayer.Core/Audio/AudioEncoder.cs and Fingerprint.cs are the same thing for .NET; keep them in step.
#pragma once
#include "decoder.h"

namespace media {

class Encoder {
public:
    // Formats go by the names the settings have for them. bits is 16, 24, or 32 for floating point, and only counts for lossless ones.
    Encoder(const std::string& path, const std::string& format, int rate, int channels, int bits, const std::string& quality) : channels_(channels) {
        try {
            struct { const char *format, *muxer, *codec; } const kinds[] = {
                {"Flac", "flac", "flac"}, {"Alac", "ipod", "alac"}, {"WavPack", "wv", "wavpack"}, {"Mp3", "mp3", "libmp3lame"}, {"Aac", "ipod", "aac"},
                {"Opus", "opus", "libopus"}, {"Vorbis", "ogg", "libvorbis"}, {"Wav", "wav", bits <= 16 ? "pcm_s16le" : bits <= 24 ? "pcm_s24le" : "pcm_f32le"},
            };
            const char *muxer = nullptr, *name = nullptr;
            for (auto& k : kinds) if (format == k.format) { muxer = k.muxer; name = k.codec; }
            auto codec = name ? avcodec_find_encoder_by_name(name) : nullptr;
            if (!codec) throw Failure{"没有 " + format + " 的编码器\nThere is no encoder for " + format};
            ok(avformat_alloc_output_context2(&fmt_, nullptr, muxer, path.c_str()));
            codec_ = avcodec_alloc_context3(codec);
            codec_->sample_rate = rate;
            codec_->time_base = {1, rate};
            av_channel_layout_default(&codec_->ch_layout, channels);
            auto lossless = format == "Flac" || format == "Alac" || format == "WavPack" || format == "Wav";
            codec_->sample_fmt =
                format == "Flac" ? (bits <= 16 ? AV_SAMPLE_FMT_S16 : AV_SAMPLE_FMT_S32) :
                format == "Alac" ? (bits <= 16 ? AV_SAMPLE_FMT_S16P : AV_SAMPLE_FMT_S32P) :
                format == "WavPack" ? (bits <= 16 ? AV_SAMPLE_FMT_S16P : bits <= 24 ? AV_SAMPLE_FMT_S32P : AV_SAMPLE_FMT_FLTP) :
                format == "Wav" ? (bits <= 16 ? AV_SAMPLE_FMT_S16 : bits <= 24 ? AV_SAMPLE_FMT_S32 : AV_SAMPLE_FMT_FLT) :
                format == "Opus" ? AV_SAMPLE_FMT_FLT : AV_SAMPLE_FMT_FLTP;
            if (lossless && bits > 16 && bits <= 24) codec_->bits_per_raw_sample = 24;
            if (!quality.empty()) {
                auto scale = quality[0];
                auto n = atoi(quality.c_str() + (scale == 'L' || scale == 'V' || scale == 'Q' ? 1 : 0));
                if (scale == 'L') codec_->compression_level = n;
                else if (scale == 'V' || scale == 'Q') { codec_->flags |= AV_CODEC_FLAG_QSCALE; codec_->global_quality = n * FF_QP2LAMBDA; }
                else codec_->bit_rate = n * 1000LL;
            }
            if (fmt_->oformat->flags & AVFMT_GLOBALHEADER) codec_->flags |= AV_CODEC_FLAG_GLOBAL_HEADER;
            ok(avcodec_open2(codec_, codec, nullptr));

            stream_ = avformat_new_stream(fmt_, nullptr);
            stream_->time_base = codec_->time_base;
            ok(avcodec_parameters_from_context(stream_->codecpar, codec_));
            // Without this the file would carry the encoder's name twice, and nothing else reads it.
            fmt_->flags |= AVFMT_FLAG_BITEXACT;
            ok(avio_open(&fmt_->pb, path.c_str(), AVIO_FLAG_WRITE));
            ok(avformat_write_header(fmt_, nullptr));

            block_ = codec_->frame_size > 0 ? codec_->frame_size : 4096;
            waiting_.resize(size_t(block_) * channels);
            packet_ = av_packet_alloc();
            frame_ = av_frame_alloc();
            frame_->format = codec_->sample_fmt;
            frame_->nb_samples = block_;
            frame_->sample_rate = rate;
            av_channel_layout_copy(&frame_->ch_layout, &codec_->ch_layout);
            ok(av_frame_get_buffer(frame_, 0));
            auto whole = bits <= 16 ? 16 : 24;
            scale_ = double(1LL << (whole - 1));
            shift_ = av_get_bytes_per_sample(codec_->sample_fmt) * 8 - whole;
        } catch (...) { close(); throw; }
    }
    ~Encoder() { close(); }
    Encoder(const Encoder&) = delete;

    void write(const float* samples, int count) {
        while (count > 0) {
            auto n = std::min(count, int(waiting_.size()) - count_);
            memcpy(waiting_.data() + count_, samples, size_t(n) * sizeof(float));
            count_ += n;
            samples += n;
            count -= n;
            if (count_ == int(waiting_.size())) encode();
        }
    }

    // Writes what is left and closes the file. Without this the file is not usable.
    void finish() {
        if (finished_) return;
        if (count_ > 0) encode();
        send(nullptr);
        ok(av_write_trailer(fmt_));
        finished_ = true;
        ok(avio_closep(&fmt_->pb));
    }

private:
    AVFormatContext* fmt_ = nullptr;
    AVCodecContext* codec_ = nullptr;
    AVFrame* frame_ = nullptr;
    AVPacket* packet_ = nullptr;
    AVStream* stream_ = nullptr;
    std::vector<float> waiting_;
    int channels_, block_ = 0, shift_ = 0, count_ = 0;
    int64_t sent_ = 0;
    double scale_ = 1;
    bool finished_ = false;

    static void ok(int r) { check(r, "无法写入音频", "The audio could not be written"); }

    // Scaling by a power of two is exact, so whole numbers of this depth come out as they went in.
    int whole(float v) const { return int(std::clamp(std::nearbyint(double(v) * scale_), -scale_, scale_ - 1)); }

    void encode() {
        auto frames = count_ / channels_;
        ok(av_frame_make_writable(frame_));
        frame_->nb_samples = frames;
        frame_->pts = sent_;
        auto planar = av_sample_fmt_is_planar(codec_->sample_fmt) != 0;
        for (int c = 0; c < channels_; c++) {
            auto plane = frame_->extended_data[planar ? c : 0];
            auto step = planar ? 1 : channels_, first = planar ? 0 : c;
            auto in = waiting_.data() + c;
            switch (av_get_packed_sample_fmt(codec_->sample_fmt)) {
                case AV_SAMPLE_FMT_FLT: for (int i = 0; i < frames; i++) reinterpret_cast<float*>(plane)[i * step + first] = in[i * channels_]; break;
                case AV_SAMPLE_FMT_S16: for (int i = 0; i < frames; i++) reinterpret_cast<int16_t*>(plane)[i * step + first] = int16_t(whole(in[i * channels_])); break;
                default: for (int i = 0; i < frames; i++) reinterpret_cast<int32_t*>(plane)[i * step + first] = int32_t(uint32_t(whole(in[i * channels_])) << shift_); break;
            }
        }
        send(frame_);
        sent_ += frames;
        count_ = 0;
    }

    void send(AVFrame* frame) {
        ok(avcodec_send_frame(codec_, frame));
        while (true) {
            auto r = avcodec_receive_packet(codec_, packet_);
            if (r == AVERROR(EAGAIN) || r == AVERROR_EOF) return;
            ok(r);
            av_packet_rescale_ts(packet_, codec_->time_base, stream_->time_base);
            packet_->stream_index = 0;
            ok(av_interleaved_write_frame(fmt_, packet_));
        }
    }

    void close() {
        av_frame_free(&frame_);
        av_packet_free(&packet_);
        avcodec_free_context(&codec_);
        if (!fmt_) return;
        if (fmt_->pb) avio_closep(&fmt_->pb);
        avformat_free_context(fmt_);
        fmt_ = nullptr;
    }
};

// What a song sounds like, in the form AcoustID knows; of the first two minutes, as is usual. Leaves the decoder set to 11025 Hz mono.
inline std::string fingerprint(Decoder& decoder, double start) {
    constexpr int rate = 11025, seconds = 120;
    auto ok = [](int r) { check(r, "无法计算声纹", "The fingerprint could not be made"); };
    struct Output {
        AVFormatContext* fmt = nullptr;
        AVPacket* packet = av_packet_alloc();
        ~Output() {
            av_packet_free(&packet);
            if (!fmt) return;
            if (fmt->pb) { uint8_t* rest; avio_close_dyn_buf(fmt->pb, &rest); av_free(rest); fmt->pb = nullptr; }
            avformat_free_context(fmt);
        }
    } out;
    ok(avformat_alloc_output_context2(&out.fmt, nullptr, "chromaprint", nullptr));
    auto stream = avformat_new_stream(out.fmt, nullptr);
    auto par = stream->codecpar;
    par->codec_type = AVMEDIA_TYPE_AUDIO;
    par->codec_id = AV_CODEC_ID_PCM_S16LE;
    par->sample_rate = rate;
    par->bits_per_coded_sample = 16;
    av_channel_layout_default(&par->ch_layout, 1);
    stream->time_base = {1, rate};
    ok(avio_open_dyn_buf(&out.fmt->pb));
    ok(avformat_write_header(out.fmt, nullptr));
    decoder.configure(rate, 1);
    if (start > 0) decoder.seek(start);
    std::vector<float> buffer(4096);
    auto left = rate * seconds;
    while (left > 0) {
        auto n = decoder.read(buffer.data(), std::min(left, 4096));
        if (n <= 0) break;
        ok(av_new_packet(out.packet, n * 2));
        for (int i = 0; i < n; i++) reinterpret_cast<int16_t*>(out.packet->data)[i] = int16_t(std::clamp(std::nearbyint(buffer[i] * 32768.0f), -32768.0f, 32767.0f));
        out.packet->pts = out.packet->dts = rate * seconds - left;
        out.packet->duration = n;
        auto r = av_write_frame(out.fmt, out.packet);
        av_packet_unref(out.packet);
        ok(r);
        left -= n;
    }
    if (left == rate * seconds) ok(AVERROR_INVALIDDATA);
    ok(av_write_trailer(out.fmt));
    uint8_t* text;
    auto size = avio_close_dyn_buf(out.fmt->pb, &text);
    out.fmt->pb = nullptr;
    if (size <= 0 || !text) { av_free(text); ok(AVERROR_INVALIDDATA); }
    std::string all(reinterpret_cast<char*>(text), size);
    av_free(text);
    while (!all.empty() && (all.back() == '\n' || all.back() == '\0')) all.pop_back();
    return all;
}

}  // namespace media
