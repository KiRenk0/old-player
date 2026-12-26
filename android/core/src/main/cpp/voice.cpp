// Java side: Sing.kt.
#include <android/asset_manager_jni.h>
#include <jni.h>
#include <memory>
#include "../../../../../shared/sing/voice.h"

static voice::Separator* at(jlong h) { return reinterpret_cast<voice::Separator*>(h); }
static void fail(JNIEnv* e, const char* what) { e->ThrowNew(e->FindClass("java/io/IOException"), what); }

extern "C" {
#define FN(name) JNICALL Java_com_oldplayer_core_audio_Native_##name

JNIEXPORT jlong FN(voiceOpen)(JNIEnv* e, jobject, jobject assets, jstring name, jint rate) {
    auto text = e->GetStringUTFChars(name, nullptr);
    std::unique_ptr<AAsset, void (*)(AAsset*)> file(AAssetManager_open(AAssetManager_fromJava(e, assets), text, AASSET_MODE_BUFFER), [](AAsset* a) { if (a) AAsset_close(a); });
    e->ReleaseStringUTFChars(name, text);
    try {
        const void* data = file ? AAsset_getBuffer(file.get()) : nullptr;
        if (!data) throw std::runtime_error("voice.bin is missing");
        return reinterpret_cast<jlong>(new voice::Separator(static_cast<const uint8_t*>(data), AAsset_getLength64(file.get()), rate));
    } catch (const std::exception& x) {
        fail(e, x.what());
        return 0;
    }
}

JNIEXPORT jint FN(voiceHop)(JNIEnv*, jobject, jlong h) { return at(h)->hop; }
JNIEXPORT void FN(voiceReset)(JNIEnv*, jobject, jlong h) { at(h)->reset(); }
JNIEXPORT void FN(voiceClose)(JNIEnv*, jobject, jlong h) { delete at(h); }

JNIEXPORT void FN(voiceRun)(JNIEnv* e, jobject, jlong h, jfloatArray mix, jint first, jint count, jfloatArray out) {
    // Not the critical kind: this takes a tenth of a second, too long to hold up the garbage collector.
    auto from = e->GetFloatArrayElements(mix, nullptr), to = e->GetFloatArrayElements(out, nullptr);
    try {
        if (!from || !to) throw std::runtime_error("memory");
        at(h)->run(from, first, count, to);
    } catch (const std::exception& x) {
        fail(e, x.what());
    }
    if (from) e->ReleaseFloatArrayElements(mix, from, JNI_ABORT);
    if (to) e->ReleaseFloatArrayElements(out, to, 0);
}
}
