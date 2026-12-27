// shared/sing/voice.h for Swift. See SongStream.swift.
#pragma once
#include <stddef.h>
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
typedef struct OPVoice OPVoice;
/// Null when the data is not a voice model.
OPVoice* _Nullable op_voice_open(const void* _Nonnull data, size_t size, int rate);
void op_voice_close(OPVoice* _Nonnull v);
int op_voice_hop(const OPVoice* _Nonnull v);
void op_voice_reset(OPVoice* _Nonnull v);
void op_voice_run(OPVoice* _Nonnull v, const float* _Nonnull mix, int first, int count, float* _Nonnull voice);
/// For the tests: 2 * 64 * 1024 magnitudes in, as many mask values out. False when the data is not a voice model.
int op_voice_mask(const void* _Nonnull data, size_t size, const float* _Nonnull magnitudes, float* _Nonnull mask);

// shared/mix/smartmix.h. See Mix.swift.
typedef struct OPStop OPStop;
OPStop* _Nonnull op_stop_new(void);
void op_stop_set(OPStop* _Nonnull s);
void op_stop_free(OPStop* _Nonnull s);
typedef struct OPMix OPMix;
typedef struct { int64_t cut, resume; int onBeat, beats; double firstBpm, secondBpm; int frames, places; } OPMixFacts;
typedef struct { int at, second; int64_t itemFrame; } OPMixPlace;
/// Null when the songs are best played one after the other, or `stop` was set. `model` may be null.
OPMix* _Nullable op_mix_make(const void* _Nullable model, size_t size, const float* _Nonnull first, int firstFrames, int64_t firstFrom, const float* _Nonnull second, int secondFrames, int64_t secondFrom, int rate, int joined, const OPStop* _Nonnull stop);
void op_mix_free(OPMix* _Nonnull m);
OPMixFacts op_mix_facts(const OPMix* _Nonnull m);
const float* _Nonnull op_mix_samples(const OPMix* _Nonnull m);
OPMixPlace op_mix_place(const OPMix* _Nonnull m, int i);
#ifdef __cplusplus
}
#endif
