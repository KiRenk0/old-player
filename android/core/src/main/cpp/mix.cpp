// Java side: Mix.kt.
#include <android/asset_manager_jni.h>
#include <jni.h>
#include <memory>
#include "../../../../../shared/mix/smartmix.h"
#include "../../../../../shared/sing/voice.h"

using Stop = std::atomic<bool>;

extern "C" {
#define FN(name) JNICALL Java_com_oldplayer_core_audio_Native_##name

JNIEXPORT jlong FN(mixStopper)(JNIEnv*, jobject) { return reinterpret_cast<jlong>(new Stop(false)); }
JNIEXPORT void FN(mixStop)(JNIEnv*, jobject, jlong s) { reinterpret_cast<Stop*>(s)->store(true); }
JNIEXPORT void FN(mixFree)(JNIEnv*, jobject, jlong s) { delete reinterpret_cast<Stop*>(s); }

/// Null, or {samples, {cut, resume, onBeat, beats, then at, second, item frame of every place}}.
JNIEXPORT jobjectArray FN(mixMake)(JNIEnv* e, jobject, jobject assets, jfloatArray first, jlong firstFrom, jfloatArray second, jlong secondFrom, jint rate, jboolean joined, jlong stopper) {
    const auto stop = reinterpret_cast<const Stop*>(stopper);
    const auto one = e->GetFloatArrayElements(first, nullptr), two = e->GetFloatArrayElements(second, nullptr);
    jobjectArray result = nullptr;
    try {
        if (!one || !two) throw std::runtime_error("memory");
        std::unique_ptr<voice::Separator> cutter;
        const auto voices = [&](const float* stereo, int frames) -> mix::Floats {
            if (!cutter) {
                std::unique_ptr<AAsset, void (*)(AAsset*)> file(AAssetManager_open(AAssetManager_fromJava(e, assets), "sing/voice.bin", AASSET_MODE_BUFFER), [](AAsset* a) { if (a) AAsset_close(a); });
                const void* data = file ? AAsset_getBuffer(file.get()) : nullptr;
                if (!data) return {}; // songs can be joined without it
                cutter = std::make_unique<voice::Separator>(static_cast<const uint8_t*>(data), AAsset_getLength64(file.get()), rate);
            }
            return mix::splitVoice(*cutter, stereo, frames, stop);
        };
        const auto t = mix::make(one, e->GetArrayLength(first) / 2, firstFrom, two, e->GetArrayLength(second) / 2, secondFrom, rate, voices, joined, stop);
        if (t) {
            std::vector<jlong> facts{t->cut, t->resume, t->onBeat, t->beats};
            for (const auto& p : t->places) { facts.push_back(p.at); facts.push_back(p.second); facts.push_back(p.itemFrame); }
            const auto samples = e->NewFloatArray((jsize)t->samples.size());
            const auto places = e->NewLongArray((jsize)facts.size());
            const auto array = samples && places ? e->NewObjectArray(2, e->FindClass("java/lang/Object"), nullptr) : nullptr;
            if (array) {
                e->SetFloatArrayRegion(samples, 0, (jsize)t->samples.size(), t->samples.data());
                e->SetLongArrayRegion(places, 0, (jsize)facts.size(), facts.data());
                e->SetObjectArrayElement(array, 0, samples);
                e->SetObjectArrayElement(array, 1, places);
                result = array;
            }
        }
    } catch (const mix::Cancelled&) { // nobody waits for it any more
    } catch (const std::exception& x) {
        e->ThrowNew(e->FindClass("java/io/IOException"), x.what());
    }
    if (one) e->ReleaseFloatArrayElements(first, one, JNI_ABORT);
    if (two) e->ReleaseFloatArrayElements(second, two, JNI_ABORT);
    return result;
}
}
