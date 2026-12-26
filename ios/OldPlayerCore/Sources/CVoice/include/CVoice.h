// shared/sing/voice.h for Swift. See SongStream.swift.
#pragma once
#include <stddef.h>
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
#ifdef __cplusplus
}
#endif
