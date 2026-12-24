// FFmpeg decoding for the Kotlin engine: any file or stream in, interleaved float out.
// windows/OldPlayer.Core/Audio/FFmpegDecoder.cs is the same thing for .NET; keep the two in step.
#include <jni.h>
#include <unistd.h>
#include <algorithm>
#include <climits>
#include <cmath>
#include <cstring>
#include <memory>
#include <string>
#include <vector>
extern "C" {
#include <libavcodec/avcodec.h>
#include <libavformat/avformat.h>
#include <libavutil/opt.h>
#include <libswresample/swresample.h>
}

namespace {

JavaVM* g_vm;
jclass g_failure;
jmethodID g_read, g_seek, g_length;

struct Failure { std::string text; };

std::string reason(int error) {
    char text[AV_ERROR_MAX_STRING_SIZE]{};
    av_strerror(error, text, sizeof text);
    return text;
}

// Both languages, a line each; DecoderException picks one.
Failure failure(int r, const char* zh, const char* en) {
    return {std::string(zh) + "：" + reason(r) + "\n" + en + ": " + reason(r)};
}

void check(int r, const char* zh, const char* en) {
    if (r < 0) throw failure(r, zh, en);
}

JNIEnv* env() {
    JNIEnv* e = nullptr;
    g_vm->GetEnv(reinterpret_cast<void**>(&e), JNI_VERSION_1_6);
    return e;
}

bool isDsd(AVCodecID id) {
    return id == AV_CODEC_ID_DSD_LSBF || id == AV_CODEC_ID_DSD_MSBF || id == AV_CODEC_ID_DSD_LSBF_PLANAR || id == AV_CODEC_ID_DSD_MSBF_PLANAR;
}

bool isLossless(AVCodecID id) {
    auto d = avcodec_descriptor_get(id);
    return d && (d->props & AV_CODEC_PROP_LOSSLESS) && !(d->props & AV_CODEC_PROP_LOSSY);
}

class Decoder {
public:
    int64_t bitRate = 0;
    int sampleRate = 0, channels = 0, bits = 0, outRate = 0, outChannels = 0;
    double seconds = 0;
    bool dsd = false, lossless = false;
    const char* codecName = "";
    const char* container = "";
    jthrowable inputError = nullptr;  // why the stream stopped giving data; a lost connection is not the end of the song

    // Takes ownership of fd. Exactly one of fd and stream is used.
    Decoder(JNIEnv* e, int fd, jobject stream, std::string name) : fd_(fd), name_(std::move(name)) {
        if (stream) {
            stream_ = e->NewGlobalRef(stream);
            bytes_ = static_cast<jbyteArray>(e->NewGlobalRef(e->NewByteArray(kBuffer)));
        }
    }

    ~Decoder() {
        close();
        auto e = env();
        if (inputError) e->DeleteGlobalRef(inputError);
        if (stream_) e->DeleteGlobalRef(stream_);
        if (bytes_) e->DeleteGlobalRef(bytes_);
        if (fd_ >= 0) ::close(fd_);
    }

    void open() {
        openInput();
        auto par = st_->codecpar;
        dsd = isDsd(par->codec_id);
        lossless = dsd || isLossless(par->codec_id);
        startTime_ = st_->start_time != AV_NOPTS_VALUE ? st_->start_time * av_q2d(st_->time_base) : 0;
        // FFmpeg reports DSD as bytes per second per channel; show the bit rate people know (2.8224 MHz).
        sampleRate = dsd ? par->sample_rate * 8 : par->sample_rate;
        channels = par->ch_layout.nb_channels;
        bits = dsd ? 1 : par->bits_per_raw_sample > 0 ? par->bits_per_raw_sample
             : par->bits_per_coded_sample > 0 && isLossless(par->codec_id) ? par->bits_per_coded_sample : 0;
        bitRate = par->bit_rate > 0 ? par->bit_rate : fmt_->bit_rate;
        codecName = avcodec_get_name(par->codec_id);
        container = fmt_->iformat->name;
        seconds = fmt_->duration > 0 ? fmt_->duration / double(AV_TIME_BASE) : st_->duration > 0 ? st_->duration * av_q2d(st_->time_base) : 0;
        // Headerless streams only get a guess from the bit rate, which can be far off. Local files are cheap to measure.
        if (fd_ >= 0 && (seconds <= 0 || fmt_->duration_estimation_method == AVFMT_DURATION_FROM_BITRATE)) {
            auto measured = measure();
            close();
            openInput();
            if (measured > 0) seconds = measured;
        }
        configure(dsd ? 176400 : sampleRate, channels);
    }

    void configure(int rate, int count) {
        outRate = rate;
        outChannels = count;
        swr_free(&swr_);
        at_ = left_ = 0;
    }

    // Returns samples written, always whole frames; 0 at the end.
    int read(JNIEnv* e, jfloatArray target, int wanted) {
        wanted -= wanted % outChannels;
        int written = 0;
        while (written < wanted) {
            if (left_ == 0 && !fill()) break;
            auto n = std::min(left_, wanted - written);
            e->SetFloatArrayRegion(target, written, n, pending_.data() + at_);
            at_ += n;
            left_ -= n;
            written += n;
        }
        return written;
    }

    // Sample-accurate where the container has usable timestamps.
    void seek(double position) {
        auto target = std::max(0.0, position) + startTime_;
        auto ts = static_cast<int64_t>(target / av_q2d(st_->time_base));
        auto r = avformat_seek_file(fmt_, st_->index, INT64_MIN, ts, ts, 0);
        if (r < 0) r = av_seek_frame(fmt_, st_->index, ts, AVSEEK_FLAG_BACKWARD | AVSEEK_FLAG_ANY);
        check(r, "无法跳转", "Cannot seek");
        avcodec_flush_buffers(codec_);
        swr_free(&swr_);
        at_ = left_ = 0;
        inputEof_ = codecEof_ = false;
        dropBefore_ = target;
    }

    std::vector<std::string> tags() const {
        std::vector<std::string> all;
        for (auto set : {fmt_->metadata, st_->metadata}) {
            const AVDictionaryEntry* t = nullptr;
            while ((t = av_dict_iterate(set, t))) { all.emplace_back(t->key); all.emplace_back(t->value); }
        }
        return all;
    }

    AVPacket* picture() const {
        for (unsigned i = 0; i < fmt_->nb_streams; i++) {
            auto s = fmt_->streams[i];
            if ((s->disposition & AV_DISPOSITION_ATTACHED_PIC) && s->attached_pic.size > 0) return &s->attached_pic;
        }
        return nullptr;
    }

private:
    static constexpr int kBuffer = 64 * 1024;
    int fd_;
    std::string name_;
    jobject stream_ = nullptr;
    jbyteArray bytes_ = nullptr;
    AVFormatContext* fmt_ = nullptr;
    AVIOContext* io_ = nullptr;
    AVCodecContext* codec_ = nullptr;
    AVStream* st_ = nullptr;
    AVPacket* packet_ = nullptr;
    AVFrame* frame_ = nullptr;
    SwrContext* swr_ = nullptr;
    AVChannelLayout inLayout_{};
    int inRate_ = 0, inFormat_ = -1, damage_ = 0;
    std::vector<float> pending_;
    int at_ = 0, left_ = 0;
    bool inputEof_ = false, codecEof_ = false;
    double dropBefore_ = NAN, startTime_ = 0;

    void close() {
        swr_free(&swr_);
        av_channel_layout_uninit(&inLayout_);
        inFormat_ = -1;
        av_frame_free(&frame_);
        av_packet_free(&packet_);
        avcodec_free_context(&codec_);
        avformat_close_input(&fmt_);
        if (io_) { av_freep(&io_->buffer); avio_context_free(&io_); }
    }

    void openInput() {
        if (fd_ >= 0) lseek(fd_, 0, SEEK_SET);
        auto buffer = static_cast<uint8_t*>(av_malloc(kBuffer));
        io_ = avio_alloc_context(buffer, kBuffer, 0, this, onRead, nullptr, onSeek);
        fmt_ = avformat_alloc_context();
        fmt_->pb = io_;
        fmt_->flags |= AVFMT_FLAG_CUSTOM_IO;
        check(avformat_open_input(&fmt_, name_.c_str(), nullptr, nullptr), "无法打开文件", "Cannot open the file");
        check(avformat_find_stream_info(fmt_, nullptr), "无法读取流信息", "Cannot read the stream information");
        const AVCodec* decoder = nullptr;
        auto index = av_find_best_stream(fmt_, AVMEDIA_TYPE_AUDIO, -1, -1, &decoder, 0);
        check(index, "没有可播放的音轨", "There is no audio track to play");
        st_ = fmt_->streams[index];
        for (unsigned i = 0; i < fmt_->nb_streams; i++) if (int(i) != index) fmt_->streams[i]->discard = AVDISCARD_ALL;
        codec_ = avcodec_alloc_context3(decoder);
        check(avcodec_parameters_to_context(codec_, st_->codecpar), "解码参数无效", "Invalid decoder parameters");
        // Needed for the decoder to trim encoder delay and padding, which is what makes MP3/AAC gapless.
        codec_->pkt_timebase = st_->time_base;
        check(avcodec_open2(codec_, decoder, nullptr), "解码器打开失败", "Cannot open the decoder");
        packet_ = av_packet_alloc();
        frame_ = av_frame_alloc();
        inputEof_ = codecEof_ = false;
    }

    double measure() {
        int64_t ticks = 0, first = INT64_MAX, last = INT64_MIN;
        while (av_read_frame(fmt_, packet_) >= 0) {
            if (packet_->stream_index == st_->index) {
                ticks += packet_->duration;
                if (packet_->pts != AV_NOPTS_VALUE) {
                    first = std::min(first, packet_->pts);
                    last = std::max(last, packet_->pts + packet_->duration);
                }
            }
            av_packet_unref(packet_);
        }
        if (last > first) ticks = std::max(ticks, last - first);
        return ticks * av_q2d(st_->time_base);
    }

    bool fill() {
        while (true) {
            if (codecEof_) return swr_ && resample(nullptr, 0);
            auto r = avcodec_receive_frame(codec_, frame_);
            if (r == 0) {
                auto got = convert();
                av_frame_unref(frame_);
                if (got) return true;
                continue;
            }
            if (r == AVERROR_EOF) { codecEof_ = true; continue; }
            if (r != AVERROR(EAGAIN)) {
                if (++damage_ > 500) throw failure(r, "文件损坏", "The file is damaged");
                continue;
            }
            if (inputEof_) { codecEof_ = true; continue; }
            if (readPacket() < 0) {
                inputEof_ = true;
                avcodec_send_packet(codec_, nullptr);
                continue;
            }
            // A damaged packet is dropped so one bad frame does not end the song.
            avcodec_send_packet(codec_, packet_);
            av_packet_unref(packet_);
        }
    }

    int readPacket() {
        while (true) {
            auto r = av_read_frame(fmt_, packet_);
            if (r < 0) {
                if (inputError) throw Failure{};
                return r;
            }
            if (packet_->stream_index == st_->index) return 0;
            av_packet_unref(packet_);
        }
    }

    bool convert() {
        auto f = frame_;
        if (f->nb_samples <= 0) return false;
        if (!swr_ || inRate_ != f->sample_rate || inFormat_ != f->format || av_channel_layout_compare(&inLayout_, &f->ch_layout) != 0) {
            swr_free(&swr_);
            AVChannelLayout in{}, out{};
            if (f->ch_layout.order == AV_CHANNEL_ORDER_UNSPEC) av_channel_layout_default(&in, f->ch_layout.nb_channels);
            else av_channel_layout_copy(&in, &f->ch_layout);
            if (in.nb_channels == outChannels) av_channel_layout_copy(&out, &in); else av_channel_layout_default(&out, outChannels);
            auto r = swr_alloc_set_opts2(&swr_, &out, AV_SAMPLE_FMT_FLT, outRate, &in, AVSampleFormat(f->format), f->sample_rate, 0, nullptr);
            if (r >= 0) {
                av_opt_set_int(swr_, "filter_size", 64, 0);
                av_opt_set_double(swr_, "cutoff", 0.97, 0);
            }
            if (r >= 0) r = swr_init(swr_);
            av_channel_layout_uninit(&in);
            av_channel_layout_uninit(&out);
            check(r, "重采样初始化失败", "Cannot start the resampler");
            inRate_ = f->sample_rate;
            inFormat_ = f->format;
            av_channel_layout_copy(&inLayout_, &f->ch_layout);
        }
        int skip = 0;
        if (!std::isnan(dropBefore_)) {
            if (f->best_effort_timestamp != AV_NOPTS_VALUE) {
                auto start = f->best_effort_timestamp * av_q2d(st_->time_base);
                skip = int(std::clamp(std::round((dropBefore_ - start) * f->sample_rate), 0.0, double(INT_MAX)));
                if (skip >= f->nb_samples) return false;
            }
            dropBefore_ = NAN;
        }
        auto format = AVSampleFormat(f->format);
        auto planar = av_sample_fmt_is_planar(format) != 0;
        auto count = f->ch_layout.nb_channels;
        auto step = av_get_bytes_per_sample(format) * (planar ? 1 : count);
        std::vector<const uint8_t*> in(planar ? count : 1);
        for (size_t i = 0; i < in.size(); i++) in[i] = f->extended_data[i] + size_t(skip) * step;
        return resample(in.data(), f->nb_samples - skip);
    }

    bool resample(const uint8_t** in, int frames) {
        auto capacity = swr_get_out_samples(swr_, frames);
        if (capacity <= 0) return false;
        if (pending_.size() < size_t(capacity) * outChannels) pending_.resize(size_t(capacity) * outChannels);
        uint8_t* out[] = {reinterpret_cast<uint8_t*>(pending_.data())};
        auto got = swr_convert(swr_, out, capacity, in, frames);
        check(got, "重采样失败", "Resampling failed");
        at_ = 0;
        left_ = got * outChannels;
        return got > 0;
    }

    // Runs on the thread that called into this library, so the JVM is always attached.
    static int onRead(void* self, uint8_t* buffer, int size) {
        auto d = static_cast<Decoder*>(self);
        if (d->fd_ >= 0) {
            auto n = ::read(d->fd_, buffer, size);
            return n > 0 ? int(n) : n == 0 ? AVERROR_EOF : AVERROR(errno);
        }
        auto e = env();
        size = std::min(size, kBuffer);
        auto n = e->CallIntMethod(d->stream_, g_read, d->bytes_, size);
        if (d->caught(e)) return AVERROR(EIO);
        if (n <= 0) return AVERROR_EOF;
        e->GetByteArrayRegion(d->bytes_, 0, n, reinterpret_cast<jbyte*>(buffer));
        return n;
    }

    static int64_t onSeek(void* self, int64_t offset, int whence) {
        auto d = static_cast<Decoder*>(self);
        if (d->fd_ >= 0) {
            if (whence & AVSEEK_SIZE) {
                auto now = lseek64(d->fd_, 0, SEEK_CUR);
                auto size = lseek64(d->fd_, 0, SEEK_END);
                lseek64(d->fd_, now, SEEK_SET);
                return size;
            }
            return lseek64(d->fd_, offset, whence & 3);
        }
        auto e = env();
        auto r = whence & AVSEEK_SIZE ? e->CallLongMethod(d->stream_, g_length) : e->CallLongMethod(d->stream_, g_seek, jlong(offset), jint(whence & 3));
        return d->caught(e) ? AVERROR(EIO) : r;
    }

    bool caught(JNIEnv* e) {
        auto t = e->ExceptionOccurred();
        if (!t) return false;
        e->ExceptionClear();
        if (inputError) e->DeleteGlobalRef(inputError);
        inputError = static_cast<jthrowable>(e->NewGlobalRef(t));
        e->DeleteLocalRef(t);
        return true;
    }
};

void raise(JNIEnv* e, jthrowable cause, const Failure& f) {
    if (cause) e->Throw(cause); else e->ThrowNew(g_failure, f.text.c_str());
}

Decoder* at(jlong handle) { return reinterpret_cast<Decoder*>(handle); }

// Tags may hold any bytes; NewStringUTF would abort on some of them, so text crosses as bytes.
jbyteArray bytes(JNIEnv* e, const void* data, size_t size) {
    auto a = e->NewByteArray(jsize(size));
    if (a) e->SetByteArrayRegion(a, 0, jsize(size), static_cast<const jbyte*>(data));
    return a;
}

}  // namespace

extern "C" {

JNIEXPORT jint JNI_OnLoad(JavaVM* vm, void*) {
    g_vm = vm;
    auto e = env();
    g_failure = static_cast<jclass>(e->NewGlobalRef(e->FindClass("com/oldplayer/core/audio/DecoderException")));
    auto source = e->FindClass("com/oldplayer/core/audio/ByteSource");
    g_read = e->GetMethodID(source, "read", "([BI)I");
    g_seek = e->GetMethodID(source, "seek", "(JI)J");
    g_length = e->GetMethodID(source, "length", "()J");
    av_log_set_level(AV_LOG_QUIET);
    return JNI_VERSION_1_6;
}

#define FN(name) JNICALL Java_com_oldplayer_core_audio_Native_##name

JNIEXPORT jlong FN(open)(JNIEnv* e, jobject, jint fd, jobject stream, jstring name) {
    auto text = e->GetStringUTFChars(name, nullptr);
    auto d = std::make_unique<Decoder>(e, fd, stream, text);
    e->ReleaseStringUTFChars(name, text);
    try {
        d->open();
        return reinterpret_cast<jlong>(d.release());
    } catch (const Failure& f) {
        auto cause = d->inputError ? static_cast<jthrowable>(e->NewLocalRef(d->inputError)) : nullptr;
        d.reset();
        raise(e, cause, f);
        return 0;
    }
}

JNIEXPORT void FN(close)(JNIEnv*, jobject, jlong h) { delete at(h); }

// rate, channels, bits, bit rate, dsd, lossless, microseconds
JNIEXPORT jlongArray FN(facts)(JNIEnv* e, jobject, jlong h) {
    auto d = at(h);
    jlong v[] = {d->sampleRate, d->channels, d->bits, d->bitRate, d->dsd, d->lossless, jlong(d->seconds * 1e6)};
    auto a = e->NewLongArray(7);
    e->SetLongArrayRegion(a, 0, 7, v);
    return a;
}

JNIEXPORT jstring FN(names)(JNIEnv* e, jobject, jlong h) {
    return e->NewStringUTF((std::string(at(h)->codecName) + "\n" + at(h)->container).c_str());
}

JNIEXPORT void FN(configure)(JNIEnv*, jobject, jlong h, jint rate, jint channels) { at(h)->configure(rate, channels); }

JNIEXPORT jint FN(read)(JNIEnv* e, jobject, jlong h, jfloatArray target, jint samples) {
    try { return at(h)->read(e, target, samples); }
    catch (const Failure& f) { raise(e, at(h)->inputError, f); return 0; }
}

JNIEXPORT void FN(seek)(JNIEnv* e, jobject, jlong h, jdouble seconds) {
    try { at(h)->seek(seconds); }
    catch (const Failure& f) { raise(e, at(h)->inputError, f); }
}

JNIEXPORT jobjectArray FN(tags)(JNIEnv* e, jobject, jlong h) {
    auto all = at(h)->tags();
    auto a = e->NewObjectArray(jsize(all.size()), e->FindClass("[B"), nullptr);
    for (size_t i = 0; i < all.size(); i++) {
        auto b = bytes(e, all[i].data(), all[i].size());
        e->SetObjectArrayElement(a, jsize(i), b);
        e->DeleteLocalRef(b);
    }
    return a;
}

JNIEXPORT jbyteArray FN(picture)(JNIEnv* e, jobject, jlong h) {
    auto p = at(h)->picture();
    return p ? bytes(e, p->data, p->size) : nullptr;
}

}  // extern "C"
