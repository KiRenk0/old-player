// What Kotlin sees of FFmpeg. The work itself is in shared/media, which the iPhone uses too.
#include <jni.h>
#include "../../../../../shared/media/decoder.h"
#include "../../../../../shared/media/encoder.h"

namespace {

JavaVM* g_vm;
jclass g_failure;
jmethodID g_read, g_seek, g_length;

JNIEnv* env() {
    JNIEnv* e = nullptr;
    g_vm->GetEnv(reinterpret_cast<void**>(&e), JNI_VERSION_1_6);
    return e;
}

std::string string(JNIEnv* e, jstring s) {
    auto text = e->GetStringUTFChars(s, nullptr);
    std::string all = text;
    e->ReleaseStringUTFChars(s, text);
    return all;
}

// A ByteSource. Runs on the thread that called into this library, so the JVM is always attached.
struct JavaInput : media::Input {
    static constexpr int kBuffer = 64 * 1024;
    jobject stream;
    jbyteArray bytes;
    jthrowable error = nullptr;  // why the stream stopped giving data; a lost connection is not the end of the song

    JavaInput(JNIEnv* e, jobject s) : stream(e->NewGlobalRef(s)), bytes(static_cast<jbyteArray>(e->NewGlobalRef(e->NewByteArray(kBuffer)))) {}
    ~JavaInput() override {
        auto e = env();
        if (error) e->DeleteGlobalRef(error);
        e->DeleteGlobalRef(stream);
        e->DeleteGlobalRef(bytes);
    }
    bool broken() const override { return error; }

    int read(uint8_t* buffer, int size) override {
        auto e = env();
        size = std::min(size, kBuffer);
        auto n = e->CallIntMethod(stream, g_read, bytes, size);
        if (caught(e)) return AVERROR(EIO);
        if (n <= 0) return AVERROR_EOF;
        e->GetByteArrayRegion(bytes, 0, n, reinterpret_cast<jbyte*>(buffer));
        return n;
    }

    int64_t seek(int64_t offset, int whence) override {
        auto e = env();
        auto r = whence & AVSEEK_SIZE ? e->CallLongMethod(stream, g_length) : e->CallLongMethod(stream, g_seek, jlong(offset), jint(whence & 3));
        return caught(e) ? AVERROR(EIO) : r;
    }

    bool caught(JNIEnv* e) {
        auto t = e->ExceptionOccurred();
        if (!t) return false;
        e->ExceptionClear();
        if (error) e->DeleteGlobalRef(error);
        error = static_cast<jthrowable>(e->NewGlobalRef(t));
        e->DeleteLocalRef(t);
        return true;
    }
};

void raise(JNIEnv* e, jthrowable cause, const media::Failure& f) {
    if (cause) e->Throw(cause); else e->ThrowNew(g_failure, f.text.c_str());
}

struct Open {
    JavaInput* java = nullptr;  // belongs to the decoder; null for files
    std::unique_ptr<media::Decoder> decoder;
    jthrowable cause() const { return java ? java->error : nullptr; }
};
Open* open(jlong handle) { return reinterpret_cast<Open*>(handle); }
media::Decoder* at(jlong handle) { return open(handle)->decoder.get(); }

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

// Takes ownership of fd. Exactly one of fd and stream is used.
JNIEXPORT jlong FN(open)(JNIEnv* e, jobject, jint fd, jobject stream, jstring name, jboolean strict) {
    auto o = std::make_unique<Open>();
    std::unique_ptr<media::Input> input;
    if (stream) input.reset(o->java = new JavaInput(e, stream)); else input = std::make_unique<media::FileInput>(fd);
    o->decoder = std::make_unique<media::Decoder>(std::move(input), string(e, name), strict);
    try {
        o->decoder->open();
        return reinterpret_cast<jlong>(o.release());
    } catch (const media::Failure& f) {
        auto cause = o->cause() ? static_cast<jthrowable>(e->NewLocalRef(o->cause())) : nullptr;
        o.reset();
        raise(e, cause, f);
        return 0;
    }
}

JNIEXPORT void FN(close)(JNIEnv*, jobject, jlong h) { delete open(h); }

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
    // Whoever reads a stream calls back into Java, so the array cannot be held still meanwhile.
    thread_local std::vector<float> buffer;
    if (buffer.size() < size_t(samples)) buffer.resize(samples);
    try {
        auto got = at(h)->read(buffer.data(), samples);
        e->SetFloatArrayRegion(target, 0, got, buffer.data());
        return got;
    } catch (const media::Failure& f) { raise(e, open(h)->cause(), f); return 0; }
}

JNIEXPORT void FN(seek)(JNIEnv* e, jobject, jlong h, jdouble seconds) {
    try { at(h)->seek(seconds); }
    catch (const media::Failure& f) { raise(e, open(h)->cause(), f); }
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

JNIEXPORT jint FN(damage)(JNIEnv*, jobject, jlong h) { return at(h)->damage(); }

JNIEXPORT jbyteArray FN(streamInfo)(JNIEnv* e, jobject, jlong h) {
    auto p = at(h)->streamInfo();
    return p ? bytes(e, p, 34) : nullptr;
}

// ---- writing ---------------------------------------------------------------------------------

JNIEXPORT jlong FN(encoderOpen)(JNIEnv* e, jobject, jstring path, jstring format, jint rate, jint channels, jint bits, jstring quality) {
    try { return reinterpret_cast<jlong>(new media::Encoder(string(e, path), string(e, format), rate, channels, bits, string(e, quality))); }
    catch (const media::Failure& f) { raise(e, nullptr, f); return 0; }
}

JNIEXPORT void FN(encoderWrite)(JNIEnv* e, jobject, jlong h, jfloatArray samples, jint count) {
    auto data = e->GetFloatArrayElements(samples, nullptr);
    try { reinterpret_cast<media::Encoder*>(h)->write(data, count); }
    catch (const media::Failure& f) { e->ReleaseFloatArrayElements(samples, data, JNI_ABORT); raise(e, nullptr, f); return; }
    e->ReleaseFloatArrayElements(samples, data, JNI_ABORT);
}

JNIEXPORT void FN(encoderFinish)(JNIEnv* e, jobject, jlong h) {
    try { reinterpret_cast<media::Encoder*>(h)->finish(); }
    catch (const media::Failure& f) { raise(e, nullptr, f); }
}

JNIEXPORT void FN(encoderClose)(JNIEnv*, jobject, jlong h) { delete reinterpret_cast<media::Encoder*>(h); }

JNIEXPORT jstring FN(fingerprint)(JNIEnv* e, jobject, jlong h, jdouble start) {
    try { return e->NewStringUTF(media::fingerprint(*at(h), start).c_str()); }
    catch (const media::Failure& f) { raise(e, open(h)->cause(), f); return nullptr; }
}

}  // extern "C"
